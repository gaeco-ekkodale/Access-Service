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

namespace Gaeco.Access.Api.Endpoints.Classifications;

/// <summary>
/// Request of <see cref="GetPropertiesByClassificationIdEndpoint"/>.
/// </summary>
public sealed class GetPropertiesByClassificationIdRequest
{
    /// <summary>Gets or sets the ID of the classification whose properties are to be retrieved.</summary>
    public string ClassificationId { get; set; } = string.Empty;
}

/// <summary>
/// An endpoint to retrieve the properties of a specific classification.
/// </summary>
public sealed class GetPropertiesByClassificationIdEndpoint : Endpoint<GetPropertiesByClassificationIdRequest, List<ClassificationPropertyDTO>>
{
    private readonly IClassificationsService _classificationsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetPropertiesByClassificationIdEndpoint"/> class.
    /// </summary>
    public GetPropertiesByClassificationIdEndpoint(IClassificationsService classificationsService)
    {
        _classificationsService = classificationsService;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(ClassificationsRoutes.Base + "/classification/{classificationId}/properties");
        Description(b => b
            .WithTags(ClassificationsRoutes.Tag)
            .WithName("GetPropertiesByClassificationID")
            .Produces<string>(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s =>
        {
            s.Summary = "Retrieve properties of certain classification.";
            s.Description = "An Endpoint to retrieve the Properties of a specific classification.";
        });
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetPropertiesByClassificationIdRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.ClassificationId))
        {
            await Send.ResultAsync(TypedResults.BadRequest("Invalid classification ID."));
            return;
        }

        var properties = await _classificationsService.GetPropertiesByClassificationIdAsync(req.ClassificationId, ct);
        await Send.OkAsync(properties, ct);
    }
}
