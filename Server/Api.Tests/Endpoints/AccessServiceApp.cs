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
using System.Text.Encodings.Web;
using System.Text.Json;
using Gaeco.Access.Api.Authorization;
using Gaeco.Access.Api.Options;
using Gaeco.Access.Api.Services;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure;
using FastEndpoints.Testing;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute.ClearExtensions;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// Hosts the real application (routing, FastEndpoints, JSON options, middleware, authorization) in memory.
/// Everything behind the endpoints is replaced: services and repositories are NSubstitute singletons,
/// the database is in-memory, the background workers are removed and JWT bearer authentication is
/// replaced by <see cref="TestAuthHandler"/>.
/// </summary>
public sealed class AccessServiceApp : AppFixture<Program>
{
    /// <summary>Authorization header value that <see cref="TestAuthHandler"/> accepts.</summary>
    public const string AuthorizationHeader = TestAuthHandler.SchemeName;

    protected override void ConfigureApp(IWebHostBuilder a)
    {
        // appsettings.Development.json provides every setting that is validated on start.
        a.UseEnvironment("Development");
    }

    protected override void ConfigureServices(IServiceCollection s)
    {
        // No Kafka publication or Keycloak sync in endpoint tests. The projections' consumers are
        // internal to their packages, so they are matched by assembly.
        Type[] workers = [typeof(Gaeco.Access.Api.Services.Publishing.AccessRightsPublicationHostedService), typeof(UserGroupsSyncHostedService), typeof(ProgressBroadcastWorker)];
        foreach (var worker in s.Where(d => d.ServiceType == typeof(IHostedService)
                                            && (workers.Contains(d.ImplementationType)
                                                || d.ImplementationType?.Assembly == typeof(IGuidelineProjector).Assembly
                                                || d.ImplementationType?.Assembly == typeof(IUseCaseProjector).Assembly)).ToList())
        {
            s.Remove(worker);
        }

        // Never touch a real database (a local dev Postgres may listen on the configured port).
        s.RemoveAll<DbContextOptions<AccessRightDbContext>>();
        s.RemoveAll<IDbContextOptionsConfiguration<AccessRightDbContext>>();
        s.AddDbContext<AccessRightDbContext>(o => o.UseInMemoryDatabase("endpoint-tests"));

        s.RemoveAll<IAccessRightsService>();
        s.RemoveAll<IAccessRulesRepository>();
        s.RemoveAll<IAccessRightsRepository>();
        s.RemoveAll<IClassificationsService>();
        s.RemoveAll<IGuidelineClassesService>();
        s.RemoveAll<IUserGroupsRepository>();
        s.RemoveAll<IRightsPublicationRepository>();
        s.RemoveAll<IUseCaseCatalog>();
        s.AddSingleton(Substitute.For<IAccessRightsService>());
        s.AddSingleton(Substitute.For<IAccessRulesRepository>());
        s.AddSingleton(Substitute.For<IAccessRightsRepository>());
        s.AddSingleton(Substitute.For<IClassificationsService>());
        s.AddSingleton(Substitute.For<IGuidelineClassesService>());
        s.AddSingleton(Substitute.For<IUserGroupsRepository>());
        s.AddSingleton(Substitute.For<IRightsPublicationRepository>());
        s.AddSingleton(Substitute.For<IUseCaseCatalog>());

        s.AddAuthentication(o =>
            {
                o.DefaultScheme = TestAuthHandler.SchemeName;
                o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                o.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            })
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
    }

    public IAccessRightsService AccessRightsService => Services.GetRequiredService<IAccessRightsService>();

    public IAccessRulesRepository AccessRulesRepository => Services.GetRequiredService<IAccessRulesRepository>();

    public IAccessRightsRepository AccessRightsRepository => Services.GetRequiredService<IAccessRightsRepository>();

    public IClassificationsService ClassificationsService => Services.GetRequiredService<IClassificationsService>();

    public IGuidelineClassesService GuidelineClassesService => Services.GetRequiredService<IGuidelineClassesService>();

    public IUserGroupsRepository UserGroupsRepository => Services.GetRequiredService<IUserGroupsRepository>();

    public IRightsPublicationRepository RightsPublicationRepository => Services.GetRequiredService<IRightsPublicationRepository>();

    public IUseCaseCatalog UseCaseCatalog => Services.GetRequiredService<IUseCaseCatalog>();

    /// <summary>Forgets the configured returns and received calls of all substitutes.</summary>
    public void ResetSubstitutes()
    {
        AccessRightsService.ClearSubstitute();
        AccessRulesRepository.ClearSubstitute();
        AccessRightsRepository.ClearSubstitute();
        ClassificationsService.ClearSubstitute();
        GuidelineClassesService.ClearSubstitute();
        UserGroupsRepository.ClearSubstitute();
        RightsPublicationRepository.ClearSubstitute();
        UseCaseCatalog.ClearSubstitute();
    }
}

/// <summary>
/// Authenticates requests that carry <c>Authorization: Test</c>; everything else is anonymous and
/// therefore challenged with 401, like a request without a valid bearer token.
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

    /// <summary>The Keycloak groups of the test user, as the <c>groups</c> claim carries them.</summary>
    public static readonly string[] Groups = ["/Planners", "/Facility"];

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
            [
                new Claim(ClaimTypes.NameIdentifier, "test-user"),
                new Claim(AdminRoleHandler.ResourceAccessClaim, resourceAccess, "JSON"),
                .. Groups.Select(group => new Claim("groups", group)),
            ],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
