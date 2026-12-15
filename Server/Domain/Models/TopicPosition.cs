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

namespace Gaeco.Access.Domain.Models;

/// <summary>
/// The service's record of a topic it publishes to: which topic (by id) and the offset after its last
/// committed transaction, marker included. One row per topic. At the start of the service the topic is
/// compared with it; while running, the offsets the broker assigns to the messages sent are. A topic
/// that disagrees was recreated, lost messages or has messages the service does not know of; the
/// publication state is then read back from the topic.
/// </summary>
[Table("topic_position")]
public class TopicPosition
{
    /// <summary>Gets the name of the topic.</summary>
    [Key]
    [MaxLength(249)]
    [Column("topic")]
    public string Topic { get; private set; } = string.Empty;

    /// <summary>Gets the Kafka topic id, or null if the broker has none.</summary>
    [MaxLength(64)]
    [Column("topic_id")]
    public string? TopicId { get; private set; }

    /// <summary>Gets the offset the topic ends at when nothing was written since the service's last transaction.</summary>
    [Column("next_offset")]
    public long NextOffset { get; private set; }

    /// <summary>Initializes a new instance of the <see cref="TopicPosition"/> class.</summary>
    /// <param name="topic">The name of the topic.</param>
    public TopicPosition(string topic)
    {
        Topic = topic;
    }

    /// <summary>
    /// Why the topic as the broker has it disagrees with this record, or null if it agrees. Compared at
    /// the start, after the producer is initialized: by then the marker of the last transaction is written.
    /// </summary>
    /// <param name="topicId">The id of the topic now, or null if the broker has none.</param>
    /// <param name="highWatermark">The offset the next record will get.</param>
    public string? Disagreement(string? topicId, long highWatermark) =>
        topicId != TopicId ? $"the topic was recreated (id {topicId ?? "none"}, recorded {TopicId ?? "none"})"
        : highWatermark < NextOffset ? $"the topic ends at {highWatermark}, before the recorded {NextOffset}: it lost messages"
        : highWatermark > NextOffset ? $"the topic ends at {highWatermark}, after the recorded {NextOffset}: it has records this record does not know of"
        : null;

    /// <summary>
    /// Whether reading the topic from <see cref="NextOffset"/> on is enough to know what it holds: the
    /// same topic, grown since (e.g. an aborted transaction, or messages after a database restore).
    /// </summary>
    /// <param name="topicId">The id of the topic now, or null if the broker has none.</param>
    /// <param name="highWatermark">The offset the next record will get.</param>
    public bool GrewSince(string? topicId, long highWatermark) => topicId == TopicId && highWatermark > NextOffset;

    /// <summary>Records the topic as it was read back: its id and its end.</summary>
    /// <param name="topicId">The id of the topic, or null if the broker has none.</param>
    /// <param name="highWatermark">The offset the next record will get.</param>
    public void ReadBack(string? topicId, long highWatermark)
    {
        TopicId = topicId;
        NextOffset = highWatermark;
    }

    /// <summary>
    /// Records an acknowledged message of the open transaction; false, with nothing recorded, unless it
    /// is at <see cref="NextOffset"/>. Kafka writes the marker of the previous transaction before a new
    /// one of the same <c>transactional.id</c> adds the partition, so any other offset means the topic
    /// was recreated, lost messages or got others meanwhile.
    /// </summary>
    /// <param name="offset">The offset of the message.</param>
    public bool TryAdvance(long offset)
    {
        if (offset != NextOffset)
            return false;
        NextOffset = offset + 1;
        return true;
    }

    /// <summary>The transaction committed: its marker takes the next offset.</summary>
    public void Committed() => NextOffset++;

    /// <remarks>Required by Entity Framework Core for materialization.</remarks>
    private TopicPosition()
    {
    }
}
