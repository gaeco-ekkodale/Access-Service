// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Gaeco.Access.Contracts;

/// <summary>
/// The Kafka topics of the AccessService. Both are compacted with one partition and one writer: each
/// key holds the full state of one thing, a delete is a tombstone (a message with a null value).
/// </summary>
public static class AccessTopics
{
    /// <summary>
    /// <see cref="ClassificationRightsUpserted"/> per use case, user group and classification, keyed by
    /// <see cref="AccessEventKeys.ClassificationRights"/>.
    /// </summary>
    public const string ClassificationRights = "ekkodale.gaeco.core-access.public.classificationrights";

    /// <summary><see cref="UserGroupUpserted"/> per user group, keyed by <see cref="AccessEventKeys.UserGroup"/>.</summary>
    public const string UserGroups = "ekkodale.gaeco.core-access.public.usergroups";

    /// <summary>The number of partitions of both topics.</summary>
    public const int Partitions = 1;

    /// <summary>
    /// The topic settings of the contract: compacted, tombstones kept for 7 days (a reader with unread
    /// messages older than that reads from the start), and a replaced value gone within about two hours,
    /// so a rebuild reads little history.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Configs { get; } = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>
    {
        ["cleanup.policy"] = "compact",
        ["delete.retention.ms"] = "604800000",
        ["segment.ms"] = "3600000",
        ["max.compaction.lag.ms"] = "3600000",
    });
}

/// <summary>
/// The Kafka message keys. A key with several parts has each part percent-encoded (every UTF-8 byte
/// except <c>A-Z a-z 0-9 - _ . ~</c> becomes <c>%XX</c>), so no part adds a <c>/</c>.
/// </summary>
public static class AccessEventKeys
{
    /// <summary>The key of the rights of one user group on one classification in one use case: <c>useCaseId/userGroupId/classification</c>.</summary>
    /// <param name="useCaseId">The UseCaseService id of the use case.</param>
    /// <param name="userGroupId">The Keycloak id of the user group.</param>
    /// <param name="classificationIdentifier">The identifier of the classification.</param>
    public static string ClassificationRights(Guid useCaseId, Guid userGroupId, string classificationIdentifier) =>
        $"{useCaseId:D}/{userGroupId:D}/{EncodePart(classificationIdentifier)}";

    /// <summary>The key of a user group: its id.</summary>
    /// <param name="userGroupId">The Keycloak id of the user group.</param>
    public static string UserGroup(Guid userGroupId) => userGroupId.ToString("D");

    /// <summary>Reads a key of <see cref="AccessTopics.ClassificationRights"/>; false if it is none. Never throws.</summary>
    /// <param name="key">The message key.</param>
    /// <param name="useCaseId">The use case.</param>
    /// <param name="userGroupId">The user group.</param>
    /// <param name="classificationIdentifier">The classification identifier, decoded.</param>
    public static bool TryParseClassificationRights(string? key, out Guid useCaseId, out Guid userGroupId, out string classificationIdentifier)
    {
        (useCaseId, userGroupId, classificationIdentifier) = (Guid.Empty, Guid.Empty, string.Empty);
        var parts = key?.Split('/');
        if (parts is not { Length: 3 }
            || !Guid.TryParse(DecodePart(parts[0]), out useCaseId)
            || !Guid.TryParse(DecodePart(parts[1]), out userGroupId))
            return false;
        classificationIdentifier = DecodePart(parts[2]);
        return classificationIdentifier.Length > 0;
    }

    /// <summary>Reads a key of <see cref="AccessTopics.UserGroups"/>; false if it is none. Never throws.</summary>
    /// <param name="key">The message key.</param>
    /// <param name="userGroupId">The user group.</param>
    public static bool TryParseUserGroup(string? key, out Guid userGroupId)
    {
        userGroupId = Guid.Empty;
        return key is not null && Guid.TryParse(DecodePart(key), out userGroupId);
    }

