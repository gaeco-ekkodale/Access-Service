// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text;
using System.Text.Json;
using Gaeco.Access.Projection.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Gaeco.Access.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Gaeco.Access.Contracts;
using static Gaeco.Access.Projection.Tests.TestEvents;

namespace Gaeco.Access.Projection.Tests;

/// <summary>The wire format of the contract and the tables of the projection.</summary>
public sealed class AccessContractTests
{
    private static readonly string RightsKey = AccessEventKeys.ClassificationRights(UseCase1, Planners, Wall);
    private static readonly string GroupKey = AccessEventKeys.UserGroup(Planners);

    [Fact]
    public void Json_Upserted_IsPascalCaseWithIdsAsStrings()
    {
        var json = Json(Upsert(UseCase1, Planners, "https://ifc/IfcWall", Right(FireRating, AccessRights.Write)));

        Assert.Equal(
            "{\"UseCaseId\":\"11111111-1111-1111-1111-111111111111\",\"UserGroupId\":\"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa\",\"ClassificationIdentifier\":\"https://ifc/IfcWall\",\"Properties\":[{\"PropertyIdentifier\":\"Pset_WallCommon.FireRating\",\"Right\":\"Write\"}]}",
            json);
        Assert.Equal(Planners, AccessEventJson.Deserialize<ClassificationRightsUpserted>(json)!.UserGroupId);
        Assert.Equal(
            "{\"UserGroupId\":\"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa\",\"Name\":\"Planners\",\"Path\":\"/Planners\"}",
            Json(Group(Planners, "/Planners")));
    }

    [Fact]
    public void Json_PropertiesAreAlwaysWritten_UmlautsStay_ReadingIgnoresCase()
    {
        // Properties is required: the schema says so, and an upsert without one is a delete.
        Assert.Equal(
            "{\"UseCaseId\":\"11111111-1111-1111-1111-111111111111\",\"UserGroupId\":\"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa\",\"ClassificationIdentifier\":\"Tür\",\"Properties\":[]}",
            Json(new ClassificationRightsUpserted { UseCaseId = UseCase1, UserGroupId = Planners, ClassificationIdentifier = "Tür" }));
        Assert.Empty(AccessEventJson.Deserialize<ClassificationRightsUpserted>("{\"ClassificationIdentifier\":\"Tür\"}")!.Properties);
        Assert.Equal("/x", AccessEventJson.Deserialize<UserGroupUpserted>("{\"path\":\"/x\",\"Unknown\":1}")!.Path);
    }

    [Fact]
    public void Read_Tombstone_IsADeleteWithTheIdsOfTheKey_WhateverItsHeaders()
    {
        var classification = "https://ifc/IfcWall#a b";
        Assert.Equal(Delete(UseCase1, Planners, classification),
            AccessEventJson.Read(AccessEventKeys.ClassificationRights(UseCase1, Planners, classification), AccessEventTypes.ClassificationRightsDeleted, null));
        Assert.Equal(Delete(UseCase1, Planners, Wall), AccessEventJson.Read(RightsKey, null, null));
        Assert.Equal(GroupDeleted(Planners), AccessEventJson.Read(GroupKey, AccessEventTypes.UserGroupDeleted, null));
        Assert.Equal(GroupDeleted(Planners), AccessEventJson.Read(GroupKey, "Anything", null));
    }

