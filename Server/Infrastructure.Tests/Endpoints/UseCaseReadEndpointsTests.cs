// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Text.Json.Nodes;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Endpoints;

/// <summary>
/// Pins the JSON of <c>GET api/UseCases</c> as the client receives it, produced from use case events
/// by the real projection and serializer.
/// </summary>
public sealed class UseCaseReadEndpointsTests : IClassFixture<ApiWithPostgresFixture>
{
    private const string FireProtection = "6f1c0000-0000-0000-0000-000000000001";
    private const string Energy = "6f1c0000-0000-0000-0000-000000000002";
    private const string Acoustics = "6f1c0000-0000-0000-0000-000000000003";
    private const string Deleted = "6f1c0000-0000-0000-0000-000000000004";

    private readonly ApiWithPostgresFixture _fixture;

    public UseCaseReadEndpointsTests(ApiWithPostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetUseCases_ListsTheProjectedUseCasesByName()
    {
        // Arrange — renamed, deleted and without description
        await ApplyAsync(
            new UseCaseUpserted { UseCaseId = Guid.Parse(FireProtection), Name = "Fire", Description = "Fire ratings of walls and doors" },
            new UseCaseUpserted { UseCaseId = Guid.Parse(Energy), Name = "Energy" },
            new UseCaseUpserted { UseCaseId = Guid.Parse(Deleted), Name = "Deleted" },
            new UseCaseUpserted { UseCaseId = Guid.Parse(Acoustics), Name = "Acoustics", Description = "Sound insulation" },
            new UseCaseUpserted { UseCaseId = Guid.Parse(FireProtection), Name = "Fire protection", Description = "Fire ratings of walls and doors" },
            new UseCaseDeleted { UseCaseId = Guid.Parse(Deleted) });
        using var client = _fixture.CreateClient();

        // Act
        var response = await client.GetAsync("/api/UseCases", Ct);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct)).ShouldBeJson($$"""
            [
              { "id": "{{Acoustics}}", "name": "Acoustics", "description": "Sound insulation" },
              { "id": "{{Energy}}", "name": "Energy", "description": null },
              { "id": "{{FireProtection}}", "name": "Fire protection", "description": "Fire ratings of walls and doors" }
            ]
            """);
    }

    private async Task ApplyAsync(params UseCaseEvent[] useCaseEvents)
    {
        foreach (var useCaseEvent in useCaseEvents)
        {
            // One scope per event, like the package's consumer.
            using var scope = _fixture.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCaseEvent, Ct);
        }
    }
}
