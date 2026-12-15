// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Infrastructure;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.Guideline.Projection;

namespace Gaeco.Access.Api.Services;

/// <summary>
/// Requests the publication of the access rights a guideline projection change can affect: those of
/// every use case and user group with a rule on the guideline, or with rights on a classification that
/// was created, changed or deleted. The publication expands the rules again first, so a new class
/// follows its parent and a class or property gone loses its rows' backing.
/// </summary>
/// <remarks>
/// Rules and access rights are never deleted here; a rule whose class or property is gone stays and
/// applies again once it returns. Only the rights whose classification property the projection
/// holds are published, so the publication sends a delete for rights that lost their backing and sends
/// them again once it returns (a classification or property back on the topic). Classifications are
/// matched by identifier across guidelines, so a classification still defined by another guideline keeps
/// its rights active. The handler runs in the projection's scope and transaction: the publication
/// requests, the projection change and the read position commit together. The publication follows once
/// the projection reports that it has caught up.
/// </remarks>
public sealed class GuidelineProjectionRightsHandler : IGuidelineProjectionHandler
{
    private readonly AccessRightDbContext _context;
    private readonly ILogger<GuidelineProjectionRightsHandler> _logger;

    public GuidelineProjectionRightsHandler(AccessRightDbContext context, ILogger<GuidelineProjectionRightsHandler> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// One request per guideline: new, changed, returned, deleted and referenced-only classifications
    /// (properties can have gone or come back), and the rules on a deleted guideline.
    /// </remarks>
    public async Task OnBatchAppliedAsync(GuidelineChanges changes, CancellationToken cancellationToken)
    {
        var byGuideline = new Dictionary<Guid, HashSet<string>>();
        HashSet<string> Of(Guid guidelineId) =>
            byGuideline.TryGetValue(guidelineId, out var ids) ? ids : byGuideline[guidelineId] = new HashSet<string>(StringComparer.Ordinal);

        foreach (var change in changes.UpsertedClassifications)
            Of(change.GuidelineId).Add(change.ClassificationIdentifier);
        foreach (var change in changes.DeletedClassifications)
            Of(change.GuidelineId).Add(change.ClassificationIdentifier);
        foreach (var change in changes.DeletedGuidelines)
            Of(change.GuidelineId);

        foreach (var (guidelineId, classificationIds) in byGuideline)
            await RequestAsync(classificationIds, guidelineId, cancellationToken);
    }

    private async Task RequestAsync(IReadOnlyCollection<string> classificationIds, Guid guidelineId, CancellationToken cancellationToken)
    {
        var pairs = _context.AccessRules
            .Where(r => r.GuidelineId == guidelineId)
            .Select(r => new RightsPair { UseCaseId = r.UseCaseId, UserGroupId = r.UserGroupId })
            .Union(_context.AccessRights
                .Where(ar => classificationIds.Contains(ar.GuidelineClassificationId))
                .Select(ar => new RightsPair { UseCaseId = ar.UseCaseId, UserGroupId = ar.UserGroupId }));
        var requested = await _context.RequestPublicationOfAsync(pairs, cancellationToken);
        if (requested > 0)
        {
            _logger.LogInformation("Requested the publication of {Count} use case and user group pairs with rules on guideline {GuidelineId} or rights on {ClassificationCount} changed classifications.",
                requested, guidelineId, classificationIds.Count);
        }
    }
}
