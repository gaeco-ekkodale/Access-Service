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

/// <summary>
/// The right of one property of a classification, as a rights file of version 1 lists it;
/// <see cref="PropertyRight.None"/> grants nothing.
/// </summary>
/// <param name="ClassificationId">The classification identifier.</param>
/// <param name="PropertyId">The property identifier.</param>
/// <param name="Right">The right the property is to have.</param>
public sealed record AccessRightChange(string ClassificationId, string PropertyId, PropertyRight Right);
