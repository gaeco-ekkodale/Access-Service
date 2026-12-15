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

/// <summary>Route values of <see cref="GetAccessRightsByUseCaseUserGroupEndpoint"/>.</summary>
public sealed class GetAccessRightsByUseCaseUserGroupRequest
{
    /// <summary>Gets or sets the use case ID.</summary>
    public string UseCaseId { get; set; } = string.Empty;

    /// <summary>Gets or sets the user group ID.</summary>
    public string UserGroupId { get; set; } = string.Empty;
}

/// <summary>
/// Gets access rights by use case ID and user group ID.
/// </summary>
public sealed class GetAccessRightsByUseCaseUserGroupEndpoint : Endpoint<GetAccessRightsByUseCaseUserGroupRequest, List<AccessRightDTO>>
{
    private readonly IAccessRightsRepository _accessRightsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetAccessRightsByUseCaseUserGroupEndpoint"/> class.
    /// </summary>
    public GetAccessRightsByUseCaseUserGroupEndpoint(IAccessRightsRepository accessRightsRepository)
    {
        _accessRightsRepository = accessRightsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base + "/usecase/{useCaseId}/usergroup/{userGroupId}");
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("GetAccessRightsByUseCaseUserGroupAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "Gets access rights by use case ID and user group ID, the orphaned ones with their orphanReason.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetAccessRightsByUseCaseUserGroupRequest req, CancellationToken ct)
    {
        var accessRights = await _accessRightsRepository.GetAccessRightsByUseCaseUserGroupAsync(req.UseCaseId, req.UserGroupId);
        var orphanReasons = await _accessRightsRepository.GetOrphanReasonsAsync(accessRights.Select(a => a.Id).ToList(), ct);
        await Send.OkAsync(accessRights.ToDtos(orphanReasons), ct);
    }
}
