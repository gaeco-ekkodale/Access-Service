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
using DotNet.Testcontainers.Builders;
using Gaeco.Access.Projection.Internal;
using Gaeco.Access.Projection.Testing;
using Gaeco.Access.Projection.Tests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using Xunit;
using Gaeco.Access.Contracts;

[assembly: AssemblyFixture(typeof(Containers))]

namespace Gaeco.Access.Projection.Tests;

/// <summary>One PostgreSQL and one Kafka container for all tests; each test uses a database of its own.</summary>
public sealed class Containers : IAsyncLifetime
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
            // transactions and compaction work the same. Memory is capped: other test runs share the host.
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

    public void SkipWithoutDocker()
    {
        if (SkipReason is not null)
            Assert.Skip(SkipReason);
    }

    /// <summary>The connection string of a new database, created on first use.</summary>
    /// <remarks>
    /// Every database has a pool of its own. Idle connections close after two seconds, so the pools of
    /// finished tests do not use up the connections of the shared server.
    /// </remarks>
    public string NewDatabase() =>
        $"{Postgres!.GetConnectionString()};Database=projection_{Guid.NewGuid():N};Connection Idle Lifetime=2;Connection Pruning Interval=1";
}

/// <summary>A projection on its own PostgreSQL database, without Kafka.</summary>
internal sealed class DbProjection : IAsyncDisposable
{
    public const string ConsumerGroup = "test-group";

    private DbProjection(string connectionString, QueryTrackingBehavior tracking, bool retryOnFailure)
    {
        ConnectionString = connectionString;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(Log);
        services.AddDbContext<SampleDbContext>(o => o
            .UseNpgsql(connectionString, npgsql =>
            {
                if (retryOnFailure)
                    npgsql.EnableRetryOnFailure(maxRetryCount: 2);
            })
            .UseQueryTrackingBehavior(tracking));
        services.AddAccessProjection<SampleDbContext>(o =>
        {
            o.ConsumerGroup = ConsumerGroup;
            o.BootstrapServers = "localhost:9092";
        });
        services.AddAccessProjectionHandler<RecordingHandler>();
        services.AddAccessProjector<SampleDbContext>();
        Services = services.BuildServiceProvider(validateScopes: true);
    }

    public string ConnectionString { get; }

    public ServiceProvider Services { get; }

    public HandlerLog Log { get; } = new();

    /// <param name="containers">The containers.</param>
    /// <param name="tracking">The query tracking default of the service's DbContext.</param>
    /// <param name="retryOnFailure">Whether the DbContext uses Npgsql's <c>EnableRetryOnFailure</c>.</param>
    public static async Task<DbProjection> CreateAsync(Containers containers, QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll, bool retryOnFailure = false)
    {
        containers.SkipWithoutDocker();
        var projection = new DbProjection(containers.NewDatabase(), tracking, retryOnFailure);
        await using var scope = projection.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SampleDbContext>().Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        return projection;
    }

    /// <summary>Applies events one by one through the test API, each in its own scope.</summary>
    public async Task ApplyAsync(params AccessEvent[] events)
    {
        foreach (var accessEvent in events)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<Testing.IAccessProjector>().ApplyAsync(accessEvent, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Runs <paramref name="work"/> with the internal projector in a scope of its own.</summary>
    public async Task<T> ProjectorAsync<T>(Func<AccessProjector<SampleDbContext>, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<AccessProjector<SampleDbContext>>());
    }

    public Task ProjectorAsync(Func<AccessProjector<SampleDbContext>, Task> work) =>
        ProjectorAsync(async p =>
        {
            await work(p);
            return true;
        });

    public async Task<T> CatalogAsync<T>(Func<IAccessCatalog, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<IAccessCatalog>());
    }

    public async Task<T> QueriesAsync<T>(Func<IAccessQueries, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<IAccessQueries>());
    }

    public async Task<T> DbAsync<T>(Func<SampleDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<SampleDbContext>());
    }

    public Task<List<T>> RowsAsync<T>() where T : class =>
        DbAsync(db => db.Set<T>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));

    public ValueTask DisposeAsync() => Services.DisposeAsync();
}

public class SampleDbContext(DbContextOptions<SampleDbContext> options) : DbContext(options)
{
    /// <summary>The service's own data, written by <see cref="RecordingHandler"/> inside the projection transaction.</summary>
    public DbSet<HandledEvent> HandledEvents => Set<HandledEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<HandledEvent>(e =>
        {
            e.ToTable("handled_event");
            e.HasKey(h => h.Id);
        });
        modelBuilder.ApplyAccessProjection("access_");
    }
}

public class HandledEvent
{
    public int Id { get; set; }

    public string Hook { get; set; } = string.Empty;

    /// <summary>The classification of a rights change, the path or id of a user group change.</summary>
    public string Key { get; set; } = string.Empty;
}

public sealed class HandlerLog
{
    private readonly Lock _lock = new();
    private readonly List<AccessChanges> _batches = [];

    /// <summary>How many more handler calls throw, to simulate a failing reaction.</summary>
    public int FailuresLeft { get; set; }

    /// <summary>A handler call with a change for which this returns true throws.</summary>
    public Func<object, bool>? FailWhen { get; set; }

    /// <summary>Runs inside every handler call, in its transaction, with the handler's DbContext.</summary>
    public Func<SampleDbContext, AccessChanges, Task>? OnCall { get; set; }

    /// <summary>The handler calls, one per topic and batch that changed something.</summary>
    public List<AccessChanges> Batches
    {
        get
        {
            lock (_lock)
                return [.. _batches];
        }
    }

    /// <summary>The topics of the caught-up calls.</summary>
    public ConcurrentQueue<string> CaughtUp { get; } = new();

