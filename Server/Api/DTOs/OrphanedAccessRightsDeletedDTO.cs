// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.ComponentModel.DataAnnotations;

namespace Gaeco.Access.Api.DTOs;

/// <summary>
/// The result of deleting orphaned access rights.
/// </summary>
public class OrphanedAccessRightsDeletedDTO
{
    /// <summary>
    /// Gets or sets the number of deleted access rights.
    /// </summary>
    [Required]
    public int Deleted { get; set; }
}
