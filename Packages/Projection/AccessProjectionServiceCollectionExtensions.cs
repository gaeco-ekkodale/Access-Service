// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Confluent.Kafka;
using Gaeco.Access.Projection.Internal;
using Gaeco.Access.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Gaeco.Access.Contracts;

namespace Gaeco.Access.Projection;

/// <summary>Registers the access projection.</summary>
public static class AccessProjectionServiceCollectionExtensions
{
    /// <summary>
    /// Keeps a projection of the gaeco access rights and user groups in <typeparamref name="TDbContext"/>:
    /// the reader of <see cref="AccessTopics.ClassificationRights"/> and <see cref="AccessTopics.UserGroups"/>
    /// as a hosted service, <see cref="IAccessCatalog"/> and <see cref="IAccessQueries"/> (scoped), and
    /// <see cref="IAccessProjectionProgress"/> (singleton). Tests add <see cref="IAccessProjector"/> with
    /// <see cref="AccessProjectorServiceCollectionExtensions.AddAccessProjector{TDbContext}"/>. One
    /// projection per service, and one running reader per database.
    /// </summary>
    /// <typeparam name="TDbContext">The service's DbContext on PostgreSQL; it calls <see cref="AccessProjectionModelBuilderExtensions.ApplyAccessProjection"/>.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Sets <see cref="AccessProjectionOptions.ConsumerGroup"/> and <see cref="AccessProjectionOptions.BootstrapServers"/>.</param>
    /// <returns>The service collection, for chaining.</returns>
    /// <exception cref="ArgumentException">A required option is missing.</exception>
    /// <exception cref="InvalidOperationException">The projection is registered already.</exception>
    public static IServiceCollection AddAccessProjection<TDbContext>(this IServiceCollection services, Action<AccessProjectionOptions> configure)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new AccessProjectionOptions();
        configure(options);
        if (string.IsNullOrWhiteSpace(options.ConsumerGroup))
            throw new ArgumentException($"{nameof(AccessProjectionOptions.ConsumerGroup)} is required, e.g. \"app-my-service.access\".", nameof(configure));
        if (string.IsNullOrWhiteSpace(options.BootstrapServers))
            throw new ArgumentException($"{nameof(AccessProjectionOptions.BootstrapServers)} is required: pass the Kafka address from the service's own Kafka settings.", nameof(configure));
        if (services.Any(d => d.ServiceType == typeof(IOptions<AccessProjectionOptions>)))
            throw new InvalidOperationException($"{nameof(AddAccessProjection)} was already called; a service keeps one access projection.");

        services.AddSingleton(Options.Create(options));
        services.AddScoped<AccessProjector<TDbContext>>();
        services.AddScoped<IAccessCatalog, AccessCatalog<TDbContext>>();
        services.AddScoped<IAccessQueries, AccessQueries<TDbContext>>();
        services.AddSingleton<AccessProjectionProgressTracker>();
        services.AddSingleton<IAccessProjectionProgress>(provider => provider.GetRequiredService<AccessProjectionProgressTracker>());
        services.AddHostedService<AccessProjectionConsumer<TDbContext>>();
        return services;
    }

    /// <summary>
    /// Adds a scoped <see cref="IAccessProjectionHandler"/>, called with what each batch changed inside
    /// its transaction. Handlers run in registration order.
    /// </summary>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection, for chaining.</returns>
    public static IServiceCollection AddAccessProjectionHandler<THandler>(this IServiceCollection services)
        where THandler : class, IAccessProjectionHandler
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccessProjectionHandler, THandler>());
        return services;
    }
}

/// <summary>The settings of the access projection.</summary>
public sealed class AccessProjectionOptions
{
    /// <summary>
    /// The Kafka consumer group and client id, e.g. <c>"app-my-service.access"</c>. The reader commits
    /// its positions there for monitoring only; the checkpoint stores it as information.
    /// </summary>
    public string? ConsumerGroup { get; set; }

    /// <summary>The Kafka bootstrap servers, from the service's own Kafka settings.</summary>
    public string? BootstrapServers { get; set; }

    /// <summary>
    /// Optional: adds the service's settings to the reader's consumer, e.g. the login. The settings of
    /// the reading rules (bootstrap servers, group and client id, isolation level, offset reset, offset
    /// store, auto commit, partition EOF, fetch wait and backoff) are applied after it, so it cannot
    /// change them.
    /// </summary>
    public Action<ClientConfig>? ConfigureKafka { get; set; }
}
