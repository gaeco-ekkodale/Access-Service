// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

namespace Gaeco.Access.Contracts;

/// <summary>The right a user group has on one property of a classification.</summary>
public sealed record PropertyRightContent
{
    /// <summary>
    /// The identifier of the property, as in the guideline topic (<c>Gaeco.Guideline.Contracts</c>,
    /// <c>PropertyContent.Identifier</c>).
    /// </summary>
    public string PropertyIdentifier { get; init; } = string.Empty;

    /// <summary>One of <see cref="AccessRights"/>.</summary>
    public string Right { get; init; } = string.Empty;
}

/// <summary>
/// Values of <see cref="PropertyRightContent.Right"/>. Rights are positive: a property without an entry
/// has no right, so there is no "none" value.
/// </summary>
public static class AccessRights
{
    /// <summary>The property may be read.</summary>
    public const string Read = "Read";

    /// <summary>The property may be read and written; includes <see cref="Read"/>.</summary>
    public const string Write = "Write";

    /// <summary>
    /// Whether <paramref name="right"/> is one of the rights of this contract version. Consumers treat
    /// an unknown right as no right: it belongs to a newer contract version.
    /// </summary>
    /// <param name="right">A value of <see cref="PropertyRightContent.Right"/>.</param>
    public static bool IsKnown(string? right) => right is Read or Write;

    /// <summary>
    /// The stronger of two rights, e.g. for a user in several groups: <see cref="Write"/> over
    /// <see cref="Read"/>; null if neither is known.
    /// </summary>
    /// <param name="first">A right, or null.</param>
    /// <param name="second">Another right, or null.</param>
    public static string? Strongest(string? first, string? second) =>
        first == Write || second == Write ? Write
        : first == Read || second == Read ? Read
        : null;
}
