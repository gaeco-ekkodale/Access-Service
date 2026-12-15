// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Microsoft.Extensions.Configuration;

namespace Gaeco.Access.Infrastructure;

/// <summary>
/// The service's Keycloak client (<c>core-access</c>), which the AppOrchestrator sets per container in the
/// environment variables <see cref="IdKey"/> and <see cref="SecretKey"/>. The service logs in to Kafka and to
/// the Keycloak admin API with it, and reads the admin role from <c>resource_access.&lt;client id&gt;</c>.
/// </summary>
public static class AppClient
{
    /// <summary>The configuration key (and environment variable) of the client id.</summary>
    public const string IdKey = "KEYCLOAK_CLIENT_ID";

    /// <summary>The configuration key (and environment variable) of the client secret.</summary>
    public const string SecretKey = "KEYCLOAK_CLIENT_SECRET";

    /// <summary>The client id; fails when it is not configured.</summary>
    public static string Id(IConfiguration configuration) => Required(configuration, IdKey);

    /// <summary>The client secret; fails when it is not configured.</summary>
    public static string Secret(IConfiguration configuration) => Required(configuration, SecretKey);

    private static string Required(IConfiguration configuration, string key) =>
        configuration[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException(
                $"{key} is not set. The AppOrchestrator sets {IdKey} and {SecretKey} for the service; " +
                "started from the IDE they come from appsettings.Development.json.");
}
