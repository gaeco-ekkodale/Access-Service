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

/// <summary>A rule of a user group in a use case.</summary>
public class AccessRuleDTO
{
    /// <summary>Gets or sets the user group.</summary>
    [Required]
    public Guid UserGroupId { get; set; }

    /// <summary>Gets or sets the guideline.</summary>
    [Required]
    public string GuidelineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the class, for a class or property rule.</summary>
    public string? ClassificationId { get; set; }

    /// <summary>Gets or sets the property, for a property rule.</summary>
    public string? PropertyId { get; set; }

    /// <summary>Gets or sets the right.</summary>
    [Required]
    public PropertyRight Right { get; set; }

    /// <summary>Gets or sets whether the guideline projection no longer holds the target; the rule applies again once it returns.</summary>
    [Required]
    public bool IsOrphaned { get; set; }
}

/// <summary>The rules of a use case.</summary>
public class AccessRulesDTO
{
    /// <summary>Gets or sets the rules.</summary>
    [Required]
    public List<AccessRuleDTO> Rules { get; set; } = [];
}

/// <summary>The use cases in which the caller's user groups have rules, or with <see cref="IsAdmin"/> any group has.</summary>
public class AccessRuleUseCasesDTO
{
    /// <summary>Gets or sets whether the caller administers the rights and therefore sees the use cases of all user groups.</summary>
    [Required]
    public bool IsAdmin { get; set; }

    /// <summary>Gets or sets the ids of the use cases with at least one rule, ordered.</summary>
    [Required]
    public List<Guid> UseCaseIds { get; set; } = [];
}

/// <summary>A rule to set, or with no right to remove so that its target inherits again.</summary>
public class AccessRuleChangeDTO : IAccessRuleTarget
{
    /// <summary>Gets or sets the guideline.</summary>
    [Required]
    public string GuidelineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the class; none for the whole guideline.</summary>
    public string? ClassificationId { get; set; }

    /// <summary>Gets or sets the property of the class; none for the class itself.</summary>
    public string? PropertyId { get; set; }

    /// <summary>Gets or sets the right; none removes the rule.</summary>
    public PropertyRight? Right { get; set; }
}

/// <summary>Rule changes of one user group, saved together.</summary>
public class AccessRuleChangesRequestDTO
{
    /// <summary>Gets or sets the changes, at most one per target.</summary>
    [Required]
    public List<AccessRuleChangeDTO> Changes { get; set; } = [];
}

/// <summary>What saving rule changes did.</summary>
public class AccessRuleCommitResultDTO
{
    /// <summary>Gets or sets the rules added.</summary>
    [Required]
    public int Added { get; set; }

    /// <summary>Gets or sets the rules whose right changed.</summary>
    [Required]
    public int Changed { get; set; }

    /// <summary>Gets or sets the rules removed.</summary>
    [Required]
    public int Removed { get; set; }
}
