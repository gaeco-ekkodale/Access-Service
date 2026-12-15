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
using Microsoft.Extensions.Logging;

namespace Gaeco.Access.Api.Tests.Services;

/// <summary>
/// Unit tests of the mapping in <see cref="ClassificationsService"/> on a substituted
/// <see cref="IGuidelineCatalog"/>; queries against the projection are covered by the infrastructure tests.
/// </summary>
public class ClassificationsServiceTests
{
    private static readonly PropertySetContent Dimensions = new() { Identifier = "Pset_Dimensions", Name = "Dimensions" };
    private static readonly Guid G1 = Guid.Parse("11111111-0000-0000-0000-000000000001");

    private readonly IGuidelineCatalog _catalog;
    private readonly ILogger<ClassificationsService> _logger;
    private readonly ClassificationsService _sut;

    public ClassificationsServiceTests()
    {
        _catalog = Substitute.For<IGuidelineCatalog>();
        _logger = Substitute.For<ILogger<ClassificationsService>>();
        _sut = new ClassificationsService(_catalog, _logger);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    #region GetPropertiesByClassificationIdAsync

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_ReturnsEmpty_WhenClassificationNotFound()
    {
        _catalog.GetPropertiesAsync("missing", Arg.Any<CancellationToken>()).Returns([]);

        var result = await _sut.GetPropertiesByClassificationIdAsync("missing", Ct);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_ReturnsProperties_WithPropertySetInfo()
    {
        _catalog.GetPropertiesAsync("IfcWall", Arg.Any<CancellationToken>()).Returns(
        [
            Cp("Height", Dimensions, "Real") with { Property = Property("Height", "Real") with { Name = "Overall height" } }
        ]);

        var result = await _sut.GetPropertiesByClassificationIdAsync("IfcWall", Ct);

        var property = Assert.Single(result);
        Assert.Equal("Height", property.Id);
        Assert.Equal("Overall height", property.Name);
        Assert.Equal(StorageType.Real, property.StorageType);
        Assert.Equal("Pset_Dimensions", property.PropertySetId);
        Assert.Equal("Dimensions", property.PropertySetName);
    }

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_KeepsTheFirstEntryPerProperty_AndSkipsEntriesWithoutProperty()
    {
        _catalog.GetPropertiesAsync("IfcWall", Arg.Any<CancellationToken>()).Returns(
        [
            Cp("Height", Dimensions, "Real"),
            new ClassificationPropertyContent { Identifier = "NoProperty" },
            Cp("Height", new PropertySetContent { Identifier = "Pset_Other", Name = "Other" }, "Real") with { Identifier = "Other.Height" },
            new ClassificationPropertyContent { Identifier = "Unkeyed", Property = new PropertyContent { Name = "Unkeyed" } },
            Cp("Width", Dimensions, "Integer")
        ]);

        var result = await _sut.GetPropertiesByClassificationIdAsync("IfcWall", Ct);

        Assert.Equal([("Height", "Pset_Dimensions"), ("Width", "Pset_Dimensions")], result.Select(p => (p.Id, p.PropertySetId)));
    }

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_PropertySetWithoutIdentifier_IsLeftEmpty()
    {
        _catalog.GetPropertiesAsync("IfcWall", Arg.Any<CancellationToken>()).Returns(
            [Cp("Height", new PropertySetContent { Name = "Unkeyed set" }, "Real")]);

        var property = Assert.Single(await _sut.GetPropertiesByClassificationIdAsync("IfcWall", Ct));

        Assert.Equal(string.Empty, property.PropertySetId);
        Assert.Equal(string.Empty, property.PropertySetName);
    }

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_DecodesUrlEncodedId()
    {
        _catalog.GetPropertiesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);

        await _sut.GetPropertiesByClassificationIdAsync("IfcWall%20Type", Ct);

        await _catalog.Received(1).GetPropertiesAsync("IfcWall Type", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetPropertiesByClassificationIdAsync_UnknownStorageType_DefaultsWithWarning()
    {
        _catalog.GetPropertiesAsync("IfcWall", Arg.Any<CancellationToken>()).Returns([Cp("Height", null, "UnknownType")]);

        var property = Assert.Single(await _sut.GetPropertiesByClassificationIdAsync("IfcWall", Ct));

        Assert.Equal(default, property.StorageType);
        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("UnknownType")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    #endregion

    #region GetClassificationAsync

    [Fact]
    public async Task GetClassificationAsync_ReturnsNull_WhenClassificationNotFound()
    {
        _catalog.FindClassificationAsync("missing", Arg.Any<CancellationToken>()).Returns((ClassificationContent?)null);

        Assert.Null(await _sut.GetClassificationAsync("missing", Ct));
    }

    [Fact]
    public async Task GetClassificationAsync_GroupsPropertiesByPropertySet()
    {
        _catalog.FindClassificationAsync("IfcWall", Arg.Any<CancellationToken>()).Returns(new ClassificationContent
        {
            Identifier = "IfcWall",
            Name = "Wall",
            Properties = [Cp("Height", Dimensions, "Real"), Cp("Tag", null, "String"), Cp("Width", Dimensions, "Integer"), Cp("Height", null, "Real")]
        });

        var result = await _sut.GetClassificationAsync("IfcWall", Ct);

        Assert.NotNull(result);
        Assert.Equal("IfcWall", result.Id);
        Assert.Equal("Wall", result.Name);
        Assert.Equal(
            [("Pset_Dimensions", "Dimensions", "Height,Width"), ("", "", "Tag")],
            result.PropertySets.Select(ps => (ps.Id, ps.Name, string.Join(",", ps.Properties.Select(p => p.Id)))));
    }

    [Fact]
    public async Task GetClassificationAsync_DecodesUrlEncodedId()
    {
        await _sut.GetClassificationAsync("IfcWall%20Type", Ct);

        await _catalog.Received(1).FindClassificationAsync("IfcWall Type", Arg.Any<CancellationToken>());
    }

    #endregion

    #region Guidelines

    [Fact]
    public async Task GetGuidelinesAsync_UsesGuidelineServiceIdAsId()
    {
        _catalog.GetGuidelinesAsync(Arg.Any<CancellationToken>()).Returns([Info(G1, "IFC 4.3", "IFC", "4.3")]);

        var guideline = Assert.Single(await _sut.GetGuidelinesAsync(Ct));

        Assert.Equal(G1.ToString(), guideline.Id);
        Assert.Equal("IFC 4.3", guideline.Name);
        Assert.Equal("IFC", guideline.Identifier);
        Assert.Equal("4.3", guideline.Version);
    }

    [Fact]
    public async Task GetGuidelinesAsync_HeaderWithoutName_ShowsTheGuidelineId()
    {
        _catalog.GetGuidelinesAsync(Arg.Any<CancellationToken>()).Returns([Info(G1, "", null, null)]);

        Assert.Equal(G1.ToString(), Assert.Single(await _sut.GetGuidelinesAsync(Ct)).Name);
    }

    [Fact]
    public async Task GetClassificationsByGuidelineAsync_ReturnsNull_WhenGuidelineUnknown()
    {
        _catalog.GetGuidelinesAsync(Arg.Any<CancellationToken>()).Returns([Info(G1, "IFC 4.3", "IFC", "4.3")]);

        Assert.Null(await _sut.GetClassificationsByGuidelineAsync("unknown", Ct));
        await _catalog.DidNotReceiveWithAnyArgs().GetClassificationsAsync(default, default);
    }

    [Fact]
    public async Task GetClassificationDetailByGuidelineAsync_ReturnsNull_WhenGuidelineUnknown()
    {
        _catalog.GetGuidelinesAsync(Arg.Any<CancellationToken>()).Returns([]);

        Assert.Null(await _sut.GetClassificationDetailByGuidelineAsync("unknown", "IfcWall", Ct));
        await _catalog.DidNotReceiveWithAnyArgs().FindClassificationAsync(default!, default!, default);
    }

    #endregion

    private static GuidelineInfo Info(Guid id, string name, string? identifier, string? version) =>
        new(id, name, identifier, version, null, null, null, null, DateTimeOffset.UtcNow, 1);

    private static PropertyContent Property(string identifier, string storageType) =>
        new() { Identifier = identifier, Name = identifier, StorageType = storageType };

    private static ClassificationPropertyContent Cp(string propertyId, PropertySetContent? propertySet, string storageType) => new()
    {
        Identifier = propertyId,
        Property = Property(propertyId, storageType),
        PropertySet = propertySet
    };
}
