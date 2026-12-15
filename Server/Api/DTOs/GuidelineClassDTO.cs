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

/// <summary>A class of a guideline, as compact as the tree needs it.</summary>
public class GuidelineClassDTO
{
    /// <summary>Gets or sets the identifier.</summary>
    [Required]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the readable name: the guideline's label, else derived from the code.</summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the code, e.g. the IFC class name.</summary>
    public string? Code { get; set; }

    /// <summary>Gets or sets the identifier of the parent class in the same guideline.</summary>
    public string? Parent { get; set; }
}

/// <summary>A property of a class, with the property set it is listed in.</summary>
public class ClassPropertyDTO
{
    /// <summary>Gets or sets the property identifier.</summary>
    [Required]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the name.</summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the code.</summary>
    public string? Code { get; set; }

    /// <summary>Gets or sets the property set identifier, if any.</summary>
    public string? PropertySetId { get; set; }

    /// <summary>Gets or sets the property set name, if any.</summary>
    public string? PropertySetName { get; set; }
}

/// <summary>A property of a class found by its name or code.</summary>
public class PropertySearchHitDTO
{
    /// <summary>Gets or sets the guideline.</summary>
    [Required]
    public string GuidelineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the class.</summary>
    [Required]
    public string ClassificationId { get; set; } = string.Empty;

    /// <summary>Gets or sets the property.</summary>
    [Required]
    public string PropertyId { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the property.</summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the property set it is listed in, if any.</summary>
    public string? PropertySetName { get; set; }
}

/// <summary>What a search over the class properties of all guidelines found.</summary>
public class GuidelineSearchDTO
{
    /// <summary>Gets or sets the properties found, per class.</summary>
    [Required]
    public List<PropertySearchHitDTO> Properties { get; set; } = [];

    /// <summary>Gets or sets whether there were more hits than returned.</summary>
    [Required]
    public bool Truncated { get; set; }
}
