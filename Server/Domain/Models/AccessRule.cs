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
using Gaeco.Access.Domain.Models.Enums;

namespace Gaeco.Access.Domain.Models;

/// <summary>What a rule targets.</summary>
public enum AccessRuleKind
{
    /// <summary>
    /// The whole guideline: every class without a nearer rule, also classes that arrive later. Optional;
    /// without any rule a class has None.
    /// </summary>
    Guideline = 0,

    /// <summary>A class and, through <c>Parent</c>, every class below it without a nearer rule.</summary>
    Class = 1,

    /// <summary>One property of one class; wins over the rules of its class.</summary>
    Property = 2
}

/// <summary>
/// The right of a user group in a use case on a guideline, a class of it or a property of a class. The
/// nearest rule wins: a property's own rule, else the rule of its class or of the nearest class above
/// it, else the rule of the guideline, else None. The rules are expanded into <see cref="AccessRight"/> rows, which the publication sends.
/// </summary>
/// <remarks>
/// <see cref="ClassificationIdentifier"/> is empty for a guideline rule and <see cref="PropertyIdentifier"/>
/// empty unless the rule targets a property, so the key needs no nullable column.
/// </remarks>
[Table("access_rule")]
public class AccessRule
{
    /// <summary>Gets the id of the use case.</summary>
    [Column("use_case_id")]
    public Guid UseCaseId { get; private set; }

    /// <summary>Gets the id of the user group.</summary>
    [Column("user_group_id")]
    public Guid UserGroupId { get; private set; }

    /// <summary>Gets the GuidelineService id of the guideline.</summary>
    [Column("guideline_id")]
    public Guid GuidelineId { get; private set; }

    /// <summary>Gets what the rule targets.</summary>
    [Column("kind")]
    public AccessRuleKind Kind { get; private set; }

    /// <summary>Gets the identifier of the class; empty for a guideline rule.</summary>
    [MaxLength(300)]
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; private set; } = string.Empty;

    /// <summary>Gets the identifier of the property; empty unless <see cref="Kind"/> is <see cref="AccessRuleKind.Property"/>.</summary>
    [MaxLength(300)]
    [Column("property_identifier")]
    public string PropertyIdentifier { get; private set; } = string.Empty;

    /// <summary>Gets the right.</summary>
    [Column("right")]
    public PropertyRight Right { get; set; }

    /// <summary>Initializes a new instance of the <see cref="AccessRule"/> class.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="target">What the rule targets.</param>
    /// <param name="right">The right.</param>
    public AccessRule(Guid useCaseId, Guid userGroupId, AccessRuleTarget target, PropertyRight right)
    {
        UseCaseId = useCaseId;
        UserGroupId = userGroupId;
        GuidelineId = target.GuidelineId;
        Kind = target.Kind;
        ClassificationIdentifier = target.ClassificationIdentifier;
        PropertyIdentifier = target.PropertyIdentifier;
        Right = right;
    }

    /// <summary>Gets what the rule targets.</summary>
    [NotMapped]
    public AccessRuleTarget Target => new(GuidelineId, ClassificationIdentifier, PropertyIdentifier);

    /// <remarks>Required by Entity Framework Core for materialization.</remarks>
    private AccessRule()
    {
    }
}

/// <summary>A guideline, a class of it, or a property of one of its classes.</summary>
/// <param name="GuidelineId">The GuidelineService id of the guideline.</param>
/// <param name="ClassificationIdentifier">The class; empty for the guideline.</param>
/// <param name="PropertyIdentifier">The property; empty unless a property is targeted.</param>
public readonly record struct AccessRuleTarget(Guid GuidelineId, string ClassificationIdentifier, string PropertyIdentifier)
{
    /// <summary>What the target is.</summary>
    public AccessRuleKind Kind =>
        PropertyIdentifier.Length > 0 ? AccessRuleKind.Property
        : ClassificationIdentifier.Length > 0 ? AccessRuleKind.Class
        : AccessRuleKind.Guideline;

    /// <summary>The guideline itself.</summary>
    public static AccessRuleTarget Of(Guid guidelineId) => new(guidelineId, string.Empty, string.Empty);

    /// <summary>A class or, with <paramref name="propertyIdentifier"/>, a property of it; null parts are empty.</summary>
    public static AccessRuleTarget Of(Guid guidelineId, string? classificationIdentifier, string? propertyIdentifier = null) =>
        new(guidelineId, classificationIdentifier ?? string.Empty, string.IsNullOrEmpty(classificationIdentifier) ? string.Empty : propertyIdentifier ?? string.Empty);

    /// <summary>The target for a message, e.g. <c>class IfcWall</c>.</summary>
    public string Describe() => Kind switch
    {
        AccessRuleKind.Guideline => $"guideline {GuidelineId}",
        AccessRuleKind.Class => $"class {ClassificationIdentifier}",
        _ => $"property {PropertyIdentifier} of {ClassificationIdentifier}",
    };
}

/// <summary>A rule to set, or with a null <paramref name="Right"/> to remove so that the target inherits again.</summary>
/// <param name="Target">What the rule targets.</param>
/// <param name="Right">The right, or null to remove the rule.</param>
public sealed record AccessRuleChange(AccessRuleTarget Target, PropertyRight? Right);

/// <summary>What saving rule changes did.</summary>
/// <param name="Added">Rules added.</param>
/// <param name="Changed">Rules whose right changed.</param>
/// <param name="Removed">Rules removed.</param>
public sealed record AccessRuleCommitResult(int Added, int Changed, int Removed);

/// <summary>A rule of a use case as read for editing, and whether its target is still in the guideline.</summary>
/// <param name="UserGroupId">The id of the user group.</param>
/// <param name="Target">What the rule targets.</param>
/// <param name="Right">The right.</param>
/// <param name="IsOrphaned">
/// True if the guideline projection no longer holds the guideline, the class or the property of the class;
/// the rule is kept and applies again once its target returns.
/// </param>
public sealed record AccessRuleState(Guid UserGroupId, AccessRuleTarget Target, PropertyRight Right, bool IsOrphaned);

/// <summary>How many rules a user group may have per use case and guideline.</summary>
public static class AccessRuleLimits
{
    /// <summary>The most class and property rules; a save that ends above it is refused.</summary>
    public const int Max = 500;
}

/// <summary>A save would leave a user group with more rules on a guideline than <see cref="AccessRuleLimits.Max"/>.</summary>
public sealed class AccessRuleLimitException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="AccessRuleLimitException"/> class.</summary>
    /// <param name="guidelineId">The guideline.</param>
    /// <param name="count">The number of rules the save would leave.</param>
    public AccessRuleLimitException(Guid guidelineId, int count)
        : base($"Guideline {guidelineId} would have {count} rules; at most {AccessRuleLimits.Max} are allowed per group. Set a rule on a class above them instead.")
    {
        GuidelineId = guidelineId;
        Count = count;
    }

    /// <summary>Gets the guideline.</summary>
    public Guid GuidelineId { get; }

    /// <summary>Gets the number of rules the save would leave.</summary>
    public int Count { get; }
}

/// <summary>What expanding the rules of a use case and user group changed in its <see cref="AccessRight"/> rows.</summary>
/// <param name="Created">Rows added.</param>
/// <param name="Updated">Rows whose right or name changed.</param>
/// <param name="Deleted">Rows removed.</param>
public sealed record AccessRuleExpansion(int Created, int Updated, int Deleted);
