// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;

namespace Gaeco.Access.Api.Services;

/// <summary>
/// The classification properties of the guideline projection as access rights see them: rights are
/// granted per property identifier, so each property counts once.
/// </summary>
internal static class ClassificationProperties
{
    /// <summary>The first entry per property identifier, in guideline order; entries without one are skipped.</summary>
    public static IEnumerable<ClassificationPropertyContent> DistinctProperties(IEnumerable<ClassificationPropertyContent?>? classificationProperties)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cp in classificationProperties ?? [])
        {
            var propertyId = cp?.Property?.Identifier;
            if (string.IsNullOrEmpty(propertyId) || !seen.Add(propertyId))
                continue;

            yield return cp!;
        }
    }

    /// <summary>The property set identifier, or null for a standalone property.</summary>
    public static string? PropertySetId(ClassificationPropertyContent cp) =>
        string.IsNullOrEmpty(cp.PropertySet?.Identifier) ? null : cp.PropertySet.Identifier;
}
