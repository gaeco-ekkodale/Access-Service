// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Api.Services;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Services;

/// <summary>
/// Tests of <see cref="GuidelineClassesService"/> on the projection in PostgreSQL: the properties of a
/// class as the explorer lists them, and the property search.
/// </summary>
public class GuidelineClassesServiceTests : IClassFixture<PostgresFixture>
{
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");

    private static readonly PropertySetContent Common = new() { Identifier = "Pset_WallCommon", Name = "Common" };
    private static readonly PropertySetContent Unnamed = new() { Identifier = "Pset_Unnamed" };

    private readonly PostgresFixture _fixture;

    public GuidelineClassesServiceTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Properties_InGuidelineOrder_EachOnce_NamedByNameElseCodeElseId()
    {
        await using var services = await CreateServicesAsync();

        var properties = await WithServiceAsync(services, s => s.GetPropertiesAsync(Ifc, "IfcWall", Ct));

        properties!.Select(p => (p.Id, p.Name, p.Code, p.PropertySetId, p.PropertySetName)).ShouldBe(
        [
            ("FireRating", "Fire rating", "FireRating", "Pset_WallCommon", "Common"),
            ("IsExternal", "IsExternal", "IsExternal", "Pset_WallCommon", "Common"),
            ("Tag", "Tag", null, null, null),
            ("Load", "Load", null, "Pset_Unnamed", "Pset_Unnamed"),
        ]);
    }

    [Fact]
    public async Task Properties_OfAClassTheGuidelineDoesNotHave_AreNull()
    {
        await using var services = await CreateServicesAsync();

        (await WithServiceAsync(services, s => s.GetPropertiesAsync(Ifc, "IfcUnknown", Ct))).ShouldBeNull();
        (await WithServiceAsync(services, s => s.GetPropertiesAsync(Guid.NewGuid(), "IfcWall", Ct))).ShouldBeNull();
    }

    [Fact]
    public async Task Search_FindsPropertiesByNameOrCode_OncePerClass()
    {
        await using var services = await CreateServicesAsync();

        var found = await WithServiceAsync(services, s => s.SearchAsync("FIRE", 10, Ct));

        found.Properties.Select(p => (p.GuidelineId, p.ClassificationId, p.PropertyId, p.Name, p.PropertySetName)).ShouldBe(
        [
            (Ifc.ToString(), "IfcSlab", "FireRating", "Fire rating", null),
            (Ifc.ToString(), "IfcWall", "FireRating", "Fire rating", "Common"),
        ]);
        found.Truncated.ShouldBeFalse();
    }

    [Fact]
    public async Task Search_WithMoreHitsThanAsked_IsTruncated()
    {
        await using var services = await CreateServicesAsync();

        var found = await WithServiceAsync(services, s => s.SearchAsync("e", 1, Ct));

        found.Properties.Count.ShouldBe(1);
        found.Truncated.ShouldBeTrue();
    }

    /// <summary>
    /// IfcWall below IfcRoot: FireRating with a name, IsExternal with only a code and listed in two sets,
    /// Tag standalone without name or code, Load in a set without a name, and an entry without property.
    /// IfcSlab lists FireRating without a set.
    /// </summary>
    private async Task<ServiceProvider> CreateServicesAsync()
    {
        var services = await _fixture.CreateServicesAsync();
        await using var scope = services.CreateAsyncScope();
        var projector = scope.ServiceProvider.GetRequiredService<IGuidelineProjector>();
        await projector.ApplyAsync(Class("IfcRoot", null), Ct);
        await projector.ApplyAsync(Class("IfcWall", "IfcRoot",
            Cp(new PropertyContent { Identifier = "FireRating", Name = "Fire rating", Code = "FireRating" }, Common),
            Cp(new PropertyContent { Identifier = "IsExternal", Code = "IsExternal" }, Common),
            Cp(new PropertyContent { Identifier = "IsExternal", Code = "IsExternal" }, Unnamed) with { Identifier = "Unnamed.IsExternal" },
            Cp(new PropertyContent { Identifier = "Tag" }, null),
            Cp(new PropertyContent { Identifier = "Load", Name = " " }, Unnamed),
            new ClassificationPropertyContent { Identifier = "NoProperty" }), Ct);
        await projector.ApplyAsync(Class("IfcSlab", "IfcRoot",
            Cp(new PropertyContent { Identifier = "FireRating", Name = "Fire rating", Code = "FireRating" }, null) with { Identifier = "Slab.FireRating" }), Ct);
        return services;
    }

    private static async Task<T> WithServiceAsync<T>(IServiceProvider services, Func<GuidelineClassesService, Task<T>> call)
    {
        await using var scope = services.CreateAsyncScope();
        return await call(ActivatorUtilities.CreateInstance<GuidelineClassesService>(scope.ServiceProvider));
    }

    private static ClassificationUpserted Class(string identifier, string? parent, params ClassificationPropertyContent[] properties) => new()
    {
        GuidelineId = Ifc,
        Classification = new ClassificationContent { Identifier = identifier, Name = identifier, Parent = parent, Properties = [.. properties] },
    };

    private static ClassificationPropertyContent Cp(PropertyContent property, PropertySetContent? propertySet) => new()
    {
        Identifier = (propertySet?.Identifier ?? "none") + "." + property.Identifier,
        Property = property,
        PropertySet = propertySet,
    };
}
