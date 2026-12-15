// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Services;

/// <summary>
/// Tests of <see cref="UseCaseCleanupHostedService"/> on PostgreSQL: rights of deleted use cases removed
/// in chunks, unknown use cases only after the grace period and only while the projection is caught up;
/// rounds at the start, on the signal, when the projection has caught up, at the next deadline and
/// after a failure, and none while idle.
/// </summary>
public class UseCaseCleanupTests : IClassFixture<PostgresFixture>
{
    private static readonly Guid FireProtection = Guid.Parse("6f1c0000-0000-0000-0000-000000000001");
    private static readonly Guid Energy = Guid.Parse("6f1c0000-0000-0000-0000-000000000002");
    private static readonly Guid Leftover = Guid.Parse("6f1c0000-0000-0000-0000-000000000003");
    private static readonly Guid Planners = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");
    private static readonly Guid Owners = Guid.Parse("a0000000-0000-0000-0000-000000000002");

    private readonly PostgresFixture _fixture;

    public UseCaseCleanupTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeletedUseCase_LosesItsRightsInChunks_OthersStay()
    {
        // Arrange — more rights than one chunk, in two user groups
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection), Upserted(Energy));
        await SeedRightsAsync(FireProtection, Planners, UseCaseCleanupRepository.Chunk + 1200);
        await SeedRightsAsync(FireProtection, Owners, 10);
        await SeedRightsAsync(Energy, Planners, 10);
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Act
        var cleaned = await CleanUpAsync(services);

        // Assert
        cleaned.ShouldBe(new UseCaseCleanupRound(1, null));
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Energy, 10)));
        (await CleanupsAsync()).ShouldBe([(FireProtection, true)]);
        (await CleanUpAsync(services)).ShouldBe(new UseCaseCleanupRound(0, null));
    }

    [Fact]
    public async Task DeletedUseCase_RulesSavedInTheRaceAreRemovedAsWell()
    {
        // Arrange — a save that checked before the deletion committed
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection));
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });
        await SeedRuleAsync(FireProtection, Planners);
        await SeedRightsAsync(FireProtection, Planners, 3);

        // Act
        await CleanUpAsync(services);

        // Assert
        (await RightsPerUseCaseAsync()).ShouldBeEmpty();
        (await RuleCountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task DeletedUseCase_WithRightsOnTheTopic_RequestsTheirPublication()
    {
        // Arrange — deleted before this version: no request left, the topic still has a classification
        await using var services = await _fixture.CreateServicesAsync();
        await SeedRightsAsync(Leftover, Planners, 3);
        await using (var db = _fixture.CreateContext())
        {
            db.ClassificationRightsPublications.Add(new ClassificationRightsPublication(Leftover, Owners, "IfcWall"));
            await db.SaveChangesAsync(Ct);
            await db.Database.ExecuteSqlAsync($"INSERT INTO use_case_cleanup (use_case_id, deleted, since) VALUES ({Leftover}, true, now())", Ct);
        }

        // Act
        await CleanUpAsync(services);
        await CleanUpAsync(services);

        // Assert — requested once
        (await RightsPerUseCaseAsync()).ShouldBeEmpty();
        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.Select(r => new { r.UseCaseId, r.UserGroupId }).ToListAsync(Ct))
            .ShouldBe([new { UseCaseId = Leftover, UserGroupId = Owners }]);
    }

    [Fact]
    public async Task UnknownUseCase_KeepsItsRightsUntilTheGracePeriodPassed()
    {
        // Arrange — rights and rules of a use case the caught-up projection does not hold
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(Energy));
        await SeedRightsAsync(Leftover, Planners, 20);
        await SeedRuleAsync(Leftover, Owners);
        await SeedRightsAsync(Energy, Planners, 5);

        // Act — first seen
        var first = await CleanUpAsync(services);

        // Assert — the next round is due when the grace period ends
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Leftover, 20), (Energy, 5)));
        (await CleanupsAsync()).ShouldBe([(Leftover, false)]);
        first!.NextDeadline!.Value.ShouldBeInRange(UseCaseCleanupHostedService.UnknownGrace - TimeSpan.FromMinutes(1), UseCaseCleanupHostedService.UnknownGrace);

        // Act — unknown for longer than the grace period
        await AgeCleanupsAsync(UseCaseCleanupHostedService.UnknownGrace + TimeSpan.FromSeconds(1));
        var second = await CleanUpAsync(services);

        // Assert
        second.ShouldBe(new UseCaseCleanupRound(1, null));
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Energy, 5)));
        (await RuleCountAsync()).ShouldBe(0);
        (await CleanupsAsync()).ShouldBe([(Leftover, true)]);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("rebuilding")]
    [InlineData("starting")]
    public async Task UnknownUseCase_IsNotTrackedWhileTheProjectionIsNotCaughtUp(string state)
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        services.GetRequiredService<ProjectionProgressStub>().UseCases = state switch
        {
            "pending" => TestProgress.UseCases(caughtUp: false, pending: 3),
            "rebuilding" => TestProgress.UseCases(caughtUp: false, rebuilding: true),
            _ => new UseCaseProjectionProgress(),
        };
        await SeedRightsAsync(Leftover, Planners, 5);
        await using (var db = _fixture.CreateContext())
            await db.Database.ExecuteSqlAsync($"INSERT INTO use_case_cleanup (use_case_id, deleted, since) VALUES ({Energy}, false, now() - interval '1 hour')", Ct);
        await SeedRightsAsync(Energy, Planners, 5);

        // Act
        var round = await CleanUpAsync(services);

        // Assert — neither tracked nor taken for deleted; the next round comes when the projection has caught up
        round.ShouldBe(new UseCaseCleanupRound(0, null));
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Leftover, 5), (Energy, 5)));
        (await CleanupsAsync()).ShouldBe([(Energy, false)]);
    }

    [Fact]
    public async Task UnknownUseCase_ThatArrives_KeepsItsRights()
    {
        // Arrange — rights saved before the use case's event arrived, seen unknown long ago
        await using var services = await _fixture.CreateServicesAsync();
        await SeedRightsAsync(FireProtection, Planners, 5);
        await CleanUpAsync(services);
        await AgeCleanupsAsync(TimeSpan.FromHours(1));

        // Act
        await ApplyAsync(services, Upserted(FireProtection));
        await CleanUpAsync(services);

        // Assert
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((FireProtection, 5)));
        (await CleanupsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Removal_LeavesAUseCaseTheProjectionHoldsAgain()
    {
        // Arrange — a record of a deletion while the use case is back, as in a removal racing its creation
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(FireProtection));
        await SeedRightsAsync(FireProtection, Planners, 5);
        await SeedRuleAsync(FireProtection, Planners);

        // Act
        await using var scope = services.CreateAsyncScope();
        var removed = await scope.ServiceProvider.GetRequiredService<IUseCaseCleanupRepository>().RemoveAsync(FireProtection, Ct);

        // Assert
        removed.ShouldBe(new UseCaseRemoval(0, 0));
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((FireProtection, 5)));
        (await RuleCountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Round_IsSkippedWhileAnotherInstanceCleansUp()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await using var other = services.CreateAsyncScope();
        await using var otherLock = await other.ServiceProvider.GetRequiredService<IUseCaseCleanupRepository>().TryLockAsync(Ct);
        otherLock.ShouldNotBeNull();

        // Act + Assert
        (await CleanUpAsync(services)).ShouldBeNull();
    }

    [Fact]
    public async Task Round_WithNothingUnknown_HasNoDeadline()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        await ApplyAsync(services, Upserted(Energy));
        await SeedRightsAsync(Energy, Planners, 5);

        // Act + Assert — the service waits for the signal only
        (await CleanUpAsync(services)).ShouldBe(new UseCaseCleanupRound(0, null));
    }

    [Fact]
    public async Task Round_ThatRemovedAUseCase_WakesThePublicationUp()
    {
        // Arrange
        await using var services = await _fixture.CreateServicesAsync();
        var publication = services.GetRequiredService<AccessRightsPublicationSignal>();
        await CleanUpAsync(services);
        (await publication.WaitAsync(TimeSpan.FromMilliseconds(100), Ct)).ShouldBeFalse();
        await ApplyAsync(services, Upserted(FireProtection));
        await SeedRightsAsync(FireProtection, Planners, 3);
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Act
        await CleanUpAsync(services);

        // Assert
        (await publication.WaitAsync(TimeSpan.FromSeconds(1), Ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Service_CleansUpAtTheStart_ThenSendsNothingWhileIdle()
    {
        // Arrange — a deletion before the start
        var commands = new CommandCounter();
        await using var services = await CreateServicesAsync(commands);
        await ApplyAsync(services, Upserted(FireProtection), Upserted(Energy));
        await SeedRightsAsync(FireProtection, Planners, 3);
        await SeedRightsAsync(Energy, Planners, 3);
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Act
        await using var service = await StartAsync(services, commands);

        // Assert
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Energy, 3)));
        var afterStart = commands.Count;
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        commands.Count.ShouldBe(afterStart);
    }

    [Fact]
    public async Task Service_CleansUpWhenTheUseCaseProjectionHasCaughtUp()
    {
        // Arrange — a deletion after the start round
        var commands = new CommandCounter();
        await using var services = await CreateServicesAsync(commands);
        var progress = services.GetRequiredService<ProjectionProgressStub>();
        await using var service = await StartAsync(services, commands);
        await ApplyAsync(services, Upserted(FireProtection));
        await SeedRightsAsync(FireProtection, Planners, 3);
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((FireProtection, 3)));

        // Act — the reader applied the deletion and reaches the end
        progress.ReportUseCases(TestProgress.UseCases(caughtUp: false, pending: 1));
        progress.ReportUseCases(TestProgress.UseCases());

        // Assert
        await EventuallyAsync(async () => (await RightsPerUseCaseAsync()).Count == 0);
    }

    [Fact]
    public async Task Service_CleansUpOnTheSignal()
    {
        // Arrange — rights of a use case recorded as deleted after the start round, without a wake-up
        var commands = new CommandCounter();
        await using var services = await CreateServicesAsync(commands);
        await using var service = await StartAsync(services, commands);
        await SeedRightsAsync(Leftover, Planners, 3);
        await using (var db = _fixture.CreateContext())
            await db.Database.ExecuteSqlAsync($"INSERT INTO use_case_cleanup (use_case_id, deleted, since) VALUES ({Leftover}, true, now())", Ct);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Leftover, 3)));

        // Act
        services.GetRequiredService<UseCaseCleanupSignal>().Notify();

        // Assert
        await EventuallyAsync(async () => (await RightsPerUseCaseAsync()).Count == 0);
    }

    [Fact]
    public async Task Service_TakesAnUnknownUseCaseForDeletedAtItsDeadline()
    {
        // Arrange — unknown for a few seconds less than the grace period
        await using var services = await _fixture.CreateServicesAsync();
        await SeedRightsAsync(Leftover, Planners, 3);
        await using (var db = _fixture.CreateContext())
        {
            var since = UseCaseCleanupHostedService.UnknownGrace - TimeSpan.FromSeconds(3);
            await db.Database.ExecuteSqlAsync($"INSERT INTO use_case_cleanup (use_case_id, deleted, since) VALUES ({Leftover}, false, now() - {since})", Ct);
        }

        // Act
        await using var service = await StartAsync(services);

        // Assert — kept at first, removed at the deadline without a wake-up
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        (await RightsPerUseCaseAsync()).ShouldBe(Rights((Leftover, 3)));
        await EventuallyAsync(async () => (await RightsPerUseCaseAsync()).Count == 0);
        (await CleanupsAsync()).ShouldBe([(Leftover, true)]);
    }

    [Fact]
    public async Task Service_RetriesAFailedRound()
    {
        // Arrange — the first round cannot reach the database
        var failures = new FailingLocks(1);
        await using var services = await _fixture.CreateServicesAsync(s => s.AddScoped<IUseCaseCleanupRepository>(p =>
            new FailingCleanupRepository(new UseCaseCleanupRepository(p.GetRequiredService<AccessRightDbContext>()), failures)));
        await ApplyAsync(services, Upserted(FireProtection));
        await SeedRightsAsync(FireProtection, Planners, 3);
        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = FireProtection });

        // Act
        await using var service = await StartAsync(services);

        // Assert — tried again after the first retry delay, without a wake-up
        await EventuallyAsync(async () => (await RightsPerUseCaseAsync()).Count == 0, UseCaseCleanupHostedService.FirstRetryDelay * 3);
        failures.Left.ShouldBe(0);
    }

    /// <summary>The services with <paramref name="commands"/> counting what their DbContexts send.</summary>
    private Task<ServiceProvider> CreateServicesAsync(CommandCounter commands) =>
        _fixture.CreateServicesAsync(s => s.ConfigureDbContext<AccessRightDbContext>(o => o.AddInterceptors(commands)));

    /// <summary>
    /// The hosted service, started; with <paramref name="commands"/> once its start round is done.
    /// Disposing it stops it.
    /// </summary>
    private static async Task<RunningService> StartAsync(IServiceProvider services, CommandCounter? commands = null)
    {
        var before = commands?.Count;
        var service = ActivatorUtilities.CreateInstance<UseCaseCleanupHostedService>(services);
        await service.StartAsync(Ct);
        if (commands is not null)
        {
            await EventuallyAsync(() => Task.FromResult(commands.Count > before));
            await commands.WaitUntilQuietAsync(Ct);
        }
        return new RunningService(service);
    }

    /// <summary>Waits until <paramref name="condition"/> holds, checked every 200 ms; fails after <paramref name="timeout"/>, 10 s by default.</summary>
    private static async Task EventuallyAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!await condition())
        {
            (DateTime.UtcNow < deadline).ShouldBeTrue("The condition did not hold in time.");
            await Task.Delay(200, Ct);
        }
    }

    private sealed class RunningService(UseCaseCleanupHostedService service) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await service.StopAsync(CancellationToken.None);
            service.Dispose();
        }
    }

    /// <summary>How many more locks of <see cref="FailingCleanupRepository"/> fail.</summary>
    private sealed class FailingLocks(int count)
    {
        private readonly Lock _lock = new();

        public int Left
        {
            get
            {
                lock (_lock)
                    return count;
            }
        }

        public bool Fail()
        {
            lock (_lock)
            {
                if (count == 0)
                    return false;
                count--;
                return true;
            }
        }
    }

    /// <summary>The cleanup repository, whose lock fails as long as <see cref="FailingLocks"/> says so.</summary>
    private sealed class FailingCleanupRepository(UseCaseCleanupRepository inner, FailingLocks failures) : IUseCaseCleanupRepository
    {
        public Task<int> MarkDeletedAsync(Guid useCaseId, CancellationToken cancellationToken = default) => inner.MarkDeletedAsync(useCaseId, cancellationToken);

        public Task<UseCaseRemoval?> ForgetAsync(Guid useCaseId, CancellationToken cancellationToken = default) => inner.ForgetAsync(useCaseId, cancellationToken);

        public Task<UnknownUseCases> TrackUnknownAsync(TimeSpan grace, CancellationToken cancellationToken = default) => inner.TrackUnknownAsync(grace, cancellationToken);

        public Task<IReadOnlyList<Guid>> GetPendingAsync(CancellationToken cancellationToken = default) => inner.GetPendingAsync(cancellationToken);

        public Task<UseCaseRemoval> RemoveAsync(Guid useCaseId, CancellationToken cancellationToken = default) => inner.RemoveAsync(useCaseId, cancellationToken);

        public Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken = default) =>
            failures.Fail() ? throw new InvalidOperationException("Simulated database outage.") : inner.TryLockAsync(cancellationToken);
    }

    private static Task<UseCaseCleanupRound?> CleanUpAsync(IServiceProvider services) =>
        ActivatorUtilities.CreateInstance<UseCaseCleanupHostedService>(services).CleanUpAsync(Ct);

    private static async Task ApplyAsync(IServiceProvider services, params UseCaseEvent[] useCaseEvents)
    {
        foreach (var useCaseEvent in useCaseEvents)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCaseEvent, Ct);
        }
    }

    private async Task SeedRightsAsync(Guid useCaseId, Guid userGroupId, int count)
    {
        await using var db = _fixture.CreateContext();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO accessright (id, name, guideline_classification_id, usergroup_id, usecase_id, guidline_classification_property_id, "right")
            SELECT gen_random_uuid()::text, 'p' || i, 'IfcWall', {userGroupId}, {useCaseId}, 'p' || i, 2
            FROM generate_series(1, {count}) AS i
            """, Ct);
    }

    private async Task SeedRuleAsync(Guid useCaseId, Guid userGroupId)
    {
        await using var db = _fixture.CreateContext();
        db.AccessRules.Add(new AccessRule(useCaseId, userGroupId, AccessRuleTarget.Of(Ifc), PropertyRight.Read));
        await db.SaveChangesAsync(Ct);
    }

    private async Task AgeCleanupsAsync(TimeSpan age)
    {
        await using var db = _fixture.CreateContext();
        await db.Database.ExecuteSqlAsync($"UPDATE use_case_cleanup SET since = since - {age}", Ct);
    }

    private async Task<List<(Guid UseCaseId, int Count)>> RightsPerUseCaseAsync()
    {
        await using var read = _fixture.CreateContext();
        var counts = await read.AccessRights.GroupBy(a => a.UseCaseId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(Ct);
        return Rights(counts.Select(c => (c.Key, c.Count)).ToArray());
    }

    private static List<(Guid UseCaseId, int Count)> Rights(params (Guid UseCaseId, int Count)[] counts) =>
        counts.OrderBy(c => c.UseCaseId).ToList();

    private async Task<int> RuleCountAsync()
    {
        await using var read = _fixture.CreateContext();
        return await read.AccessRules.CountAsync(Ct);
    }

    private async Task<List<(Guid UseCaseId, bool Deleted)>> CleanupsAsync()
    {
        await using var read = _fixture.CreateContext();
        var cleanups = await read.UseCaseCleanups.AsNoTracking().Select(c => new { c.UseCaseId, c.Deleted }).ToListAsync(Ct);
        return cleanups.Select(c => (c.UseCaseId, c.Deleted)).ToList();
    }

    private static UseCaseUpserted Upserted(Guid useCaseId) => new() { UseCaseId = useCaseId, Name = useCaseId.ToString() };
}
