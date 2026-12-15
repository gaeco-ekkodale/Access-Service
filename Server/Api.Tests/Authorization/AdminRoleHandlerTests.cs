// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Security.Claims;
using Gaeco.Access.Api.Authorization;
using Gaeco.Access.Api.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Authorization;

public sealed class AdminRoleHandlerTests
{
    private readonly AdminRoleHandler _handler;

    public AdminRoleHandlerTests()
    {
        var keycloak = Substitute.For<IOptionsMonitor<KeycloakOptions>>();
        keycloak.CurrentValue.Returns(new KeycloakOptions { ClientId = "core-access" });
        _handler = new AdminRoleHandler(keycloak, NullLogger<AdminRoleHandler>.Instance);
    }

    private async Task<bool> IsAdminAsync(params string[] resourceAccess)
    {
        var claims = resourceAccess.Select(json => new Claim(AdminRoleHandler.ResourceAccessClaim, json, "JSON"));
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
        var context = new AuthorizationHandlerContext([new AdminRequirement()], user, null);
        await _handler.HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task TheAdminRoleOfTheClient_MakesAnAdmin() =>
        (await IsAdminAsync("""{"account":{"roles":["view-profile"]},"core-access":{"roles":["user","admin"]}}""")).ShouldBeTrue();

    [Theory]
    [InlineData("""{"core-access":{"roles":["user"]}}""")]
    [InlineData("""{"other-client":{"roles":["admin"]}}""")]
    [InlineData("""{"core-access":{"roles":["Admin"]}}""")]
    [InlineData("""{"core-access":{"roles":"admin"}}""")]
    [InlineData("""{"core-access":["admin"]}""")]
    [InlineData("""["admin"]""")]
    [InlineData("not json")]
    public async Task AnythingElse_MakesNoAdmin(string resourceAccess) =>
        (await IsAdminAsync(resourceAccess)).ShouldBeFalse();

    [Fact]
    public async Task WithoutTheClaim_NoAdmin() =>
        (await IsAdminAsync()).ShouldBeFalse();
}
