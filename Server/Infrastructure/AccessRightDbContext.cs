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
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Entities;
using Gaeco.UseCase.Projection;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Infrastructure;

/// <summary>
/// Database context of the Access Service: access rights and user groups with their publication state, and the
/// guideline and use case projections.
/// </summary>
public class AccessRightDbContext : DbContext
{
    /// <summary>
    /// Gets or sets the database set of <see cref="AccessRight"/> entities.
    /// </summary>
    public DbSet<AccessRight> AccessRights
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the rules per use case and user group: an optional rule on a guideline and rules on
    /// classes and properties, the nearest winning, expanded into <see cref="AccessRights"/>.
    /// </summary>
    public DbSet<AccessRule> AccessRules
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets what was published on the Gaeco.Access.Contracts topic, per use case, user group and classification.
    /// </summary>
    public DbSet<ClassificationRightsPublication> ClassificationRightsPublications
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the use cases and user groups whose rights changed and have to be published.
    /// </summary>
    public DbSet<RightsPublicationRequest> RightsPublicationRequests
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the deleted or unknown use cases whose rules and access rights are removed in the background.
    /// </summary>
    public DbSet<UseCaseCleanup> UseCaseCleanups
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the database set of <see cref="UserGroup"/> entities.
    /// </summary>
    public DbSet<UserGroup> UserGroups
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets what was published on the Gaeco.Access.Contracts user group topic, per user group.
    /// </summary>
    public DbSet<UserGroupPublication> UserGroupPublications
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the service's record of each topic it publishes to: its id and the offset of its
    /// next message.
    /// </summary>
    public DbSet<TopicPosition> TopicPositions
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the database set of <see cref="KafkaDeadLetter"/> entities for poison message tracking.
    /// </summary>
    /// <remarks>Currently unused: the guideline projection retries failing events instead of dead-lettering them.</remarks>
    public DbSet<KafkaDeadLetter> KafkaDeadLetters
    {
        get; set;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AccessRightDbContext"/> class.
    /// </summary>
    /// <param name="options">The options for this context.</param>
    public AccessRightDbContext(DbContextOptions<AccessRightDbContext> options) : base(options)
    {
    }

    /// <summary>
    /// Creation setting for the use-case model to use Guid as the PK.
    /// </summary>
    /// <param name="modelBuilder">The builder being used to construct the model for this context.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccessRight>().HasKey(x => x.Id);
        modelBuilder.Entity<AccessRight>().ToTable("accessright");
        // The projection hooks request the publication by classification and by use case; commits,
        // reads and the publication go by use case and user group, the reads and changes of one
        // class also by classification.
        modelBuilder.Entity<AccessRight>().HasIndex(x => x.GuidelineClassificationId);
        modelBuilder.Entity<AccessRight>().HasIndex(x => new { x.UseCaseId, x.UserGroupId, x.GuidelineClassificationId })
            .HasDatabaseName("IX_accessright_usecase_usergroup_classification");

        // One rule per target; the projection hook looks the rules up by guideline.
        modelBuilder.Entity<AccessRule>()
            .HasKey(x => new { x.UseCaseId, x.UserGroupId, x.GuidelineId, x.ClassificationIdentifier, x.PropertyIdentifier });
        modelBuilder.Entity<AccessRule>().HasIndex(x => x.GuidelineId);

        modelBuilder.Entity<ClassificationRightsPublication>()
            .HasKey(x => new { x.UseCaseId, x.UserGroupId, x.ClassificationIdentifier });

        modelBuilder.Entity<RightsPublicationRequest>().HasIndex(x => new { x.UseCaseId, x.UserGroupId });

        modelBuilder.Entity<TopicPosition>().HasKey(x => x.Topic);

        modelBuilder.Entity<UserGroup>().HasKey(x => x.Id);
        modelBuilder.Entity<UserGroup>().ToTable("usergroup");

        // The guideline* tables of Gaeco.Guideline.Projection; written only by the package.
        modelBuilder.ApplyGuidelineProjection(tablePrefix: "guideline_");
        // Whether a classification with its identifier in any guideline holds a property, from the index alone.
        modelBuilder.Entity<ProjectedClassificationProperty>()
            .HasIndex(x => new { x.ClassificationIdentifier, x.PropertyIdentifier })
            .HasDatabaseName("IX_guideline_cp_classification_property");
        // The property search finds the classification properties of the properties it matched.
        modelBuilder.Entity<ProjectedClassificationProperty>()
            .HasIndex(x => new { x.GuidelineId, x.PropertyIdentifier })
            .HasDatabaseName("IX_guideline_cp_guideline_property");

        // The usecase* tables of Gaeco.UseCase.Projection; written only by the package.
        modelBuilder.ApplyUseCaseProjection(tablePrefix: "usecase_");

        // KafkaDeadLetter
        modelBuilder.Entity<KafkaDeadLetter>(e =>
        {
            e.HasKey(x => x.Id);
            e.ToTable("kafka_dead_letter");
            e.Property(x => x.Value).HasColumnType("text");
            e.HasIndex(x => x.FailedAt);
        });

        base.OnModelCreating(modelBuilder);
    }
}
