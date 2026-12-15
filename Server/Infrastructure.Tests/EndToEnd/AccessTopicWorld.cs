// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Gaeco.Access.Api.Options;
using Gaeco.Access.Api.Producer;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using Gaeco.Access.Contracts;
using Gaeco.Access.Projection;
using Gaeco.Access.Projection.Entities;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;

namespace Gaeco.Access.Infrastructure.Tests.EndToEnd;

/// <summary>A right as a projection holds it: use case, user group, classification, property, right.</summary>
public readonly record struct ProjectedRight(Guid UseCaseId, Guid UserGroupId, string Classification, string Property, string Right)
    : IComparable<ProjectedRight>
{
    public int CompareTo(ProjectedRight other)
    {
        var order = UseCaseId.CompareTo(other.UseCaseId);
        if (order == 0)
            order = UserGroupId.CompareTo(other.UserGroupId);
        if (order == 0)
            order = string.CompareOrdinal(Classification, other.Classification);
        if (order == 0)
            order = string.CompareOrdinal(Property, other.Property);
        return order;
    }

    public override string ToString() => $"{UseCaseId.ToString()[..4]}/{UserGroupId.ToString()[..4]}/{Classification}/{Property}={Right}";
}

/// <summary>A Kafka broker and a PostgreSQL server for all end-to-end tests of a class.</summary>
public sealed class KafkaPostgresFixture : IAsyncLifetime
{
    public KafkaContainer? Kafka { get; private set; }

    public PostgreSqlContainer? Postgres { get; private set; }

    /// <summary>Why the tests are skipped, or null.</summary>
    public string? SkipReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        try
        {
            // The platform runs apache/kafka 4.3, whose listeners Testcontainers 4.15 cannot configure;
            // the protocol the tests use is the same. Memory is capped: other test runs share the host.
            Kafka = new KafkaBuilder("apache/kafka:3.7.2")
                .WithEnvironment("KAFKA_HEAP_OPTS", "-Xmx512m -Xms256m")
                .WithCreateParameterModifier(p => (p.HostConfig ??= new()).Memory = 1024L * 1024 * 1024)
                .Build();
            Postgres = new PostgreSqlBuilder("postgres:18")
                .WithCreateParameterModifier(p => (p.HostConfig ??= new()).Memory = 512L * 1024 * 1024)
                .Build();
            await Task.WhenAll(Kafka.StartAsync(), Postgres.StartAsync());
        }
        catch (DockerUnavailableException ex)
        {
            // Only a missing Docker skips; a container that fails to start fails the tests.
            SkipReason = $"Docker is not available: {ex.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Kafka is not null)
            await Kafka.DisposeAsync();
        if (Postgres is not null)
            await Postgres.DisposeAsync();
    }
}

