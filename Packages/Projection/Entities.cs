// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Contracts;

namespace Gaeco.Access.Projection.Entities;

/// <summary>
/// The rights of one user group on the properties of one classification within one use case, from its
/// last <see cref="ClassificationRightsUpserted"/>: one row per message key. Table
/// <c>{tablePrefix}classification_rights</c>, key (<see cref="UseCaseId"/>, <see cref="UserGroupId"/>,
/// <see cref="ClassificationIdentifier"/>), an index on <see cref="ClassificationIdentifier"/>.
/// </summary>
public class ProjectedClassificationRights
{
    /// <summary>The UseCaseService id of the use case, <c>uuid</c>.</summary>
    public Guid UseCaseId { get; internal set; }

    /// <summary>The Keycloak id of the user group, <c>uuid</c>.</summary>
    public Guid UserGroupId { get; internal set; }

    /// <summary>The identifier of the classification, <c>COLLATE "C"</c>.</summary>
    public string ClassificationIdentifier { get; internal set; } = string.Empty;

    /// <summary>
    /// The rights on the properties: at least one, one per property, known rights only, ordered
    /// ordinally by property identifier. Stored in the <c>jsonb</c> column <c>properties</c> as an
    /// object from property identifier to right, e.g. <c>{"Pset_WallCommon.FireRating": "Write"}</c>;
    /// <c>EF.Functions.JsonExists</c> and <c>JsonContains</c> query it in SQL.
    /// </summary>
    public IReadOnlyList<PropertyAccessRight> Properties { get; internal set; } = [];

    /// <summary>When the projection last changed these rights.</summary>
    public DateTimeOffset UpdatedAt { get; internal set; }
}

/// <summary>
/// A user group, from its last <see cref="UserGroupUpserted"/>. Table <c>{tablePrefix}user_group</c>,
/// key <see cref="UserGroupId"/>, an index on <see cref="Path"/>.
/// </summary>
public class ProjectedUserGroup
{
    /// <summary>The Keycloak id of the user group, <c>uuid</c>.</summary>
    public Guid UserGroupId { get; internal set; }

    /// <summary>The name of the group; the path if the group has no name.</summary>
    public string Name { get; internal set; } = string.Empty;

    /// <summary>The full path, e.g. <c>/Planners</c>, as the <c>groups</c> claim of a token carries it; <c>COLLATE "C"</c>.</summary>
    public string Path { get; internal set; } = string.Empty;

    /// <summary>When the projection last changed the group.</summary>
    public DateTimeOffset UpdatedAt { get; internal set; }
}

/// <summary>
/// The read position in one partition, written in the same transaction as the data. Table
/// <c>{tablePrefix}checkpoint</c>, key (<see cref="Topic"/>, <see cref="Partition"/>).
/// </summary>
internal sealed class AccessCheckpoint
{
    public string Topic { get; set; } = string.Empty;

    public int Partition { get; set; }

    /// <summary>The offset of the next message to read.</summary>
    public long NextOffset { get; set; }

    /// <summary>The Kafka topic id the offset belongs to, or null for a broker without topic ids.</summary>
    public string? TopicId { get; set; }

    /// <summary>
    /// Written into every row the reader writes. A rebuild takes a higher one; at its end the rows with
    /// a lower one were not on the topic and are deleted.
    /// </summary>
    public long Generation { get; set; }

    /// <summary>True from the start of a rebuild until its end.</summary>
    public bool Rebuilding { get; set; }

    /// <summary>The consumer group of the reader that wrote the checkpoint; information only.</summary>
    public string ConsumerGroup { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// The rights of a key before the running rebuild first wrote it, so that the rebuild reports only net
/// changes. Table <c>{tablePrefix}classification_rights_rebuild</c>; empty outside a rebuild.
/// </summary>
internal sealed class ClassificationRightsRebuildEntry
{
    public Guid UseCaseId { get; set; }

    public Guid UserGroupId { get; set; }

    public string ClassificationIdentifier { get; set; } = string.Empty;

    /// <summary>The content hash before the rebuild, or null if the key had no rights.</summary>
    public string? ContentHash { get; set; }
}

/// <summary>
/// A user group before the running rebuild first wrote it. Table <c>{tablePrefix}user_group_rebuild</c>;
/// empty outside a rebuild.
/// </summary>
internal sealed class UserGroupRebuildEntry
{
    public Guid UserGroupId { get; set; }

    /// <summary>The content hash before the rebuild, or null if the group did not exist.</summary>
    public string? ContentHash { get; set; }
}
