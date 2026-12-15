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
using Gaeco.Access.Api.Services;
using Gaeco.Access.Domain.Models;
using Gaeco.UseCase.Projection;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// The endpoints the client offers to admins only require the Admin policy; reading stays open to
/// every authenticated user. Admin requests are covered by the tests of each endpoint.
/// </summary>
public sealed class AdminAuthorizationTests(AccessServiceApp app) : EndpointTestBase(app)
{
    private const string Pair = "usecase/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/usergroup/cccccccc-cccc-cccc-cccc-cccccccccccc";

    public static TheoryData<string, string> AdminEndpoints => new()
    {
        { "PATCH", $"/api/AccessRules/{Pair}" },
        { "POST", $"/api/AccessRights/{Pair}/import" },
        { "DELETE", "/api/AccessRights/orphaned" },
    };

    private HttpClient NonAdminClient() => App.CreateClient(c =>
    {
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName, TestAuthHandler.NonAdminParameter);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    });

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task AdminEndpoint_ForAnAuthenticatedNonAdmin_ReturnsForbidden(string method, string url)
    {
        using var client = NonAdminClient();

        var response = await client.SendAsync(Request(new HttpMethod(method), url, "[]"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        App.AccessRightsService.ReceivedCalls().ShouldBeEmpty();
        App.AccessRulesRepository.ReceivedCalls().ShouldBeEmpty();
        App.AccessRightsRepository.ReceivedCalls().ShouldBeEmpty();
        App.UserGroupsRepository.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(AdminEndpoints))]
    public async Task AdminEndpoint_WithoutAuthentication_ReturnsUnauthorized(string method, string url)
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.SendAsync(Request(new HttpMethod(method), url, "[]"), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        App.AccessRightsService.ReceivedCalls().ShouldBeEmpty();
        App.AccessRulesRepository.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task DeleteOrphaned_ForAnAdmin_DeletesThem()
    {
        App.AccessRightsService.DeleteOrphanedAccessRightsAsync(null, null, Arg.Any<CancellationToken>()).Returns(2);

        var response = await Client.DeleteAsync("/api/AccessRights/orphaned", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await App.AccessRightsService.Received(1).DeleteOrphanedAccessRightsAsync(null, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Import_ForAnAdmin_ImportsTheFile()
    {
        App.UseCaseCatalog.FindUseCaseAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => new UseCaseInfo(call.Arg<Guid>(), "Fire protection", null));
        App.UserGroupsRepository.GetAllUserGroupsAsync()
            .Returns([new UserGroup { Id = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"), Name = "Planners", Path = "/Planners" }]);
        App.AccessRightsService
            .ImportRightsAsync(default, default, default!, default, Ct)
            .ReturnsForAnyArgs((0, 0));

        var response = await Client.PostAsync(
            $"/api/AccessRights/{Pair}/import",
            Json("""{ "format": "gaeco.access-rights", "version": 1, "accessRights": [] }"""),
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await App.AccessRightsService.ReceivedWithAnyArgs(1).ImportRightsAsync(default, default, default!, default, Ct);
    }

    [Fact]
    public async Task ReadingAccessRights_ForAnAuthenticatedNonAdmin_IsAllowed()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(null, null).Returns(AsyncEnumerable.Empty<ListedAccessRight>());
        using var client = NonAdminClient();

        var response = await client.GetAsync("/api/AccessRights", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