/// <summary>
/// One test's world: the AccessService's publication with its own database and the real producer,
/// the two Access topics (deleted at the start), and any number of consuming services with
/// <c>Gaeco.Access.Projection</c>, each with a database of its own.
/// </summary>
public sealed class AccessTopicWorld : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    private readonly KafkaPostgresFixture _fixture;
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..8];
    private readonly List<ConsumingService> _consumers = [];
    private readonly HashSet<Guid> _projectedUseCases = [];
    private readonly Dictionary<string, SortedSet<string>> _projectedProperties = [];
    private ServiceProvider? _producer;

    private AccessTopicWorld(KafkaPostgresFixture fixture)
    {
        _fixture = fixture;
    }

    /// <summary>Intercepts the sends of the producer.</summary>
    public InterceptingTransactions Producer { get; private set; } = null!;

    private string BootstrapServers => _fixture.Kafka!.GetBootstrapAddress();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A world with an empty producer database and no Access topics.</summary>
    public static async Task<AccessTopicWorld> CreateAsync(KafkaPostgresFixture fixture)
    {
        var world = new AccessTopicWorld(fixture);
        await world.DeleteTopicAsync(AccessTopics.ClassificationRights);
        await world.DeleteTopicAsync(AccessTopics.UserGroups);

        await using (var db = world.ProducerDb())
            await db.Database.MigrateAsync(Ct);

        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(new TestOutputLoggerProvider("producer")));
        services.AddDbContext<AccessRightDbContext>(o => o.UseNpgsql(world.ConnectionString($"producer_{world._suffix}")).AddInterceptors(world.Commands));
        services.AddScoped<IAccessRightsRepository, AccessRightsRepository>();
        services.AddScoped<IAccessRulesRepository, AccessRulesRepository>();
        services.AddScoped<IRightsPublicationRepository, RightsPublicationRepository>();
        services.AddScoped<IUserGroupPublicationRepository, UserGroupPublicationRepository>();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new KafkaOptions { Address = world.BootstrapServers }));
        services.AddSingleton<KafkaTransactions>();
        services.AddSingleton<InterceptingTransactions>();
        services.AddSingleton<IKafkaTransactions>(p => p.GetRequiredService<InterceptingTransactions>());
        services.AddSingleton<ITopicAdmin, KafkaTopicAdmin>();
        services.AddSingleton<KafkaTopicReader>();
        services.AddSingleton<CountingReader>();
        services.AddSingleton<ITopicReader>(p => p.GetRequiredService<CountingReader>());
        services.AddSingleton<AccessRightsPublicationSignal>();
        services.AddSingleton<PublicationGate>();
        services.AddSingleton<RightsPublicationProgress>();
        services.AddScoped<AccessRightsPublisher>();
        services.AddScoped<UserGroupsPublisher>();
        // The projections only back the committed rights (see CommitAsync); their consumers never run.
        services.AddGuidelineProjection<AccessRightDbContext>(o =>
        {
            o.ConsumerGroup = "accessrights-service-group";
            o.BootstrapServers = world.BootstrapServers;
        });
        services.AddGuidelineProjector<AccessRightDbContext>();
        services.AddUseCaseProjection<AccessRightDbContext>(o =>
        {
            o.ConsumerGroup = "access-service-usecase-group";
            o.BootstrapServers = world.BootstrapServers;
        });
        services.AddUseCaseProjector<AccessRightDbContext>();
        ProjectionProgressStub.Register(services);
        world._producer = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        world.Producer = world._producer.GetRequiredService<InterceptingTransactions>();
        world.Reader = world._producer.GetRequiredService<CountingReader>();
        return world;
    }

    /// <summary>Counts how often the producer reads a topic back.</summary>
    public CountingReader Reader { get; private set; } = null!;

    /// <summary>Counts the commands the producer sends to its database.</summary>
    public CommandCounter Commands { get; } = new();

    /// <summary>The signal the producer raises after a change.</summary>
    public AccessRightsPublicationSignal PublicationSignal => _producer!.GetRequiredService<AccessRightsPublicationSignal>();

    /// <summary>The progress of the producer's projections, as a test reports it.</summary>
    public ProjectionProgressStub Projections => _producer!.GetRequiredService<ProjectionProgressStub>();

    // The producer side.

    /// <summary>
    /// Replaces the rights of a use case and user group, as an expansion leaves them; the producer's
    /// projections get the use case and the classification properties first, so every right is active.
    /// </summary>
    public async Task CommitAsync(Guid useCaseId, Guid userGroupId, params (string Classification, string Property, PropertyRight Right)[] rights)
    {
        await BackAsync(useCaseId, rights.Select(r => (r.Classification, r.Property)));
        await RightsRows.ReplaceAsync(_producer!, useCaseId, userGroupId,
            rights.Select(r => new AccessRight(string.Empty, r.Property, r.Classification, userGroupId, useCaseId, r.Property, r.Right)), Ct);
    }

    /// <summary>Adds what the producer's projections lack of the use case and the classification properties.</summary>
    private async Task BackAsync(Guid useCaseId, IEnumerable<(string Classification, string Property)> properties)
    {
        if (_projectedUseCases.Add(useCaseId))
        {
            await using var scope = _producer!.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(
                new UseCaseUpserted { UseCaseId = useCaseId, Name = useCaseId.ToString() }, Ct);
        }

        foreach (var classification in properties.GroupBy(p => p.Classification, p => p.Property))
        {
            var held = _projectedProperties.TryGetValue(classification.Key, out var known) ? known : _projectedProperties[classification.Key] = new(StringComparer.Ordinal);
            // Count, not Any: every property is added.
            if (classification.Count(held.Add) == 0)
                continue;

            await using var scope = _producer!.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(new ClassificationUpserted
            {
                GuidelineId = Guid.Parse("e2e00000-0000-0000-0000-000000000001"),
                Classification = new ClassificationContent
                {
                    Identifier = classification.Key,
                    Name = classification.Key,
                    Properties = held.Select(p => new ClassificationPropertyContent
                    {
                        Identifier = p,
                        Property = new PropertyContent { Identifier = p, Name = p, StorageType = nameof(StorageType.String) },
                    }).ToList(),
                },
            }, Ct);
        }
    }

    public async Task AddGroupAsync(Guid id, string path)
    {
        await using var db = ProducerDb();
        db.UserGroups.Add(new UserGroup { Id = id, Name = path.TrimStart('/'), Path = path });
        await db.SaveChangesAsync(Ct);
    }

    public async Task RemoveGroupAsync(Guid id)
    {
        await using var db = ProducerDb();
        await db.UserGroups.Where(g => g.Id == id).ExecuteDeleteAsync(Ct);
    }

    /// <summary>
    /// One publication cycle, as the hosted service runs it: the user groups, then the rights; by default
    /// the first after a start, which compares the topics with their records.
    /// </summary>
    public async Task<bool> PublishAsync(bool checkTopic = true)
    {
        await using var scope = _producer!.CreateAsyncScope();
        var groups = await scope.ServiceProvider.GetRequiredService<UserGroupsPublisher>().PublishAsync(checkTopic, Ct);
        var result = await scope.ServiceProvider.GetRequiredService<AccessRightsPublisher>().PublishAsync(checkTopic, ct: Ct);
        if (result is { Failed: [var (_, error), ..] })
            throw error;
        return groups && result is not null;
    }

    /// <summary>One call of the rights publication alone; false if another call held its lock.</summary>
    public async Task<bool> PublishRightsAsync(bool checkTopic = true)
    {
        await using var scope = _producer!.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccessRightsPublisher>().PublishAsync(checkTopic, ct: Ct) is not null;
    }

    /// <summary>The hosted publication of another instance of the service, not started.</summary>
    public AccessRightsPublicationHostedService PublicationService() =>
        ActivatorUtilities.CreateInstance<AccessRightsPublicationHostedService>(_producer!);

    /// <summary>Holds both publishing locks, as another instance that publishes.</summary>
    public async Task<IAsyncDisposable> LockPublishingAsync()
    {
        var scope = _producer!.CreateAsyncScope();
        var rights = await scope.ServiceProvider.GetRequiredService<IRightsPublicationRepository>().TryLockPublishingAsync(Ct);
        var groups = await scope.ServiceProvider.GetRequiredService<IUserGroupPublicationRepository>().TryLockPublishingAsync(Ct);
        Assert.NotNull(rights);
        Assert.NotNull(groups);
        return new Held(scope, rights, groups);
    }

    /// <summary>
    /// A producer with the service's transactional id of the rights topic that sent a message in a
    /// transaction and left it open, as an instance that crashed while publishing.
    /// </summary>
    public async Task<IDisposable> LeaveTransactionOpenAsync()
    {
        await _producer!.GetRequiredService<ITopicAdmin>().EnsureTopicAsync(AccessTopics.ClassificationRights, Ct);
        var options = _producer.GetRequiredService<Microsoft.Extensions.Options.IOptions<KafkaOptions>>().Value;
        var crashed = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = BootstrapServers,
            TransactionalId = KafkaTransactions.TransactionalId(options, AccessTopics.ClassificationRights),
        }).Build();
        crashed.InitTransactions(TimeSpan.FromSeconds(30));
        crashed.BeginTransaction();
        await crashed.ProduceAsync(AccessTopics.ClassificationRights,
            new Message<string, string> { Key = AccessEventKeys.ClassificationRights(Guid.Empty, Guid.Empty, "IfcWall"), Value = "{}" }, Ct);
        return crashed;
    }

    /// <summary>
    /// Initializes a producer with the service's transactional id of <paramref name="topic"/>, as another
    /// instance that started: Kafka aborts the open transaction of the service's producer and fences it.
    /// </summary>
    public IDisposable FenceProducer(string topic)
    {
        var options = _producer!.GetRequiredService<Microsoft.Extensions.Options.IOptions<KafkaOptions>>().Value;
        var fencing = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = BootstrapServers,
            TransactionalId = KafkaTransactions.TransactionalId(options, topic),
        }).Build();
        fencing.InitTransactions(TimeSpan.FromSeconds(30));
        return fencing;
    }

    /// <summary>The end of the committed data of the topic, as a read_committed reader sees it.</summary>
    public async Task<long> CommittedEndAsync(string topic)
    {
        using var admin = Admin();
        var listed = await admin.ListOffsetsAsync(
            [new TopicPartitionOffsetSpec { TopicPartition = new TopicPartition(topic, 0), OffsetSpec = OffsetSpec.Latest() }],
            new ListOffsetsOptions { IsolationLevel = IsolationLevel.ReadCommitted });
        return listed.ResultInfos.Single().TopicPartitionOffsetError.Offset.Value;
    }

    /// <summary>
    /// The committed end once it stops moving, within a few seconds: the broker writes the marker of a
    /// transaction just after the commit returns.
    /// </summary>
    public async Task<long> CommittedEndSettledAsync(string topic)
    {
        var end = await CommittedEndAsync(topic);
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(100, Ct);
            var next = await CommittedEndAsync(topic);
            if (next == end && i >= 4)
                return end;
            end = next;
        }
        return end;
    }

    private sealed class Held(AsyncServiceScope scope, params IAsyncDisposable[] locks) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            foreach (var held in locks)
                await held.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    public async Task<TopicPosition> PositionAsync(string topic)
    {
        await using var db = ProducerDb();
        return await db.TopicPositions.AsNoTracking().SingleAsync(p => p.Topic == topic, Ct);
    }

    /// <summary>The recorded end of the topic, 0 if nothing was published to it.</summary>
    private async Task<long> EndAsync(string topic)
    {
        await using var db = ProducerDb();
        return (await db.TopicPositions.AsNoTracking().SingleOrDefaultAsync(p => p.Topic == topic, Ct))?.NextOffset ?? 0;
    }

    /// <summary>The rights as a projection should hold them, ordered.</summary>
    public async Task<List<ProjectedRight>> ExpectedRightsAsync()
    {
        await using var db = ProducerDb();
        var rights = await db.AccessRights.AsNoTracking().ToListAsync(Ct);
        return rights.GroupBy(r => (r.UseCaseId, r.UserGroupId))
            .SelectMany(pair => ClassificationRightsMapper.Map(pair.Key.UseCaseId, pair.Key.UserGroupId, pair)
                .SelectMany(c => AccessEventJson.Deserialize<ClassificationRightsUpserted>(c.Body)!.Properties!
                    .Select(p => new ProjectedRight(pair.Key.UseCaseId, pair.Key.UserGroupId, c.ClassificationIdentifier, p.PropertyIdentifier, p.Right))))
            .Order()
            .ToList();
    }

    /// <summary>The user groups as a projection should hold them, ordered by id.</summary>
    public async Task<List<(Guid Id, string Path)>> ExpectedGroupsAsync()
    {
        await using var db = ProducerDb();
        return (await db.UserGroups.AsNoTracking().ToListAsync(Ct)).Select(g => (g.Id, g.Path)).Order().ToList();
    }

    /// <summary>Runs SQL on the producer's database, e.g. to fill its projections at scale.</summary>
    public async Task ProducerExecuteAsync(string sql)
    {
        await using var db = ProducerDb();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    /// <summary>Calls a service of the producer in a scope of its own.</summary>
    public async Task<T> WithServiceAsync<TService, T>(Func<TService, Task<T>> call) where TService : notnull
    {
        await using var scope = _producer!.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>Calls the producer's rules repository in a scope of its own.</summary>
    public async Task<T> WithRulesAsync<T>(Func<IAccessRulesRepository, Task<T>> call)
    {
        await using var scope = _producer!.CreateAsyncScope();
        return await call(scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>());
    }

    /// <summary>Copies the producer's tables, like a database backup.</summary>
    public Task BackUpProducerAsync() => ProducerSqlAsync(t => $"DROP TABLE IF EXISTS backup_{t}; CREATE TABLE backup_{t} AS SELECT * FROM {t};");

    /// <summary>Puts the copied tables back, like restoring the backup.</summary>
    public Task RestoreProducerAsync() => ProducerSqlAsync(t => $"DELETE FROM {t}; INSERT INTO {t} SELECT * FROM backup_{t};");

    private async Task ProducerSqlAsync(Func<string, string> sql)
    {
        await using var db = ProducerDb();
        foreach (var table in PostgresFixture.ProducerTables)
            await db.Database.ExecuteSqlRawAsync(sql(table), Ct);
    }

    public AccessRightDbContext ProducerDb() =>
        new(new DbContextOptionsBuilder<AccessRightDbContext>().UseNpgsql(ConnectionString($"producer_{_suffix}")).Options);

    // The consumers.

    /// <summary>Starts the consuming service <paramref name="name"/>, with the database it had before if it ran already.</summary>
    public async Task<ConsumingService> StartConsumerAsync(string name)
    {
        var consumer = _consumers.SingleOrDefault(c => c.Name == name);
        if (consumer is null)
        {
            consumer = new ConsumingService(name, ConnectionString($"consumer_{name}_{_suffix}"), $"group_{name}_{_suffix}", BootstrapServers);
            await using (var db = consumer.Db())
                await db.Database.EnsureCreatedAsync(Ct);
            _consumers.Add(consumer);
        }
        await consumer.StartAsync();
        return consumer;
    }

    /// <summary>
    /// Waits until the consumer holds exactly the producer's rights and user groups, is caught up, and
    /// its checkpoints are at the end of both topics as the producer recorded it.
    /// </summary>
    public async Task WaitUntilConvergedAsync(ConsumingService consumer)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            var (expectedRights, expectedGroups) = (await ExpectedRightsAsync(), await ExpectedGroupsAsync());
            var actualRights = await consumer.RightsAsync();
            var actualGroups = await consumer.GroupsAsync();
            var rights = await consumer.CheckpointAsync(AccessTopics.ClassificationRights);
            var groups = await consumer.CheckpointAsync(AccessTopics.UserGroups);
            var (rightsEnd, groupsEnd) = (await EndAsync(AccessTopics.ClassificationRights), await EndAsync(AccessTopics.UserGroups));
            // The last message of a transaction comes right before its marker.
            if (actualRights.SequenceEqual(expectedRights) && actualGroups.SequenceEqual(expectedGroups) && consumer.Progress.CaughtUp
                && (rightsEnd == 0 || rights?.NextOffset >= rightsEnd - 1)
                && (groupsEnd == 0 || groups?.NextOffset >= groupsEnd - 1))
                return;
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Consumer {consumer.Name} did not converge: it holds [{string.Join(", ", actualRights)}] and [{string.Join(", ", actualGroups)}] at "
                    + $"{rights?.NextOffset.ToString(CultureInfo.InvariantCulture) ?? "no checkpoint"}, caught up {consumer.Progress.CaughtUp}, "
                    + $"expected [{string.Join(", ", expectedRights)}] and [{string.Join(", ", expectedGroups)}] at {rightsEnd}.");
            await Task.Delay(250, Ct);
        }
    }

    /// <summary>Waits until the naive consumer holds exactly the producer's rights.</summary>
    public async Task WaitUntilConvergedAsync(NaiveConsumer consumer)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            var expected = await ExpectedRightsAsync();
            if (consumer.Rights.SequenceEqual(expected))
                return;
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"The naive consumer did not converge: it holds [{string.Join(", ", consumer.Rights)}], expected [{string.Join(", ", expected)}].");
            await Task.Delay(250, Ct);
        }
    }

    /// <summary>A naive consumer of the rights topic.</summary>
    public NaiveConsumer StartNaiveConsumer() => new(BootstrapServers);

    /// <summary>A consuming service that starts now with an empty database replays the topics to the current state.</summary>
    public async Task AssertReplayConvergesAsync()
    {
        var replay = await StartConsumerAsync($"replay{_consumers.Count}");
        await WaitUntilConvergedAsync(replay);
        await replay.StopAsync();
    }

    // The topics.

    /// <summary>The committed messages of the topic, from offset 0, as a read_committed reader sees them.</summary>
    public List<TopicRecord> ReadTopic(string topic)
    {
        using var consumer = new ConsumerBuilder<string?, byte[]?>(new ConsumerConfig
        {
            BootstrapServers = BootstrapServers,
            GroupId = $"reader_{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            IsolationLevel = IsolationLevel.ReadCommitted,
            EnablePartitionEof = true,
        }).Build();
        var partition = new TopicPartition(topic, 0);
        var end = consumer.QueryWatermarkOffsets(partition, TimeSpan.FromSeconds(10)).High.Value;
        consumer.Assign(new TopicPartitionOffset(partition, Offset.Beginning));
        var records = new List<TopicRecord>();
        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("Reading the topic timed out.");
            var result = consumer.Consume(TimeSpan.FromSeconds(1));
            if (result is null)
                continue;
            if (result.IsPartitionEOF)
            {
                if (result.Offset.Value >= end)
                    break;
                continue;
            }
            var eventType = result.Message.Headers.TryGetLastBytes(AccessEventHeaders.Type, out var type) ? Encoding.UTF8.GetString(type) : "";
            records.Add(new TopicRecord(result.Offset.Value, eventType, result.Message.Key, result.Message.Headers.Select(h => h.Key).ToList(), result.Message.Value is null));
        }
        consumer.Close();
        return records;
    }

    /// <summary>The id of the topic.</summary>
    public async Task<string> TopicIdAsync(string topic)
    {
        using var admin = Admin();
        return (await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]))).TopicDescriptions.Single().TopicId.ToString();
    }

    /// <summary>The settings and the partition count of the topic.</summary>
    public async Task<(int Partitions, Dictionary<string, string> Configs)> DescribeTopicAsync(string topic)
    {
        using var admin = Admin();
        var description = (await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]))).TopicDescriptions.Single();
        var configs = (await admin.DescribeConfigsAsync([new ConfigResource { Type = ResourceType.Topic, Name = topic }])).Single();
        return (description.Partitions.Count, configs.Entries.ToDictionary(e => e.Key, e => e.Value.Value));
    }

    public async Task SetTopicConfigAsync(string topic, string name, string value)
    {
        using var admin = Admin();
        await admin.IncrementalAlterConfigsAsync(new Dictionary<ConfigResource, List<ConfigEntry>>
        {
            [new ConfigResource { Type = ResourceType.Topic, Name = topic }] =
                [new ConfigEntry { Name = name, Value = value, IncrementalOperation = AlterConfigOpType.Set }],
        });
    }

    /// <summary>Deletes the topic, if it exists, and waits until the broker has removed it.</summary>
    public async Task DeleteTopicAsync(string topic)
    {
        using var admin = Admin();
        try
        {
            await admin.DeleteTopicsAsync([topic]);
        }
        catch (DeleteTopicsException ex) when (ex.Results.Single().Error.Code == ErrorCode.UnknownTopicOrPart)
        {
            return;
        }

        var deadline = DateTime.UtcNow + Timeout;
        while (true)
        {
            try
            {
                await admin.DescribeTopicsAsync(TopicCollection.OfTopicNames([topic]));
            }
            catch (DescribeTopicsException ex) when (ex.Results.TopicDescriptions.Single().Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                return;
            }
            if (DateTime.UtcNow > deadline)
                Assert.Fail("The topic was not deleted in time.");
            await Task.Delay(250, Ct);
        }
    }

    /// <summary>Deletes the topic and creates it anew, as the producer would, with a new topic id.</summary>
    public async Task RecreateTopicAsync(string topic)
    {
        await DeleteTopicAsync(topic);
        await _producer!.GetRequiredService<ITopicAdmin>().EnsureTopicAsync(topic, Ct);
    }

    /// <summary>
    /// Makes the topic hold only its first <paramref name="keep"/> committed messages, with their keys,
    /// headers and values, as a broker restored from an older backup would. The topic gets a new id on
    /// the way; tests that need the old one hand it to the consumer.
    /// </summary>
    public async Task TruncateTopicAsync(string topic, int keep)
    {
        var kept = new List<Message<string?, byte[]?>>();
        using (var consumer = new ConsumerBuilder<string?, byte[]?>(new ConsumerConfig
        {
            BootstrapServers = BootstrapServers,
            GroupId = $"reader_{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            IsolationLevel = IsolationLevel.ReadCommitted,
        }).Build())
        {
            consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));
            while (kept.Count < keep)
            {
                if (consumer.Consume(TimeSpan.FromSeconds(10)) is not { Message: { } message })
                    Assert.Fail("Reading the messages to keep timed out.");
                else
                    kept.Add(message);
            }
        }

        await RecreateTopicAsync(topic);
        using var producer = new ProducerBuilder<string?, byte[]?>(new ProducerConfig { BootstrapServers = BootstrapServers, Acks = Acks.All }).Build();
        foreach (var message in kept)
            await producer.ProduceAsync(topic, message, Ct);
    }

    private IAdminClient Admin() => new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();

    private string ConnectionString(string database) =>
        new NpgsqlConnectionStringBuilder(_fixture.Postgres!.GetConnectionString()) { Database = database }.ConnectionString;

    public async ValueTask DisposeAsync()
    {
        foreach (var consumer in _consumers)
            await consumer.StopAsync();
        if (_producer is not null)
            await _producer.DisposeAsync();
    }
}

