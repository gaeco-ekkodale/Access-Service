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
/// A user group as the Gaeco.Access.Contracts user group topic has it, reduced to the hash of its last
/// <c>UserGroupUpserted</c> event body. The same hash means unchanged; a group no longer stored is sent
/// as deleted and its row removed, so the table holds one row per group alive on the topic.
/// </summary>
[Table("user_group_publication")]
public class UserGroupPublication
{
    /// <summary>Gets the id of the user group.</summary>
    [Key]
    [Column("user_group_id")]
    public Guid UserGroupId { get; private set; }

    /// <summary>Gets the SHA-256 of the published event body, as lower-case hex.</summary>
    [Required]
    [MaxLength(64)]
    [Column("hash")]
    public string Hash { get; private set; } = string.Empty;


    /// <summary>Initializes a new instance of the <see cref="UserGroupPublication"/> class.</summary>
    /// <param name="userGroupId">The id of the user group.</param>
    public UserGroupPublication(Guid userGroupId)
    {
        UserGroupId = userGroupId;
    }

    /// <summary>Records an event the broker acknowledged, or read back from the topic.</summary>
    /// <param name="hash">The hash of the event body.</param>
    public void Published(string hash)
    {
        Hash = hash;
    }

    /// <remarks>Required by Entity Framework Core for materialization.</remarks>
    private UserGroupPublication()
    {
    }
}
