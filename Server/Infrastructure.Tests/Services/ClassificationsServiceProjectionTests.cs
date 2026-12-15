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
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Services;

/// <summary>
/// Tests of <see cref="ClassificationsService"/> on the projection in PostgreSQL: property
/// de-duplication, stored property counts and guideline lookups.
/// </summary>
public class ClassificationsServiceProjectionTests : IClassFixture<PostgresFixture>
{
    private const string FirstGuideline = "11111111-0000-0000-0000-000000000001";
    private const string SecondGuideline = "22222222-0000-0000-0000-000000000002";

    private static readonly PropertySetContent Dimensions = new() { Identifier = "Pset_Dimensions", Name = "Dimensions" };
    private static readonly PropertySetContent Other = new() { Identifier = "Pset_Other", Name = "Other" };

    private readonly PostgresFixture _fixture;

    public ClassificationsServiceProjectionTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// IfcWall as IFC lists it: Height twice (in two property sets, the second time under another
    /// classification property identifier), an entry without property and one whose property has no
    /// identifier - six entries, three properties.
    /// </summary>
    private static ClassificationUpserted Wall(string guidelineId = FirstGuideline) => new()
    {
        GuidelineId = Guid.Parse(guidelineId),
        Classification = new ClassificationContent
        {
            Identifier = "IfcWall",
            Name = "Wall",
            Properties =
            [
                Cp("Width", Dimensions, StorageType.Integer),
                Cp("Height", Dimensions, StorageType.Real),
                Cp("Height", Other, StorageType.Real) with { Identifier = "Other.Height" },
                new ClassificationPropertyContent { Identifier = "NoProperty" },
                new ClassificationPropertyContent { Identifier = "Unkeyed", Property = new PropertyContent { Name = "Unkeyed" } },
                Cp("Tag", null, StorageType.String)
            ]
        }
    };

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_ReturnsTheFirstEntryPerPropertyInGuidelineOrder()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Wall());

        var properties = await WithServiceAsync(services, s => s.GetPropertiesByClassificationIdAsync("IfcWall", Ct));

        properties.Select(p => (p.Id, p.PropertySetId, p.PropertySetName, p.StorageType)).ShouldBe(
        [
            ("Width", "Pset_Dimensions", "Dimensions", StorageType.Integer),
            ("Height", "Pset_Dimensions", "Dimensions", StorageType.Real),
            ("Tag", "", "", StorageType.String)
        ]);
    }

    [Fact]
    public async Task GetClassificationsAsync_CountsEachPropertyOnce()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Wall());

        var result = await WithServiceAsync(services, s => s.GetClassificationsAsync(Ct));

        // Six entries, three distinct properties: the count matches GetPropertiesByClassificationId.
        result!.Classifications.Single().PropertyCount.ShouldBe(3);
        await using var scope = services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<IGuidelineCatalog>().GetClassificationsAsync(null, Ct)).Single().PropertyCount.ShouldBe(3);
    }

    [Fact]
    public async Task GetClassificationsAsync_EmptyProjection_ReturnsNull()
    {
        await using var services = await _fixture.CreateServicesAsync();

        (await WithServiceAsync(services, s => s.GetClassificationsAsync(Ct))).ShouldBeNull();
    }

    [Fact]
    public async Task GetClassificationsAsync_ClassificationWithoutItsHeader_ShowsTheGuidelineIdAsGuidelineName()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Wall());

        var result = await WithServiceAsync(services, s => s.GetClassificationsAsync(Ct));

        result!.Classifications.Single().GuidelineName.ShouldBe(FirstGuideline);
    }

    [Fact]
    public async Task GetClassificationDetailByGuidelineAsync_ListsEachPropertyOnceUnderItsFirstPropertySet()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Guideline(FirstGuideline, "IFC"), Wall());

        var detail = await WithServiceAsync(services, s => s.GetClassificationDetailByGuidelineAsync(FirstGuideline, "IfcWall", Ct));

        detail.ShouldNotBeNull();
        detail.PropertySets.Select(ps => (ps.Id, ps.Name, string.Join(",", ps.Properties.Select(p => p.Id))))
            .ShouldBe([("Pset_Dimensions", "Dimensions", "Width,Height")]);
        detail.StandaloneProperties.Select(p => p.Id).ShouldBe(["Tag"]);
    }

    [Fact]
    public async Task GetClassificationDetailByGuidelineAsync_ClassificationOfAnotherGuideline_ReturnsNull()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Guideline(FirstGuideline, "IFC"), Guideline(SecondGuideline, "IBPDI"), Wall());

        (await WithServiceAsync(services, s => s.GetClassificationDetailByGuidelineAsync(SecondGuideline, "IfcWall", Ct))).ShouldBeNull();
    }

    [Fact]
    public async Task GetClassificationsByGuidelineAsync_IdentifierSharedByTwoGuidelines_AnswersWithTheMostRecentlyUpdated()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services,
            Guideline(SecondGuideline, "IFC"),
            Wall(SecondGuideline) with { Classification = Wall().Classification with { Identifier = "IfcSlab", Name = "Slab" } },
            // The header of the first guideline changes last.
            Guideline(FirstGuideline, "IFC"),
            Wall(FirstGuideline));

        var result = await WithServiceAsync(services, s => s.GetClassificationsByGuidelineAsync("IFC", Ct));

        result!.Classifications.Select(c => c.Id).ShouldBe(["IfcWall"]);
    }

    [Fact]
    public async Task GetClassificationAsync_GroupsThePropertiesByPropertySet()
    {
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Wall());

        var classification = await WithServiceAsync(services, s => s.GetClassificationAsync("IfcWall", Ct));

        classification.ShouldNotBeNull();
        classification.Name.ShouldBe("Wall");
        classification.PropertySets.Select(ps => (ps.Id, ps.Name, string.Join(",", ps.Properties.Select(p => p.Id))))
            .ShouldBe([("Pset_Dimensions", "Dimensions", "Width,Height"), ("", "", "Tag")]);
    }

    private static async Task<T> WithServiceAsync<T>(IServiceProvider services, Func<IClassificationsService, Task<T>> action)
    {
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IClassificationsService>());
    }

    private static async Task ApplyAsync(IServiceProvider services, params GuidelineEvent[] guidelineEvents)
    {
        foreach (var guidelineEvent in guidelineEvents)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(guidelineEvent, Ct);
        }
    }

    private static GuidelineUpserted Guideline(string guidelineId, string identifier) => new()
    {
        GuidelineId = Guid.Parse(guidelineId),
        Name = $"{identifier} ({guidelineId[..4]})",
        Guideline = new GuidelineElement { Identifier = identifier, Version = "1.0" },
        Domain = new GuidelineElement { Identifier = identifier, Version = "1.0" }
    };

    private static ClassificationPropertyContent Cp(string propertyId, PropertySetContent? propertySet, StorageType storageType) => new()
    {
        Identifier = propertyId,
        Property = new PropertyContent { Identifier = propertyId, Name = propertyId, StorageType = storageType.ToString() },
        PropertySet = propertySet
    };
}
