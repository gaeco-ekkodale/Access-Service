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
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Contracts;

namespace Gaeco.Access.Api.Services.Publishing;

/// <summary>A <see cref="ClassificationRightsUpserted"/> serialized for sending, with the hash that tells whether it changed.</summary>
/// <param name="ClassificationIdentifier">The identifier of the classification.</param>
/// <param name="Body">The event as <see cref="AccessEventJson"/> serializes it, the message value.</param>
/// <param name="Hash">The SHA-256 of <paramref name="Body"/>, lower-case hex.</param>
public sealed record EncodedClassificationRights(string ClassificationIdentifier, byte[] Body, string Hash);

/// <summary>Turns the access rights of a use case and user group into Gaeco.Access.Contracts events.</summary>
public static class ClassificationRightsMapper
{
    /// <summary>
    /// One event per classification with at least one right, ordered by classification identifier;
    /// the properties ordered by identifier. <see cref="PropertyRight.None"/> grants nothing and is
    /// left out; a property listed twice keeps its strongest right.
    /// </summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="rights">The access rights of the use case and user group.</param>
    /// <exception cref="InvalidDataException">An event exceeds <see cref="AccessEventJson.MaxMessageBytes"/>.</exception>
    public static IReadOnlyList<EncodedClassificationRights> Map(Guid useCaseId, Guid userGroupId, IEnumerable<AccessRight> rights) =>
        Map(useCaseId, userGroupId, rights
            .Where(r => r.Right != PropertyRight.None)
            .Select(r => new GrantedRight(r.GuidelineClassificationId, r.GuidlineClassificationPropertyId, r.Right)));

    /// <summary>One event per classification of <paramref name="rights"/>, as <see cref="Map(Guid, Guid, IEnumerable{AccessRight})"/>.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="rights">The granted rights of the use case and user group.</param>
    /// <exception cref="InvalidDataException">An event exceeds <see cref="AccessEventJson.MaxMessageBytes"/>.</exception>
    public static IReadOnlyList<EncodedClassificationRights> Map(Guid useCaseId, Guid userGroupId, IEnumerable<GrantedRight> rights) =>
        rights
            .GroupBy(r => r.ClassificationIdentifier, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => Encode(useCaseId, userGroupId, g.Key, g))
            .ToList();

    /// <summary>The event of one classification; the properties ordered by identifier, a property listed twice with its strongest right.</summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="classificationIdentifier">The classification.</param>
    /// <param name="rights">Its granted rights, at least one.</param>
    /// <exception cref="InvalidDataException">The event exceeds <see cref="AccessEventJson.MaxMessageBytes"/>.</exception>
    public static EncodedClassificationRights Encode(Guid useCaseId, Guid userGroupId, string classificationIdentifier, IEnumerable<GrantedRight> rights)
    {
        var properties = rights
            .GroupBy(r => r.PropertyIdentifier, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new PropertyRightContent
            {
                PropertyIdentifier = g.Key,
                Right = g.Select(r => ToContract(r.Right)).Aggregate((string?)null, AccessRights.Strongest)!,
            })
            .ToList();

        var upserted = new ClassificationRightsUpserted
        {
            UseCaseId = useCaseId,
            UserGroupId = userGroupId,
            ClassificationIdentifier = classificationIdentifier,
            Properties = properties,
        };
        var body = AccessEventJson.SerializeToUtf8Bytes(upserted);
        if (body.Length > AccessEventJson.MaxMessageBytes)
        {
            throw new InvalidDataException(
                $"The rights of user group {userGroupId} on {classificationIdentifier} in use case {useCaseId} are {body.Length} bytes, " +
                $"more than the {AccessEventJson.MaxMessageBytes} of one message.");
        }
        return new EncodedClassificationRights(classificationIdentifier, body, PublicationHash.Of(body));
    }

    private static string ToContract(PropertyRight right) => right switch
    {
        PropertyRight.Write => AccessRights.Write,
        PropertyRight.Read => AccessRights.Read,
        _ => throw new ArgumentOutOfRangeException(nameof(right), right, "Only granted rights are published."),
    };
}
