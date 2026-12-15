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
using System.ComponentModel.DataAnnotations;

namespace Gaeco.Access.Api.DTOs;

/// <summary>
/// One access right in an <see cref="AccessRightsExportDTO"/>.
/// </summary>
public class ExportedAccessRightDTO
{
    /// <summary>
    /// Gets or sets the identifier of the classification.
    /// </summary>
    [Required]
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the identifier of the property.
    /// </summary>
    [Required]
    public string PropertyId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the property, for whoever reads the file. The import takes the
    /// name from the guideline.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the right on the property.
    /// </summary>
    [Required]
    public PropertyRight Right { get; set; }
}