/// <summary>A message of an Access topic as read.</summary>
public sealed record TopicRecord(long Offset, string EventType, string? Key, IReadOnlyList<string> Headers, bool Tombstone);

/// <summary>A consuming service: its database with the projection and, while started, its host.</summary>
public sealed class ConsumingService(string name, string connectionString, string consumerGroup, string bootstrapServers)
{
    private IHost? _host;

    public string Name { get; } = name;

    /// <summary>What the delete hooks were raised for, across starts: "group/classification" for rights, "group" for user groups.</summary>
    public ConcurrentQueue<string> Deleted { get; } = new();

    /// <summary>What the rights upsert hooks were raised for, across starts: "group/classification".</summary>
    public ConcurrentQueue<string> Upserted { get; } = new();

    public async Task StartAsync()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Logging.AddProvider(new TestOutputLoggerProvider(Name));
        builder.Services.AddDbContext<ConsumerDbContext>(o => o.UseNpgsql(connectionString, n => n.EnableRetryOnFailure()));
        builder.Services.AddSingleton(new RecordedHooks(Deleted, Upserted));
        builder.Services.AddAccessProjection<ConsumerDbContext>(o =>
        {
            o.ConsumerGroup = consumerGroup;
            o.BootstrapServers = bootstrapServers;
        });
        builder.Services.AddAccessProjectionHandler<HookRecorder>();
        _host = builder.Build();
        await _host.StartAsync(TestContext.Current.CancellationToken);
    }

    public async Task StopAsync()
    {
        if (_host is null)
            return;
        await _host.StopAsync(CancellationToken.None);
        _host.Dispose();
        _host = null;
    }

    public ConsumerDbContext Db() => new(new DbContextOptionsBuilder<ConsumerDbContext>().UseNpgsql(connectionString).Options);

    /// <summary>The progress of the projection; needs the service started.</summary>
    public AccessProjectionProgress Progress =>
        (_host ?? throw new InvalidOperationException($"Consumer {Name} is not started.")).Services.GetRequiredService<IAccessProjectionProgress>().Current;

    public async Task<List<ProjectedRight>> RightsAsync()
    {
        await using var db = Db();
        return (await db.Set<ProjectedClassificationRights>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken))
            .SelectMany(r => r.Properties.Select(p => new ProjectedRight(r.UseCaseId, r.UserGroupId, r.ClassificationIdentifier, p.PropertyIdentifier, p.Right)))
            .Order()
            .ToList();
    }

    public async Task<List<(Guid Id, string Path)>> GroupsAsync()
    {
        await using var db = Db();
        return (await db.Set<ProjectedUserGroup>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken))
            .Select(g => (g.UserGroupId, g.Path)).Order().ToList();
    }

    public async Task<CheckpointRow?> CheckpointAsync(string topic)
    {
        await using var db = Db();
        return await db.Database.SqlQuery<CheckpointRow>(
                $"SELECT next_offset AS \"NextOffset\", topic_id AS \"TopicId\" FROM access_checkpoint WHERE topic = {topic}")
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Sets the stored read position and topic id of <paramref name="topic"/>, as if the consumer had read the topic with that id up to there.</summary>
    public async Task SetCheckpointAsync(string topic, long nextOffset, string? topicId)
    {
        await using var db = Db();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE access_checkpoint SET next_offset = {nextOffset}, topic_id = {topicId} WHERE topic = {topic}", TestContext.Current.CancellationToken);
    }
}

