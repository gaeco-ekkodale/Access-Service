// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;

namespace Gaeco.Access.Api.Services;

/// <summary>Changes the rules of the user groups and cleans up orphaned rights; each change wakes the publication.</summary>
public interface IAccessRightsService
{
    /// <summary>
    /// Sets and removes rules of a use case and user group; see <see cref="Domain.Repositories.IAccessRulesRepository.ApplyAsync"/>.
    /// A rule set must target a guideline, class or class property the guideline projection holds; removing works on any.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="changes">The changes, at most one per target.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="ArgumentException">A rule is set on a target the projection does not hold.</exception>
    Task<AccessRuleCommitResult> CommitRulesAsync(Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRuleChange> changes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves imported rules: with <paramref name="merge"/> over the rules there are, otherwise they replace
    /// all rules of the use case and user group. Rules on targets the projection does not hold are skipped.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="rules">The rules, at most one per target.</param>
    /// <param name="merge">Whether to keep the rules not imported.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What was saved, and how many rules were skipped.</returns>
    Task<(AccessRuleCommitResult Result, int Skipped)> ImportRulesAsync(Guid useCaseId, Guid userGroupId, IReadOnlyCollection<(AccessRuleTarget Target, PropertyRight Right)> rules, bool merge, CancellationToken cancellationToken = default);

    /// <summary>Replaces the rules with rules derived from rights per property; see <see cref="Domain.Repositories.IAccessRulesRepository.ImportRightsAsync"/>.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="rights">The rights.</param>
    /// <param name="merge">Whether the current rights count where none is given.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<(int Rules, int Skipped)> ImportRightsAsync(Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRightChange> rights, bool merge, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the orphaned access rights of one use case and user group or of all.
    /// </summary>
    /// <param name="useCaseId">The use case, or null for all.</param>
    /// <param name="userGroupId">The user group, or null for all.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of deleted access rights.</returns>
    Task<int> DeleteOrphanedAccessRightsAsync(Guid? useCaseId, Guid? userGroupId, CancellationToken cancellationToken = default);
}
