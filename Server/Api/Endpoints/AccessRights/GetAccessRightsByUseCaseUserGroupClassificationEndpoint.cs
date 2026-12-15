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

/// <summary>Route values of <see cref="GetAccessRightsByUseCaseUserGroupClassificationEndpoint"/>.</summary>
public sealed class GetAccessRightsByUseCaseUserGroupClassificationRequest
{
    /// <summary>Gets or sets the use case ID.</summary>
    public string UseCaseId { get; set; } = string.Empty;

    /// <summary>Gets or sets the user group ID.</summary>
    public string UserGroupId { get; set; } = string.Empty;

    /// <summary>Gets or sets the classification ID.</summary>
    public string ClassificationId { get; set; } = string.Empty;
}

/// <summary>
/// Gets access rights by use case ID, user group ID, and classification ID.
/// </summary>
public sealed class GetAccessRightsByUseCaseUserGroupClassificationEndpoint : Endpoint<GetAccessRightsByUseCaseUserGroupClassificationRequest, List<AccessRightDTO>>
{
    private readonly IAccessRightsRepository _accessRightsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetAccessRightsByUseCaseUserGroupClassificationEndpoint"/> class.
    /// </summary>
    public GetAccessRightsByUseCaseUserGroupClassificationEndpoint(IAccessRightsRepository accessRightsRepository)
    {
        _accessRightsRepository = accessRightsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base + "/usecase/{useCaseId}/usergroup/{userGroupId}/classification/{classificationId}");
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("GetAccessRightsByUseCaseUserGroupClassificationAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description = "Gets access rights by use case ID, user group ID, and classification ID.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetAccessRightsByUseCaseUserGroupClassificationRequest req, CancellationToken ct)
    {
        var accessRights = await _accessRightsRepository.GetAccessRightsByUseCaseUserGroupClassificationAsync(
            req.UseCaseId, req.UserGroupId, req.ClassificationId);
        var orphanReasons = await _accessRightsRepository.GetOrphanReasonsAsync(accessRights.Select(a => a.Id).ToList(), ct);
        await Send.OkAsync(accessRights.ToDtos(orphanReasons), ct);
    }
}
