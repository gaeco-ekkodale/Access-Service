// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.DTOs;
using FastEndpoints;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Endpoints.UseCases;

/// <summary>
/// Retrieves the use cases from the use case projection, ordered by name.
/// </summary>
public sealed class GetUseCasesEndpoint : EndpointWithoutRequest<List<UseCaseDTO>>
{
    private readonly IUseCaseCatalog _useCaseCatalog;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetUseCasesEndpoint"/> class.
    /// </summary>
    public GetUseCasesEndpoint(IUseCaseCatalog useCaseCatalog)
    {
        _useCaseCatalog = useCaseCatalog;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(UseCasesRoutes.Base);
        Description(b => b
            .WithTags(UseCasesRoutes.Tag)
            .WithName("GetUseCases")
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve all use cases.";
            s.Description = "An Endpoint to retrieve all use cases, ordered by name.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        // The catalog orders by name, then by id.
        var useCases = await _useCaseCatalog.GetUseCasesAsync(ct);
        await Send.OkAsync(
            useCases.Select(u => new UseCaseDTO { Id = u.UseCaseId, Name = u.Name, Description = u.Description }).ToList(),
            ct);
    }
}
