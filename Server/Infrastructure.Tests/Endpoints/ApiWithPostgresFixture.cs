// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Gaeco.Access.Api.Authorization;
using Gaeco.Access.Api.Options;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Testcontainers.PostgreSql;

namespace Gaeco.Access.Infrastructure.Tests.Endpoints;

/// <summary>
/// Hosts the real application on a PostgreSQL container, so endpoint tests pin the JSON the API
/// produces from the guideline and use case projections end to end.
/// </summary>
/// <remarks>
/// Only what reaches outside the test is replaced: background workers are removed, the user group
/// repository is a substitute (startup would call Keycloak) and authentication uses
/// <see cref="TestAuthHandler"/>. The app migrates the database on startup.
/// </remarks>
public sealed class ApiWithPostgresFixture : IAsyncLifetime
{
    // Memory is capped: other test runs share the host.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18")
        .WithCreateParameterModifier(p => (p.HostConfig ??= new()).Memory = 512L * 1024 * 1024)
        .Build();

    private WebApplicationFactory<Program>? _factory;

    /// <summary>The services of the running app, e.g. to seed the projection in a scope.</summary>
    public IServiceProvider Services => Factory.Services;

    private WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("The fixture is not initialized.");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        var connectionString = _container.GetConnectionString();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // appsettings.Development.json provides every setting that is validated on start.
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                // Removes the app's workers and the projections' consumers (Kafka, Keycloak); the web
                // host's own hosted service lives in another assembly and stays.
                var workerAssemblies = new[] { typeof(Program).Assembly, typeof(IGuidelineProjector).Assembly, typeof(IUseCaseProjector).Assembly };
                foreach (var worker in services
                             .Where(d => d.ServiceType == typeof(IHostedService)
                                         && d.ImplementationType is { } type
                                         && workerAssemblies.Contains(type.Assembly))
                             .ToList())
                {
                    services.Remove(worker);
                }

                // Never the configured database: a local dev Postgres may listen on that port.
                services.RemoveAll<DbContextOptions<AccessRightDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AccessRightDbContext>>();
                services.AddDbContext<AccessRightDbContext>(o => o.UseNpgsql(connectionString));

                // The tests apply guideline and use case events themselves.
                services.AddGuidelineProjector<AccessRightDbContext>();
                services.AddUseCaseProjector<AccessRightDbContext>();

                services.RemoveAll<IUserGroupsRepository>();
                services.AddSingleton(Substitute.For<IUserGroupsRepository>());

                services.AddAuthentication(o =>
                    {
                        o.DefaultScheme = TestAuthHandler.SchemeName;
                        o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                        o.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            });
        });

        // Starts the host, which applies the migrations.
        _factory.CreateClient().Dispose();
    }

    /// <summary>An authenticated client that accepts JSON, like the generated frontend client.</summary>
    public HttpClient CreateClient()
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}

/// <summary>
/// Authenticates requests that carry <c>Authorization: Test</c>; everything else is anonymous.
/// </summary>
/// <summary>
/// Authenticates the Authorization header <see cref="SchemeName"/> as an admin and
/// <see cref="NonAdminHeader"/> as a user without the admin role, with the <c>resource_access</c>
/// claim Keycloak writes for the configured client; any other request stays anonymous.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<KeycloakOptions> keycloak) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    /// <summary>The Authorization header of a user without the admin role.</summary>
    public const string NonAdminHeader = SchemeName + " " + NonAdminParameter;

    /// <summary>The parameter of <see cref="NonAdminHeader"/>.</summary>
    public const string NonAdminParameter = "user";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (header != SchemeName && header != NonAdminHeader)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        string[] roles = header == SchemeName ? [AuthorizationPolicies.AdminRole, "user"] : ["user"];
        var resourceAccess = JsonSerializer.Serialize(new Dictionary<string, object> { [keycloak.Value.ClientId] = new { roles } });
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "test-user"), new Claim(AdminRoleHandler.ResourceAccessClaim, resourceAccess, "JSON")],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
