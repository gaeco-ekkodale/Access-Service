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
using Gaeco.Access.Domain.Models;
using FastEndpoints;

namespace Gaeco.Access.Api.Endpoints.Classifications;

/// <summary>
/// An endpoint to retrieve all classifications.
/// </summary>
public sealed class GetClassificationsEndpoint : EndpointWithoutRequest<ClassificationsListSet>
{
    private readonly IClassificationsService _classificationsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetClassificationsEndpoint"/> class.
    /// </summary>
    public GetClassificationsEndpoint(IClassificationsService classificationsService)
    {
        _classificationsService = classificationsService;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(ClassificationsRoutes.Base);
        Description(b => b
            .WithTags(ClassificationsRoutes.Tag)
            .WithName("GetClassifications")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve all classifications.";
            s.Description = "An Endpoint to retrieve all classifications.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        var response = await _classificationsService.GetClassificationsAsync(ct);
        await Send.OkAsync(response ?? new ClassificationsListSet(), ct);
    }
}
