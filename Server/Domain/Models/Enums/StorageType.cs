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
/// The storage type of a property, matching <c>Guideline.Model.Enums.StorageType</c>. The guideline
/// events carry the member name; the API returns it as a string.
/// </summary>
public enum StorageType
{
    Boolean = 0,
    Character = 1,
    Integer = 2,
    Real = 3,
    String = 4,
    Time = 5,
    Date = 6
}
