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
/// The rights of a user group on a classification within a use case as the Gaeco.Access.Contracts rights topic
/// has them, reduced to the hash of their last <c>ClassificationRightsUpserted</c> event body. The same
/// hash means unchanged; rights no longer held are sent as deleted and their row removed, so the table
/// holds one row per key alive on the topic.
/// </summary>
[Table("classification_rights_publication")]
public class ClassificationRightsPublication
{
    /// <summary>Gets the id of the use case.</summary>
    [Column("use_case_id")]
    public Guid UseCaseId { get; private set; }

    /// <summary>Gets the id of the user group.</summary>
    [Column("user_group_id")]
    public Guid UserGroupId { get; private set; }

    /// <summary>Gets the identifier of the classification.</summary>
    [Column("classification_identifier")]
    public string ClassificationIdentifier { get; private set; } = string.Empty;

    /// <summary>Gets the SHA-256 of the published event body, as lower-case hex.</summary>
    [Required]
    [MaxLength(64)]
    [Column("hash")]
    public string Hash { get; private set; } = string.Empty;


    /// <summary>
    /// Initializes a new instance of the <see cref="ClassificationRightsPublication"/> class.
    /// </summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    /// <param name="classificationIdentifier">The identifier of the classification.</param>
    public ClassificationRightsPublication(Guid useCaseId, Guid userGroupId, string classificationIdentifier)
    {
        UseCaseId = useCaseId;
        UserGroupId = userGroupId;
        ClassificationIdentifier = classificationIdentifier;
    }

    /// <summary>Records an event the broker acknowledged, or read back from the topic.</summary>
    /// <param name="hash">The hash of the event body.</param>
    public void Published(string hash)
    {
        Hash = hash;
    }

    /// <remarks>Required by Entity Framework Core for materialization.</remarks>
    private ClassificationRightsPublication()
    {
    }
}

/// <summary>
/// The rights of a user group within a use case changed and have to be published. Written in the
/// transaction of the change; removed once the publication covered it.
/// </summary>
/// <remarks>
/// Rows are only ever inserted, never updated, so concurrent changes of the same use case and user
/// group cannot conflict. The publication handles all rows of a pair at once and removes those up to
/// the highest <see cref="Id"/> it saw.
/// </remarks>
[Table("rights_publication_request")]
public class RightsPublicationRequest
{
    /// <summary>Gets the sequential id.</summary>
    [Key]
    [Column("id")]
    public long Id { get; private set; }

    /// <summary>Gets the id of the use case.</summary>
    [Column("use_case_id")]
    public Guid UseCaseId { get; private set; }

    /// <summary>Gets the id of the user group.</summary>
    [Column("user_group_id")]
    public Guid UserGroupId { get; private set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RightsPublicationRequest"/> class.
    /// </summary>
    /// <param name="useCaseId">The id of the use case.</param>
    /// <param name="userGroupId">The id of the user group.</param>
    public RightsPublicationRequest(Guid useCaseId, Guid userGroupId)
    {
        UseCaseId = useCaseId;
        UserGroupId = userGroupId;
    }

    /// <remarks>Required by Entity Framework Core for materialization.</remarks>
    private RightsPublicationRequest()
    {
    }
}
