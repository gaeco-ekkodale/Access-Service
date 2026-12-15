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

namespace Gaeco.Access.Api.Endpoints.UserGroups;

/// <summary>
/// Retrieves the IDs of all stored user groups along with their names. Returns the locally synchronized
/// user groups, so clients do not wait on a live Keycloak roundtrip.
/// </summary>
public sealed class GetKeycloakGroupsEndpoint : EndpointWithoutRequest<List<UserGroupDTO>>
{
    private readonly IUserGroupsRepository _userGroupsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetKeycloakGroupsEndpoint"/> class.
    /// </summary>
    public GetKeycloakGroupsEndpoint(IUserGroupsRepository userGroupsRepository)
    {
        _userGroupsRepository = userGroupsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(UserGroupsRoutes.Base);
        Description(b => b
            .WithTags(UserGroupsRoutes.Tag)
            .WithName("GetKeycloakGroups")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "API call to retrieve the IDs and names of all stored User Groups. "
                                   + "This endpoint provides a list of UserGroupIds and their corresponding names, "
                                   + "which can be used for further operations.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        var groups = await _userGroupsRepository.GetAllUserGroupsAsync();
        await Send.OkAsync(groups?.ToDtos() ?? [], ct);
    }
}
