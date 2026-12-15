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
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>A use case and user group whose rights are published together.</summary>
public sealed class RightsPair
{
    /// <summary>Gets the id of the use case.</summary>
    public Guid UseCaseId { get; init; }

    /// <summary>Gets the id of the user group.</summary>
    public Guid UserGroupId { get; init; }
}

/// <summary>Writes <see cref="RightsPublicationRequest"/>s.</summary>
public static class RightsPublicationRequests
{
    /// <summary>
    /// Requests the publication of every use case and user group in <paramref name="pairs"/>, each once,
    /// saved at once; opens no transaction of its own, so it joins the caller's.
    /// </summary>
    /// <param name="context">The database context.</param>
    /// <param name="pairs">The pairs, read in one query.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of pairs requested.</returns>
    public static async Task<int> RequestPublicationOfAsync(this AccessRightDbContext context, IQueryable<RightsPair> pairs, CancellationToken cancellationToken = default)
    {
        var distinct = await pairs.Distinct().ToListAsync(cancellationToken);
        if (distinct.Count == 0)
            return 0;

        context.RightsPublicationRequests.AddRange(distinct.Select(p => new RightsPublicationRequest(p.UseCaseId, p.UserGroupId)));
        await context.SaveChangesAsync(cancellationToken);
        return distinct.Count;
    }
}
