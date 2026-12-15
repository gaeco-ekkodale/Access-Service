// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Microsoft.EntityFrameworkCore;
using Xunit;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.Tests.TestEvents;

namespace Gaeco.Access.Projection.Tests;

public sealed class AccessCatalogTests(Containers containers) : IAsyncLifetime
{
    private DbProjection _projection = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _projection = await DbProjection.CreateAsync(containers);
        await _projection.ApplyAsync(
            Upsert(UseCase1, Planners, Wall, Right(IsExternal, AccessRights.Read), Right(FireRating, AccessRights.Read)),
            Upsert(UseCase1, Facility, Wall, Right(FireRating, AccessRights.Write)),
            Upsert(UseCase1, Facility, Door, Right(Width, AccessRights.Read)),
            Upsert(UseCase2, Planners, Door, Right(Width, AccessRights.Write)),
            Group(Planners, "/Planners"),
            Group(Facility, "/Planners/Facility"),
            Group(Lighting, "/Lighting"));
    }

    public async ValueTask DisposeAsync()
    {
        if (_projection is not null)
            await _projection.DisposeAsync();
    }

    [Fact]
    public async Task GetEffectiveRightsAsync_SeveralGroups_MergesToTheStrongestRightPerProperty()
    {
        var rights = await _projection.CatalogAsync(c => c.GetEffectiveRightsAsync(UseCase1, [Planners, Facility], Ct));

        Assert.Equal(
            [
                new ClassificationPropertyRight(Door, Width, AccessRights.Read),
                new ClassificationPropertyRight(Wall, FireRating, AccessRights.Write),
                new ClassificationPropertyRight(Wall, IsExternal, AccessRights.Read),
            ],
            rights);
    }

    [Fact]
    public async Task StreamEffectiveRightsAsync_SameEntriesInTheSameOrderAsTheList()
    {
        var listed = await _projection.CatalogAsync(c => c.GetEffectiveRightsAsync(UseCase1, [Planners, Facility], Ct));
        var streamed = await _projection.CatalogAsync(c => c.StreamEffectiveRightsAsync(UseCase1, [Planners, Facility], Ct).ToListAsync(Ct).AsTask());

        Assert.Equal(listed, streamed);
        Assert.Empty(await _projection.CatalogAsync(c => c.StreamEffectiveRightsAsync(UseCase1, [], Ct).ToListAsync(Ct).AsTask()));
    }

    [Fact]
    public async Task GetEffectiveRightsAsync_SomeClassifications_MergesOnlyThose()
    {
        var rights = await _projection.CatalogAsync(c => c.GetEffectiveRightsAsync(UseCase1, [Planners, Facility], [Wall], Ct));

        Assert.Equal([new ClassificationPropertyRight(Wall, FireRating, AccessRights.Write), new ClassificationPropertyRight(Wall, IsExternal, AccessRights.Read)], rights);
    }

    [Fact]
    public async Task GetEffectiveRightsAsync_OneClassification_ReturnsItsPropertiesOnly()
    {
        var rights = await _projection.CatalogAsync(c => c.GetEffectiveRightsAsync(UseCase1, [Planners], Wall, Ct));

        Assert.Equal([new PropertyAccessRight(FireRating, AccessRights.Read), new PropertyAccessRight(IsExternal, AccessRights.Read)], rights);
        Assert.False(rights[0].CanWrite);
    }

    [Fact]
    public async Task GetEffectiveRightsAsync_NoGroups_ReturnsNothing()
    {
        Assert.Empty(await _projection.CatalogAsync(c => c.GetEffectiveRightsAsync(UseCase1, [], Ct)));
    }

    [Fact]
    public async Task GetEffectiveRightsAsync_OrdersOrdinallyInSql()
    {
        await _projection.ApplyAsync(Upsert(UseCase2, Lighting, "b", Right("b", AccessRights.Read), Right("B", AccessRights.Read), Right("ä", AccessRights.Read)),
            Upsert(UseCase2, Lighting, "B", Right("a", AccessRights.Read)), Upsert(UseCase2, Lighting, "a", Right("a", AccessRights.Read)));

        var rights = await _projection.CatalogAsync(c => c.GetEffectiveRightsAsync(UseCase2, [Lighting], Ct));

        Assert.Equal(["B a", "a a", "b B", "b b", "b ä"], rights.Select(r => $"{r.ClassificationIdentifier} {r.PropertyIdentifier}"));
    }

    [Fact]
    public async Task GetGroupRightsAsync_KeepsTheGroupApart()
    {
        var rights = await _projection.CatalogAsync(c => c.GetGroupRightsAsync(UseCase1, Facility, Ct));

        Assert.Equal([new ClassificationPropertyRight(Door, Width, AccessRights.Read), new ClassificationPropertyRight(Wall, FireRating, AccessRights.Write)], rights);
    }

    [Fact]
    public async Task StreamRightsAsync_Filters_ReturnTheMatchingRowsWithTheirGroups()
    {
        Task<List<string>> Rows(Guid? useCase = null, Guid[]? groups = null, string[]? classifications = null) =>
            _projection.CatalogAsync(async c => (await c.StreamRightsAsync(useCase, groups, classifications, Ct).ToListAsync(Ct))
                .Select(r => $"{(r.UseCaseId == UseCase1 ? 1 : 2)} {(r.UserGroupId == Planners ? "P" : "F")} {r.ClassificationIdentifier} " +
                    string.Join(",", r.Properties.Select(p => $"{p.PropertyIdentifier}={p.Right}")))
                .Order(StringComparer.Ordinal)
                .ToList());

        Assert.Equal(
            [$"1 F {Door} {Width}=Read", $"1 F {Wall} {FireRating}=Write", $"1 P {Wall} {FireRating}=Read,{IsExternal}=Read", $"2 P {Door} {Width}=Write"],
            await Rows());
        Assert.Equal([$"1 F {Door} {Width}=Read", $"2 P {Door} {Width}=Write"], await Rows(classifications: [Door]));
        Assert.Equal([$"1 F {Wall} {FireRating}=Write", $"1 P {Wall} {FireRating}=Read,{IsExternal}=Read"], await Rows(UseCase1, [Planners, Facility], [Wall]));
        Assert.Equal([$"2 P {Door} {Width}=Write"], await Rows(UseCase2));
        Assert.Empty(await Rows(UseCase1, groups: []));
        Assert.Empty(await Rows(classifications: []));
    }

    [Fact]
    public async Task GetUseCaseIdsAsync_ReturnsTheUseCasesWithAnyRightOfTheGroups()
    {
        Assert.Equal([UseCase1, UseCase2], await _projection.CatalogAsync(c => c.GetUseCaseIdsAsync([Planners], Ct)));
        Assert.Equal([UseCase1], await _projection.CatalogAsync(c => c.GetUseCaseIdsAsync([Facility], Ct)));
        Assert.Empty(await _projection.CatalogAsync(c => c.GetUseCaseIdsAsync([Guid.NewGuid()], Ct)));
    }

    [Fact]
    public async Task ResolveUserGroupIdsAsync_PathsAndTopLevelNames_ReturnTheKnownGroups()
    {
        Assert.Equal([Planners, Facility, Lighting],
            await _projection.CatalogAsync(c => c.ResolveUserGroupIdsAsync(["/Planners/Facility", "Lighting", "Planners", "/Unknown", "Facility", ""], Ct)));
        // Paths match exactly.
        Assert.Empty(await _projection.CatalogAsync(c => c.ResolveUserGroupIdsAsync(["/planners", "/Planners/"], Ct)));
    }

    [Fact]
    public async Task GetUserGroupsAsync_OrderedOrdinallyByPath()
    {
        var groups = await _projection.CatalogAsync(c => c.GetUserGroupsAsync(Ct));

        Assert.Equal(["/Lighting", "/Planners", "/Planners/Facility"], groups.Select(g => g.Path));
        Assert.Equal(new UserGroupInfo(Facility, "Planners/Facility", "/Planners/Facility"), groups[2]);
    }

    [Fact]
    public async Task Queries_FilterThePropertiesInSql_WithJsonExistsAndJsonContains()
    {
        var withFireRating = await _projection.QueriesAsync(q => q.ClassificationRights
            .Where(r => EF.Functions.JsonExists(r.Properties, FireRating))
            .Select(r => r.UserGroupId)
            .OrderBy(id => id)
            .ToListAsync(Ct));
        var writable = await _projection.QueriesAsync(q => q.ClassificationRights
            .Where(r => EF.Functions.JsonContains(r.Properties, $$"""{"{{FireRating}}": "Write"}"""))
            .Select(r => new { r.UseCaseId, r.UserGroupId, r.ClassificationIdentifier })
            .ToListAsync(Ct));
        var sql = await _projection.QueriesAsync(q => Task.FromResult(q.ClassificationRights.Where(r => EF.Functions.JsonExists(r.Properties, FireRating)).ToQueryString()));

        Assert.Equal([Planners, Facility], withFireRating);
        Assert.Equal((UseCase1, Facility, Wall), Assert.Single(writable) is var w ? (w.UseCaseId, w.UserGroupId, w.ClassificationIdentifier) : default);
        Assert.Contains(".properties ? ", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Queries_JoinTheUserGroupsWithTheRights()
    {
        var rows = await _projection.QueriesAsync(q => (
            from rights in q.ClassificationRights
            join g in q.UserGroups on rights.UserGroupId equals g.UserGroupId
            where rights.UseCaseId == UseCase1 && rights.ClassificationIdentifier == Wall
            orderby g.Path
            select g.Path).ToListAsync(Ct));

        Assert.Equal(["/Planners", "/Planners/Facility"], rows);
    }
}
