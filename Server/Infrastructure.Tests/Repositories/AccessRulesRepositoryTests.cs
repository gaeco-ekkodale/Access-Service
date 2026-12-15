// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Repositories;

/// <summary>
/// The rules on PostgreSQL: resolution along the class tree of the guideline projection, the expansion
/// into rows, the derivation of the migration, saving with its limits, and guideline updates.
/// </summary>
/// <remarks>
/// The tree: Root ← Element ← BuiltElement ← Wall ← WallStandardCase, and BuiltElement ← Door.
/// </remarks>
public class AccessRulesRepositoryTests : IClassFixture<PostgresFixture>
{
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");
    private static readonly Guid Other = Guid.Parse("0be00000-0000-0000-0000-000000000002");
    private static readonly Guid Unknown = Guid.Parse("0aa00000-0000-0000-0000-000000000003");

    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Group = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherGroup = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private readonly PostgresFixture _fixture;

    public AccessRulesRepositoryTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RuleOnTheTopClass_GivesEveryPropertyBelowItsRight_AndClassesWithoutARuleHaveNone()
    {
        await using var services = await CreateServicesAsync();

        await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Read));
        var expansion = await ExpandAsync(services, Group);

        expansion.ShouldBe(new AccessRuleExpansion(11, 0, 0));
        (await RowsAsync(Group)).ShouldAllBe(r => r.Right == PropertyRight.Read && r.Class != "Thing");
    }

    [Fact]
    public async Task GuidelineRule_ReachesEveryClass_AlsoOneArrivingLater_AndClassesBelowCanDiffer()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(AccessRuleTarget.Of(Ifc), PropertyRight.Read), Set(Class("Wall"), PropertyRight.None));
        await ExpandAsync(services, Group);

        await ApplyAsync(services, Upserted(Ifc, "Slab", null, "Depth"));
        await ExpandAsync(services, Group);

        var rows = await RowsAsync(Group);
        rows.Select(r => r.Class).Distinct().Order().ShouldBe(["BuiltElement", "Door", "Element", "Root", "Slab"]);
        rows.ShouldAllBe(r => r.Right == PropertyRight.Read);
    }

    [Fact]
    public async Task RemovingTheGuidelineRule_LeavesNoAccess()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(AccessRuleTarget.Of(Ifc), PropertyRight.Write), Set(Class("Door"), PropertyRight.Read));
        await ExpandAsync(services, Group);

        (await CommitAsync(services, Group, Remove(AccessRuleTarget.Of(Ifc)))).ShouldBe(new AccessRuleCommitResult(0, 0, 1));
        await ExpandAsync(services, Group);

        (await RowsAsync(Group)).ShouldBe([("Door", "Height", PropertyRight.Read), ("Door", "Name", PropertyRight.Read), ("Door", "Width", PropertyRight.Read)]);
    }

    [Fact]
    public async Task RemovingTheLastRule_RemovesTheRows()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(Class("Wall"), PropertyRight.Read));
        await ExpandAsync(services, Group);

        await CommitAsync(services, Group, Remove(Class("Wall")));

        (await RowsAsync(Group)).ShouldBeEmpty();
        (await ExpandAsync(services, Group)).ShouldBeNull();
    }

    [Fact]
    public async Task ClassRule_ReachesEveryClassBelow_OverSeveralLevels()
    {
        await using var services = await CreateServicesAsync();

        await CommitAsync(services, Group, Set(Class("Element"), PropertyRight.Write));
        await ExpandAsync(services, Group);

        (await RowsAsync(Group)).Select(r => r.Class).Distinct().Order().ShouldBe(["BuiltElement", "Door", "Element", "Wall", "WallStandardCase"]);
        (await RowsAsync(Group)).ShouldAllBe(r => r.Right == PropertyRight.Write);
    }

    [Fact]
    public async Task NearestRuleWins()
    {
        await using var services = await CreateServicesAsync();

        await CommitAsync(services, Group,
            Set(Class("Root"), PropertyRight.Read), Set(Class("Element"), PropertyRight.Write), Set(Class("Wall"), PropertyRight.None));
        await ExpandAsync(services, Group);

        var rights = (await RowsAsync(Group)).GroupBy(r => r.Class).Select(g => (g.Key, g.Select(r => r.Right).Distinct().Single())).OrderBy(r => r.Key).ToList();
        rights.ShouldBe([("BuiltElement", PropertyRight.Write), ("Door", PropertyRight.Write), ("Element", PropertyRight.Write), ("Root", PropertyRight.Read)]);
    }

    [Fact]
    public async Task PropertyRule_BeatsItsClass_AndStaysOnItsClass()
    {
        await using var services = await CreateServicesAsync();

        await CommitAsync(services, Group,
            Set(Class("Wall"), PropertyRight.Write), Set(Property("Wall", "FireRating"), PropertyRight.Read));
        await ExpandAsync(services, Group);

        (await RowsAsync(Group)).ShouldBe(
        [
            ("Wall", "FireRating", PropertyRight.Read),
            ("Wall", "IsExternal", PropertyRight.Write),
            ("Wall", "Name", PropertyRight.Write),
            ("WallStandardCase", "FireRating", PropertyRight.Write),
            ("WallStandardCase", "Name", PropertyRight.Write),
        ]);
    }

    [Fact]
    public async Task RemovingARule_InheritsAgain_AndExpandingTwiceChangesNothing()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Read), Set(Class("Wall"), PropertyRight.Write));
        await ExpandAsync(services, Group);

        var result = await CommitAsync(services, Group, Remove(Class("Wall")));
        var expansion = await ExpandAsync(services, Group);

        result.ShouldBe(new AccessRuleCommitResult(0, 0, 1));
        expansion.ShouldBe(new AccessRuleExpansion(0, 5, 0));
        (await RowsAsync(Group)).ShouldAllBe(r => r.Right == PropertyRight.Read);
        (await ExpandAsync(services, Group)).ShouldBe(new AccessRuleExpansion(0, 0, 0));
    }

    [Fact]
    public async Task Expand_WithoutRules_LeavesTheRowsAlone()
    {
        await using var services = await CreateServicesAsync();
        await RightsRows.ReplaceAsync(services, UseCase, Group, [Row("Wall", "Name", PropertyRight.Read)], Ct);

        (await ExpandAsync(services, Group)).ShouldBeNull();

        (await RowsAsync(Group)).ShouldBe([("Wall", "Name", PropertyRight.Read)]);
    }

    [Fact]
    public async Task Derivation_FromRows_GivesRulesThatExpandToTheSameRows()
    {
        await using var services = await CreateServicesAsync();
        // Element and below Read, Wall Write but its FireRating None, Door mixed with more Read; another group only Root.
        await RightsRows.ReplaceAsync(services, UseCase, Group,
        [
            Row("Element", "Name", PropertyRight.Read),
            Row("BuiltElement", "Name", PropertyRight.Read),
            Row("Wall", "Name", PropertyRight.Write), Row("Wall", "IsExternal", PropertyRight.Write),
            Row("WallStandardCase", "Name", PropertyRight.Write), Row("WallStandardCase", "FireRating", PropertyRight.Write),
            Row("Door", "Name", PropertyRight.Read), Row("Door", "Width", PropertyRight.Read), Row("Door", "Height", PropertyRight.Write),
        ], Ct);
        await RightsRows.ReplaceAsync(services, UseCase, OtherGroup, [Row("Root", "Name", PropertyRight.Write)], Ct);
        var before = await RowsAsync(Group);
        var otherBefore = await RowsAsync(OtherGroup);

        await using (var db = _fixture.CreateContext())
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlRawAsync(RightsRows.DeriveRulesFromAllRows, Ct);
            await transaction.CommitAsync(Ct);
        }

        var rules = await RulesAsync(services, Group);
        rules.ShouldBe(
        [
            (Property("Door", "Height"), PropertyRight.Write),
            (Class("Element"), PropertyRight.Read),
            (Class("Wall"), PropertyRight.Write),
            (Property("Wall", "FireRating"), PropertyRight.None),
        ], ignoreOrder: true);
        (await ExpandAsync(services, Group)).ShouldBe(new AccessRuleExpansion(0, 0, 0));
        (await ExpandAsync(services, OtherGroup)).ShouldBe(new AccessRuleExpansion(0, 0, 0));
        (await RowsAsync(Group)).ShouldBe(before);
        (await RowsAsync(OtherGroup)).ShouldBe(otherBefore);
    }

    [Fact]
    public async Task Commit_RequestsThePublication_OnlyWhenARuleChanged()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Read));

        var unchanged = await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Read), Remove(Class("Wall")));

        unchanged.ShouldBe(new AccessRuleCommitResult(0, 0, 0));
        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.CountAsync(Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Unheld_AreTheTargetsTheGuidelineProjectionDoesNotHold()
    {
        await using var services = await CreateServicesAsync();
        await using var scope = services.CreateAsyncScope();

        var unheld = await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().GetUnheldAsync(
            [AccessRuleTarget.Of(Ifc), AccessRuleTarget.Of(Unknown), Class("Wall"), Class("IfcUnknown"), Property("Wall", "FireRating"), Property("Door", "FireRating")], Ct);

        unheld.ShouldBe([AccessRuleTarget.Of(Unknown), Class("IfcUnknown"), Property("Door", "FireRating")]);
    }

    [Fact]
    public async Task ApplyReplacing_RemovesTheRulesNotNamed()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Read), Set(Class("Wall"), PropertyRight.Write), Set(Class("Door"), PropertyRight.None));

        await using (var scope = services.CreateAsyncScope())
        {
            var result = await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().ApplyAsync(UseCase, Group,
                [Set(Class("Root"), PropertyRight.Read), Set(Class("Wall"), PropertyRight.Read), Set(Property("Wall", "Name"), PropertyRight.None)], removeOthers: true, Ct);
            result.ShouldBe(new AccessRuleCommitResult(1, 1, 1));
        }

        (await RulesAsync(services, Group)).ShouldBe(
            [(Class("Root"), PropertyRight.Read), (Class("Wall"), PropertyRight.Read), (Property("Wall", "Name"), PropertyRight.None)], ignoreOrder: true);
    }

    [Fact]
    public async Task ApplyReplacing_WithNothing_RemovesTheRules_AndTheRows()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(Class("Wall"), PropertyRight.Read));
        await ExpandAsync(services, Group);

        await using (var scope = services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().ApplyAsync(UseCase, Group, [], removeOthers: true, Ct))
                .ShouldBe(new AccessRuleCommitResult(0, 0, 1));

        (await RulesAsync(services, Group)).ShouldBeEmpty();
        (await RowsAsync(Group)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Commit_UpToTheLimit_IsSaved_AndAboveIsRefused()
    {
        await using var services = await CreateServicesAsync();
        await ApplyAsync(services, Upserted(Ifc, "Big", "Root", [.. Enumerable.Range(0, AccessRuleLimits.Max + 1).Select(i => $"P{i}")]));
        var properties = Enumerable.Range(0, AccessRuleLimits.Max).Select(i => Set(Property("Big", $"P{i}"), PropertyRight.Read)).ToArray();

        (await CommitAsync(services, Group, properties)).Added.ShouldBe(AccessRuleLimits.Max);
        var exception = await Should.ThrowAsync<AccessRuleLimitException>(() =>
            CommitAsync(services, Group, Set(Property("Big", $"P{AccessRuleLimits.Max}"), PropertyRight.Read)));

        exception.Count.ShouldBe(AccessRuleLimits.Max + 1);
        (await RulesAsync(services, Group)).Count.ShouldBe(AccessRuleLimits.Max);
        // As many rules as before, or fewer, are always allowed.
        (await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Read), Remove(Property("Big", "P0")))).ShouldBe(new AccessRuleCommitResult(1, 0, 1));
    }

    [Fact]
    public async Task CopiedRules_ExpandToTheSameRows()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group,
            Set(Class("Root"), PropertyRight.Read), Set(Class("BuiltElement"), PropertyRight.Write), Set(Property("Door", "Width"), PropertyRight.None));

        // The client stages the source's rules as changes of the target; the target's own rules are removed.
        await CommitAsync(services, OtherGroup, Set(Class("Wall"), PropertyRight.None));
        var source = await RulesAsync(services, Group);
        await CommitAsync(services, OtherGroup, [.. source.Select(r => Set(r.Target, r.Right)), Remove(Class("Wall"))]);
        await ExpandAsync(services, Group);
        await ExpandAsync(services, OtherGroup);

        (await RulesAsync(services, OtherGroup)).ShouldBe(source, ignoreOrder: true);
        (await RowsAsync(OtherGroup)).ShouldBe(await RowsAsync(Group));
    }

    [Fact]
    public async Task GuidelineUpdate_NewClassFollowsItsParent_AndGoneTargetsAreOrphanedButKept()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group,
            Set(Class("BuiltElement"), PropertyRight.Write), Set(Class("Door"), PropertyRight.Read),
            Set(Property("Wall", "IsExternal"), PropertyRight.None));
        await ExpandAsync(services, Group);
        await ClearRequestsAsync();

        await ApplyAsync(services,
            Upserted(Ifc, "CurtainWall", "BuiltElement", "Name"),
            Upserted(Ifc, "Wall", "BuiltElement", "Name", "FireRating"));
        await ApplyAsync(services, new ClassificationDeleted { GuidelineId = Ifc, ClassificationIdentifier = "Door" });

        await using (var read = _fixture.CreateContext())
            (await read.RightsPublicationRequests.Select(r => r.UserGroupId).Distinct().ToListAsync(Ct)).ShouldBe([Group]);
        await ExpandAsync(services, Group);
        (await RowsAsync(Group)).Where(r => r.Class == "CurtainWall").ShouldBe([("CurtainWall", "Name", PropertyRight.Write)]);

        await using var scope = services.CreateAsyncScope();
        var states = await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().GetRulesAsync(UseCase, Group, Ct);
        states.Where(s => s.IsOrphaned).Select(s => s.Target).ShouldBe([Class("Door"), Property("Wall", "IsExternal")], ignoreOrder: true);
        states.Count.ShouldBe(3);
    }

    [Fact]
    public async Task ImportRights_FromAFileOfRightsPerProperty_DerivesRulesWithTheSameRights()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Set(Class("Root"), PropertyRight.Write));

        await using (var scope = services.CreateAsyncScope())
        {
            var (rules, skipped) = await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().ImportRightsAsync(UseCase, Group,
            [
                new AccessRightChange("Wall", "Name", PropertyRight.Read),
                new AccessRightChange("Wall", "IsExternal", PropertyRight.Read),
                new AccessRightChange("Wall", "FireRating", PropertyRight.Read),
                new AccessRightChange("Gone", "Name", PropertyRight.Read),
            ], merge: false, Ct);
            (rules, skipped).ShouldBe((2, 1));
        }
        await ExpandAsync(services, Group);

        (await RulesAsync(services, Group)).ShouldBe([(Class("Wall"), PropertyRight.Read), (Class("WallStandardCase"), PropertyRight.None)], ignoreOrder: true);
        (await RowsAsync(Group)).ShouldBe([("Wall", "FireRating", PropertyRight.Read), ("Wall", "IsExternal", PropertyRight.Read), ("Wall", "Name", PropertyRight.Read)]);
    }

    [Fact]
    public async Task UseCasesWithRules_CountOnlyKnownUseCasesAndPresentGroups_AlsoForRulesWhoseTargetIsGone()
    {
        // Arrange — the owners are missing in Keycloak; the gone use case is not in the projection
        var energy = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var empty = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var gone = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var facility = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        await using var services = await _fixture.CreateServicesAsync();
        foreach (var (id, name) in new[] { (UseCase, "Fire"), (energy, "Energy"), (empty, "Empty") })
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(new UseCaseUpserted { UseCaseId = id, Name = name }, Ct);
        }

        await using (var seed = _fixture.CreateContext())
        {
            seed.UserGroups.AddRange(
                new UserGroup { Id = Group, Name = "Planners", Path = "/Planners" },
                new UserGroup { Id = OtherGroup, Name = "Owners", Path = "/Owners", MissingSince = DateTimeOffset.UtcNow },
                new UserGroup { Id = facility, Name = "Facility", Path = "/Facility" });
            seed.AccessRules.AddRange(
                new AccessRule(UseCase, Group, AccessRuleTarget.Of(Unknown), PropertyRight.Read),
                new AccessRule(energy, OtherGroup, AccessRuleTarget.Of(Ifc), PropertyRight.Read),
                new AccessRule(energy, facility, AccessRuleTarget.Of(Ifc, "Wall"), PropertyRight.Write),
                new AccessRule(gone, Group, AccessRuleTarget.Of(Ifc), PropertyRight.Read));
            await seed.SaveChangesAsync(Ct);
        }

        // Act
        await using var read = services.CreateAsyncScope();
        var rules = read.ServiceProvider.GetRequiredService<IAccessRulesRepository>();
        var ofAll = await rules.GetUseCasesWithRulesAsync(null, Ct);
        var ofPlanners = await rules.GetUseCasesWithRulesAsync(["/Planners"], Ct);
        var ofOwners = await rules.GetUseCasesWithRulesAsync(["/Owners"], Ct);
        var ofFacilityAndUnknown = await rules.GetUseCasesWithRulesAsync(["/Facility", "/Unknown"], Ct);

        // Assert
        ofAll.ShouldBe([UseCase, energy], ignoreOrder: true);
        ofPlanners.ShouldBe([UseCase]);
        ofOwners.ShouldBeEmpty();
        ofFacilityAndUnknown.ShouldBe([energy]);
    }

    private static AccessRuleTarget Class(string classificationId) => AccessRuleTarget.Of(Ifc, classificationId);

    private static AccessRuleTarget Property(string classificationId, string propertyId) => AccessRuleTarget.Of(Ifc, classificationId, propertyId);

    private static AccessRuleChange Set(AccessRuleTarget target, PropertyRight right) => new(target, right);

    private static AccessRuleChange Remove(AccessRuleTarget target) => new(target, null);

    private static AccessRight Row(string classificationId, string propertyId, PropertyRight right) =>
        new(string.Empty, propertyId, classificationId, Group, UseCase, propertyId, right);

    /// <summary>The services, with the use case and the class tree in the projections; another guideline has one class.</summary>
    private async Task<ServiceProvider> CreateServicesAsync()
    {
        var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services,
            Upserted(Ifc, "Root", null, "Name"),
            Upserted(Ifc, "Element", "Root", "Name"),
            Upserted(Ifc, "BuiltElement", "Element", "Name"),
            Upserted(Ifc, "Wall", "BuiltElement", "Name", "IsExternal", "FireRating"),
            Upserted(Ifc, "WallStandardCase", "Wall", "Name", "FireRating"),
            Upserted(Ifc, "Door", "BuiltElement", "Name", "Width", "Height"),
            Upserted(Other, "Thing", null, "Name"));
        return services;
    }

    private static ClassificationUpserted Upserted(Guid guidelineId, string identifier, string? parent, params string[] propertyIds) => new()
    {
        GuidelineId = guidelineId,
        Classification = new ClassificationContent
        {
            Identifier = identifier,
            Name = identifier,
            Code = identifier,
            Parent = parent,
            Properties = propertyIds.Select(id => new ClassificationPropertyContent
            {
                Identifier = id,
                Property = new PropertyContent { Identifier = id, Name = id, StorageType = nameof(StorageType.String) },
            }).ToList(),
        },
    };

    private static async Task ApplyAsync(IServiceProvider services, params GuidelineEvent[] guidelineEvents)
    {
        foreach (var guidelineEvent in guidelineEvents)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(guidelineEvent, Ct);
        }
    }

    private static async Task<AccessRuleCommitResult> CommitAsync(IServiceProvider services, Guid userGroupId, params AccessRuleChange[] changes)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().ApplyAsync(UseCase, userGroupId, changes, removeOthers: false, Ct);
    }

    private static async Task<AccessRuleExpansion?> ExpandAsync(IServiceProvider services, Guid userGroupId)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().ExpandAsync(UseCase, userGroupId, Ct);
    }

    private static async Task<List<(AccessRuleTarget Target, PropertyRight Right)>> RulesAsync(IServiceProvider services, Guid userGroupId)
    {
        await using var scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().GetRulesAsync(UseCase, userGroupId, Ct))
            .Select(r => (r.Target, r.Right))
            .ToList();
    }

    /// <summary>The rows of a group: class, property and right, ordered.</summary>
    private async Task<List<(string Class, string Property, PropertyRight Right)>> RowsAsync(Guid userGroupId)
    {
        await using var read = _fixture.CreateContext();
        return (await read.AccessRights.AsNoTracking()
                .Where(a => a.UseCaseId == UseCase && a.UserGroupId == userGroupId)
                .Select(a => new { a.GuidelineClassificationId, a.GuidlineClassificationPropertyId, a.Right })
                .ToListAsync(Ct))
            .Select(a => (a.GuidelineClassificationId, a.GuidlineClassificationPropertyId, a.Right))
            .OrderBy(a => a.GuidelineClassificationId, StringComparer.Ordinal)
            .ThenBy(a => a.GuidlineClassificationPropertyId, StringComparer.Ordinal)
            .ToList();
    }

    private async Task ClearRequestsAsync()
    {
        await using var db = _fixture.CreateContext();
        await db.RightsPublicationRequests.ExecuteDeleteAsync(Ct);
    }
}