    /// <summary>Percent-encodes one key part.</summary>
    /// <param name="part">The part.</param>
    public static string EncodePart(string part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var builder = new StringBuilder(part.Length);
        foreach (var b in Encoding.UTF8.GetBytes(part))
        {
            if (b is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9'
                or (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~')
                builder.Append((char)b);
            else
                builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    /// <summary>Decodes one percent-encoded key part.</summary>
    /// <param name="part">The part.</param>
    public static string DecodePart(string part) => Uri.UnescapeDataString(part);
}

/// <summary>The Kafka headers: CloudEvents 1.0, Kafka binary content mode. Values are UTF-8 strings.</summary>
public static class AccessEventHeaders
{
    /// <summary>The CloudEvents version, <see cref="SpecVersionValue"/>.</summary>
    public const string SpecVersion = "ce_specversion";

    /// <summary>The event type, one of <see cref="AccessEventTypes"/>; tells a reader how to read the body.</summary>
    public const string Type = "ce_type";

    /// <summary>A unique id of the event.</summary>
    public const string Id = "ce_id";

    /// <summary>The writer, as its Keycloak client id, e.g. <c>core-access</c>. Informational.</summary>
    public const string Source = "ce_source";

    /// <summary>When the event occurred, RFC 3339 in UTC. Informational.</summary>
    public const string Time = "ce_time";

    /// <summary><see cref="JsonContentType"/>; absent on a tombstone.</summary>
    public const string ContentType = "content-type";

    /// <summary>The value of <see cref="SpecVersion"/>.</summary>
    public const string SpecVersionValue = "1.0";

    /// <summary>The value of <see cref="ContentType"/>.</summary>
    public const string JsonContentType = "application/json";

    /// <summary>The headers of one message, with a new <see cref="Id"/> on each call.</summary>
    /// <param name="eventType">One of <see cref="AccessEventTypes"/>.</param>
    /// <param name="source">The writer's Keycloak client id.</param>
    /// <param name="time">When the event occurred.</param>
    /// <param name="tombstone">Whether the message is a tombstone, which has no <see cref="ContentType"/>.</param>
    public static IReadOnlyList<KeyValuePair<string, string>> Create(string eventType, string source, DateTimeOffset time, bool tombstone = false)
    {
        var headers = new List<KeyValuePair<string, string>>(6)
        {
            new(SpecVersion, SpecVersionValue),
            new(Type, eventType),
            new(Id, Guid.NewGuid().ToString("D")),
            new(Source, source),
            new(Time, time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)),
        };
        if (!tombstone)
            headers.Add(new(ContentType, JsonContentType));
        return headers;
    }
}

/// <summary>The values of <see cref="AccessEventHeaders.Type"/>.</summary>
public static class AccessEventTypes
{
    /// <summary>Body: <see cref="Gaeco.Access.Contracts.ClassificationRightsUpserted"/>.</summary>
    public const string ClassificationRightsUpserted = "ClassificationRightsUpserted";

    /// <summary>A tombstone on <see cref="AccessTopics.ClassificationRights"/>.</summary>
    public const string ClassificationRightsDeleted = "ClassificationRightsDeleted";

    /// <summary>Body: <see cref="Gaeco.Access.Contracts.UserGroupUpserted"/>.</summary>
    public const string UserGroupUpserted = "UserGroupUpserted";

    /// <summary>A tombstone on <see cref="AccessTopics.UserGroups"/>.</summary>
    public const string UserGroupDeleted = "UserGroupDeleted";

    /// <summary>Whether the type belongs to this contract version; readers skip unknown types quietly.</summary>
    /// <param name="eventType">The value of <see cref="AccessEventHeaders.Type"/>.</param>
    public static bool IsKnown(string? eventType) =>
        eventType is ClassificationRightsUpserted or ClassificationRightsDeleted or UserGroupUpserted or UserGroupDeleted;
}

/// <summary>
/// An event of the access topics: <see cref="ClassificationRightsUpserted"/> or
/// <see cref="ClassificationRightsDeleted"/> on <see cref="AccessTopics.ClassificationRights"/>,
/// <see cref="UserGroupUpserted"/> or <see cref="UserGroupDeleted"/> on <see cref="AccessTopics.UserGroups"/>.
/// </summary>
public abstract record AccessEvent
{
    /// <summary>Only the event types of this contract derive from it.</summary>
    private protected AccessEvent()
    {
    }

    /// <summary>The topic the event belongs to.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public abstract string Topic { get; }

    /// <summary>The message key of the event (<see cref="AccessEventKeys"/>).</summary>
    public abstract string ToKey();
}

/// <summary>
/// The rights of one user group on the properties of one classification within one use case, in full:
/// a property not listed has no right.
/// </summary>
public sealed record ClassificationRightsUpserted : AccessEvent
{
    /// <inheritdoc />
    [System.Text.Json.Serialization.JsonIgnore]
    public override string Topic => AccessTopics.ClassificationRights;

    /// <summary>The UseCaseService id of the use case; the same as in the key.</summary>
    public Guid UseCaseId { get; init; }

    /// <summary>The Keycloak id of the user group; the same as in the key.</summary>
    public Guid UserGroupId { get; init; }

    /// <summary>
    /// The identifier of the classification, as on the guideline topic (<c>Gaeco.Guideline.Contracts</c>); the
    /// same as in the key. Not scoped to a guideline: the rights apply to every classification with this
    /// identifier.
    /// </summary>
    public string ClassificationIdentifier { get; init; } = string.Empty;

    /// <summary>
    /// The rights on the properties, ordered by <see cref="PropertyRightContent.PropertyIdentifier"/>. The
    /// AccessService writes at least one; an upsert without a right a reader knows is a delete of its key.
    /// </summary>
    public IReadOnlyList<PropertyRightContent> Properties { get; init; } = [];

    /// <inheritdoc />
    public override string ToKey() => AccessEventKeys.ClassificationRights(UseCaseId, UserGroupId, ClassificationIdentifier);
}

/// <summary>
/// The rights of a user group on a classification within a use case were removed. On the topic this is a
/// tombstone, a message without a value; the type carries the ids of its key to the reader and is never
/// serialized.
/// </summary>
public sealed record ClassificationRightsDeleted : AccessEvent
{
    /// <inheritdoc />
    public override string Topic => AccessTopics.ClassificationRights;

    /// <summary>The UseCaseService id of the use case.</summary>
    public Guid UseCaseId { get; init; }

    /// <summary>The Keycloak id of the user group.</summary>
    public Guid UserGroupId { get; init; }

    /// <summary>The identifier of the classification.</summary>
    public string ClassificationIdentifier { get; init; } = string.Empty;

    /// <inheritdoc />
    public override string ToKey() => AccessEventKeys.ClassificationRights(UseCaseId, UserGroupId, ClassificationIdentifier);
}

/// <summary>
/// A Keycloak user group, so a reader can map the <c>groups</c> claim of a token (the group paths,
/// e.g. <c>/Planners</c>) to the ids the rights use.
/// </summary>
public sealed record UserGroupUpserted : AccessEvent
{
    /// <inheritdoc />
    [System.Text.Json.Serialization.JsonIgnore]
    public override string Topic => AccessTopics.UserGroups;

    /// <summary>The Keycloak id of the user group; the same as in the key.</summary>
    public Guid UserGroupId { get; init; }

    /// <summary>The name of the group.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The full path, e.g. <c>/Planners</c>, as the <c>groups</c> claim of a token carries it.</summary>
    public string Path { get; init; } = string.Empty;

    /// <inheritdoc />
    public override string ToKey() => AccessEventKeys.UserGroup(UserGroupId);
}

/// <summary>
/// The user group was deleted. On the topic this is a tombstone; the type carries the id of its key to
/// the reader and is never serialized.
/// </summary>
public sealed record UserGroupDeleted : AccessEvent
{
    /// <inheritdoc />
    public override string Topic => AccessTopics.UserGroups;

    /// <summary>The Keycloak id of the user group.</summary>
    public Guid UserGroupId { get; init; }

    /// <inheritdoc />
    public override string ToKey() => AccessEventKeys.UserGroup(UserGroupId);
}
