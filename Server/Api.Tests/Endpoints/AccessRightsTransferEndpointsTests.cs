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
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.UseCase.Projection;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// Contract tests of the export and import of rights files: rules (version 2) and rights per property (version 1).
/// </summary>
public sealed class AccessRightsTransferEndpointsTests(AccessServiceApp app) : EndpointTestBase(app)
{
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");
    private static readonly Guid UseCaseId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid UserGroupId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private static string ExportUrl => $"/api/AccessRights/usecase/{UseCaseId}/usergroup/{UserGroupId}/export";

    private static string ImportUrl(string? mode = null) =>
        $"/api/AccessRights/usecase/{UseCaseId}/usergroup/{UserGroupId}/import" + (mode is null ? "" : $"?mode={mode}");

    private static string File(string entries, string format = "gaeco.access-rights", int version = 1) => $$"""
        { "format": "{{format}}", "version": {{version}}, "accessRights": [{{entries}}] }
        """;

    private static string RulesFile(string rules, int version = 2) => $$"""
        { "format": "gaeco.access-rights", "version": {{version}}, "rules": [{{rules}}] }
        """;

    private static string Entry(string classificationId, string propertyId, string right = "Read") =>
        $$"""{ "classificationId": "{{classificationId}}", "propertyId": "{{propertyId}}", "name": "ignored", "right": "{{right}}" }""";

    private static string Rule(string? classificationId, string? propertyId, string right = "Read") =>
        $$"""{ "guidelineId": "{{Ifc}}", "classificationId": {{Quoted(classificationId)}}, "propertyId": {{Quoted(propertyId)}}, "className": "ignored", "right": "{{right}}" }""";

    private static readonly (AccessRuleTarget, PropertyRight)[] Expected =
    [
        (AccessRuleTarget.Of(Ifc), PropertyRight.Read),
        (AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Write),
        (AccessRuleTarget.Of(Ifc, "IfcGone", "Gone"), PropertyRight.None),
    ];

    private static string Quoted(string? value) => value is null ? "null" : $"\"{value}\"";

    private void TargetExists()
    {
        App.UseCaseCatalog.FindUseCaseAsync(UseCaseId, Arg.Any<CancellationToken>())
            .Returns(new UseCaseInfo(UseCaseId, "Fire protection", null));
        App.UserGroupsRepository.GetAllUserGroupsAsync()
            .Returns([new UserGroup { Id = UserGroupId, Name = "Planners", Path = "/Planners" }]);
        App.AccessRightsService.ImportRightsAsync(default, default, default!, default, Ct).ReturnsForAnyArgs((0, 0));
        App.AccessRightsService.ImportRulesAsync(default, default, default!, default, Ct).ReturnsForAnyArgs((new AccessRuleCommitResult(0, 0, 0), 0));
        App.AccessRulesRepository.GetRulesAsync(default, default, Ct).ReturnsForAnyArgs([]);
    }

