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
using Gaeco.Access.Domain.Repositories;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Services;

/// <summary>
/// Tests of <see cref="UseCaseProjectionRightsHandler"/> on PostgreSQL: projection change, removed rules,
/// the cleanup record and the publication requests are verified together, in their shared transaction.
/// </summary>
public class UseCaseProjectionRightsHandlerTests : IClassFixture<PostgresFixture>
{
    private static readonly Guid FireProtection = Guid.Parse("6f1c0000-0000-0000-0000-000000000001");
    private static readonly Guid Energy = Guid.Parse("6f1c0000-0000-0000-0000-000000000002");
    private static readonly Guid Planners = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");
    private static readonly Guid Owners = Guid.Parse("a0000000-0000-0000-0000-000000000002");
    private static readonly Guid Viewers = Guid.Parse("a0000000-0000-0000-0000-000000000003");

    private readonly PostgresFixture _fixture;

    public UseCaseProjectionRightsHandlerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UseCaseDeleted_RemovesItsRules_RecordsIt_AndRequestsEveryUserGroup()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"), Upserted(Energy, "Energy"));
        await SeedAccessRightsAsync(
            ("fire-planners-height", FireProtection, Planners, "Height"),
            ("fire-planners-width", FireProtection, Planners, "Width"),
            ("fire-owners-height", FireProtection, Owners, "Height"),
            ("energy-planners-height", Energy, Planners, "Height"));
        await SeedRulesAsync((FireProtection, Planners), (FireProtection, Viewers), (Energy, Planners));

