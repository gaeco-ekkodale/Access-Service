// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Models.Enums;

namespace Gaeco.Access.Domain.Models;

/// <summary>An access right as listed, with why it is orphaned.</summary>
/// <param name="AccessRight">The access right.</param>
/// <param name="OrphanReason">Why it is orphaned, or null while it is active.</param>
public sealed record ListedAccessRight(AccessRight AccessRight, AccessRightOrphanReason? OrphanReason);
