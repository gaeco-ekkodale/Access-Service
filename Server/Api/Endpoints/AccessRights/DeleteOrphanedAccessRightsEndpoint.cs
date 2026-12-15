// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Authorization;
using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Api.Services;
using FastEndpoints;

namespace Gaeco.Access.Api.Endpoints.AccessRights;

/// <summary>Query of <see cref="DeleteOrphanedAccessRightsEndpoint"/>.</summary>
public sealed class DeleteOrphanedAccessRightsRequest
{
    /// <summary>Gets or sets the use case whose orphaned rights to delete; all use cases if omitted.</summary>
    [QueryParam]
    public Guid? UseCaseId { get; set; }

    /// <summary>Gets or sets the user group whose orphaned rights to delete; all user groups if omitted.</summary>
    [QueryParam]
    public Guid? UserGroupId { get; set; }
}

/// <summary>
/// Deletes orphaned access rights: those whose use case, classification or property the service no
/// longer knows. Nothing else deletes them; they are not published while orphaned.
/// </summary>
public sealed class DeleteOrphanedAccessRightsEndpoint : Endpoint<DeleteOrphanedAccessRightsRequest, OrphanedAccessRightsDeletedDTO>
{
    private readonly IAccessRightsService _accessRightsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="DeleteOrphanedAccessRightsEndpoint"/> class.
    /// </summary>
    public DeleteOrphanedAccessRightsEndpoint(IAccessRightsService accessRightsService)
    {
        _accessRightsService = accessRightsService;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Delete(AccessRightsRoutes.Base + "/orphaned");
        Policies(AuthorizationPolicies.Admin);
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("DeleteOrphanedAccessRightsAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "Deletes the orphaned access rights of a use case and user group, or of all when the query omits them.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(DeleteOrphanedAccessRightsRequest req, CancellationToken ct)
    {
        var deleted = await _accessRightsService.DeleteOrphanedAccessRightsAsync(req.UseCaseId, req.UserGroupId, ct);
        await Send.OkAsync(new OrphanedAccessRightsDeletedDTO { Deleted = deleted }, ct);
    }
}
