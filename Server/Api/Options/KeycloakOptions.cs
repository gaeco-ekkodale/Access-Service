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

namespace Gaeco.Access.Api.Options;

/// <summary>
/// Provides a class to manage connection information for keycloak.
/// </summary>
public class KeycloakOptions
{
    public const string SectionName = "Keycloak";

    /// <summary>
    /// Keycloak server url.
    /// </summary>
    [Required]
    public string ServerUrl { get; set; }

    /// <summary>
    /// Realm used in the connection.
    /// </summary>
    [Required]
    public string Realm { get; set; }

    /// <summary>
    /// Url to the realm.
    /// </summary>
    [Required]
    public string RealmUrl => $"{ServerUrl}/realms/{Realm}";

    /// <summary>
    /// The service's client (<see cref="AppClient.IdKey"/>, see <see cref="UseAppClient"/>); its roles in the
    /// access token's <c>resource_access</c> claim decide who is an admin.
    /// </summary>
    [Required]
    public string ClientId { get; set; }

    /// <summary>
    /// The audience an access token must name in its <c>aud</c> claim (<c>Keycloak:Audience</c>): the service's own
    /// client. Empty: <see cref="ClientId"/>.
    /// </summary>
    public string? Audience
    {
        get => string.IsNullOrEmpty(_audience) ? ClientId : _audience;
        set => _audience = value;
    }

    private string? _audience;

    /// <summary>
    /// The secret of <see cref="ClientId"/> (<see cref="AppClient.SecretKey"/>), for the Keycloak admin API.
    /// </summary>
    [Required]
    public string ClientSecret { get; set; }

    /// <summary>Takes <see cref="ClientId"/> and <see cref="ClientSecret"/> from the service's client.</summary>
    public KeycloakOptions UseAppClient(IConfiguration configuration)
    {
        ClientId = configuration[AppClient.IdKey];
        ClientSecret = configuration[AppClient.SecretKey];
        return this;
    }
}