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
using System.ComponentModel.DataAnnotations.Schema;

namespace Gaeco.Access.Domain.Models;

/// <summary>
/// Represents a user group definition.
/// </summary>
[Table("usergroup")]
public class UserGroup
{
    /// <summary>
    /// Gets or sets the unique identifier for the user group.
    /// </summary>
    [Key]
    [Column("id")]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name of the user group.
    /// </summary>
    [Required]
    [MaxLength(150)]
    [Column("name")]
    public string Name { get; set; }

    /// <summary>
    /// Gets or sets the full path of the group in Keycloak, e.g. <c>/Planners</c>, as the <c>groups</c>
    /// claim of a token carries it.
    /// </summary>
    [Required]
    [MaxLength(300)]
    [Column("path")]
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets since when Keycloak no longer has the group, or null while it has it. A missing group
    /// is kept, so that its access rights are kept as orphaned and become active again if the group
    /// returns with the same id; it is neither listed nor published.
    /// </summary>
    [Column("missing_since")]
    public DateTimeOffset? MissingSince { get; set; }
}