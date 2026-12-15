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
/// Request of <see cref="GetClassificationDetailEndpoint"/>.
/// </summary>
public sealed class GetClassificationDetailRequest
{
    /// <summary>Gets or sets the ID or Identifier of the guideline.</summary>
    public string GuidelineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the ID or Identifier of the classification.</summary>
    public string ClassificationId { get; set; } = string.Empty;
}

/// <summary>
/// An endpoint to retrieve the properties and property sets of a specific classification within a guideline.
/// </summary>
public sealed class GetClassificationDetailEndpoint : Endpoint<GetClassificationDetailRequest, ClassificationDetailDTO>
{
    private readonly IClassificationsService _classificationsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetClassificationDetailEndpoint"/> class.
    /// </summary>
    public GetClassificationDetailEndpoint(IClassificationsService classificationsService)
    {
        _classificationsService = classificationsService;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(GuidelinesRoutes.Base + "/{guidelineId}/classifications/{classificationId}/detail");
        Description(b => b
            .WithTags(GuidelinesRoutes.Tag)
            .WithName("GetClassificationDetail")
            .Produces<string>(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve property sets and properties of a classification.";
            s.Description = "An Endpoint to retrieve all property sets (with their properties) and standalone properties of a specific classification within a guideline.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetClassificationDetailRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.GuidelineId) || string.IsNullOrEmpty(req.ClassificationId))
        {
            await Send.ResultAsync(TypedResults.BadRequest("Invalid guideline or classification ID."));
            return;
        }

        var result = await _classificationsService.GetClassificationDetailByGuidelineAsync(req.GuidelineId, req.ClassificationId, ct);
        if (result == null)
        {
            // MVC's NotFound() answered with a problem details body.
            await Send.ResultAsync(TypedResults.Problem(statusCode: StatusCodes.Status404NotFound));
            return;
        }

        await Send.OkAsync(result, ct);
    }
}
