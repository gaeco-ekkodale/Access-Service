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
/// A use case whose rules and access rights are removed in the background: deleted, or unknown to the
/// use case projection while it has rules or rights.
/// </summary>
/// <remarks>
/// A deleted use case keeps its row until it is created again, so rules saved for it after the
/// deletion are refused or removed as well. An unknown use case is removed once it has stayed unknown
/// for a grace period while the projection was caught up; it is then deleted.
/// </remarks>
[Table("use_case_cleanup")]
public class UseCaseCleanup
{
    /// <summary>Gets the id of the use case.</summary>
    [Key]
    [Column("use_case_id")]
    public Guid UseCaseId { get; private set; }

    /// <summary>Gets whether the use case is deleted; false while it is only unknown.</summary>
    [Column("deleted")]
    public bool Deleted { get; private set; }

    /// <summary>Gets when the use case was deleted or first seen unknown.</summary>
    [Column("since")]
    public DateTimeOffset Since { get; private set; }

    /// <remarks>Required by Entity Framework Core for materialization.</remarks>
    private UseCaseCleanup()
    {
    }
}

/// <summary>Rules were to be saved for a deleted use case.</summary>
public sealed class UseCaseDeletedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="UseCaseDeletedException"/> class.</summary>
    /// <param name="useCaseId">The deleted use case.</param>
    public UseCaseDeletedException(Guid useCaseId)
        : base($"Use case {useCaseId} was deleted.")
    {
        UseCaseId = useCaseId;
    }

    /// <summary>Gets the deleted use case.</summary>
    public Guid UseCaseId { get; }
}