/// <summary>
/// A consumer of the contract's "Basic" profile: a plain consumer group, read_committed, from the earliest
/// offset, that applies every upsert and tombstone to a dictionary by key.
/// </summary>
public sealed class NaiveConsumer : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly ConcurrentDictionary<(Guid, Guid, string), IReadOnlyList<PropertyRightContent>> _rights = new();

    public NaiveConsumer(string bootstrapServers)
    {
        _loop = Task.Run(() =>
        {
            using var consumer = new ConsumerBuilder<string?, byte[]?>(new ConsumerConfig
            {
                BootstrapServers = bootstrapServers,
                GroupId = $"naive_{Guid.NewGuid():N}",
                AutoOffsetReset = AutoOffsetReset.Earliest,
                IsolationLevel = IsolationLevel.ReadCommitted,
            }).Build();
            consumer.Subscribe(AccessTopics.ClassificationRights);
            while (!_stop.IsCancellationRequested)
            {
                ConsumeResult<string?, byte[]?>? result;
                try
                {
                    result = consumer.Consume(TimeSpan.FromMilliseconds(250));
                }
                catch (ConsumeException)
                {
                    continue;
                }
                if (result?.Message is not { } message
                    || !AccessEventKeys.TryParseClassificationRights(message.Key, out var useCaseId, out var userGroupId, out var classification))
                    continue;
                if (message.Value is null)
                    _rights.TryRemove((useCaseId, userGroupId, classification), out _);
                else if (message.Headers.TryGetLastBytes(AccessEventHeaders.Type, out var type)
                    && Encoding.UTF8.GetString(type) == AccessEventTypes.ClassificationRightsUpserted)
                    _rights[(useCaseId, userGroupId, classification)] = AccessEventJson.Deserialize<ClassificationRightsUpserted>(message.Value)!.Properties ?? [];
            }
            consumer.Close();
        });
    }

    public List<ProjectedRight> Rights =>
        _rights.SelectMany(r => r.Value.Select(p => new ProjectedRight(r.Key.Item1, r.Key.Item2, r.Key.Item3, p.PropertyIdentifier, p.Right))).Order().ToList();

    public void Dispose()
    {
        _stop.Cancel();
        _loop.Wait(TimeSpan.FromSeconds(10));
        _stop.Dispose();
    }
}

