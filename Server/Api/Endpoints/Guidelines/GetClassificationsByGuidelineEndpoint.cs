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

namespace Gaeco.Access.Api.Endpoints.Guidelines;

/// <summary>
/// Request of <see cref="GetClassificationsByGuidelineEndpoint"/>.
/// </summary>
public sealed class GetClassificationsByGuidelineRequest
{
    /// <summary>Gets or sets the ID or Identifier of the guideline.</summary>
    public string GuidelineId { get; set; } = string.Empty;
}

/// <summary>
/// An endpoint to retrieve all classifications of a specific guideline.
/// </summary>
public sealed class GetClassificationsByGuidelineEndpoint : Endpoint<GetClassificationsByGuidelineRequest, ClassificationsListSet>
{
    private readonly IClassificationsService _classificationsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetClassificationsByGuidelineEndpoint"/> class.
    /// </summary>
    public GetClassificationsByGuidelineEndpoint(IClassificationsService classificationsService)
    {
        _classificationsService = classificationsService;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(GuidelinesRoutes.Base + "/{guidelineId}/classifications");
        Description(b => b
            .WithTags(GuidelinesRoutes.Tag)
            .WithName("GetClassificationsByGuideline")
            .Produces<string>(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve classifications of a specific guideline.";
            s.Description = "An Endpoint to retrieve all classifications belonging to a specific guideline.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetClassificationsByGuidelineRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.GuidelineId))
        {
            await Send.ResultAsync(TypedResults.BadRequest("Invalid guideline ID."));
            return;
        }

        var result = await _classificationsService.GetClassificationsByGuidelineAsync(req.GuidelineId, ct);
        if (result == null)
        {
            // MVC's NotFound() answered with a problem details body.
            await Send.ResultAsync(TypedResults.Problem(statusCode: StatusCodes.Status404NotFound));
            return;
        }

        await Send.OkAsync(result, ct);
    }
}