        // Act
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Assert — the rules go at once, the rights in the background; every user group of rights or rules is requested
        (await RulesAsync()).ShouldBe([(Energy, Planners)]);
        (await RemainingAccessRightIdsAsync()).Count.ShouldBe(4);
        (await CleanupsAsync()).ShouldBe([(FireProtection, true)]);
        (await PublicationRequestsAsync()).ShouldBe([(FireProtection, Planners), (FireProtection, Owners), (FireProtection, Viewers)], ignoreOrder: true);
        (await ProjectedUseCasesAsync(services)).ShouldBe([Energy]);
    }

    [Fact]
    public async Task UseCaseDeleted_WithoutAccessRights_RequestsNoPublication()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"), Upserted(Energy, "Energy"));
        await SeedAccessRightsAsync(("energy-planners-height", Energy, Planners, "Height"));

        // Act
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["energy-planners-height"]);
        (await PublicationRequestsAsync()).ShouldBeEmpty();
        (await ProjectedUseCasesAsync(services)).ShouldBe([Energy]);
    }

    [Fact]
    public async Task UseCaseDeleted_WithRightsStillOnTheTopic_RequestsTheirPublication()
    {
        // Arrange — the rights are gone already, the topic still has them
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"));
        await using (var seed = _fixture.CreateContext())
        {
            seed.ClassificationRightsPublications.Add(new ClassificationRightsPublication(FireProtection, Owners, "IfcWall"));
            await seed.SaveChangesAsync(Ct);
        }

        // Act
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Assert
        (await PublicationRequestsAsync()).ShouldBe([(FireProtection, Owners)]);
    }

    [Fact]
    public async Task UseCaseRenamed_RequestsNoPublication()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"));
        await SeedAccessRightsAsync(("fire-planners-height", FireProtection, Planners, "Height"));

        // Act
        await ApplyAsync(services, Upserted(FireProtection, "Fire safety"));

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["fire-planners-height"]);
        (await PublicationRequestsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task UseCaseCreatedAgain_StartsWithoutRulesAndRights()
    {
        // Arrange — deleted, before the cleanup removed its rights; a rule saved in the race with the deletion
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"), Upserted(Energy, "Energy"));
        await SeedAccessRightsAsync(
            ("fire-planners-height", FireProtection, Planners, "Height"),
            ("fire-owners-height", FireProtection, Owners, "Height"),
            ("energy-planners-height", Energy, Planners, "Height"));
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });
        await SeedRulesAsync((FireProtection, Owners));
        await ClearPublicationRequestsAsync();

        // Act
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"));

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["energy-planners-height"]);
        (await RulesAsync()).ShouldBeEmpty();
        (await CleanupsAsync()).ShouldBeEmpty();
        (await PublicationRequestsAsync()).ShouldBeEmpty();
        (await ProjectedUseCasesAsync(services)).ShouldBe([Energy, FireProtection], ignoreOrder: true);
    }

    [Fact]
    public async Task UseCaseCreated_KeepsRulesAndRightsSavedBeforeItArrived()
    {
        // Arrange — saved right after the use case was created, before its event arrived; the cleanup saw it unknown
        await using var services = await _fixture.CreateServicesAsync();
        await SeedAccessRightsAsync(("fire-planners-height", FireProtection, Planners, "Height"));
        await SeedRulesAsync((FireProtection, Planners));
        await using (var db = _fixture.CreateContext())
            await db.Database.ExecuteSqlAsync($"INSERT INTO use_case_cleanup (use_case_id, deleted, since) VALUES ({FireProtection}, false, now())", Ct);

        // Act
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"));

        // Assert
        (await RemainingAccessRightIdsAsync()).ShouldBe(["fire-planners-height"]);
        (await RulesAsync()).ShouldBe([(FireProtection, Planners)]);
        (await CleanupsAsync()).ShouldBeEmpty();
        (await PublicationRequestsAsync()).ShouldBe([(FireProtection, Planners)]);
    }

    [Fact]
    public async Task RulesSavedForADeletedUseCase_AreRefused()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"));
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Act
        await using var scope = services.CreateAsyncScope();
        var rules = scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>();
        var refused = await Should.ThrowAsync<UseCaseDeletedException>(() =>
            rules.ApplyAsync(FireProtection, Planners, [new AccessRuleChange(AccessRuleTarget.Of(Ifc), PropertyRight.Read)], removeOthers: false, Ct));

        // Assert
        refused.UseCaseId.ShouldBe(FireProtection);
        (await RulesAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task FailingEvent_RollsBackTheRemovalAndTheProjectionTogether()
    {
        // Arrange — a handler after this one fails, as the database could at that point
        await using var services = await _fixture.CreateServicesAsync(s => s.AddUseCaseProjectionHandler<FailingHandler>());
        await ApplyAsync(services, Upserted(FireProtection, "Fire protection"));
        await SeedAccessRightsAsync(("fire-planners-height", FireProtection, Planners, "Height"));
        await SeedRulesAsync((FireProtection, Planners));

        // Act
        await Should.ThrowAsync<InvalidOperationException>(() => ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection }));

        // Assert — nothing of the event is committed: the event is retried as a whole
        (await RemainingAccessRightIdsAsync()).ShouldBe(["fire-planners-height"]);
        (await RulesAsync()).ShouldBe([(FireProtection, Planners)]);
        (await CleanupsAsync()).ShouldBeEmpty();
        (await PublicationRequestsAsync()).ShouldBeEmpty();
        (await ProjectedUseCasesAsync(services)).ShouldBe([FireProtection]);
    }

    private static async Task ApplyAsync(IServiceProvider services, params UseCaseEvent[] useCaseEvents)
    {
        foreach (var useCaseEvent in useCaseEvents)
        {
            // One scope per event, like the package's consumer.
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCaseEvent, Ct);
        }
    }

    private static async Task<List<Guid>> ProjectedUseCasesAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var useCases = await scope.ServiceProvider.GetRequiredService<IUseCaseCatalog>().GetUseCasesAsync(Ct);
        return useCases.Select(u => u.UseCaseId).ToList();
    }

    private async Task SeedAccessRightsAsync(params (string Id, Guid UseCaseId, Guid UserGroupId, string PropertyId)[] rights)
    {
        await using var seed = _fixture.CreateContext();
        foreach (var (id, useCaseId, userGroupId, propertyId) in rights)
        {
            seed.AccessRights.Add(new AccessRight(id, propertyId, "IfcWall", userGroupId, useCaseId, propertyId, PropertyRight.Write));
        }
        await seed.SaveChangesAsync(Ct);
    }

    private async Task SeedRulesAsync(params (Guid UseCaseId, Guid UserGroupId)[] pairs)
    {
        await using var seed = _fixture.CreateContext();
        foreach (var (useCaseId, userGroupId) in pairs)
            seed.AccessRules.Add(new AccessRule(useCaseId, userGroupId, AccessRuleTarget.Of(Ifc), PropertyRight.Read));
        await seed.SaveChangesAsync(Ct);
    }

    private async Task<List<string>> RemainingAccessRightIdsAsync()
    {
        await using var read = _fixture.CreateContext();
        return await read.AccessRights.AsNoTracking().Select(ar => ar.Id).ToListAsync(Ct);
    }

    private async Task<List<(Guid UseCaseId, Guid UserGroupId)>> RulesAsync()
    {
        await using var read = _fixture.CreateContext();
        var rules = await read.AccessRules.AsNoTracking().Select(r => new { r.UseCaseId, r.UserGroupId }).ToListAsync(Ct);
        return rules.Select(r => (r.UseCaseId, r.UserGroupId)).ToList();
    }

    private async Task<List<(Guid UseCaseId, bool Deleted)>> CleanupsAsync()
    {
        await using var read = _fixture.CreateContext();
        var cleanups = await read.UseCaseCleanups.AsNoTracking().Select(c => new { c.UseCaseId, c.Deleted }).ToListAsync(Ct);
        return cleanups.Select(c => (c.UseCaseId, c.Deleted)).ToList();
    }

    private async Task<List<(Guid UseCaseId, Guid UserGroupId)>> PublicationRequestsAsync()
    {
        await using var read = _fixture.CreateContext();
        var requests = await read.RightsPublicationRequests.AsNoTracking()
            .Select(r => new { r.UseCaseId, r.UserGroupId })
            .ToListAsync(Ct);
        return requests.Select(r => (r.UseCaseId, r.UserGroupId)).ToList();
    }

    private async Task ClearPublicationRequestsAsync()
    {
        await using var db = _fixture.CreateContext();
        await db.RightsPublicationRequests.ExecuteDeleteAsync(Ct);
    }

    private static UseCaseUpserted Upserted(Guid useCaseId, string name) => new() { UseCaseId = useCaseId, Name = name };

    /// <summary>Fails every batch with a deletion; registered after <see cref="UseCaseProjectionRightsHandler"/>.</summary>
    private sealed class FailingHandler : IUseCaseProjectionHandler
    {
        public Task OnBatchAppliedAsync(UseCaseChanges changes, CancellationToken cancellationToken) =>
            changes.DeletedUseCases.Count > 0
                ? throw new InvalidOperationException("Simulated failure after the publication requests.")
                : Task.CompletedTask;
    }
}
