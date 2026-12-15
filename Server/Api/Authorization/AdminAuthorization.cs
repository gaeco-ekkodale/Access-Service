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
using System.Text.Json;
using Gaeco.Access.Api.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Gaeco.Access.Api.Authorization;

/// <summary>The authorization policies of the API.</summary>
public static class AuthorizationPolicies
{
    /// <summary>
    /// Admins only: the access token carries <see cref="AdminRole"/> as a client role of
    /// <see cref="KeycloakOptions.ClientId"/>, the rule the client's <c>useIsAdmin</c> applies.
    /// </summary>
    public const string Admin = "Admin";

    /// <summary>The client role that makes a user an admin, declared by the label <c>app.client.role.admin</c>.</summary>
    public const string AdminRole = "admin";

    /// <summary>Adds the <see cref="Admin"/> policy and its handler.</summary>
    public static IServiceCollection AddAdminPolicy(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationHandler, AdminRoleHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(Admin, policy => policy.RequireAuthenticatedUser().AddRequirements(new AdminRequirement()));
        return services;
    }
}

/// <summary>Requires the admin client role, see <see cref="AuthorizationPolicies.Admin"/>.</summary>
public sealed class AdminRequirement : IAuthorizationRequirement;

/// <summary>
/// Meets <see cref="AdminRequirement"/> when the <c>resource_access</c> claim, as Keycloak writes it
/// (<c>{"&lt;client id&gt;": {"roles": ["admin", ...]}}</c>), lists the admin role for the client.
/// </summary>
public sealed class AdminRoleHandler(IOptionsMonitor<KeycloakOptions> keycloak, ILogger<AdminRoleHandler> logger)
    : AuthorizationHandler<AdminRequirement>
{
    /// <summary>The claim Keycloak puts the client roles in.</summary>
    public const string ResourceAccessClaim = "resource_access";

    /// <inheritdoc />
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminRequirement requirement)
    {
        var options = keycloak.CurrentValue;
        if (context.User.FindAll(ResourceAccessClaim).Any(claim => HasRole(claim, options.ClientId, AuthorizationPolicies.AdminRole)))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }

    /// <summary>Whether the claim lists <paramref name="role"/> for <paramref name="clientId"/>.</summary>
    internal bool HasRole(Claim claim, string clientId, string role)
    {
        try
        {
            using var json = JsonDocument.Parse(claim.Value);
            return json.RootElement.ValueKind == JsonValueKind.Object
                   && json.RootElement.TryGetProperty(clientId, out var client)
                   && client.ValueKind == JsonValueKind.Object
                   && client.TryGetProperty("roles", out var roles)
                   && roles.ValueKind == JsonValueKind.Array
                   && roles.EnumerateArray().Any(r => r.ValueKind == JsonValueKind.String && r.GetString() == role);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "The {Claim} claim of the access token is no JSON object.", ResourceAccessClaim);
            return false;
        }
    }
}
