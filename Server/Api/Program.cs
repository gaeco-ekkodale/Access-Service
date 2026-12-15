// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Authorization;
using Gaeco.Access.Api.Endpoints;
using Gaeco.Access.Api.Extensions;
using Gaeco.Access.Api.Hubs;
using Gaeco.Access.Api.Middleware;
using Gaeco.Access.Api.Options;
using Gaeco.Access.Api.Producer;
using Gaeco.Access.Api.Services;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.Access.Api.Telemetry;
using FastEndpoints;
using FastEndpoints.Swagger;
using FluentValidation;
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using NSwag;
using System.Reflection;
using System.Text.Json.Serialization;
using Throw;

var builder = WebApplication.CreateBuilder(args);
ConfigurationManager configuration = builder.Configuration;

// The service's Keycloak client: without it neither Kafka nor Keycloak accept the service.
AppClient.Id(configuration);
AppClient.Secret(configuration);

TelemetryOptions? telOpts = configuration.GetSection("OpenTelemetry").Get<TelemetryOptions>();
telOpts.ThrowIfNull("OpenTelemetry configuration is missing");
builder.AddMonitoring(telOpts, Assembly.GetExecutingAssembly());

// FluentValidation
// Register validators from assembly for configuration validation
builder.Services.AddValidatorsFromAssemblyContaining<Program>(ServiceLifetime.Singleton);

// Add Configuration
// Load and validate application configuration sections
builder.Services.AddAppConfiguration(builder.Configuration);

// Add services to the container.
builder.Services.AddHttpClient();
builder.Services.AddPostgres();
builder.Services.AddScoped<IAccessRightsRepository, AccessRightsRepository>();
builder.Services.AddScoped<IAccessRulesRepository, AccessRulesRepository>();
builder.Services.AddScoped<IUserGroupsRepository, UserGroupsRepository>();

// Enums are serialized as strings, as the MVC controllers did. Applies to IResults (TypedResults)
// and the exception middleware; the FastEndpoints serializer is configured in UseFastEndpoints.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Publishes on the compacted Gaeco.Access.Contracts topics, one Kafka transaction per publication.
builder.Services.AddSingleton<IKafkaTransactions, KafkaTransactions>();
builder.Services.AddScoped<IRightsPublicationRepository, RightsPublicationRepository>();
builder.Services.AddScoped<IUserGroupPublicationRepository, UserGroupPublicationRepository>();
builder.Services.AddScoped<UserGroupsPublisher>();
builder.Services.AddSingleton<ITopicAdmin, KafkaTopicAdmin>();
builder.Services.AddSingleton<ITopicReader, KafkaTopicReader>();
builder.Services.AddSingleton<AccessRightsPublicationSignal>();
builder.Services.AddSingleton<PublicationGate>();
builder.Services.AddSingleton<RightsPublicationProgress>();
builder.Services.AddScoped<AccessRightsPublisher>();
builder.Services.AddHostedService<AccessRightsPublicationHostedService>();

// Add the UserGroupsSyncHostedService to periodically sync user groups every 8 hours
builder.Services.AddHostedService<UserGroupsSyncHostedService>();

#region Authentication

builder.Services.AddKeycloakAuthentication();
// FastEndpoints endpoints require an authenticated user unless they allow anonymous access,
// like the former [Authorize] controllers. What the client offers to admins only requires the Admin
// policy on top.
builder.Services.AddAuthorization();
builder.Services.AddAdminPolicy();

#endregion Authentication

#region Endpoints & Swagger

builder.Services.AddFastEndpoints();
builder.Services.SwaggerDocument(options =>
{
    options.ShortSchemaNames = true;
    options.RemoveEmptyRequestSchema = true;
    // Tags are set per endpoint (AccessRights, Classifications, Guidelines, UseCases, UserGroups).
    options.AutoTagPathSegmentIndex = 0;
    options.DocumentSettings = settings =>
    {
        settings.DocumentName = "v1";
        settings.Version = "v1";
        settings.Title = "AccessService API";
        settings.Description = "An ASP.NET Core Web API for the access service";
    };
});

#endregion Endpoints & Swagger

#region CORS

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAllOrigins",
        builder => builder
            .AllowAnyOrigin()  // Allowing any origin
            .AllowAnyMethod()  // Allowing any HTTP method
            .AllowAnyHeader()); // Allowing any header
});

#endregion CORS

// The class tree of IFC is about 330 KB of JSON, mostly identifiers; compressed it is a fraction.
builder.Services.AddResponseCompression(options => options.MimeTypes = ["application/json"]);

#region Services

builder.Services.AddScoped<IAccessRightsService, AccessRightsService>();
builder.Services.AddScoped<IClassificationsService, ClassificationsService>();
builder.Services.AddScoped<IGuidelineClassesService, GuidelineClassesService>();

#endregion Services

#region Guideline projection