    [Fact]
    public async Task Export_ListsTheRulesWithoutUseCaseAndUserGroup_AndLeavesOutTheOrphanedOnes()
    {
        App.AccessRulesRepository.GetRulesAsync(UseCaseId, UserGroupId, Arg.Any<CancellationToken>()).Returns(
        [
            new AccessRuleState(UserGroupId, AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Write, false),
            new AccessRuleState(UserGroupId, AccessRuleTarget.Of(Ifc, "IfcWall", "FireRating"), PropertyRight.None, false),
            new AccessRuleState(UserGroupId, AccessRuleTarget.Of(Ifc, "IfcGone"), PropertyRight.Write, true),
        ]);

        var response = await Client.GetAsync(ExportUrl, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetProperty("format").GetString().ShouldBe("gaeco.access-rights");
        body.GetProperty("version").GetInt32().ShouldBe(2);
        body.GetProperty("rules").EnumerateArray()
            .Select(r => (r.GetProperty("classificationId").GetString(), r.GetProperty("propertyId").GetString(), r.GetProperty("right").GetString()))
            .ShouldBe([("IfcWall", null, "Write"), ("IfcWall", "FireRating", "None")]);
        var json = body.GetRawText();
        json.ShouldNotContain(UseCaseId.ToString());
        json.ShouldNotContain(UserGroupId.ToString());
    }

    [Fact]
    public async Task Export_ForAnAuthenticatedNonAdmin_IsAllowed()
    {
        App.AccessRulesRepository.GetRulesAsync(UseCaseId, UserGroupId, Arg.Any<CancellationToken>()).Returns([]);
        using var client = App.CreateClient(c =>
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName, TestAuthHandler.NonAdminParameter));

        var response = await client.GetAsync(ExportUrl, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Import_OfRules_PassesThemAndTheModeToTheService()
    {
        TargetExists();
        App.AccessRightsService.ImportRulesAsync(default, default, default!, default, Ct).ReturnsForAnyArgs((new AccessRuleCommitResult(2, 0, 0), 1));

        var response = await Client.PostAsync(
            ImportUrl("Merge"),
            Json(RulesFile($"{Rule(null, null, "Read")},{Rule("IfcWall", null, "Write")},{Rule("IfcGone", "Gone", "None")}")),
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        (body.GetProperty("importedCount").GetInt32(), body.GetProperty("skippedCount").GetInt32()).ShouldBe((2, 1));
        await App.AccessRightsService.Received(1).ImportRulesAsync(
            UseCaseId,
            UserGroupId,
            Arg.Is<IReadOnlyCollection<(AccessRuleTarget Target, PropertyRight Right)>>(r => r.SequenceEqual(Expected)),
            true,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Import_OfRightsPerProperty_IsTurnedIntoRules_ReplacingByDefault()
    {
        TargetExists();

        var response = await Client.PostAsync(ImportUrl(), Json(File($"{Entry("IfcWall", "Height", "Write")},{Entry("IfcGone", "Gone")}")), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await App.AccessRightsService.Received(1).ImportRightsAsync(
            UseCaseId,
            UserGroupId,
            Arg.Is<IReadOnlyCollection<AccessRightChange>>(r => r.Select(x => new { x.ClassificationId, x.PropertyId, x.Right })
                .SequenceEqual(new[] { new { ClassificationId = "IfcWall", PropertyId = "Height", Right = PropertyRight.Write }, new { ClassificationId = "IfcGone", PropertyId = "Gone", Right = PropertyRight.Read } })),
            false,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Import_IntoAnUnknownUseCase_ReturnsNotFound()
    {
        TargetExists();
        App.UseCaseCatalog.FindUseCaseAsync(UseCaseId, Arg.Any<CancellationToken>()).Returns((UseCaseInfo?)null);

        var response = await Client.PostAsync(ImportUrl(), Json(File(Entry("IfcWall", "Height"))), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().ImportRightsAsync(default, default, default!, default, Ct);
    }

    [Fact]
    public async Task Import_IntoAnUnknownUserGroup_ReturnsNotFound()
    {
        TargetExists();
        App.UserGroupsRepository.GetAllUserGroupsAsync().Returns([]);

        var response = await Client.PostAsync(ImportUrl(), Json(RulesFile(Rule("IfcWall", null))), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().ImportRulesAsync(default, default, default!, default, Ct);
    }

    [Theory]
    [InlineData("other.format", 1)]
    [InlineData("gaeco.access-rights", 3)]
    public async Task Import_OfAnotherFormatOrVersion_ReturnsValidationProblem(string format, int version)
    {
        TargetExists();

        var response = await Client.PostAsync(ImportUrl(), Json(File(Entry("IfcWall", "Height"), format, version)), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().ImportRightsAsync(default, default, default!, default, Ct);
    }

    [Fact]
    public async Task Import_OfVersion2WithoutRules_ReturnsValidationProblem()
    {
        TargetExists();

        var response = await Client.PostAsync(ImportUrl(), Json(File(Entry("IfcWall", "Height"), version: 2)), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Import_WithAPropertyListedTwice_ReturnsValidationProblem()
    {
        TargetExists();

        var response = await Client.PostAsync(
            ImportUrl(),
            Json(File($"{Entry("IfcWall", "Height")},{Entry("IfcWall", "Height", "Write")}")),
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(response)).GetProperty("errors").EnumerateObject().Select(e => e.Value[0].GetString());
        errors.ShouldContain("The file lists a classification and property more than once.");
    }

    [Fact]
    public async Task Import_OfAPropertyRuleWithoutItsClass_ReturnsValidationProblem()
    {
        TargetExists();

        var response = await Client.PostAsync(ImportUrl(), Json(RulesFile(Rule(null, "FireRating"))), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(response)).GetProperty("errors").EnumerateObject().Select(e => e.Value[0].GetString());
        errors.ShouldContain("A property rule needs its class.");
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().ImportRulesAsync(default, default, default!, default, Ct);
    }

    [Fact]
    public async Task Import_WithARuleTargetListedTwice_ReturnsValidationProblem()
    {
        TargetExists();

        var response = await Client.PostAsync(ImportUrl(), Json(RulesFile($"{Rule("IfcWall", null)},{Rule("IfcWall", null, "Write")}")), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(response)).GetProperty("errors").EnumerateObject().Select(e => e.Value[0].GetString());
        errors.ShouldContain("The file lists a rule target more than once.");
    }

    [Fact]
    public async Task Import_OfARuleWhoseGuidelineIdIsNoGuid_ReturnsValidationProblem()
    {
        TargetExists();
        var rule = Rule("IfcWall", null).Replace(Ifc.ToString(), "ifc", StringComparison.Ordinal);

        var response = await Client.PostAsync(ImportUrl(), Json(RulesFile($"{rule},{rule}")), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(response)).GetProperty("errors").EnumerateObject().Select(e => e.Value[0].GetString());
        errors.ShouldContain("The GuidelineId must be a GUID.");
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().ImportRulesAsync(default, default, default!, default, Ct);
    }

    [Fact]
    public async Task Import_WithoutPropertyId_ReturnsValidationProblem()
    {
        TargetExists();

        var response = await Client.PostAsync(ImportUrl(), Json(File(Entry("IfcWall", ""))), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await ReadJsonAsync(response)).GetProperty("errors").EnumerateObject().Select(e => e.Value[0].GetString());
        errors.ShouldContain("The PropertyId field is required.");
    }
}
