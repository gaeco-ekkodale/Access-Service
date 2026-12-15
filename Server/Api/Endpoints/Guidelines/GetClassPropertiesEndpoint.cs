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

/// <summary>Request of <see cref="GetClassPropertiesEndpoint"/>.</summary>
public sealed class GetClassPropertiesRequest
{
    /// <summary>Gets or sets the GuidelineService id of the guideline.</summary>
    public string GuidelineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the class identifier; a query parameter, as identifiers are URIs.</summary>
    [QueryParam]
    public string ClassificationId { get; set; } = string.Empty;
}

/// <summary>The properties of one class, with the property set each is listed in.</summary>
public sealed class GetClassPropertiesEndpoint : Endpoint<GetClassPropertiesRequest, List<ClassPropertyDTO>>
{
    private readonly IGuidelineClassesService _classes;

    /// <summary>Initializes a new instance of the <see cref="GetClassPropertiesEndpoint"/> class.</summary>
    public GetClassPropertiesEndpoint(IGuidelineClassesService classes)
    {
        _classes = classes;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(GuidelinesRoutes.Base + "/{guidelineId}/classes/properties");
        Description(b => b
            .WithTags(GuidelinesRoutes.Tag)
            .WithName("GetClassPropertiesAsync")
            .Produces<string>(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "The properties of a class of a guideline in guideline order, each once, with the property set it is listed in.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetClassPropertiesRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.ClassificationId))
        {
            await Send.ResultAsync(TypedResults.BadRequest("A classificationId is required."));
            return;
        }

        var properties = Guid.TryParse(req.GuidelineId, out var guidelineId)
            ? await _classes.GetPropertiesAsync(guidelineId, req.ClassificationId, ct)
            : null;
        if (properties is null)
        {
            await Send.ResultAsync(TypedResults.Problem(statusCode: StatusCodes.Status404NotFound));
            return;
        }

        await Send.OkAsync(properties, ct);
    }
}
