// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Gaeco.Access.Projection.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Gaeco.Access.Projection;

/// <summary>Maps the projection tables into the service's DbContext.</summary>
public static class AccessProjectionModelBuilderExtensions
{
    /// <summary>The column of the rebuild generation, a shadow property of the projected rows.</summary>
    internal const string Generation = "Generation";

    /// <summary>The column of the content hash, a shadow property of the projected rows.</summary>
    internal const string ContentHash = "ContentHash";

    /// <summary>
    /// Maps the tables <c>{tablePrefix}classification_rights</c>, <c>{tablePrefix}user_group</c>,
    /// <c>{tablePrefix}classification_rights_rebuild</c>, <c>{tablePrefix}user_group_rebuild</c> and
    /// <c>{tablePrefix}checkpoint</c>, e.g. <c>access_classification_rights</c> for <c>"access_"</c>.
    /// Call it from <c>OnModelCreating</c>, then add a migration. PostgreSQL only.
    /// </summary>
    /// <param name="modelBuilder">The model builder of the DbContext.</param>
    /// <param name="tablePrefix">Lowercase letters, digits and <c>_</c>, ending with <c>_</c>, e.g. <c>"access_"</c>.</param>
    /// <param name="schema">The database schema of the tables, or null for the default schema.</param>
    /// <returns>The model builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="tablePrefix"/> is not such a prefix.</exception>
    public static ModelBuilder ApplyAccessProjection(this ModelBuilder modelBuilder, string tablePrefix, string? schema = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ValidateTablePrefix(tablePrefix);

        // The key serves the reads by use case and user groups, the index the reads by classification.
        modelBuilder.Entity<ProjectedClassificationRights>(e =>
        {
            e.ToTable(tablePrefix + "classification_rights", schema);
            e.HasKey(r => new { r.UseCaseId, r.UserGroupId, r.ClassificationIdentifier });
            e.HasIndex(r => r.ClassificationIdentifier);
            e.Property(r => r.UseCaseId).HasColumnName("use_case_id");
            e.Property(r => r.UserGroupId).HasColumnName("user_group_id");
            e.Property(r => r.ClassificationIdentifier).HasColumnName("classification_identifier").UseCollation("C");
            e.Property(r => r.Properties).HasColumnName("properties").HasColumnType("jsonb")
                .HasConversion(PropertiesJson.Converter, PropertiesJson.Comparer);
            e.Property(r => r.UpdatedAt).HasColumnName("updated_at");
            e.Property<long>(Generation).HasColumnName("generation");
            e.Property<string>(ContentHash).HasColumnName("content_hash").IsRequired();
        });

        // The path index serves the claim lookup.
        modelBuilder.Entity<ProjectedUserGroup>(e =>
        {
            e.ToTable(tablePrefix + "user_group", schema);
            e.HasKey(g => g.UserGroupId);
            e.HasIndex(g => g.Path);
            e.Property(g => g.UserGroupId).HasColumnName("user_group_id");
            e.Property(g => g.Name).HasColumnName("name");
            e.Property(g => g.Path).HasColumnName("path").UseCollation("C");
            e.Property(g => g.UpdatedAt).HasColumnName("updated_at");
            e.Property<long>(Generation).HasColumnName("generation");
            e.Property<string>(ContentHash).HasColumnName("content_hash").IsRequired();
        });

        modelBuilder.Entity<ClassificationRightsRebuildEntry>(e =>
        {
            e.ToTable(tablePrefix + "classification_rights_rebuild", schema);
            e.HasKey(r => new { r.UseCaseId, r.UserGroupId, r.ClassificationIdentifier });
            e.Property(r => r.UseCaseId).HasColumnName("use_case_id");
            e.Property(r => r.UserGroupId).HasColumnName("user_group_id");
            e.Property(r => r.ClassificationIdentifier).HasColumnName("classification_identifier").UseCollation("C");
            e.Property(r => r.ContentHash).HasColumnName("content_hash");
        });

        modelBuilder.Entity<UserGroupRebuildEntry>(e =>
        {
            e.ToTable(tablePrefix + "user_group_rebuild", schema);
            e.HasKey(r => r.UserGroupId);
            e.Property(r => r.UserGroupId).HasColumnName("user_group_id");
            e.Property(r => r.ContentHash).HasColumnName("content_hash");
        });

        modelBuilder.Entity<AccessCheckpoint>(e =>
        {
            e.ToTable(tablePrefix + "checkpoint", schema);
            e.HasKey(c => new { c.Topic, c.Partition });
            e.Property(c => c.Topic).HasColumnName("topic").UseCollation("C");
            e.Property(c => c.Partition).HasColumnName("partition");
            e.Property(c => c.NextOffset).HasColumnName("next_offset");
            e.Property(c => c.TopicId).HasColumnName("topic_id");
            e.Property(c => c.Generation).HasColumnName("generation");
            e.Property(c => c.Rebuilding).HasColumnName("rebuilding");
            e.Property(c => c.ConsumerGroup).HasColumnName("consumer_group");
            e.Property(c => c.UpdatedAt).HasColumnName("updated_at");
        });

        return modelBuilder;
    }

    internal static void ValidateTablePrefix(string tablePrefix)
    {
        ArgumentNullException.ThrowIfNull(tablePrefix);
        if (tablePrefix.Length < 2 || tablePrefix[^1] != '_'
            || !tablePrefix.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
        {
            throw new ArgumentException(
                $"The table prefix \"{tablePrefix}\" is invalid: use lowercase letters, digits and '_', ending with '_' after at least one other character, e.g. \"access_\".",
                nameof(tablePrefix));
        }
    }
}

/// <summary>
/// Stores <see cref="ProjectedClassificationRights.Properties"/> as a JSON object from property
/// identifier to right. <c>jsonb</c> keeps its own key order, so reading orders ordinally.
/// </summary>
internal static class PropertiesJson
{
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static readonly ValueConverter<IReadOnlyList<PropertyAccessRight>, string> Converter = new(
        rights => Write(rights),
        json => Read(json));

    // The lists are replaced, never changed in place, so the snapshot is the list itself.
    public static readonly ValueComparer<IReadOnlyList<PropertyAccessRight>> Comparer = new(
        (a, b) => a == b || (a != null && b != null && a.SequenceEqual(b)),
        rights => rights.Count,
        rights => rights);

    public static string Write(IReadOnlyList<PropertyAccessRight> rights)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            foreach (var right in rights)
                writer.WriteString(right.PropertyIdentifier, right.Right);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static IReadOnlyList<PropertyAccessRight> Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var rights = new List<PropertyAccessRight>();
        foreach (var property in document.RootElement.EnumerateObject())
            rights.Add(new PropertyAccessRight(property.Name, property.Value.GetString()!));
        rights.Sort((a, b) => string.CompareOrdinal(a.PropertyIdentifier, b.PropertyIdentifier));
        return rights;
    }
}
