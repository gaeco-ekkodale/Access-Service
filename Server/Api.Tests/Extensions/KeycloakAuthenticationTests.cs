// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Extensions;
using Gaeco.Access.Api.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Gaeco.Access.Api.Tests.Extensions;

/// <summary>
/// The service accepts only tokens of the realm that name its own client in <c>aud</c>: the plugin tokens the
/// PluginHost exchanges carry it, a token issued for another client does not.
/// </summary>
public class KeycloakAuthenticationTests
{
    private const string Issuer = "http://keycloak.test/realms/gaeco";
    private const string Client = "core-access";
    private static readonly SymmetricSecurityKey Key = new(new byte[32]);

    private static JwtBearerOptions Scheme(Dictionary<string, string?>? settings = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KEYCLOAK_CLIENT_ID"] = Client,
                ["KEYCLOAK_CLIENT_SECRET"] = "secret",
                ["Keycloak:ServerUrl"] = "http://keycloak.test",
                ["Keycloak:Realm"] = "gaeco",
            }.Concat(settings ?? []))
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(
            configuration.GetSection(KeycloakOptions.SectionName).Get<KeycloakOptions>()!.UseAppClient(configuration)));
        services.AddKeycloakAuthentication();
        return services.BuildServiceProvider()
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
    }

    private static string Token(params string[] audiences)
    {
        var claims = new Dictionary<string, object> { ["azp"] = "core-plugin-host-server" };
        if (audiences.Length > 0)
            claims["aud"] = audiences;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>Validates as the scheme does, with the test key in place of the realm's keys.</summary>
    private static async Task<bool> IsValidAsync(string token, JwtBearerOptions? scheme = null)
    {
        var parameters = (scheme ?? Scheme()).TokenValidationParameters.Clone();
        parameters.IssuerSigningKey = Key;
        return (await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters)).IsValid;
    }

    [Fact]
    public void TheSchemeChecksIssuerAudienceAndLifetime()
    {
        var parameters = Scheme().TokenValidationParameters;

        Assert.True(parameters.ValidateIssuer && parameters.ValidateAudience && parameters.ValidateLifetime);
        Assert.Equal(Issuer, parameters.ValidIssuer);
        Assert.Equal(Client, parameters.ValidAudience);
    }

    [Fact]
    public async Task ATokenForTheOwnClient_IsAccepted() => Assert.True(await IsValidAsync(Token(Client)));

    /// <summary>A plugin token names the plugin's client, account and every app server.</summary>
    [Fact]
    public async Task APluginTokenWithTheOwnClientAmongItsAudiences_IsAccepted() =>
        Assert.True(await IsValidAsync(Token("core-homepage", "account", "core-guideline", Client)));

    [Fact]
    public async Task ATokenForAnotherClient_IsRejected() =>
        Assert.False(await IsValidAsync(Token("core-homepage", "account")));

    [Fact]
    public async Task ATokenWithoutAudience_IsRejected() => Assert.False(await IsValidAsync(Token()));

    /// <summary><c>Keycloak:Audience</c> replaces the client id as audience.</summary>
    [Fact]
    public async Task TheConfiguredAudience_ReplacesTheClient()
    {
        var scheme = Scheme(new() { ["Keycloak:Audience"] = "access-api" });

        Assert.True(await IsValidAsync(Token("access-api"), scheme));
        Assert.False(await IsValidAsync(Token(Client), scheme));
    }
}
