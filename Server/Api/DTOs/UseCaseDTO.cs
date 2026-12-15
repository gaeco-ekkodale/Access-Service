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
/// A use case as the UseCaseService publishes it.
/// </summary>
public class UseCaseDTO
{
    /// <summary>
    /// Gets or sets the UseCaseService id of the use case.
    /// </summary>
    [Required]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name of the use case.
    /// </summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the description of the use case, or null if it has none.
    /// </summary>
    public string? Description { get; set; }
}
