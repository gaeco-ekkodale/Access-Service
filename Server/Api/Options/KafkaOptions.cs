// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;
using Gaeco.Access.Infrastructure;
using Confluent.Kafka;

namespace Gaeco.Access.Api.Options;

/// <summary>
/// Kafka configuration for the access publication and the projections. Only the broker address and the
/// token endpoint are configurable, the login is the service's client (<see cref="AppClient"/>); topics (see <c>Gaeco.Access.Contracts.AccessTopics</c>), consumer groups and
/// timeouts are fixed in code because they are never an environment decision.
/// </summary>
public class KafkaOptions
{
    /// <summary>
    /// The name of the configuration section for Kafka settings.
    /// </summary>
    public const string SectionName = "Kafka";

    /// <summary>
    /// Gets or sets the Kafka broker address.
    /// </summary>
    [Required]
    public required string Address
    {
        get; set;
    }

    /// <summary>
    /// The service's Keycloak client, which it logs in to the broker with, from <see cref="AppClient.IdKey"/>
    /// (see <see cref="UseAppClient"/>). The broker lets the service write only its own topics and use only
    /// the consumer groups starting with this id.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>The secret of <see cref="ClientId"/>, from <see cref="AppClient.SecretKey"/>.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>The Keycloak token endpoint: <c>&lt;keycloak&gt;/realms/&lt;realm&gt;/protocol/openid-connect/token</c>.</summary>
    public string? TokenEndpoint { get; set; }

    /// <summary>
    /// The service's id on the topics (<c>ce_source</c>) and the prefix of its transactional ids:
    /// <see cref="ClientId"/>, or <c>core-access</c> without one.
    /// </summary>
    public string AppId => string.IsNullOrEmpty(ClientId) ? "core-access" : ClientId;

    /// <summary>Takes <see cref="ClientId"/> and <see cref="ClientSecret"/> from the service's client.</summary>
    public KafkaOptions UseAppClient(IConfiguration configuration)
    {
        ClientId = configuration[AppClient.IdKey];
        ClientSecret = configuration[AppClient.SecretKey];
        return this;
    }

    /// <summary>A consumer group of the service: the client id, a dot and the name.</summary>
    public string ConsumerGroup(string name) => $"{ClientId}.{name}";

    /// <summary>
    /// Adds the login to the broker: an access token of the client's service account with the
    /// scope "kafka". Without a client id nothing is added (e.g. a test broker without login).
    /// </summary>
    public void ApplyLogin(ClientConfig config)
    {
        if (string.IsNullOrEmpty(ClientId))
            return;

        config.SecurityProtocol = SecurityProtocol.SaslPlaintext;
        config.SaslMechanism = SaslMechanism.OAuthBearer;
        config.SaslOauthbearerMethod = SaslOauthbearerMethod.Oidc;
        config.SaslOauthbearerTokenEndpointUrl = TokenEndpoint;
        config.SaslOauthbearerClientId = ClientId;
        config.SaslOauthbearerClientSecret = ClientSecret;
        config.SaslOauthbearerScope = "kafka";
    }
}

