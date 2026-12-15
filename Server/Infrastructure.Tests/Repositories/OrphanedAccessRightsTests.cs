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
/// The orphaned access rights on PostgreSQL: their reasons, worked out from the guideline and use case
/// projections, and their explicit deletion.
/// </summary>
public class OrphanedAccessRightsTests : IClassFixture<PostgresFixture>
{
    private static readonly Guid FireProtection = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Deleted = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Planners = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid Owners = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private readonly PostgresFixture _fixture;

    public OrphanedAccessRightsTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetOrphanReasons_NamesWhatTheProjectionsLack()
    {
        // Arrange — IfcWall has Height in one guideline and Width in another
        await using var services = await CreateServicesAsync();

        // Act
        await using var scope = services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>();
        var all = await repository.GetOrphanReasonsAsync(null, Ct);
        var some = await repository.GetOrphanReasonsAsync(["wall-height", "wall-depth", "deleted-wall-height"], Ct);

        // Assert — a missing use case wins over a missing classification
        all.ShouldBe(new Dictionary<string, AccessRightOrphanReason>
        {
            ["wall-depth"] = AccessRightOrphanReason.PropertyMissing,
            ["window-width"] = AccessRightOrphanReason.ClassificationMissing,
            ["owners-window-width"] = AccessRightOrphanReason.ClassificationMissing,
            ["deleted-wall-height"] = AccessRightOrphanReason.UseCaseMissing,
            ["deleted-window-width"] = AccessRightOrphanReason.UseCaseMissing,
        }, ignoreOrder: true);
        some.Keys.ShouldBe(["wall-depth", "deleted-wall-height"], ignoreOrder: true);
        (await repository.GetOrphanReasonsAsync([], Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task StreamAccessRights_ListsEachRightWithItsOrphanReason_OfAllOrOfAUseCaseOrUserGroup()
    {
        // Arrange — the owners are missing in Keycloak
        await using var services = await CreateServicesAsync();
        await using (var seed = _fixture.CreateContext())
        {
            seed.UserGroups.AddRange(
                new UserGroup { Id = Planners, Name = "Planners", Path = "/Planners" },
                new UserGroup { Id = Owners, Name = "Owners", Path = "/Owners", MissingSince = DateTimeOffset.UtcNow });
            await seed.SaveChangesAsync(Ct);
        }

        // Act
        await using var scope = services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>();
        async Task<Dictionary<string, AccessRightOrphanReason?>> ListAsync(Guid? useCaseId, Guid? userGroupId)
        {
            var listed = new Dictionary<string, AccessRightOrphanReason?>();
            await foreach (var right in repository.StreamAccessRightsAsync(useCaseId, userGroupId).WithCancellation(Ct))
                listed.Add(right.AccessRight.Id, right.OrphanReason);
            return listed;
        }

        var all = await ListAsync(null, null);
        var ofDeleted = await ListAsync(Deleted, null);
        var ofOwners = await ListAsync(null, Owners);

        // Assert
        all.ShouldBe(new Dictionary<string, AccessRightOrphanReason?>
        {
            ["wall-height"] = null,
            ["wall-width"] = null,
            ["wall-depth"] = AccessRightOrphanReason.PropertyMissing,
            ["window-width"] = AccessRightOrphanReason.ClassificationMissing,
            ["owners-window-width"] = AccessRightOrphanReason.UserGroupMissing,
            ["deleted-wall-height"] = AccessRightOrphanReason.UseCaseMissing,
            ["deleted-window-width"] = AccessRightOrphanReason.UseCaseMissing,
        }, ignoreOrder: true);
        ofDeleted.ShouldBe(new Dictionary<string, AccessRightOrphanReason?>
        {
            ["deleted-wall-height"] = AccessRightOrphanReason.UseCaseMissing,
            ["deleted-window-width"] = AccessRightOrphanReason.UseCaseMissing,
        }, ignoreOrder: true);
        ofOwners.Keys.ShouldBe(["owners-window-width"]);
    }

    [Fact]
    public async Task GetOrphanReasons_AUserGroupKeycloakLost_WinsOverEverythingElse_AndItsRightsAreDeletedWithTheOrphaned()
    {
        // Arrange — the owners are missing in Keycloak; the planners are known and present
        await using var services = await CreateServicesAsync();
        await using (var seed = _fixture.CreateContext())
        {
            seed.UserGroups.AddRange(
                new UserGroup { Id = Planners, Name = "Planners", Path = "/Planners" },
                new UserGroup { Id = Owners, Name = "Owners", Path = "/Owners", MissingSince = DateTimeOffset.UtcNow });
            seed.AccessRights.Add(Right("owners-wall-height", FireProtection, Owners, "IfcWall", "Height"));
            await seed.SaveChangesAsync(Ct);
        }

        // Act
        await using var scope = services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>();
        var reasons = await repository.GetOrphanReasonsAsync(["wall-height", "owners-wall-height", "owners-window-width"], Ct);
        var deleted = await repository.DeleteOrphanedAccessRightsAsync(FireProtection, Owners, Ct);

        // Assert
        reasons.ShouldBe(new Dictionary<string, AccessRightOrphanReason>
        {
            ["owners-wall-height"] = AccessRightOrphanReason.UserGroupMissing,
            ["owners-window-width"] = AccessRightOrphanReason.UserGroupMissing,
        }, ignoreOrder: true);
        deleted.ShouldBe(2);
        (await RightIdsAsync()).ShouldNotContain("owners-wall-height");
    }

    [Fact]
    public async Task DeleteOrphaned_OfAUseCaseAndUserGroup_DeletesOnlyTheirOrphanedRightsAndRequestsThePair()
    {
        // Arrange
        await using var services = await CreateServicesAsync();

        // Act
        int deleted;
        await using (var scope = services.CreateAsyncScope())
            deleted = await scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>().DeleteOrphanedAccessRightsAsync(FireProtection, Planners, Ct);

        // Assert
        deleted.ShouldBe(2);
        (await RightIdsAsync()).ShouldBe(["wall-height", "wall-width", "owners-window-width", "deleted-wall-height", "deleted-window-width"], ignoreOrder: true);
        (await RequestsAsync()).ShouldBe([(FireProtection, Planners)]);
    }

    [Fact]
    public async Task DeleteOrphaned_OfAll_DeletesEveryOrphanedRightAndRequestsEveryAffectedPair()
    {
        // Arrange
        await using var services = await CreateServicesAsync();

        // Act
        int deleted;
        await using (var scope = services.CreateAsyncScope())
            deleted = await scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>().DeleteOrphanedAccessRightsAsync(null, null, Ct);

        // Assert
        deleted.ShouldBe(5);
        (await RightIdsAsync()).ShouldBe(["wall-height", "wall-width"], ignoreOrder: true);
        (await RequestsAsync()).ShouldBe([(FireProtection, Planners), (FireProtection, Owners), (Deleted, Planners)], ignoreOrder: true);
    }

    /// <summary>
    /// The projections hold <see cref="FireProtection"/> (not <see cref="Deleted"/>) and IfcWall with
    /// Height and Width; the rights refer to those and to what the projections lack.
    /// </summary>
    private async Task<ServiceProvider> CreateServicesAsync()
    {
        var services = await _fixture.CreateServicesAsync();
        await using (var scope = services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(new UseCaseUpserted { UseCaseId = FireProtection, Name = "Fire protection" }, Ct);
        foreach (var (guidelineId, property) in new[] { (Guid.Parse("1fc00000-0000-0000-0000-000000000001"), "Height"), (Guid.Parse("1fc00000-0000-0000-0000-000000000002"), "Width") })
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(new ClassificationUpserted
            {
                GuidelineId = guidelineId,
                Classification = new ClassificationContent
                {
                    Identifier = "IfcWall",
                    Name = "IfcWall",
                    Properties = [new ClassificationPropertyContent { Identifier = property, Property = new PropertyContent { Identifier = property, Name = property } }],
                },
            }, Ct);
        }

        await using var seed = _fixture.CreateContext();
        seed.AccessRights.AddRange(
            Right("wall-height", FireProtection, Planners, "IfcWall", "Height"),
            Right("wall-width", FireProtection, Planners, "IfcWall", "Width"),
            Right("wall-depth", FireProtection, Planners, "IfcWall", "Depth"),
            Right("window-width", FireProtection, Planners, "IfcWindow", "Width"),
            Right("owners-window-width", FireProtection, Owners, "IfcWindow", "Width"),
            Right("deleted-wall-height", Deleted, Planners, "IfcWall", "Height"),
            Right("deleted-window-width", Deleted, Planners, "IfcWindow", "Width"));
        await seed.SaveChangesAsync(Ct);
        return services;
    }

    private static AccessRight Right(string id, Guid useCaseId, Guid userGroupId, string classification, string property) =>
        new(id, property, classification, userGroupId, useCaseId, property, PropertyRight.Read);

    private async Task<List<string>> RightIdsAsync()
    {
        await using var read = _fixture.CreateContext();
        return await read.AccessRights.Select(r => r.Id).ToListAsync(Ct);
    }

    private async Task<List<(Guid UseCaseId, Guid UserGroupId)>> RequestsAsync()
    {
        await using var read = _fixture.CreateContext();
        return (await read.RightsPublicationRequests.Select(r => new { r.UseCaseId, r.UserGroupId }).ToListAsync(Ct))
            .Select(r => (r.UseCaseId, r.UserGroupId))
            .ToList();
    }
}