    [Fact]
    public void Read_Upsert_CaseInsensitive_IdsFromTheKeyWhenAbsent()
    {
        var rights = Upsert(UseCase1, Planners, Wall, Right(FireRating, AccessRights.Write));
        var read = (ClassificationRightsUpserted)AccessEventJson.Read(RightsKey, AccessEventTypes.ClassificationRightsUpserted,
            Encoding.UTF8.GetBytes("{\"properties\":[{\"propertyIdentifier\":\"Pset_WallCommon.FireRating\",\"right\":\"Write\"}],\"Unknown\":1}"))!;
        Assert.Equal((UseCase1, Planners, Wall), (read.UseCaseId, read.UserGroupId, read.ClassificationIdentifier));
        Assert.Equal(rights.Properties, read.Properties);

        var group = (UserGroupUpserted)AccessEventJson.Read(GroupKey, AccessEventTypes.UserGroupUpserted, "{\"Name\":\"Planners\",\"Path\":\"/Planners\"}"u8.ToArray())!;
        Assert.Equal(Group(Planners, "/Planners"), group);
        Assert.Equal(Group(Planners, "/Planners"), AccessEventJson.Read(GroupKey, AccessEventTypes.UserGroupUpserted, AccessEventJson.SerializeToUtf8Bytes(Group(Planners, "/Planners"))));
    }

    [Fact]
    public void Read_UnknownType_IsNull_MalformedThrows()
    {
        Assert.Null(AccessEventJson.Read(RightsKey, "RightsRenamed", "{}"u8.ToArray()));
        Assert.Null(AccessEventJson.Read(RightsKey, null, "{}"u8.ToArray()));
        Assert.Null(AccessEventJson.Read(GroupKey, "UserGroupMoved", "{}"u8.ToArray()));
        Assert.Throws<FormatException>(() => AccessEventJson.Read(null, AccessEventTypes.ClassificationRightsUpserted, "{}"u8.ToArray()));
        Assert.Throws<FormatException>(() => AccessEventJson.Read("", null, null));
        // The key of the other topic.
        Assert.Throws<FormatException>(() => AccessEventJson.Read(GroupKey, AccessEventTypes.ClassificationRightsUpserted, "{}"u8.ToArray()));
        Assert.Throws<FormatException>(() => AccessEventJson.Read(RightsKey, AccessEventTypes.UserGroupUpserted, "{}"u8.ToArray()));
        Assert.ThrowsAny<JsonException>(() => AccessEventJson.Read(RightsKey, AccessEventTypes.ClassificationRightsUpserted, "not json"u8.ToArray()));
        Assert.ThrowsAny<JsonException>(() => AccessEventJson.Read(GroupKey, AccessEventTypes.UserGroupUpserted, "null"u8.ToArray()));
    }

    [Theory]
    [InlineData("not/a key")]
    [InlineData("uc-1/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/IfcWall")]
    [InlineData("planners")]
    [InlineData("11111111-1111-1111-1111-111111111111/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/")]
    public void Read_AKeyOfNeitherTopic_IsNullForANewerVersion_AndThrowsForAnUpsertOfThisVersion(string key)
    {
        // The type comes before the key: a newer contract version may bring a type with a key of a new shape.
        Assert.Null(AccessEventJson.Read(key, "RightsRenamed", "{}"u8.ToArray()));
        Assert.Null(AccessEventJson.Read(key, null, "{}"u8.ToArray()));
        Assert.Null(AccessEventJson.Read(key, AccessEventTypes.ClassificationRightsDeleted, null));
        Assert.Null(AccessEventJson.Read(key, null, null));
        Assert.Throws<FormatException>(() => AccessEventJson.Read(key, AccessEventTypes.ClassificationRightsUpserted, "{}"u8.ToArray()));
        Assert.Throws<FormatException>(() => AccessEventJson.Read(key, AccessEventTypes.UserGroupUpserted, "{}"u8.ToArray()));
    }

    [Theory]
    [InlineData("{\"UseCaseId\":\"22222222-2222-2222-2222-222222222222\"}")]
    [InlineData("{\"UserGroupId\":\"bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb\"}")]
    [InlineData("{\"ClassificationIdentifier\":\"IfcDoor\"}")]
    [InlineData("{\"ClassificationIdentifier\":\"ifcwall\"}")]
    public void Read_ABodyThatNamesAnotherKey_Throws(string body)
    {
        var error = Assert.Throws<FormatException>(() => AccessEventJson.Read(RightsKey, AccessEventTypes.ClassificationRightsUpserted, Encoding.UTF8.GetBytes(body)));
        Assert.Contains($"the key {RightsKey}", error.Message, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => AccessEventJson.Read(GroupKey, AccessEventTypes.UserGroupUpserted,
            Encoding.UTF8.GetBytes(Json(Group(Facility, "/Facility")))));
    }