/// <summary>The checkpoint of a consuming service in one topic.</summary>
public sealed class CheckpointRow
{
    public long NextOffset { get; set; }

    public string? TopicId { get; set; }
}

/// <summary>A consuming service's DbContext with the projection.</summary>
public sealed class ConsumerDbContext(DbContextOptions<ConsumerDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyAccessProjection("access_");
}

/// <summary>The queues <see cref="HookRecorder"/> writes to.</summary>
public sealed record RecordedHooks(ConcurrentQueue<string> Deleted, ConcurrentQueue<string> Upserted);

/// <summary>Records what the delete hooks and the rights upsert hooks were raised for.</summary>
public sealed class HookRecorder(RecordedHooks hooks) : IAccessProjectionHandler
{
    public Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken)
    {
        foreach (var change in changes.UpsertedClassificationRights)
            hooks.Upserted.Enqueue($"{change.UserGroupId}/{change.ClassificationIdentifier}");
        foreach (var change in changes.DeletedClassificationRights)
            hooks.Deleted.Enqueue($"{change.UserGroupId}/{change.ClassificationIdentifier}");
        foreach (var change in changes.DeletedUserGroups)
            hooks.Deleted.Enqueue(change.UserGroupId.ToString());
        return Task.CompletedTask;
    }
}

