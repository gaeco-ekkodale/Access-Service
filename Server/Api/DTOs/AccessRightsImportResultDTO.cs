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
/// The outcome of an access rights import.
/// </summary>
public class AccessRightsImportResultDTO
{
    /// <summary>Gets or sets the rules or rights of the file that were imported.</summary>
    [Required]
    public int ImportedCount { get; set; }

    /// <summary>Gets or sets the rules or rights of the file whose target no guideline holds.</summary>
    [Required]
    public int SkippedCount { get; set; }
}
