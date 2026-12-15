// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Access.Domain.Models.Enums;

/// <summary>
/// Why an access right is orphaned: the guideline or use case projection no longer holds what it
/// refers to. Orphaned rights are not published; they are published again once it returns, unless
/// their use case was deleted, which removes them.
/// </summary>
public enum AccessRightOrphanReason
{
    /// <summary>The use case projection does not hold the use case; removed once it counts as deleted.</summary>
    UseCaseMissing = 0,

    /// <summary>No guideline has a classification with the identifier.</summary>
    ClassificationMissing = 1,

    /// <summary>No classification with the identifier has the property.</summary>
    PropertyMissing = 2,

    /// <summary>Keycloak no longer has the user group.</summary>
    UserGroupMissing = 3
}