    [Fact]
    public void Events_KnowTheirTopic()
    {
        Assert.Equal(AccessTopics.ClassificationRights, Upsert(UseCase1, Planners, Wall).Topic);
        Assert.Equal(AccessTopics.ClassificationRights, Delete(UseCase1, Planners, Wall).Topic);
        Assert.Equal(AccessTopics.UserGroups, Group(Planners, "/Planners").Topic);
        Assert.Equal(AccessTopics.UserGroups, GroupDeleted(Planners).Topic);
        Assert.Equal(RightsKey, Upsert(UseCase1, Planners, Wall).ToKey());
        Assert.Equal(RightsKey, Delete(UseCase1, Planners, Wall).ToKey());
        Assert.Equal(GroupKey, Group(Planners, "/Planners").ToKey());
        Assert.Equal(GroupKey, GroupDeleted(Planners).ToKey());
        // Topic is no part of the body.
        Assert.DoesNotContain("Topic", AccessEventJson.Serialize((AccessEvent)Group(Planners, "/Planners")), StringComparison.Ordinal);
    }

    [Fact]
    public void HeadersAndEventTypes_KeepTheirWireValues()
    {
        Assert.Equal(
            ("ce_specversion", "ce_type", "ce_id", "ce_source", "ce_time", "content-type"),
            (AccessEventHeaders.SpecVersion, AccessEventHeaders.Type, AccessEventHeaders.Id, AccessEventHeaders.Source, AccessEventHeaders.Time, AccessEventHeaders.ContentType));
        Assert.Equal(
            ["ClassificationRightsUpserted", "ClassificationRightsDeleted", "UserGroupUpserted", "UserGroupDeleted"],
            [AccessEventTypes.ClassificationRightsUpserted, AccessEventTypes.ClassificationRightsDeleted, AccessEventTypes.UserGroupUpserted, AccessEventTypes.UserGroupDeleted]);
        Assert.False(AccessEventTypes.IsKnown("RunCompleted"));
    }

    [Fact]
    public void Headers_AreCloudEventsBinaryMode_WithoutContentTypeOnATombstone()
    {
        var time = new DateTimeOffset(2026, 11, 10, 10, 30, 0, 123, TimeSpan.FromHours(1));

        var upsert = AccessEventHeaders.Create(AccessEventTypes.UserGroupUpserted, "core-access", time).ToDictionary();
        var tombstone = AccessEventHeaders.Create(AccessEventTypes.UserGroupDeleted, "core-access", time, tombstone: true).ToDictionary();

        Assert.Equal("1.0", upsert[AccessEventHeaders.SpecVersion]);
        Assert.Equal("core-access", upsert[AccessEventHeaders.Source]);
        Assert.Equal("2026-11-10T09:30:00.123Z", upsert[AccessEventHeaders.Time]);
        Assert.Equal("application/json", upsert[AccessEventHeaders.ContentType]);
        Assert.True(Guid.TryParse(upsert[AccessEventHeaders.Id], out _));
        Assert.NotEqual(upsert[AccessEventHeaders.Id], tombstone[AccessEventHeaders.Id]);
        Assert.Equal(AccessEventTypes.UserGroupDeleted, tombstone[AccessEventHeaders.Type]);
        Assert.False(tombstone.ContainsKey(AccessEventHeaders.ContentType));
    }

