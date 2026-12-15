// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Services;

/// <summary>
/// Tests of <see cref="GuidelineProjectionRightsHandler"/> on PostgreSQL: projection change, kept access
/// rights and the publication requests of their use cases and user groups are verified together, in
/// their shared transaction.
/// </summary>
public class GuidelineProjectionRightsHandlerTests : IClassFixture<PostgresFixture>
{
    private const string FirstGuideline = "11111111-0000-0000-0000-000000000001";
    private const string SecondGuideline = "22222222-0000-0000-0000-000000000002";

    private readonly PostgresFixture _fixture;
    private readonly Dictionary<string, (Guid UseCaseId, Guid UserGroupId)> _seeded = [];

    public GuidelineProjectionRightsHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ClassificationUpserted_RemovedProperty_KeepsTheRightsAndRequestsThePairsWithRightsOnTheClassification()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height", "Width"), Upserted(FirstGuideline, "IfcDoor", "Width"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"), ("wall-width", "IfcWall", "Width"), ("door-width", "IfcDoor", "Width"));

        // Act — IfcWall drops Width
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));

        // Assert — the publication compares every right of the classification with the projection
        (await RemainingAccessRightIdsAsync()).ShouldBe(["wall-height", "wall-width", "door-width"], ignoreOrder: true);
        (await PublicationRequestsAsync()).ShouldBe(["wall-height", "wall-width"], ignoreOrder: true);
    }

    [Fact]
    public async Task ClassificationUpserted_PropertyBack_RequestsThePairsWithRightsOnTheClassification()
    {
        // Arrange — Width was dropped, its right kept
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));
        await SeedAccessRightsAsync(("wall-width", "IfcWall", "Width"));

        // Act
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height", "Width"));

        // Assert
        (await PublicationRequestsAsync()).ShouldBe(["wall-width"]);
    }

    [Fact]
    public async Task ClassificationUpserted_Unchanged_RequestsNothing()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"));

        // Act — the same body again, as a republished guideline or a rebuild sends it
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));

        // Assert
        (await PublicationRequestsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task ClassificationDeleted_KeepsTheRightsAndRequestsTheirPairs()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"), Upserted(FirstGuideline, "IfcDoor", "Width"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"), ("wall-unknown", "IfcWall", "Unknown"), ("door-width", "IfcDoor", "Width"));

        // Act
        await ApplyAsync(services, Deleted(FirstGuideline, "IfcWall"));

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["wall-height", "wall-unknown", "door-width"], ignoreOrder: true);
        (await PublicationRequestsAsync()).ShouldBe(["wall-height", "wall-unknown"], ignoreOrder: true);
        (await ProjectedClassificationsAsync(services)).ShouldBe(["IfcDoor"]);
    }

    [Fact]
    public async Task ClassificationUpserted_ReferencedOnly_IsHandledLikeADeletion()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"));

        // Act — IfcWall becomes referenced-only
        await ApplyAsync(services, new ClassificationUpserted
        {
            GuidelineId = Guid.Parse(FirstGuideline),
            Classification = new ClassificationContent { Identifier = "IfcWall", Name = "IfcWall", ReferencedOnly = true }
        });

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["wall-height"]);
        (await PublicationRequestsAsync()).ShouldBe(["wall-height"]);
        (await ProjectedClassificationsAsync(services)).ShouldBeEmpty();
    }

    [Fact]
    public async Task GuidelineDeletedWithItsClassifications_KeepsTheRightsAndRequestsThePairsOfEach()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services,
            Guideline(FirstGuideline),
            Upserted(FirstGuideline, "IfcWall", "Height"),
            Upserted(FirstGuideline, "IfcDoor", "Width"),
            Upserted(FirstGuideline, "IfcSlab", "Depth"),
            Upserted(SecondGuideline, "IfcBeam", "Length"));
        await SeedAccessRightsAsync(
            ("wall-height", "IfcWall", "Height"), ("wall-unknown", "IfcWall", "Unknown"),
            ("door-width", "IfcDoor", "Width"), ("slab-depth", "IfcSlab", "Depth"), ("beam-length", "IfcBeam", "Length"));

        // Act — the header and each classification have a tombstone of their own
        await ApplyAsync(services,
            new GuidelineDeleted { GuidelineId = Guid.Parse(FirstGuideline) },
            Deleted(FirstGuideline, "IfcWall"),
            Deleted(FirstGuideline, "IfcDoor"),
            Deleted(FirstGuideline, "IfcSlab"));

        // Assert — the classification of the other guideline is untouched
        (await RemainingAccessRightIdsAsync()).Count.ShouldBe(5);
        (await PublicationRequestsAsync()).Distinct().ShouldBe(["wall-height", "wall-unknown", "door-width", "slab-depth"], ignoreOrder: true);
        (await ProjectedGuidelinesAsync(services)).ShouldBeEmpty();
        (await ProjectedClassificationsAsync(services)).ShouldBe(["IfcBeam"]);
    }

    [Fact]
    public async Task GuidelineDeleted_WithoutClassifications_RequestsNothing()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Guideline(FirstGuideline), Upserted(SecondGuideline, "IfcWall", "Height"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"));

        // Act
        await ApplyAsync(services, new GuidelineDeleted { GuidelineId = Guid.Parse(FirstGuideline) });

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["wall-height"]);
        (await PublicationRequestsAsync()).ShouldBeEmpty();
        (await ProjectedGuidelinesAsync(services)).ShouldBeEmpty();
        (await ProjectedClassificationsAsync(services)).ShouldBe(["IfcWall"]);
    }

    public static TheoryData<string, GuidelineEvent> RemovingEvents() => new()
    {
        { "property removed", Upserted(FirstGuideline, "IfcWall", "Height") },
        { "classification deleted", Deleted(FirstGuideline, "IfcWall") },
        { "guideline deleted", new GuidelineDeleted { GuidelineId = Guid.Parse(FirstGuideline) } },
    };

    [Theory]
    [MemberData(nameof(RemovingEvents))]
    public async Task FailingEvent_RollsBackThePublicationRequestsAndTheProjectionTogether(string name, GuidelineEvent guidelineEvent)
    {
        // Arrange — a handler after this one fails, as the database could at that point
        await using var services = await _fixture.CreateServicesAsync(s => s.AddGuidelineProjectionHandler<FailingHandler>());
        await ApplyAsync(services, Guideline(FirstGuideline), Upserted(FirstGuideline, "IfcWall", "Height", "Width"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"), ("wall-width", "IfcWall", "Width"));
        FailingHandler.Fail = true;

        try
        {
            // Act
            await Should.ThrowAsync<InvalidOperationException>(() => ApplyAsync(services, guidelineEvent));
        }
        finally
        {
            FailingHandler.Fail = false;
        }

        // Assert — nothing of the event is committed: the event is retried as a whole
        (await RemainingAccessRightIdsAsync()).ShouldBe(["wall-height", "wall-width"], ignoreOrder: true, customMessage: name);
        (await PublicationRequestsAsync()).ShouldBeEmpty(name);
        (await ProjectedClassificationsAsync(services)).ShouldBe(["IfcWall"], customMessage: name);
    }

    [Fact]
    public async Task ClassificationDeleted_APairWithARuleOnTheGuidelineAndRightsOnTheClassification_IsRequestedOnce()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"));
        var (useCaseId, userGroupId) = _seeded["wall-height"];
        await using (var seed = _fixture.CreateContext())
        {
            seed.AccessRules.Add(new AccessRule(useCaseId, userGroupId, AccessRuleTarget.Of(Guid.Parse(FirstGuideline), "IfcWall"), PropertyRight.Write));
            await seed.SaveChangesAsync(Ct);
        }

        // Act
        await ApplyAsync(services, Deleted(FirstGuideline, "IfcWall"));

        // Assert
        (await PublicationRequestsAsync()).ShouldBe(["wall-height"]);
    }

    [Fact]
    public async Task SucceedingEvent_CommitsThePublicationRequests()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FirstGuideline, "IfcWall", "Height"));
        await SeedAccessRightsAsync(("wall-height", "IfcWall", "Height"));

        // Act
        await ApplyAsync(services, Deleted(FirstGuideline, "IfcWall"));

        // Assert — read through a connection of its own, so only committed rows count
        await using var read = _fixture.CreateContext();
        (await read.AccessRights.CountAsync(Ct)).ShouldBe(1);
        var request = await read.RightsPublicationRequests.AsNoTracking().SingleAsync(Ct);
        (request.UseCaseId, request.UserGroupId).ShouldBe(_seeded["wall-height"]);
    }

    private static async Task ApplyAsync(IServiceProvider services, params GuidelineEvent[] guidelineEvents)
    {
        foreach (var guidelineEvent in guidelineEvents)
        {
            // One scope per event, like the package's consumer.
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(guidelineEvent, Ct);
        }
    }

    private static async Task<List<string>> ProjectedClassificationsAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var classifications = await scope.ServiceProvider.GetRequiredService<IGuidelineCatalog>().GetClassificationsAsync(null, Ct);
        return classifications.Select(c => c.Identifier).ToList();
    }

    private static async Task<List<string>> ProjectedGuidelinesAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var guidelines = await scope.ServiceProvider.GetRequiredService<IGuidelineCatalog>().GetGuidelinesAsync(Ct);
        return guidelines.Select(g => g.GuidelineId.ToString()).ToList();
    }

    private async Task SeedAccessRightsAsync(params (string Id, string ClassificationId, string PropertyId)[] rights)
    {
        await using var seed = _fixture.CreateContext();
        foreach (var (id, classificationId, propertyId) in rights)
        {
            // Each right in a use case and user group of its own, so a publication request names the right.
            var (useCaseId, userGroupId) = _seeded[id] = (Guid.NewGuid(), Guid.NewGuid());
            seed.AccessRights.Add(new AccessRight(id, propertyId, classificationId, userGroupId, useCaseId, propertyId, PropertyRight.Write));
        }
        await seed.SaveChangesAsync(Ct);
    }

    private async Task<List<string>> RemainingAccessRightIdsAsync()
    {
        await using var read = _fixture.CreateContext();
        return await read.AccessRights.AsNoTracking().Select(ar => ar.Id).ToListAsync(Ct);
    }

    /// <summary>The seeded rights whose use case and user group got a publication request, once per request.</summary>
    private async Task<List<string>> PublicationRequestsAsync()
    {
        await using var read = _fixture.CreateContext();
        var requests = await read.RightsPublicationRequests.AsNoTracking()
            .Select(r => new { r.UseCaseId, r.UserGroupId })
            .ToListAsync(Ct);
        return requests
            .Select(r => _seeded.Single(s => s.Value == (r.UseCaseId, r.UserGroupId)).Key)
            .ToList();
    }

    private static GuidelineUpserted Guideline(string guidelineId) => new()
    {
        GuidelineId = Guid.Parse(guidelineId),
        Name = "IFC 4.3",
        Guideline = new GuidelineElement { Identifier = "IFC", Version = "4.3" },
        Domain = new GuidelineElement { Identifier = "IFC", Version = "4.3" }
    };

    private static ClassificationUpserted Upserted(string guidelineId, string classificationId, params string[] propertyIds) => new()
    {
        GuidelineId = Guid.Parse(guidelineId),
        Classification = new ClassificationContent
        {
            Identifier = classificationId,
            Name = classificationId,
            Properties = propertyIds.Select(Cp).ToList()
        }
    };

    private static ClassificationDeleted Deleted(string guidelineId, string classificationId) => new()
    {
        GuidelineId = Guid.Parse(guidelineId),
        ClassificationIdentifier = classificationId
    };

    private static ClassificationPropertyContent Cp(string propertyId) => new()
    {
        Identifier = propertyId,
        Property = new PropertyContent { Identifier = propertyId, Name = propertyId, StorageType = nameof(StorageType.Real) },
        PropertySet = new PropertySetContent { Identifier = "Pset_Common", Name = "Common" }
    };

    /// <summary>Fails every batch while <see cref="Fail"/> is set; registered after <see cref="GuidelineProjectionRightsHandler"/>.</summary>
    private sealed class FailingHandler : IGuidelineProjectionHandler
    {
        public static bool Fail { get; set; }

        public Task OnBatchAppliedAsync(GuidelineChanges changes, CancellationToken cancellationToken) =>
            Fail ? throw new InvalidOperationException("Simulated failure after the publication requests.") : Task.CompletedTask;
    }
}
