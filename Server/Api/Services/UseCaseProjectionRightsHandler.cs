// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Repositories;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Services;

/// <summary>
/// Removes the rules and access rights of a deleted use case and requests the publication of its
/// rights, in every user group, when it is deleted or created (again).
/// </summary>
/// <remarks>
/// <para>
/// A deleted use case loses its rules here and is recorded for <see cref="UseCaseCleanupHostedService"/>,
/// which removes its access rights in chunks once the projection has caught up; until then they are not
/// published, as the projection lacks the use case. The publication sends a delete for every
/// classification of it still on the topic.
/// </para>
/// <para>
/// A use case created again starts without rules and rights: what is left of the old ones is removed
/// before it becomes visible. The handler runs in the projection's scope and transaction: the removal,
/// the record, the publication requests, the projection change and the read position commit together.
/// The publication follows once the projection reports that it has caught up.
/// </para>
/// </remarks>
public sealed class UseCaseProjectionRightsHandler : IUseCaseProjectionHandler
{
    private readonly IAccessRightsRepository _accessRights;
    private readonly IUseCaseCleanupRepository _cleanup;
    private readonly ILogger<UseCaseProjectionRightsHandler> _logger;

    public UseCaseProjectionRightsHandler(
        IAccessRightsRepository accessRights,
        IUseCaseCleanupRepository cleanup,
        ILogger<UseCaseProjectionRightsHandler> logger)
    {
        _accessRights = accessRights;
        _cleanup = cleanup;
        _logger = logger;
    }

    /// <inheritdoc/>
    /// <remarks>A renamed use case changes no rights; a deleted one was deleted by a tombstone or not found by a rebuild.</remarks>
    public async Task OnBatchAppliedAsync(UseCaseChanges changes, CancellationToken cancellationToken)
    {
        foreach (var change in changes.UpsertedUseCases)
        {
            if (change.IsNew)
                await CreatedAsync(change.UseCaseId, cancellationToken);
        }

        foreach (var change in changes.DeletedUseCases)
            await DeletedAsync(change.UseCaseId, cancellationToken);
    }

    private async Task CreatedAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        if (await _cleanup.ForgetAsync(useCaseId, cancellationToken) is { } removed && removed.Rules + removed.Rights > 0)
        {
            _logger.LogInformation("Removed {Rules} rules and {Rights} access rights left of use case {UseCaseId}, created again.",
                removed.Rules, removed.Rights, useCaseId);
        }
        await RequestAsync(useCaseId, "created", cancellationToken);
    }

    private async Task DeletedAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        // Requested first, while the rules and rights still name the user groups.
        await RequestAsync(useCaseId, "deleted", cancellationToken);
        var rules = await _cleanup.MarkDeletedAsync(useCaseId, cancellationToken);
        if (rules > 0)
            _logger.LogInformation("Removed {Rules} rules of deleted use case {UseCaseId}.", rules, useCaseId);
    }

    private async Task RequestAsync(Guid useCaseId, string change, CancellationToken cancellationToken)
    {
        var requested = await _accessRights.RequestPublicationOfUseCaseAsync(useCaseId, cancellationToken);
        if (requested > 0)
        {
            _logger.LogInformation("Requested the publication of the rights of {Count} user groups in {Change} use case {UseCaseId}.",
                requested, change, useCaseId);
        }
    }
}
