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
/// Request of <see cref="GetKeycloakGroupsByUserEndpoint"/>.
/// </summary>
public sealed class GetKeycloakGroupsByUserRequest
{
    /// <summary>Gets or sets the Keycloak user ID (not a user group ID).</summary>
    public Guid UserId { get; set; }
}

/// <summary>
/// Retrieves all user groups a specific Keycloak user belongs to.
/// </summary>
public sealed class GetKeycloakGroupsByUserEndpoint : Endpoint<GetKeycloakGroupsByUserRequest, List<UserGroupDTO>>
{
    private readonly IUserGroupsRepository _userGroupsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetKeycloakGroupsByUserEndpoint"/> class.
    /// </summary>
    public GetKeycloakGroupsByUserEndpoint(IUserGroupsRepository userGroupsRepository)
    {
        _userGroupsRepository = userGroupsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(UserGroupsRoutes.Base + "/user/{userId}");
        Description(b => b
            .WithTags(UserGroupsRoutes.Tag)
            .WithName("GetKeycloakGroupsByUser")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "API call to retrieve all User Groups associated with a specific user in Keycloak. "
                                   + "Provide a UserId (not a UserGroupId) to get information on all User Groups "
                                   + "that the specified user is part of. The UserId can be found in Keycloak.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetKeycloakGroupsByUserRequest req, CancellationToken ct)
    {
        var groups = await _userGroupsRepository.GetKeycloakGroupsByUserId(req.UserId);
        await Send.OkAsync(groups?.ToDtos() ?? [], ct);
    }
}