    public void Add(AccessChanges changes)
    {
        lock (_lock)
            _batches.Add(changes);
    }

    /// <summary>The changes of all calls; per call the upserted rights, the deleted rights, the upserted groups, the deleted groups.</summary>
    public List<T> Of<T>() => Batches.SelectMany(Changes).OfType<T>().ToList();

    public void Clear()
    {
        lock (_lock)
            _batches.Clear();
    }

    public static IEnumerable<object> Changes(AccessChanges changes) =>
        changes.UpsertedClassificationRights.Cast<object>()
            .Concat(changes.DeletedClassificationRights)
            .Concat(changes.UpsertedUserGroups)
            .Concat(changes.DeletedUserGroups);
}

public sealed class RecordingHandler(SampleDbContext db, HandlerLog log) : IAccessProjectionHandler
{
    public async Task OnBatchAppliedAsync(AccessChanges changes, CancellationToken cancellationToken)
    {
        foreach (var change in HandlerLog.Changes(changes))
        {
            var (hook, key) = change switch
            {
                ClassificationRightsUpsertedChange c => ("RightsUpserted", c.ClassificationIdentifier),
                ClassificationRightsDeletedChange c => ("RightsDeleted", c.ClassificationIdentifier),
                UserGroupUpsertedChange c => ("UserGroupUpserted", c.Path),
                UserGroupDeletedChange c => ("UserGroupDeleted", c.UserGroupId.ToString()),
                _ => throw new ArgumentException(change.GetType().Name),
            };
            db.HandledEvents.Add(new HandledEvent { Hook = hook, Key = key });
        }
        if (log.FailWhen is { } failWhen && HandlerLog.Changes(changes).Any(failWhen))
            throw new InvalidOperationException("Simulated handler failure.");
        if (log.FailuresLeft > 0)
        {
            log.FailuresLeft--;
            throw new InvalidOperationException("Simulated handler failure.");
        }
        if (log.OnCall is { } onCall)
            await onCall(db, changes);
        log.Add(changes);
    }

    public Task OnCaughtUpAsync(string topic, CancellationToken cancellationToken)
    {
        log.CaughtUp.Enqueue(topic);
        return Task.CompletedTask;
    }
}

/// <summary>Keeps every log message of Information and above.</summary>
public sealed class LogCapture : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void Dispose()
    {
    }

    private sealed class Logger(LogCapture owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                owner.Messages.Enqueue(formatter(state, exception));
        }
    }
}

internal static class TestEvents
{
    public static readonly Guid UseCase1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid UseCase2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid Planners = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    public static readonly Guid Facility = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    public static readonly Guid Lighting = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    public const string Wall = "IfcWall";
    public const string Door = "IfcDoor";
    public const string Slab = "IfcSlab";
    public const string Beam = "IfcBeam";
    public const string Roof = "IfcRoof";

    public const string FireRating = "Pset_WallCommon.FireRating";
    public const string IsExternal = "Pset_WallCommon.IsExternal";
    public const string Width = "Pset_DoorCommon.Width";

    public static PropertyRightContent Right(string propertyIdentifier, string right) =>
        new() { PropertyIdentifier = propertyIdentifier, Right = right };

    public static ClassificationRightsUpserted Upsert(Guid useCaseId, Guid userGroupId, string classification, params PropertyRightContent[] properties) => new()
    {
        UseCaseId = useCaseId,
        UserGroupId = userGroupId,
        ClassificationIdentifier = classification,
        Properties = properties,
    };

    /// <summary>A tombstone of the rights topic.</summary>
    public static ClassificationRightsDeleted Delete(Guid useCaseId, Guid userGroupId, string classification) =>
        new() { UseCaseId = useCaseId, UserGroupId = userGroupId, ClassificationIdentifier = classification };

    public static UserGroupUpserted Group(Guid id, string path) => new() { UserGroupId = id, Name = path.TrimStart('/'), Path = path };

    /// <summary>A tombstone of the user group topic.</summary>
    public static UserGroupDeleted GroupDeleted(Guid id) => new() { UserGroupId = id };

    public static string Json<T>(T value) => AccessEventJson.Serialize(value);

    /// <summary>The rights rows, e.g. <c>U1 P IfcWall Pset.A=Read,Pset.B=Write</c>, ordered ordinally.</summary>
    public static List<string> Describe(IEnumerable<Entities.ProjectedClassificationRights> rows) =>
        rows.Select(r => $"{Name(r.UseCaseId)} {Name(r.UserGroupId)} {r.ClassificationIdentifier} {string.Join(",", r.Properties.Select(p => $"{p.PropertyIdentifier}={p.Right}"))}")
            .Order(StringComparer.Ordinal)
            .ToList();

    public static string Name(Guid id) =>
        id == UseCase1 ? "U1" : id == UseCase2 ? "U2" : id == Planners ? "P" : id == Facility ? "F" : id == Lighting ? "L" : id.ToString();

    /// <summary>The decoded message of an event, as the reader passes it to the projector.</summary>
    public static AccessMessage Message(AccessEvent accessEvent) => AccessMessage.From(accessEvent);

    /// <summary>Classification identifiers that sort after the ones above.</summary>
    public static List<string> Classifications(int count, int start = 0) =>
        Enumerable.Range(start, count).Select(i => $"IfcX{i:D5}").ToList();

    /// <summary>User group ids that sort after the ones above.</summary>
    public static List<Guid> GroupIds(int count, int start = 0) =>
        Enumerable.Range(start, count).Select(i => Guid.Parse($"d0000000-0000-0000-0000-{i:D12}")).ToList();
}