    [Fact]
    public void Topics_AreCompactedWithOnePartition_AndKeepAnHourOfHistory()
    {
        Assert.Equal("ekkodale.gaeco.core-access.public.classificationrights", AccessTopics.ClassificationRights);
        Assert.Equal("ekkodale.gaeco.core-access.public.usergroups", AccessTopics.UserGroups);
        Assert.Equal(1, AccessTopics.Partitions);
        Assert.Equal(new Dictionary<string, string>
        {
            ["cleanup.policy"] = "compact",
            ["delete.retention.ms"] = "604800000",
            ["segment.ms"] = "3600000",
            ["max.compaction.lag.ms"] = "3600000",
        }, AccessTopics.Configs);
        Assert.IsType<System.Collections.ObjectModel.ReadOnlyDictionary<string, string>>(AccessTopics.Configs);
    }

    [Fact]
    public void Options_AreReadOnly()
    {
        Assert.True(AccessEventJson.Options.IsReadOnly);
        Assert.Throws<InvalidOperationException>(() => AccessEventJson.Options.WriteIndented = true);
    }

    [Fact]
    public void Key_IsUseCaseGroupAndClassification()
    {
        Assert.Equal("11111111-1111-1111-1111-111111111111/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/IfcWall", RightsKey);
        Assert.Equal("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", GroupKey);
    }

    [Theory]
    [InlineData("IfcWall", "IfcWall")]
    [InlineData("https://ifc/IfcWall#a b", "https%3A%2F%2Fifc%2FIfcWall%23a%20b")]
    [InlineData("Tür-1_2.3~", "T%C3%BCr-1_2.3~")]
    public void Key_PercentEncodesTheClassification_AndParsesBack(string classification, string encoded)
    {
        var key = AccessEventKeys.ClassificationRights(UseCase1, Planners, classification);

        Assert.EndsWith("/" + encoded, key);
        Assert.True(AccessEventKeys.TryParseClassificationRights(key, out var useCaseId, out var userGroupId, out var parsed));
        Assert.Equal((UseCase1, Planners, classification), (useCaseId, userGroupId, parsed));
        Assert.Equal(encoded, AccessEventKeys.EncodePart(classification));
        Assert.Equal(classification, AccessEventKeys.DecodePart(encoded));
        // Each part is decoded, so an encoded id reads the same.
        Assert.True(AccessEventKeys.TryParseUserGroup(GroupKey.Replace("-", "%2D", StringComparison.Ordinal), out var group));
        Assert.Equal(Planners, group);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("11111111-1111-1111-1111-111111111111/IfcWall")]
    [InlineData("x/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/IfcWall")]
    [InlineData("11111111-1111-1111-1111-111111111111/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/")]
    [InlineData("11111111-1111-1111-1111-111111111111/aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/a/b")]
    public void Key_OfAnotherShape_DoesNotParse(string? key)
    {
        Assert.False(AccessEventKeys.TryParseClassificationRights(key, out _, out _, out _));
    }

    [Theory]
    [InlineData(AccessRights.Read, null, AccessRights.Read)]
    [InlineData(AccessRights.Read, AccessRights.Write, AccessRights.Write)]
    [InlineData(AccessRights.Write, AccessRights.Read, AccessRights.Write)]
    [InlineData("Admin", null, null)]
    public void Strongest_PrefersWrite(string? first, string? second, string? expected)
    {
        Assert.Equal(expected, AccessRights.Strongest(first, second));
    }

