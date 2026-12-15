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
using Gaeco.Access.Api.Services;
using FastEndpoints;

namespace Gaeco.Access.Api.Endpoints.Guidelines;

/// <summary>
/// An endpoint to retrieve all available guidelines.
/// </summary>
public sealed class GetGuidelinesEndpoint : EndpointWithoutRequest<List<GuidelineDTO>>
{
    private readonly IClassificationsService _classificationsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetGuidelinesEndpoint"/> class.
    /// </summary>
    public GetGuidelinesEndpoint(IClassificationsService classificationsService)
    {
        _classificationsService = classificationsService;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(GuidelinesRoutes.Base);
        Description(b => b
            .WithTags(GuidelinesRoutes.Tag)
            .WithName("GetGuidelines")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve all guidelines.";
            s.Description = "An Endpoint to retrieve all available guidelines.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        var result = await _classificationsService.GetGuidelinesAsync(ct);
        await Send.OkAsync(result, ct);
    }
}
