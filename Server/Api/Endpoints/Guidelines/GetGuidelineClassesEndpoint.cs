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

/// <summary>Request of <see cref="GetGuidelineClassesEndpoint"/>.</summary>
public sealed class GetGuidelineClassesRequest
{
    /// <summary>Gets or sets the GuidelineService id of the guideline.</summary>
    public string GuidelineId { get; set; } = string.Empty;
}

/// <summary>The class tree of a guideline in one read: every class with its readable name, code and parent.</summary>
public sealed class GetGuidelineClassesEndpoint : Endpoint<GetGuidelineClassesRequest, List<GuidelineClassDTO>>
{
    private readonly IGuidelineClassesService _classes;

    /// <summary>Initializes a new instance of the <see cref="GetGuidelineClassesEndpoint"/> class.</summary>
    public GetGuidelineClassesEndpoint(IGuidelineClassesService classes)
    {
        _classes = classes;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(GuidelinesRoutes.Base + "/{guidelineId}/classes");
        Description(b => b
            .WithTags(GuidelinesRoutes.Tag)
            .WithName("GetGuidelineClassesAsync")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "Every class of a guideline with its readable name (the guideline's label, else derived from the code), code and "
            + "parent, ordered by identifier. The rights explorer builds the tree and works out the rights from it.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetGuidelineClassesRequest req, CancellationToken ct)
    {
        var classes = Guid.TryParse(req.GuidelineId, out var guidelineId) ? await _classes.GetClassesAsync(guidelineId, ct) : null;
        if (classes is null)
        {
            await Send.ResultAsync(TypedResults.Problem(statusCode: StatusCodes.Status404NotFound));
            return;
        }

        await Send.OkAsync(classes, ct);
    }
}
