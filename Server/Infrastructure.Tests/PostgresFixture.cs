// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Gaeco.Access.Infrastructure.Tests;

/// <summary>
/// Reusable PostgreSQL Testcontainers fixture for integration tests.
/// Starts a single PostgreSQL container per test class, runs migrations, and provides context creation.
/// </summary>
public class PostgresFixture : IAsyncLifetime
{
    // Memory is capped: other test runs share the host.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18")
        .WithCreateParameterModifier(p => (p.HostConfig ??= new()).Memory = 512L * 1024 * 1024)
        .Build();

    /// <summary>The tables of the service's own data and of its publication state, e.g. to back them up.</summary>
    public static readonly string[] ProducerTables =
        ["accessright", "access_rule", "use_case_cleanup", "usergroup", "classification_rights_publication", "rights_publication_request", "user_group_publication", "topic_position"];

    public string ConnectionString { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        ConnectionString = _container.GetConnectionString();

        await using var ctx = CreateContext();
        await ctx.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>A fresh DbContext on the container, e.g. to read what a test left behind.</summary>
    public AccessRightDbContext CreateContext()
    {
        return new AccessRightDbContext(new DbContextOptionsBuilder<AccessRightDbContext>()
            .UseNpgsql(ConnectionString)
            .Options);
    }

    /// <summary>
    /// Empties the projections, access rights, user groups and publication state, then builds the services the API runs the
    /// projections with (<see cref="GuidelineProjectionRightsHandler"/>, <see cref="UseCaseProjectionRightsHandler"/>, real
    /// repositories, <see cref="ClassificationsService"/>). The Kafka consumers are never started; tests apply events
    /// through <see cref="IGuidelineProjector"/> and <see cref="IUseCaseProjector"/>, and the projections report the
    /// progress of a <see cref="ProjectionProgressStub"/>, caught up unless a test changes it.
    /// </summary>
    /// <param name="configure">Adds or replaces services, e.g. a further projection handler.</param>
    public async Task<ServiceProvider> CreateServicesAsync(Action<IServiceCollection>? configure = null)
    {
        await using (var context = CreateContext())
        {
            // Every table of the model, the projections' included.
            var tables = context.Model.GetEntityTypes().Select(e => e.GetTableName()).OfType<string>().Distinct();
            var truncate = "TRUNCATE " + string.Join(", ", tables.Select(t => $"\"{t}\""));
            await context.Database.ExecuteSqlRawAsync(truncate);
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AccessRightDbContext>(o => o.UseNpgsql(ConnectionString));
        services.AddScoped<IAccessRightsRepository, AccessRightsRepository>();
        services.AddScoped<IAccessRulesRepository, AccessRulesRepository>();
        services.AddScoped<IUseCaseCleanupRepository, UseCaseCleanupRepository>();
        services.AddSingleton<UseCaseCleanupSignal>();
        services.AddSingleton<AccessRightsPublicationSignal>();
        services.AddScoped<IClassificationsService, ClassificationsService>();
        services.AddGuidelineProjection<AccessRightDbContext>(o =>
        {
            o.ConsumerGroup = "accessrights-service-group";
            o.BootstrapServers = "unused:9092";
        });
        services.AddGuidelineProjector<AccessRightDbContext>();
        services.AddGuidelineProjectionHandler<GuidelineProjectionRightsHandler>();
        services.AddUseCaseProjection<AccessRightDbContext>(o =>
        {
            o.ConsumerGroup = "access-service-usecase-group";
            o.BootstrapServers = "unused:9092";
        });
        services.AddUseCaseProjector<AccessRightDbContext>();
        services.AddUseCaseProjectionHandler<UseCaseProjectionRightsHandler>();
        ProjectionProgressStub.Register(services);
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
