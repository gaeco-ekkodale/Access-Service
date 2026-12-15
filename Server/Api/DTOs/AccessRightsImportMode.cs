// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Access.Api.DTOs;

/// <summary>
/// How an import treats the rules the target use case and user group already have.
/// </summary>
public enum AccessRightsImportMode
{
    /// <summary>The imported rules become all rules of the group.</summary>
    Replace = 0,

    /// <summary>
    /// The imported rules are added; where both have a target, the imported right wins. A file with rights
    /// per property is merged with the rights the group has now.
    /// </summary>
    Merge = 1
}
