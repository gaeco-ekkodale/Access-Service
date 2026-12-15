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

/// <summary>
/// Gets all access rights.
/// </summary>
public sealed class GetAllAccessRightsEndpoint : EndpointWithoutRequest<List<AccessRightDTO>>
{
    private readonly IAccessRightsRepository _accessRightsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetAllAccessRightsEndpoint"/> class.
    /// </summary>
    public GetAllAccessRightsEndpoint(IAccessRightsRepository accessRightsRepository)
    {
        _accessRightsRepository = accessRightsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base);
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("GetAllAccessRightsAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "Gets all access rights.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        // Streamed from the database into the response: all rights can exceed the memory of the service.
        await Send.ResultAsync(TypedResults.Ok(_accessRightsRepository.StreamAccessRightsAsync(null, null).ToDtos(ct)));
    }
}
