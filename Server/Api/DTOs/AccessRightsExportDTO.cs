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
/// The rights of one use case and user group as a file, without the use case and user group: on import
/// they are chosen anew. Version 2 holds the rules; version 1, still imported, the rights per property.
/// </summary>
public class AccessRightsExportDTO
{
    /// <summary>The value of <see cref="Format"/>.</summary>
    public const string FormatName = "gaeco.access-rights";

    /// <summary>The version of the file layout with rules.</summary>
    public const int CurrentVersion = 2;

    /// <summary>The version of the file layout with rights per property.</summary>
    public const int RightsVersion = 1;

    /// <summary>
    /// Gets or sets the marker of the file layout, always <see cref="FormatName"/>.
    /// </summary>
    [Required]
    public string Format { get; set; } = FormatName;

    /// <summary>
    /// Gets or sets the version of the file layout.
    /// </summary>
    [Required]
    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// Gets or sets when the file was exported.
    /// </summary>
    public DateTimeOffset? ExportedAt { get; set; }

    /// <summary>
    /// Gets or sets the rules, one per target (version 2).
    /// </summary>
    public List<ExportedAccessRuleDTO>? Rules { get; set; }

    /// <summary>
    /// Gets or sets the rights, one per classification and property (version 1).
    /// </summary>
    public List<ExportedAccessRightDTO>? AccessRights { get; set; }
}
