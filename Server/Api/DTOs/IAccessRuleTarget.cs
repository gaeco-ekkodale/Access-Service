// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Models;

namespace Gaeco.Access.Api.DTOs;

/// <summary>What a rule sent to the API targets: a guideline, a class of it or a property of a class.</summary>
public interface IAccessRuleTarget
{
    /// <summary>Gets the GuidelineService id of the guideline, a GUID.</summary>
    string GuidelineId { get; }

    /// <summary>Gets the class; none for the whole guideline.</summary>
    string? ClassificationId { get; }

    /// <summary>Gets the property of the class; none for the class itself.</summary>
    string? PropertyId { get; }
}

/// <summary>Conversions of <see cref="IAccessRuleTarget"/>.</summary>
public static class AccessRuleTargetExtensions
{
    /// <summary>Whether the guideline id is a GUID, as <see cref="ToTarget"/> needs it.</summary>
    public static bool HasGuidelineGuid(this IAccessRuleTarget rule) => Guid.TryParse(rule.GuidelineId, out _);

    /// <summary>The target as the domain keys it; the guideline id must be a GUID.</summary>
    public static AccessRuleTarget ToTarget(this IAccessRuleTarget rule) =>
        AccessRuleTarget.Of(Guid.Parse(rule.GuidelineId), rule.ClassificationId, rule.PropertyId);
}
