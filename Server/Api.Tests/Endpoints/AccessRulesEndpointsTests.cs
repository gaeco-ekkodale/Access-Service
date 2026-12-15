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
using System.Net.Http.Headers;
using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// Contract tests of the rules: reading those of a use case, saving changes of a group, and the class
/// tree, properties and search the explorer reads.
/// </summary>
public sealed class AccessRulesEndpointsTests(AccessServiceApp app) : EndpointTestBase(app)
{
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");
    private static readonly Guid UseCaseId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid UserGroupId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private static string CommitUrl => $"/api/AccessRules/usecase/{UseCaseId}/usergroup/{UserGroupId}";

    [Fact]
    public async Task GetRules_ListsEveryGroupsRules_WithTheirTargetAndTheLimits()
    {
        App.AccessRulesRepository.GetRulesAsync(UseCaseId, null, Arg.Any<CancellationToken>()).Returns(
        [
            new AccessRuleState(UserGroupId, AccessRuleTarget.Of(Ifc), PropertyRight.Read, false),
            new AccessRuleState(UserGroupId, AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Write, false),
            new AccessRuleState(UserGroupId, AccessRuleTarget.Of(Ifc, "IfcWall", "FireRating"), PropertyRight.None, true),
        ]);
        using var client = App.CreateClient(c =>
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName, TestAuthHandler.NonAdminParameter));

        var response = await client.GetAsync($"/api/AccessRules/usecase/{UseCaseId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetProperty("rules").EnumerateArray()
            .Select(r => (r.TryGetProperty("kind", out _), r.GetProperty("classificationId").GetString(), r.GetProperty("propertyId").GetString(),
                r.GetProperty("right").GetString(), r.GetProperty("isOrphaned").GetBoolean()))
            .ShouldBe([(false, null, null, "Read", false), (false, "IfcWall", null, "Write", false), (false, "IfcWall", "FireRating", "None", true)]);
    }

