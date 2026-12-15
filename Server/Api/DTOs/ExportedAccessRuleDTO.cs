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
using Gaeco.Access.Domain.Models.Enums;

namespace Gaeco.Access.Api.DTOs;

/// <summary>A rule in a rights file; the names are for whoever reads the file and are not imported.</summary>
public class ExportedAccessRuleDTO : IAccessRuleTarget
{
    /// <summary>Gets or sets the GuidelineService id of the guideline.</summary>
    [Required]
    public string GuidelineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the guideline.</summary>
    public string? GuidelineName { get; set; }

    /// <summary>Gets or sets the class, for a class or property rule.</summary>
    public string? ClassificationId { get; set; }

    /// <summary>Gets or sets the readable name of the class.</summary>
    public string? ClassName { get; set; }

    /// <summary>Gets or sets the property, for a property rule.</summary>
    public string? PropertyId { get; set; }

    /// <summary>Gets or sets the name of the property.</summary>
    public string? PropertyName { get; set; }

    /// <summary>Gets or sets the right.</summary>
    [Required]
    public PropertyRight Right { get; set; }
}
