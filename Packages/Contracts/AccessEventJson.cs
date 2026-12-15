// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaeco.Access.Contracts;

/// <summary>
/// The JSON form of the message bodies: PascalCase names, null properties left out, <c>false</c> and
/// <c>0</c> written, ids as strings. Reading is case-insensitive.
/// </summary>
public static class AccessEventJson
{
    /// <summary>The upper bound for one message body, well below the broker limit.</summary>
    public const int MaxMessageBytes = 1024 * 1024;

    /// <summary>The options the AccessService writes with; also usable to read. Read-only.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Serializes a body, or a part of one, to UTF-8.</summary>
    public static byte[] SerializeToUtf8Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    /// <summary>Serializes an event to UTF-8 as its concrete type, also when typed as <see cref="AccessEvent"/>.</summary>
    public static byte[] SerializeToUtf8Bytes(AccessEvent accessEvent) =>
        JsonSerializer.SerializeToUtf8Bytes(accessEvent, accessEvent.GetType(), Options);

    /// <summary>Serializes a body, or a part of one.</summary>
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    /// <summary>Serializes an event as its concrete type, also when typed as <see cref="AccessEvent"/>.</summary>
    public static string Serialize(AccessEvent accessEvent) => JsonSerializer.Serialize(accessEvent, accessEvent.GetType(), Options);

    /// <summary>Reads a body without the rules of <see cref="Read(string?, string?, byte[])"/>.</summary>
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);

    /// <summary>Reads a UTF-8 body without the rules of <see cref="Read(string?, string?, byte[])"/>.</summary>
    public static T? Deserialize<T>(ReadOnlySpan<byte> utf8Json) => JsonSerializer.Deserialize<T>(utf8Json, Options);

    /// <summary>
    /// Reads a message of either access topic. Returns null for a message of a newer contract version,
    /// which readers skip quietly: a value with an event type that is no upsert of this version, or a
    /// tombstone whose key is none of this version. A tombstone (null value) is a
    /// <see cref="ClassificationRightsDeleted"/> or <see cref="UserGroupDeleted"/> with the ids of its key,
    /// whatever its event type; the two topics have keys of different shapes.
    /// </summary>
    /// <remarks>
    /// The key is the identity: an id missing in the body is taken from the key, an id that differs from
    /// the key fails. Check that the event's <see cref="AccessEvent.Topic"/> is the topic the message
    /// came from.
    /// </remarks>
    /// <param name="key">The message key, <see cref="AccessEventKeys.ClassificationRights"/> or <see cref="AccessEventKeys.UserGroup"/>.</param>
    /// <param name="eventType">The value of the <see cref="AccessEventHeaders.Type"/> header, or null.</param>
    /// <param name="value">The message value.</param>
    /// <param name="tombstone">True if the message value is null.</param>
    /// <exception cref="FormatException">The message has no key, an upsert has a key that is no key of its topic, or a body names other ids than its key.</exception>
    /// <exception cref="JsonException">The body is not JSON of the event type.</exception>
    public static AccessEvent? Read(string? key, string? eventType, ReadOnlySpan<byte> value, bool tombstone)
    {
        if (!tombstone && eventType is not (AccessEventTypes.ClassificationRightsUpserted or AccessEventTypes.UserGroupUpserted))
            return null;
        if (string.IsNullOrEmpty(key))
            throw new FormatException("The message has no key.");
        if (tombstone)
        {
            if (AccessEventKeys.TryParseClassificationRights(key, out var useCase, out var userGroup, out var identifier))
                return new ClassificationRightsDeleted { UseCaseId = useCase, UserGroupId = userGroup, ClassificationIdentifier = identifier };
            return AccessEventKeys.TryParseUserGroup(key, out var group) ? new UserGroupDeleted { UserGroupId = group } : null;
        }

        if (eventType == AccessEventTypes.ClassificationRightsUpserted)
        {
            if (!AccessEventKeys.TryParseClassificationRights(key, out var useCaseId, out var userGroupId, out var classification))
                throw new FormatException($"The key {key} is no key of the rights topic.");
            var rights = Deserialize<ClassificationRightsUpserted>(value) ?? throw new JsonException("The body is null.");
            if ((rights.UseCaseId != Guid.Empty && rights.UseCaseId != useCaseId)
                || (rights.UserGroupId != Guid.Empty && rights.UserGroupId != userGroupId)
                || (!string.IsNullOrEmpty(rights.ClassificationIdentifier) && rights.ClassificationIdentifier != classification))
            {
                throw new FormatException(
                    $"The body names use case {rights.UseCaseId}, user group {rights.UserGroupId} and classification {rights.ClassificationIdentifier}, the key {key}.");
            }
            return rights with { UseCaseId = useCaseId, UserGroupId = userGroupId, ClassificationIdentifier = classification };
        }

        if (!AccessEventKeys.TryParseUserGroup(key, out var userGroupIdOfKey))
            throw new FormatException($"The key {key} is no key of the user group topic.");
        var userGroupUpserted = Deserialize<UserGroupUpserted>(value) ?? throw new JsonException("The body is null.");
        if (userGroupUpserted.UserGroupId != Guid.Empty && userGroupUpserted.UserGroupId != userGroupIdOfKey)
            throw new FormatException($"The body names user group {userGroupUpserted.UserGroupId}, the key {key}.");
        return userGroupUpserted with { UserGroupId = userGroupIdOfKey };
    }

    /// <inheritdoc cref="Read(string?, string?, ReadOnlySpan{byte}, bool)"/>
    public static AccessEvent? Read(string? key, string? eventType, byte[]? value) =>
        Read(key, eventType, value, value is null);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNameCaseInsensitive = true,
            // Identifiers keep their umlauts; JSON needs no more escaping than its own.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
