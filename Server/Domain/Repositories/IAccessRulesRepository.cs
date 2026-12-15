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

namespace Gaeco.Access.Domain.Repositories;

/// <summary>
/// The rules of the user groups per use case, and their expansion into <see cref="AccessRight"/> rows.
/// Every change also requests the publication of the use case and user group, saved with it; the
/// publication expands the rules before it sends what changed.
/// </summary>
public interface IAccessRulesRepository
{
    /// <summary>The rules of a use case, of one user group or of all, with whether their target is gone.</summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group, or null for all.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<AccessRuleState>> GetRulesAsync(Guid useCaseId, Guid? userGroupId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The use cases in which at least one user group has a rule: of the user groups with the given
    /// Keycloak paths (as the <c>groups</c> claim of a token carries them), or of all with null. Only
    /// use cases the use case projection holds and user groups Keycloak still has count; a rule counts
    /// also while its guideline, class or property is gone.
    /// </summary>
    /// <param name="userGroupPaths">The paths of the user groups, e.g. <c>/Planners</c>, or null for all.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ids of the use cases, ordered.</returns>
    Task<IReadOnlyList<Guid>> GetUseCasesWithRulesAsync(IReadOnlyCollection<string>? userGroupPaths, CancellationToken cancellationToken = default);

    /// <summary>The targets the guideline projection does not hold: guidelines without classes, classes, or properties of a class.</summary>
    /// <param name="targets">The targets.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<AccessRuleTarget>> GetUnheldAsync(IReadOnlyCollection<AccessRuleTarget> targets, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets and removes rules of a use case and user group, saved together; with
    /// <paramref name="removeOthers"/> every rule not named is removed as well. A pair left without rules
    /// loses its rows on the properties the projection holds.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="changes">The changes, at most one per target.</param>
    /// <param name="removeOthers">Whether the changes replace all rules of the use case and user group.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="AccessRuleLimitException">A guideline would end with more than <see cref="AccessRuleLimits.Max"/> rules.</exception>
    /// <exception cref="UseCaseDeletedException">The use case projection deleted the use case.</exception>
    Task<AccessRuleCommitResult> ApplyAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRuleChange> changes, bool removeOthers, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the rules of a use case and user group with rules derived from rights per class property,
    /// so that they expand to the same rights; with <paramref name="merge"/> the rights the rows have now
    /// count where <paramref name="rights"/> names nothing. Rights on properties the projection does not
    /// hold are skipped.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="rights">The rights, at most one per class and property.</param>
    /// <param name="merge">Whether the current rights count where none is given.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of rules saved, and of rights skipped.</returns>
    /// <exception cref="AccessRuleLimitException">A guideline would end with more than <see cref="AccessRuleLimits.Max"/> rules.</exception>
    Task<(int Rules, int Skipped)> ImportRightsAsync(
        Guid useCaseId, Guid userGroupId, IReadOnlyCollection<AccessRightChange> rights, bool merge, CancellationToken cancellationToken = default);

    /// <summary>
    /// Brings the <see cref="AccessRight"/> rows of a use case and user group to what its rules give, on
    /// every class property of the guidelines it has rules or rows on; rows of properties the projection
    /// no longer holds stay. Null, changing nothing, if it has no rule: saving or importing that leaves a
    /// pair without rules removes its rows.
    /// </summary>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<AccessRuleExpansion?> ExpandAsync(Guid useCaseId, Guid userGroupId, CancellationToken cancellationToken = default);
}