/// <summary>The real transactional producers, with ways to delay a send, to act before one and to fail after one was acknowledged.</summary>
public sealed class InterceptingTransactions(KafkaTransactions inner) : IKafkaTransactions
{
    /// <summary>Waits this long before every send.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Runs before a send, with its key.</summary>
    public Func<string, Task>? BeforeSend { get; set; }

    /// <summary>A send of this key is acknowledged by the broker but reported as failed, once.</summary>
    public string? CrashAfterAcknowledging { get; set; }

    public Task InitializeAsync(string topic, CancellationToken ct = default) => inner.InitializeAsync(topic, ct);

    public async Task<IKafkaTransaction> BeginAsync(string topic, CancellationToken ct = default) =>
        new Transaction(this, await inner.BeginAsync(topic, ct));

    private sealed class Transaction(InterceptingTransactions owner, IKafkaTransaction inner) : IKafkaTransaction
    {
        public async Task<long> ProduceAsync(string key, byte[]? value, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken ct = default)
        {
            if (owner.Delay > TimeSpan.Zero)
                await Task.Delay(owner.Delay, ct);
            if (owner.BeforeSend is { } before)
                await before(key);
            var offset = await inner.ProduceAsync(key, value, headers, ct);
            if (key == owner.CrashAfterAcknowledging)
            {
                owner.CrashAfterAcknowledging = null;
                throw new InvalidOperationException("Simulated crash after the acknowledgement.");
            }
            return offset;
        }

