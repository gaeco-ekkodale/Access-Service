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

public class KafkaOptionsTests
{
    /// <summary>
    /// The address comes from configuration (environment <c>Kafka__Address</c>), the login from the
    /// service's client (<c>KEYCLOAK_CLIENT_ID</c>, <c>KEYCLOAK_CLIENT_SECRET</c>).
    /// </summary>
    [Fact]
    public void Binding_TakesTheAddressAndTheClient()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Kafka:Address"] = "broker:29092",
                ["KEYCLOAK_CLIENT_ID"] = "core-access",
                ["KEYCLOAK_CLIENT_SECRET"] = "secret",
            })
            .Build();

        var options = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>()!.UseAppClient(configuration);

        Assert.Equal("broker:29092", options.Address);
        Assert.Equal(("core-access", "secret"), (options.ClientId, options.ClientSecret));
    }

    /// <summary>Address and login are required (the broker accepts only logged-in apps); topics are fixed by the contract.</summary>
    [Fact]
    public void Validator_RequiresTheAddressAndTheLogin()
    {
        var validator = new KafkaOptionsValidator();
        static KafkaOptions Valid() => new()
        {
            Address = "broker:29092", ClientId = "core-access", ClientSecret = "secret", TokenEndpoint = "http://keycloak/token",
        };

        Assert.True(validator.Validate(Valid()).IsValid);
        Assert.False(validator.Validate(new KafkaOptions { Address = "" }).IsValid);
        var withoutSecret = Valid();
        withoutSecret.ClientSecret = null;
        Assert.False(validator.Validate(withoutSecret).IsValid);
    }

    /// <summary>
    /// The broker takes the access token of the client's service account; the scope "kafka" adds the
    /// audience the broker requires.
    /// </summary>
    [Fact]
    public void ApplyLogin_LogsInWithTheClientsServiceAccount()
    {
        var options = new KafkaOptions
        {
            Address = "broker:29092", ClientId = "core-access", ClientSecret = "secret", TokenEndpoint = "http://keycloak/token",
        };
        var config = new Confluent.Kafka.ConsumerConfig();

        options.ApplyLogin(config);

        Assert.Equal(Confluent.Kafka.SecurityProtocol.SaslPlaintext, config.SecurityProtocol);
        Assert.Equal(Confluent.Kafka.SaslMechanism.OAuthBearer, config.SaslMechanism);
        Assert.Equal(Confluent.Kafka.SaslOauthbearerMethod.Oidc, config.SaslOauthbearerMethod);
        Assert.Equal(("core-access", "secret", "http://keycloak/token", "kafka"),
            (config.SaslOauthbearerClientId, config.SaslOauthbearerClientSecret, config.SaslOauthbearerTokenEndpointUrl, config.SaslOauthbearerScope));
    }

    /// <summary>The broker lets an app use only the consumer groups that start with its client id and a dot.</summary>
    [Fact]
    public void ConsumerGroup_StartsWithTheClientId()
    {
        Assert.Equal("core-access.usecase", new KafkaOptions { Address = "broker:29092", ClientId = "core-access" }.ConsumerGroup("usecase"));
    }

    /// <summary>
    /// The published topic names are this domain's contract with the consumers in other services,
    /// so they are fixed rather than configured.
    /// </summary>
    [Fact]
    public void PublishedTopicNames_AreFixed()
    {
        Assert.Equal("ekkodale.gaeco.core-access.public.classificationrights", Gaeco.Access.Contracts.AccessTopics.ClassificationRights);
        Assert.Equal("ekkodale.gaeco.core-access.public.usergroups", Gaeco.Access.Contracts.AccessTopics.UserGroups);
    }
}