    [Fact]
    public void ApplyAccessProjection_MapsSnakeCaseTables_UuidIds_TextKeysInCollationC_JsonbProperties_NoForeignKeys()
    {
        using var db = new SchemaDbContext(new DbContextOptionsBuilder<SchemaDbContext>().UseNpgsql("Host=unused").Options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var tables = model.GetEntityTypes().ToDictionary(e => e.ClrType, e => (e.GetSchema(), e.GetTableName()));
        Assert.Equal(5, tables.Count);
        Assert.Equal(("projection", "x_classification_rights"), tables[typeof(ProjectedClassificationRights)]);
        Assert.Equal(("projection", "x_user_group"), tables[typeof(ProjectedUserGroup)]);
        Assert.Equal(("projection", "x_classification_rights_rebuild"), tables[typeof(ClassificationRightsRebuildEntry)]);
        Assert.Equal(("projection", "x_user_group_rebuild"), tables[typeof(UserGroupRebuildEntry)]);
        Assert.Equal(("projection", "x_checkpoint"), tables[typeof(AccessCheckpoint)]);
        Assert.All(model.GetEntityTypes(), e => Assert.Empty(e.GetForeignKeys()));

        var rights = model.FindEntityType(typeof(ProjectedClassificationRights))!;
        Assert.Equal("PK_x_classification_rights", rights.FindPrimaryKey()!.GetName());
        Assert.Equal(["UseCaseId", "UserGroupId", "ClassificationIdentifier"], rights.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal(["ClassificationIdentifier"], Assert.Single(rights.GetIndexes()).Properties.Select(p => p.Name));
        Assert.Equal("uuid", Column(rights, nameof(ProjectedClassificationRights.UseCaseId)).GetColumnType());
        Assert.Equal("uuid", Column(rights, nameof(ProjectedClassificationRights.UserGroupId)).GetColumnType());
        Assert.Equal("C", Column(rights, nameof(ProjectedClassificationRights.ClassificationIdentifier)).GetCollation());
        Assert.Equal("jsonb", Column(rights, nameof(ProjectedClassificationRights.Properties)).GetColumnType());
        Assert.Equal(
            ["classification_identifier", "content_hash", "generation", "properties", "updated_at", "use_case_id", "user_group_id"],
            rights.GetProperties().Select(p => p.GetColumnName()).Order());
        Assert.True(rights.FindProperty("Generation")!.IsShadowProperty());
        Assert.True(rights.FindProperty("ContentHash")!.IsShadowProperty());
        Assert.False(rights.FindProperty("ContentHash")!.IsNullable);

        var group = model.FindEntityType(typeof(ProjectedUserGroup))!;
        Assert.Equal("uuid", Column(group, nameof(ProjectedUserGroup.UserGroupId)).GetColumnType());
        Assert.Equal("C", Column(group, nameof(ProjectedUserGroup.Path)).GetCollation());
        Assert.Equal(["Path"], Assert.Single(group.GetIndexes()).Properties.Select(p => p.Name));
        Assert.Equal(["content_hash", "generation", "name", "path", "updated_at", "user_group_id"], group.GetProperties().Select(p => p.GetColumnName()).Order());

        var rebuild = model.FindEntityType(typeof(ClassificationRightsRebuildEntry))!;
        Assert.Equal(["classification_identifier", "content_hash", "use_case_id", "user_group_id"], rebuild.GetProperties().Select(p => p.GetColumnName()).Order());
        Assert.Equal("C", Column(rebuild, nameof(ClassificationRightsRebuildEntry.ClassificationIdentifier)).GetCollation());
        Assert.Equal(["content_hash", "user_group_id"],
            model.FindEntityType(typeof(UserGroupRebuildEntry))!.GetProperties().Select(p => p.GetColumnName()).Order());

        var checkpoint = model.FindEntityType(typeof(AccessCheckpoint))!;
        Assert.Equal(["Topic", "Partition"], checkpoint.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal("C", Column(checkpoint, nameof(AccessCheckpoint.Topic)).GetCollation());
        Assert.Equal(
            ["consumer_group", "generation", "next_offset", "partition", "rebuilding", "topic", "topic_id", "updated_at"],
            checkpoint.GetProperties().Select(p => p.GetColumnName()).Order());
    }

    [Fact]
    public void TestProjector_OnlyWhereTheTestsAddIt()
    {
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() => services.AddAccessProjector<SampleDbContext>());

        services.AddAccessProjection<SampleDbContext>(o => { o.ConsumerGroup = "group"; o.BootstrapServers = "broker:9092"; });
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IAccessProjector));

        services.AddAccessProjector<SampleDbContext>();
        Assert.Contains(services, d => d.ServiceType == typeof(IAccessProjector));
    }