        public Task CommitAsync(CancellationToken ct = default) => inner.CommitAsync(ct);

        public Task AbortAsync(CancellationToken ct = default) => inner.AbortAsync(ct);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}

/// <summary>The real reader, counting how often a topic is read back.</summary>
public sealed class CountingReader(KafkaTopicReader inner) : ITopicReader
{
    private int _reads;

    public int Reads => Volatile.Read(ref _reads);

    public Task ReadAsync(string topic, long from, long until, Action<TopicMessage> onMessage, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _reads);
        return inner.ReadAsync(topic, from, until, onMessage, ct);
    }
}

/// <summary>Writes the log to the test output, which shows what happened when a test fails.</summary>
internal sealed class TestOutputLoggerProvider(string source) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new TestOutputLogger(source,
        // The SQL of every command would drown what the producer and the consumer do.
        categoryName.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ? LogLevel.Warning : LogLevel.Information);

    public void Dispose()
    {
    }

    private sealed class TestOutputLogger(string source, LogLevel minimum) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            try
            {
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"{DateTime.Now:HH:mm:ss.fff} {source} {logLevel}: {formatter(state, exception)}{(exception is null ? "" : " " + exception.Message)}");
            }
            catch (InvalidOperationException)
            {
                // Logged after the test finished.
            }
        }
    }
}
