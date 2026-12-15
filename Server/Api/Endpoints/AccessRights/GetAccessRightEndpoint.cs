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
/// Request of <see cref="GetAccessRightEndpoint"/>.
/// </summary>
public sealed class GetAccessRightRequest
{
    /// <summary>Gets or sets the ID of the access right to be retrieved.</summary>
    public string Id { get; set; } = string.Empty;
}

/// <summary>
/// Gets an access right by its ID.
/// </summary>
public sealed class GetAccessRightEndpoint : Endpoint<GetAccessRightRequest, AccessRightDTO>
{
    private readonly IAccessRightsRepository _accessRightsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetAccessRightEndpoint"/> class.
    /// </summary>
    public GetAccessRightEndpoint(IAccessRightsRepository accessRightsRepository)
    {
        _accessRightsRepository = accessRightsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base + "/{id}");
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("GetAccessRightAsync")
            .Produces<string>(StatusCodes.Status404NotFound)
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "Gets an access right by its ID.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetAccessRightRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.Id))
        {
            await Send.ResultAsync(TypedResults.BadRequest("Invalid access right ID"));
            return;
        }

        var accessRight = await _accessRightsRepository.GetAccessRightAsync(req.Id);
        if (accessRight == null)
        {
            await Send.ResultAsync(TypedResults.NotFound("Access right not found"));
            return;
        }

        var orphanReasons = await _accessRightsRepository.GetOrphanReasonsAsync([accessRight.Id], ct);
        await Send.OkAsync(accessRight.ToDto(orphanReasons), ct);
    }
}