    [Fact]
    public async Task GetUseCases_ForAnAdmin_AsksForTheRulesOfAllGroups()
    {
        App.AccessRulesRepository.GetUseCasesWithRulesAsync(null, Arg.Any<CancellationToken>()).Returns([UseCaseId]);

        var response = await Client.GetAsync("/api/AccessRules/usecases", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetProperty("isAdmin").GetBoolean().ShouldBeTrue();
        body.GetProperty("useCaseIds").EnumerateArray().Select(id => id.GetGuid()).ShouldBe([UseCaseId]);
    }

    [Fact]
    public async Task GetUseCases_ForANonAdmin_AsksForTheRulesOfTheGroupsInItsToken()
    {
        App.AccessRulesRepository
            .GetUseCasesWithRulesAsync(Arg.Is<IReadOnlyCollection<string>>(paths => paths.Order().SequenceEqual(TestAuthHandler.Groups.Order())), Arg.Any<CancellationToken>())
            .Returns([UseCaseId]);
        using var client = App.CreateClient(c =>
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName, TestAuthHandler.NonAdminParameter));

        var response = await client.GetAsync("/api/AccessRules/usecases", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetProperty("isAdmin").GetBoolean().ShouldBeFalse();
        body.GetProperty("useCaseIds").EnumerateArray().Select(id => id.GetGuid()).ShouldBe([UseCaseId]);
    }

    [Fact]
    public async Task Commit_PassesTheChangesToTheService_ANullRightRemovingTheRule()
    {
        App.AccessRightsService.CommitRulesAsync(default, default, default!, default).ReturnsForAnyArgs(new AccessRuleCommitResult(1, 1, 1));

        var response = await Client.PatchAsync(CommitUrl, Json($$"""
            { "changes": [
                { "guidelineId": "{{Ifc}}", "right": "Read" },
                { "guidelineId": "{{Ifc}}", "classificationId": "IfcWall", "right": "Write" },
                { "guidelineId": "{{Ifc}}", "classificationId": "IfcWall", "propertyId": "FireRating", "right": null }
            ] }
            """), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        (body.GetProperty("added").GetInt32(), body.GetProperty("changed").GetInt32(), body.GetProperty("removed").GetInt32()).ShouldBe((1, 1, 1));
        await App.AccessRightsService.Received(1).CommitRulesAsync(UseCaseId, UserGroupId,
            Arg.Is<IReadOnlyCollection<AccessRuleChange>>(c => c.SequenceEqual(new AccessRuleChange[]
            {
                new(AccessRuleTarget.Of(Ifc), PropertyRight.Read),
                new(AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Write),
                new(AccessRuleTarget.Of(Ifc, "IfcWall", "FireRating"), null),
            })),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("""{ "changes": [ { "guidelineId": "", "right": "Read" } ] }""")]
    [InlineData("""{ "changes": [ { "guidelineId": "ifc", "right": "Read" } ] }""")]
    [InlineData("""{ "changes": [ { "guidelineId": "1fc00000-0000-0000-0000-000000000001", "propertyId": "P", "right": "Read" } ] }""")]
    [InlineData("""{ "changes": [ { "guidelineId": "1fc00000-0000-0000-0000-000000000001", "classificationId": "C", "right": "Read" }, { "guidelineId": "1fc00000-0000-0000-0000-000000000001", "classificationId": "C", "right": "Write" } ] }""")]
    [InlineData("""{ "changes": [ { "guidelineId": "ifc", "classificationId": "C", "right": "Read" }, { "guidelineId": "ifc", "classificationId": "C", "right": "Write" } ] }""")]
    public async Task Commit_WithAnInvalidChange_ReturnsBadRequest(string json)
    {
        var response = await Client.PatchAsync(CommitUrl, Json(json), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().CommitRulesAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Commit_AboveTheLimit_ReturnsBadRequestWithTheReason()
    {
        App.AccessRightsService.CommitRulesAsync(default, default, default!, default).ReturnsForAnyArgs(
            Task.FromException<AccessRuleCommitResult>(new AccessRuleLimitException(Ifc, 501)));

        var response = await Client.PatchAsync(CommitUrl, Json($$"""{ "changes": [ { "guidelineId": "{{Ifc}}", "classificationId": "IfcWall", "right": "Read" } ] }"""), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadJsonAsync(response)).GetProperty("message").GetString().ShouldContain("at most 500");
    }

    [Fact]
    public async Task GetClasses_ReturnsTheCompactList()
    {
        App.GuidelineClassesService.GetClassesAsync(Ifc, Arg.Any<CancellationToken>()).Returns(
        [
            new GuidelineClassDTO { Id = "IfcWall", Name = "Wall", Code = "IfcWall", Parent = "IfcBuiltElement" },
        ]);

        var response = await Client.GetAsync($"/api/Guidelines/{Ifc}/classes", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var row = (await ReadJsonAsync(response))[0];
        row.EnumerateObject().Select(p => p.Name).ShouldBe(["id", "name", "code", "parent"]);
        row.GetProperty("parent").GetString().ShouldBe("IfcBuiltElement");
    }

    [Fact]
    public async Task GetClasses_OfAnUnknownGuideline_ReturnsNotFound()
    {
        var unknown = Guid.NewGuid();
        App.GuidelineClassesService.GetClassesAsync(unknown, Arg.Any<CancellationToken>()).Returns((List<GuidelineClassDTO>?)null);

        (await Client.GetAsync($"/api/Guidelines/{unknown}/classes", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        // A guideline id is a GUID; no other id is known.
        (await Client.GetAsync("/api/Guidelines/unknown/classes", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetProperties_TakesTheClassAsQueryParameter()
    {
        const string wall = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/IfcWall";
        App.GuidelineClassesService.GetPropertiesAsync(Ifc, wall, Arg.Any<CancellationToken>()).Returns(
        [
            new ClassPropertyDTO { Id = "FireRating", Name = "Fire rating", PropertySetId = "pset", PropertySetName = "Pset_WallCommon" },
        ]);

        var response = await Client.GetAsync($"/api/Guidelines/{Ifc}/classes/properties?classificationId={Uri.EscapeDataString(wall)}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response))[0].GetProperty("propertySetName").GetString().ShouldBe("Pset_WallCommon");
    }

    [Fact]
    public async Task Search_PassesTheTextAndCapsTheHits()
    {
        App.GuidelineClassesService.SearchAsync(default!, default, default).ReturnsForAnyArgs(new GuidelineSearchDTO());

        var response = await Client.GetAsync("/api/Guidelines/search?text=fire&max=100000", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await App.GuidelineClassesService.Received(1).SearchAsync("fire", 2000, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null, "IfcCurtainWall", "Curtain wall")]
    [InlineData("IfcCurtainWall", "IfcCurtainWall", "Curtain wall")]
    [InlineData("Wall", "IfcWall", "Wall")]
    [InlineData("AvailableResource", "AvailableResource", "Available resource")]
    [InlineData(null, "IfcHVACUnit", "HVAC unit")]
    [InlineData(null, null, "Thing")]
    public void ReadableName_IsTheLabel_ElseTheCodeMadeReadable(string? name, string? code, string expected) =>
        Gaeco.Access.Api.Services.GuidelineClassesService.ReadableName(name, code, "https://example.org/Thing").ShouldBe(expected);

}
