// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Text.Json.Nodes;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Endpoints;

/// <summary>
/// Pins the JSON of the classification and guideline endpoints as the client receives it, produced
/// from guideline events by the real projection, services and serializer.
/// </summary>
/// <remarks>
/// The API defines no list order (the client sorts by name), so lists are compared sorted by id and
/// everything else exactly.
/// </remarks>
public sealed class GuidelineReadEndpointsTests : IClassFixture<ApiWithPostgresFixture>
{
    private const string IfcGuideline = "11111111-0000-0000-0000-000000000001";
    private const string IbpdiGuideline = "22222222-0000-0000-0000-000000000002";

    private static readonly SemaphoreSlim SeedLock = new(1, 1);
    private static bool _seeded;

    private readonly ApiWithPostgresFixture _fixture;

    public GuidelineReadEndpointsTests(ApiWithPostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    #region api/Classifications

    [Fact]
    public async Task GetClassifications_ListsEveryProjectedClassification()
    {
        var body = await GetJsonAsync("/api/Classifications");

        SortById(body!["classifications"]!).ShouldBeJson($$"""
            [
              { "id": "Building", "name": "Building", "code": "B", "guidelineName": "IBPDI", "propertyCount": 0 },
              { "id": "IfcDoor", "name": "Door", "code": null, "guidelineName": "IFC 4.3", "propertyCount": 1 },
              { "id": "IfcWall", "name": "Wall", "code": "IfcWall", "guidelineName": "IFC 4.3", "propertyCount": 5 }
            ]
            """);
    }

    [Fact]
    public async Task GetPropertiesByClassificationId_ReturnsTheFirstEntryPerProperty()
    {
        var body = await GetJsonAsync("/api/Classifications/classification/IfcWall/properties");

        // The second "Height" (in Pset_Other) and the classification property without a property are
        // left out; the unknown storage type falls back to the enum default.
        SortById(body!).ShouldBeJson("""
            [
              { "id": "FireRating", "name": "Fire rating", "storageType": "String", "propertySetName": "", "propertySetId": "" },
              { "id": "Height", "name": "Height", "storageType": "Real", "propertySetName": "Wall common", "propertySetId": "Pset_WallCommon" },
              { "id": "Legacy", "name": "Legacy", "storageType": "Boolean", "propertySetName": "", "propertySetId": "" },
              { "id": "Tag", "name": "Tag", "storageType": "String", "propertySetName": "", "propertySetId": "" },
              { "id": "Width", "name": "Width", "storageType": "Integer", "propertySetName": "Wall common", "propertySetId": "Pset_WallCommon" }
            ]
            """);
    }

    [Fact]
    public async Task GetPropertiesByClassificationId_UnknownClassification_ReturnsAnEmptyList()
    {
        var body = await GetJsonAsync("/api/Classifications/classification/IfcUnknown/properties");

        body.ShouldBeJson("[]");
    }

    [Fact]
    public async Task GetPropertiesByClassificationId_ReferencedOnlyClassification_IsNotProjected()
    {
        var body = await GetJsonAsync("/api/Classifications/classification/IfcRoot/properties");

        body.ShouldBeJson("[]");
    }

    #endregion

    #region api/Guidelines

    [Fact]
    public async Task GetGuidelines_ListsTheGuidelinesByName()
    {
        var body = await GetJsonAsync("/api/Guidelines");

        body.ShouldBeJson($$"""
            [
              { "id": "{{IbpdiGuideline}}", "name": "IBPDI", "identifier": "ibpdi", "version": "1.0" },
              { "id": "{{IfcGuideline}}", "name": "IFC 4.3", "identifier": "IFC", "version": "4.3" }
            ]
            """);
    }

    [Theory]
    [InlineData(IfcGuideline)]
    [InlineData("IFC")]
    public async Task GetClassificationsByGuideline_ByIdOrIdentifier_ListsItsClassifications(string guideline)
    {
        var body = await GetJsonAsync($"/api/Guidelines/{guideline}/classifications");

        SortById(body!["classifications"]!).ShouldBeJson($$"""
            [
              { "id": "IfcDoor", "name": "Door", "code": null, "guidelineName": "IFC 4.3", "propertyCount": 1 },
              { "id": "IfcWall", "name": "Wall", "code": "IfcWall", "guidelineName": "IFC 4.3", "propertyCount": 5 }
            ]
            """);
    }

    [Fact]
    public async Task GetClassificationsByGuideline_UnknownGuideline_ReturnsNotFound()
    {
        await EnsureSeededAsync();
        using var client = _fixture.CreateClient();

        var response = await client.GetAsync("/api/Guidelines/unknown/classifications", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(IfcGuideline)]
    [InlineData("IFC")]
    public async Task GetClassificationDetail_GroupsThePropertiesByPropertySet(string guideline)
    {
        var body = await GetJsonAsync($"/api/Guidelines/{guideline}/classifications/IfcWall/detail");

        SortDetail(body!).ShouldBeJson("""
            {
              "id": "IfcWall",
              "name": "Wall",
              "propertySets": [
                {
                  "id": "Pset_WallCommon",
                  "name": "Wall common",
                  "properties": [
                    { "id": "Height", "name": "Height", "storageType": "Real" },
                    { "id": "Width", "name": "Width", "storageType": "Integer" }
                  ]
                }
              ],
              "standaloneProperties": [
                { "id": "FireRating", "name": "Fire rating", "storageType": "String" },
                { "id": "Legacy", "name": "Legacy", "storageType": "Boolean" },
                { "id": "Tag", "name": "Tag", "storageType": "String" }
              ]
            }
            """);
    }

    [Fact]
    public async Task GetClassificationDetail_ClassificationWithoutProperties_ReturnsEmptyLists()
    {
        var body = await GetJsonAsync("/api/Guidelines/ibpdi/classifications/Building/detail");

        body.ShouldBeJson("""
            { "id": "Building", "name": "Building", "propertySets": [], "standaloneProperties": [] }
            """);
    }

    [Theory]
    [InlineData(IbpdiGuideline, "IfcWall")]
    [InlineData(IfcGuideline, "IfcUnknown")]
    [InlineData("unknown", "IfcWall")]
    public async Task GetClassificationDetail_ClassificationNotInTheGuideline_ReturnsNotFound(string guideline, string classification)
    {
        await EnsureSeededAsync();
        using var client = _fixture.CreateClient();

        var response = await client.GetAsync($"/api/Guidelines/{guideline}/classifications/{classification}/detail", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    #endregion

    private async Task<JsonNode?> GetJsonAsync(string url)
    {
        await EnsureSeededAsync();
        using var client = _fixture.CreateClient();

        var response = await client.GetAsync(url, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    private static JsonNode SortById(JsonNode list) =>
        new JsonArray(list.AsArray()
            .OrderBy(item => item!["id"]!.GetValue<string>(), StringComparer.Ordinal)
            .Select(item => item!.DeepClone())
            .ToArray());

    /// <summary>A classification detail with its property sets and all property lists sorted by id.</summary>
    private static JsonNode SortDetail(JsonNode detail)
    {
        var sorted = detail.DeepClone();
        var propertySets = SortById(sorted["propertySets"]!);
        foreach (var propertySet in propertySets.AsArray())
        {
            propertySet!["properties"] = SortById(propertySet["properties"]!);
        }

        sorted["propertySets"] = propertySets;
        sorted["standaloneProperties"] = SortById(sorted["standaloneProperties"]!);
        return sorted;
    }

    /// <summary>
    /// The tests only read, so the guideline events are applied once for the class: two guidelines,
    /// a classification with duplicates, gaps and unknown values, and a referenced-only one.
    /// </summary>
    private async Task EnsureSeededAsync()
    {
        await SeedLock.WaitAsync(Ct);
        try
        {
            if (_seeded)
                return;

            GuidelineEvent[] events =
            [
                new GuidelineUpserted
                {
                    GuidelineId = Guid.Parse(IfcGuideline),
                    Name = "IFC 4.3",
                    Guideline = new GuidelineElement { Identifier = "IFC", Version = "4.3" },
                    Domain = new GuidelineElement { Identifier = "IFC", Version = "4.3" }
                },
                new GuidelineUpserted
                {
                    GuidelineId = Guid.Parse(IbpdiGuideline),
                    Name = "IBPDI",
                    Guideline = new GuidelineElement { Identifier = "ibpdi", Version = "1.0" },
                    Domain = new GuidelineElement { Identifier = "ibpdi", Version = "1.0" }
                },
                new ClassificationUpserted
                {
                    GuidelineId = Guid.Parse(IfcGuideline),
                    Classification = new ClassificationContent
                    {
                        Identifier = "IfcWall",
                        Name = "Wall",
                        Code = "IfcWall",
                        Properties =
                        [
                            Cp("Height", "Real", WallCommon),
                            Cp("Width", "Integer", WallCommon),
                            // IFC lists the same property in two property sets; the first entry counts.
                            Cp("Height", "Real", new PropertySetContent { Identifier = "Pset_Other", Name = "Other" }),
                            Cp("Tag", "String", null),
                            new ClassificationPropertyContent { Identifier = "NoProperty" },
                            Cp("Legacy", "NotAStorageType", null),
                            Cp("FireRating", "String", new PropertySetContent { Name = "Unkeyed" }, name: "Fire rating")
                        ]
                    }
                },
                new ClassificationUpserted
                {
                    GuidelineId = Guid.Parse(IfcGuideline),
                    Classification = new ClassificationContent
                    {
                        Identifier = "IfcDoor",
                        Name = "Door",
                        Properties = [Cp("Width", "Integer", new PropertySetContent { Identifier = "Pset_DoorCommon", Name = "Door common" })]
                    }
                },
                new ClassificationUpserted
                {
                    GuidelineId = Guid.Parse(IfcGuideline),
                    Classification = new ClassificationContent { Identifier = "IfcRoot", Name = "Root", ReferencedOnly = true }
                },
                new ClassificationUpserted
                {
                    GuidelineId = Guid.Parse(IbpdiGuideline),
                    Classification = new ClassificationContent { Identifier = "Building", Name = "Building", Code = "B" }
                }
            ];

            foreach (var guidelineEvent in events)
            {
                await ApplyAsync(guidelineEvent);
            }

            _seeded = true;
        }
        finally
        {
            SeedLock.Release();
        }
    }

    private async Task ApplyAsync(GuidelineEvent guidelineEvent)
    {
        // One scope per event, like the package's consumer.
        using var scope = _fixture.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(guidelineEvent, Ct);
    }

    private static readonly PropertySetContent WallCommon = new() { Identifier = "Pset_WallCommon", Name = "Wall common" };

    private static ClassificationPropertyContent Cp(string propertyId, string storageType, PropertySetContent? propertySet, string? name = null) => new()
    {
        // As in IFC, the classification property identifier repeats the property identifier.
        Identifier = propertyId,
        Property = new PropertyContent { Identifier = propertyId, Name = name ?? propertyId, StorageType = storageType },
        PropertySet = propertySet
    };
}

/// <summary>JSON comparison for the endpoint tests.</summary>
internal static class JsonAssertions
{
    /// <summary>Asserts that <paramref name="actual"/> equals the JSON text <paramref name="expected"/> structurally.</summary>
    public static void ShouldBeJson(this JsonNode? actual, string expected)
    {
        var expectedNode = JsonNode.Parse(expected);
        if (!JsonNode.DeepEquals(actual, expectedNode))
        {
            throw new ShouldAssertException(
                $"JSON differs.{Environment.NewLine}Expected: {expectedNode?.ToJsonString()}{Environment.NewLine}Actual:   {actual?.ToJsonString()}");
        }
    }
}