    [Fact]
    public void AddAccessProjection_MissingOptionOrCalledTwice_Throws()
    {
        var services = new ServiceCollection();

        Assert.Contains(nameof(AccessProjectionOptions.ConsumerGroup), Assert.Throws<ArgumentException>(
            () => services.AddAccessProjection<SampleDbContext>(o => o.BootstrapServers = "broker:9092")).Message);
        Assert.Contains(nameof(AccessProjectionOptions.BootstrapServers), Assert.Throws<ArgumentException>(
            () => services.AddAccessProjection<SampleDbContext>(o => { o.ConsumerGroup = "group"; o.BootstrapServers = " "; })).Message);

        services.AddAccessProjection<SampleDbContext>(o => { o.ConsumerGroup = "group"; o.BootstrapServers = "broker:9092"; });
        Assert.Throws<InvalidOperationException>(() =>
            services.AddAccessProjection<SampleDbContext>(o => { o.ConsumerGroup = "group"; o.BootstrapServers = "broker:9092"; }));
    }

    [Fact]
    public void ConsumerConfig_FollowsTheRuleSet_WhateverTheServiceConfigures()
    {
        var config = Internal.AccessProjectionConsumer<SampleDbContext>.CreateConsumerConfig(new AccessProjectionOptions
        {
            ConsumerGroup = "app-test.access",
            BootstrapServers = "broker:9092",
            ConfigureKafka = c =>
            {
                c.Set("sasl.mechanism", "OAUTHBEARER");
                c.Set("queued.max.messages.kbytes", "1");
                // The reading rules, which the service cannot change.
                c.Set("bootstrap.servers", "other:9092");
                c.Set("group.id", "other");
                c.Set("client.id", "other");
                c.Set("isolation.level", "read_uncommitted");
                c.Set("auto.offset.reset", "earliest");
                c.Set("enable.auto.offset.store", "true");
                c.Set("enable.auto.commit", "false");
                c.Set("enable.partition.eof", "false");
                c.Set("fetch.queue.backoff.ms", "1000");
                c.Set("fetch.wait.max.ms", "30000");
            },
        });

        Assert.Equal("broker:9092", config.BootstrapServers);
        Assert.Equal(("app-test.access", "app-test.access"), (config.GroupId, config.ClientId));
        Assert.Equal(Confluent.Kafka.IsolationLevel.ReadCommitted, config.IsolationLevel);
        Assert.Equal(Confluent.Kafka.AutoOffsetReset.Error, config.AutoOffsetReset);
        Assert.False(config.EnableAutoOffsetStore);
        Assert.True(config.EnableAutoCommit);
        Assert.True(config.EnablePartitionEof);
        Assert.Equal(0, config.FetchQueueBackoffMs);
        Assert.Equal(5000, config.FetchWaitMaxMs);
        // The login and the fetch sizes are the service's.
        Assert.Equal("OAUTHBEARER", config.Get("sasl.mechanism"));
        Assert.Equal(1, config.QueuedMaxMessagesKbytes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("_")]
    [InlineData("access")]
    [InlineData("Access_")]
    [InlineData("access-rights_")]
    [InlineData("access _")]
    public void ApplyAccessProjection_InvalidTablePrefix_Throws(string? tablePrefix)
    {
        var error = Assert.ThrowsAny<ArgumentException>(() => new ModelBuilder().ApplyAccessProjection(tablePrefix!));

        Assert.Equal("tablePrefix", error.ParamName);
    }

    private static IProperty Column(IEntityType entity, string property) => entity.FindProperty(property)!;

    private sealed class SchemaDbContext(DbContextOptions<SchemaDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyAccessProjection("x_", "projection");
    }
}
