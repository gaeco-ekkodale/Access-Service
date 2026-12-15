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

/// <summary>Request of <see cref="SearchGuidelinesEndpoint"/>.</summary>
public sealed class SearchGuidelinesRequest
{
    /// <summary>The most hits.</summary>
    public const int MaxHits = 2000;

    /// <summary>Gets or sets the text to look for.</summary>
    [QueryParam]
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the most properties returned.</summary>
    [QueryParam]
    public int Max { get; set; } = 500;
}

/// <summary>Finds class properties of every guideline by name or code.</summary>
public sealed class SearchGuidelinesEndpoint : Endpoint<SearchGuidelinesRequest, GuidelineSearchDTO>
{
    private readonly IGuidelineClassesService _classes;

    /// <summary>Initializes a new instance of the <see cref="SearchGuidelinesEndpoint"/> class.</summary>
    public SearchGuidelinesEndpoint(IGuidelineClassesService classes)
    {
        _classes = classes;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(GuidelinesRoutes.Base + "/search");
        Description(b => b
            .WithTags(GuidelinesRoutes.Tag)
            .WithName("SearchGuidelinesAsync")
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "The class properties whose name or code contains the text, ignoring case, once per class. "
            + $"At most max (up to {SearchGuidelinesRequest.MaxHits}); truncated says there were more.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(SearchGuidelinesRequest req, CancellationToken ct) =>
        await Send.OkAsync(await _classes.SearchAsync(req.Text ?? string.Empty, Math.Clamp(req.Max, 1, SearchGuidelinesRequest.MaxHits), ct), ct);
}
