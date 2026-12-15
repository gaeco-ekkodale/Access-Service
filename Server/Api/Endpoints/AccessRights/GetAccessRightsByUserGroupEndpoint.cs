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

/// <summary>Route values of <see cref="GetAccessRightsByUserGroupEndpoint"/>.</summary>
public sealed class GetAccessRightsByUserGroupRequest
{
    /// <summary>Gets or sets the user group ID.</summary>
    public string UserGroupId { get; set; } = string.Empty;
}

/// <summary>
/// Gets access rights by user group ID.
/// </summary>
public sealed class GetAccessRightsByUserGroupEndpoint : Endpoint<GetAccessRightsByUserGroupRequest, List<AccessRightDTO>>
{
    private readonly IAccessRightsRepository _accessRightsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetAccessRightsByUserGroupEndpoint"/> class.
    /// </summary>
    public GetAccessRightsByUserGroupEndpoint(IAccessRightsRepository accessRightsRepository)
    {
        _accessRightsRepository = accessRightsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base + "/usergroup/{userGroupId}");
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("GetAccessRightsByUserGroupAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "Gets access rights by user group ID.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetAccessRightsByUserGroupRequest req, CancellationToken ct)
    {
        if (!Guid.TryParse(req.UserGroupId, out var userGroupId))
        {
            await Send.OkAsync([], ct);
            return;
        }

        // Streamed from the database into the response, like GetAllAccessRightsEndpoint.
        await Send.ResultAsync(TypedResults.Ok(_accessRightsRepository.StreamAccessRightsAsync(null, userGroupId).ToDtos(ct)));
    }
}