// Projects the GuidelineService's guideline events into the guideline* tables. The package reads no
// configuration; the broker address and the login come from KafkaOptions. The read position is kept
// in the database; the consumer group is the Kafka client id and serves monitoring only.
KafkaOptions? kafkaOpts = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>()?.UseAppClient(configuration);
builder.Services.AddGuidelineProjection<AccessRightDbContext>(o =>
{
    o.ConsumerGroup = kafkaOpts?.ConsumerGroup("guideline");
    o.BootstrapServers = kafkaOpts?.Address;
    o.ConfigureKafka = kafkaOpts is null ? null : kafkaOpts.ApplyLogin;
});
// Requests the publication of the rights a projection change affects, in the batch's transaction.
builder.Services.AddGuidelineProjectionHandler<GuidelineProjectionRightsHandler>();

#endregion Guideline projection

#region Use case projection

// Projects the UseCaseService's use case events into the usecase* tables; the consumer group as above.
builder.Services.AddUseCaseProjection<AccessRightDbContext>(o =>
{
    o.ConsumerGroup = kafkaOpts?.ConsumerGroup("usecase");
    o.BootstrapServers = kafkaOpts?.Address;
    o.ConfigureKafka = kafkaOpts is null ? null : kafkaOpts.ApplyLogin;
});
// Removes the rules of a deleted use case and requests the publication of the rights of a deleted
// or new use case, in the batch's transaction; the hosted service removes the rights in chunks.
builder.Services.AddScoped<IUseCaseCleanupRepository, UseCaseCleanupRepository>();
builder.Services.AddSingleton<UseCaseCleanupSignal>();
builder.Services.AddUseCaseProjectionHandler<UseCaseProjectionRightsHandler>();
builder.Services.AddHostedService<UseCaseCleanupHostedService>();

#endregion Use case projection

#region Consumption progress

// Tells the clients how far the projections are behind, so that they can show that data is
// still arriving after an upload, and how far the publication of the rights is.
builder.Services.AddSignalR();
builder.Services.AddSingleton<ConsumptionProgress>();
builder.Services.AddHostedService<ProgressBroadcastWorker>();

#endregion Consumption progress

// Gives the memory of large work back once the service is quiet (see the README, "Memory").
builder.Services.AddHostedService<IdleMemoryTrimmer>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();

    try
    {
        var context = services.GetRequiredService<AccessRightDbContext>();
        // A database without migrations (the in-memory one of the tests) is used as it is.
        if (context.Database.IsRelational())
            await context.Database.MigrateAsync();
        logger.LogInformation("Database Creation ensured.");
    }
    catch (Exception e)
    {
        // Not started on an old schema.
        logger.LogCritical(e, "Migrating the database failed; the service does not start.");
        throw;
    }
}

app.UseResponseCompression();

app.UseRouting();

app.UseCors("AllowAllOrigins");

app.UseMiddleware<ExceptionHandlingMiddleware>();

// Respect reverse proxy headers (Traefik) for scheme/host
var fwdOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto
};
fwdOptions.KnownIPNetworks.Clear();
fwdOptions.KnownProxies.Clear();
app.UseForwardedHeaders(fwdOptions);

app.UseAuthentication();
app.UseAuthorization();

app.UseFastEndpoints(c =>
{
    c.Serializer.Options.Converters.Add(new JsonStringEnumConverter());
    // Validation failures answer with the same problem details body as MVC's [ApiController].
    c.Errors.ResponseBuilder = ValidationMessages.BuildValidationProblem;
    c.Errors.ProducesMetadataType = typeof(HttpValidationProblemDetails);
});

// Same document and UI paths as before (Swashbuckle): /swagger/v1/swagger.json and /swagger.
app.UseSwaggerGen(
    documentConfig =>
    {
        documentConfig.Path = "/swagger/{documentName}/swagger.json";
        documentConfig.PostProcess = (document, httpReq) =>
        {
            var scheme = httpReq.Headers["X-Forwarded-Proto"].FirstOrDefault() ?? httpReq.Scheme;
            var host = httpReq.Headers["X-Forwarded-Host"].FirstOrDefault() ?? httpReq.Host.Value;
            var basePath = httpReq.Headers["X-Forwarded-Prefix"].FirstOrDefault() ?? httpReq.PathBase.Value ?? string.Empty;

            document.Servers.Clear();
            document.Servers.Add(new OpenApiServer { Url = $"{scheme}://{host}{basePath}" });
        };
    },
    uiConfig =>
    {
        uiConfig.Path = "/swagger";
        uiConfig.DocumentPath = "/swagger/{documentName}/swagger.json";
    });

app.MapHealthChecks("/health");

// Unauthenticated by design, see ProgressHub.
app.MapHub<ProgressHub>("/hubs/progress");

await app.RunAsync();

/// <summary>
/// Entry point; public so that the integration tests can host the app via WebApplicationFactory.
/// </summary>
public partial class Program;
