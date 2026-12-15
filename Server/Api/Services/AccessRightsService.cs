// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Services;

public class AccessRightsService : IAccessRightsService
{
    private readonly IAccessRightsRepository _accessRightsRepository;
    private readonly IAccessRulesRepository _rules;
    private readonly AccessRightsPublicationSignal _publication;
    private readonly IUseCaseCatalog _useCases;
    private readonly UseCaseCleanupSignal _cleanup;
    private readonly ILogger<AccessRightsService> _logger;

    public AccessRightsService(
        IAccessRightsRepository accessRightsRepository,
        IAccessRulesRepository rules,
        AccessRightsPublicationSignal publication,
        IUseCaseCatalog useCases,
        UseCaseCleanupSignal cleanup,
        ILogger<AccessRightsService> logger)
    {
        _accessRightsRepository = accessRightsRepository;
        _rules = rules;
        _publication = publication;
        _useCases = useCases;
        _cleanup = cleanup;
        _logger = logger;
    }

    public async Task<AccessRuleCommitResult> CommitRulesAsync(Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRuleChange> changes, CancellationToken cancellationToken = default)
    {
        var unheld = await _rules.GetUnheldAsync(changes.Where(c => c.Right is not null).Select(c => c.Target).ToList(), cancellationToken);
        if (unheld.Count > 0)
            throw new ArgumentException($"The guideline projection holds no {string.Join(", ", unheld.Take(5).Select(t => t.Describe()))}{(unheld.Count > 5 ? $" and {unheld.Count - 5} more" : string.Empty)}.", nameof(changes));

        var result = await _rules.ApplyAsync(useCaseId, userGroupId, changes, removeOthers: false, cancellationToken);
        if (result.Added + result.Changed + result.Removed > 0)
            await SavedAsync(useCaseId, cancellationToken);

        _logger.LogInformation(
            "Saved the rules of user group {UserGroupId} in use case {UseCaseId}: {Added} added, {Changed} changed, {Removed} removed",
            userGroupId, useCaseId, result.Added, result.Changed, result.Removed);
        return result;
    }

    public async Task<(AccessRuleCommitResult Result, int Skipped)> ImportRulesAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<(AccessRuleTarget Target, PropertyRight Right)> rules, bool merge, CancellationToken cancellationToken = default)
    {
        var unheld = (await _rules.GetUnheldAsync(rules.Select(r => r.Target).ToList(), cancellationToken)).ToHashSet();
        var held = rules.Where(r => !unheld.Contains(r.Target)).Select(r => new AccessRuleChange(r.Target, r.Right)).ToList();
        var result = await _rules.ApplyAsync(useCaseId, userGroupId, held, removeOthers: !merge, cancellationToken);
        var skipped = rules.Count - held.Count;
        await SavedAsync(useCaseId, cancellationToken);

        _logger.LogInformation(
            "Imported {Count} rules ({Mode}, {Skipped} skipped) into user group {UserGroupId} in use case {UseCaseId}: {Added} added, {Changed} changed, {Removed} removed",
            rules.Count, merge ? "Merge" : "Replace", skipped, userGroupId, useCaseId, result.Added, result.Changed, result.Removed);
        return (result, skipped);
    }

    public async Task<(int Rules, int Skipped)> ImportRightsAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRightChange> rights, bool merge, CancellationToken cancellationToken = default)
    {
        var imported = await _rules.ImportRightsAsync(useCaseId, userGroupId, rights, merge, cancellationToken);
        await SavedAsync(useCaseId, cancellationToken);

        _logger.LogInformation(
            "Imported {Count} rights ({Mode}, {Skipped} skipped) into user group {UserGroupId} in use case {UseCaseId} as {Rules} rules",
            rights.Count, merge ? "Merge" : "Replace", imported.Skipped, userGroupId, useCaseId, imported.Rules);
        return imported;
    }

    public async Task<int> DeleteOrphanedAccessRightsAsync(Guid? useCaseId, Guid? userGroupId, CancellationToken cancellationToken = default)
    {
        var deleted = await _accessRightsRepository.DeleteOrphanedAccessRightsAsync(useCaseId, userGroupId, cancellationToken);
        if (deleted > 0)
            _publication.Notify();

        _logger.LogInformation(
            "Deleted {Count} orphaned access rights of use case {UseCaseId} and user group {UserGroupId}",
            deleted,
            useCaseId?.ToString() ?? "(all)",
            userGroupId?.ToString() ?? "(all)");

        return deleted;
    }

    /// <summary>
    /// Wakes the publication up after rules or rights of the use case were committed, and the cleanup if
    /// the use case projection does not hold the use case: rules saved before its event arrived wait out
    /// the grace period from now on, those saved in a race with its deletion are removed.
    /// </summary>
    private async Task SavedAsync(Guid useCaseId, CancellationToken cancellationToken)
    {
        _publication.Notify();
        if (await _useCases.FindUseCaseAsync(useCaseId, cancellationToken) is null)
            _cleanup.Notify();
    }
}
