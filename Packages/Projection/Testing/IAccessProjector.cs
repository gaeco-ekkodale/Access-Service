// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;

namespace Gaeco.Access.Projection.Testing;

/// <summary>
/// Applies access events without Kafka, to seed the projection in a service's own tests. For tests
/// only; not while the reader runs. Scoped.
/// </summary>
public interface IAccessProjector
{
    /// <summary>
    /// Applies one event as the reader would apply a message, handlers included, in one transaction
    /// (the DbContext's current one, if it has one). The read position stays as it is.
    /// </summary>
    /// <param name="accessEvent">
    /// A <see cref="ClassificationRightsUpserted"/> or <see cref="UserGroupUpserted"/>, or a
    /// <see cref="ClassificationRightsDeleted"/> or <see cref="UserGroupDeleted"/> for a tombstone.
    /// </param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <exception cref="FormatException">The reader would skip the event, e.g. one without a use case id or a user group without a path.</exception>
    Task ApplyAsync(AccessEvent accessEvent, CancellationToken cancellationToken = default);
}
