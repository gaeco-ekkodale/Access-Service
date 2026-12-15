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
using Gaeco.Access.Api.Mapping;
using Gaeco.Access.Domain.Repositories;
using FastEndpoints;

namespace Gaeco.Access.Api.Endpoints.AccessRights;

/// <summary>Route values of <see cref="GetAccessRightsByUseCaseEndpoint"/>.</summary>
public sealed class GetAccessRightsByUseCaseRequest
{
    /// <summary>Gets or sets the use case ID.</summary>
    public string UseCaseId { get; set; } = string.Empty;
}

/// <summary>
/// Gets access rights by use case ID.
/// </summary>
public sealed class GetAccessRightsByUseCaseEndpoint : Endpoint<GetAccessRightsByUseCaseRequest, List<AccessRightDTO>>
{
    private readonly IAccessRightsRepository _accessRightsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetAccessRightsByUseCaseEndpoint"/> class.
    /// </summary>
    public GetAccessRightsByUseCaseEndpoint(IAccessRightsRepository accessRightsRepository)
    {
        _accessRightsRepository = accessRightsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base + "/usecase/{useCaseId}");
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("GetAccessRightsByUseCaseAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "Gets access rights by use case ID.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetAccessRightsByUseCaseRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(req.UseCaseId, out var useCaseId))
        {
            await Send.OkAsync([], ct);
            return;
        }

        // Streamed from the database into the response, like GetAllAccessRightsEndpoint.
        await Send.ResultAsync(TypedResults.Ok(_accessRightsRepository.StreamAccessRightsAsync(useCaseId, null).ToDtos(ct)));
    }
}
