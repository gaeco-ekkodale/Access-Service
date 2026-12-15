// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Options;
using Gaeco.Access.Api.Validators;
using Microsoft.Extensions.Configuration;

namespace Gaeco.Access.Api.Tests.Options;

public class KeycloakOptionsTests
{
    private static KeycloakOptions Valid() => new()
    {
        ServerUrl = "http://keycloak:8080",
        Realm = "gaeco",
        ClientId = "core-access",
        ClientSecret = "secret",
    };

    /// <summary>The client comes from <c>KEYCLOAK_CLIENT_ID</c> and <c>KEYCLOAK_CLIENT_SECRET</c>.</summary>
    [Fact]
    public void Binding_TakesTheClient()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["KEYCLOAK_CLIENT_ID"] = "core-access",
                ["KEYCLOAK_CLIENT_SECRET"] = "secret",
                ["Keycloak:Realm"] = "gaeco",
            })
            .Build();

        var options = configuration.GetSection(KeycloakOptions.SectionName).Get<KeycloakOptions>()!.UseAppClient(configuration);

        Assert.Equal(("core-access", "secret"), (options.ClientId, options.ClientSecret));
    }

    /// <summary>Without the client id nobody would be an admin, so the start fails.</summary>
    [Fact]
    public void Validator_RequiresTheClientId()
    {
        var validator = new KeycloakOptionsValidator();

        Assert.True(validator.Validate(Valid()).IsValid);
        var withoutClient = Valid();
        withoutClient.ClientId = "";
        Assert.False(validator.Validate(withoutClient).IsValid);
    }
}
