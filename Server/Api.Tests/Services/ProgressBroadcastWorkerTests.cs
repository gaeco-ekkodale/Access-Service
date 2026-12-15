// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Api.Hubs;
using Gaeco.Access.Api.Services;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Services;

public class ProgressBroadcastWorkerTests
{
    private readonly IGuidelineProjectionProgress _guidelines = Substitute.For<IGuidelineProjectionProgress>();
    private readonly IUseCaseProjectionProgress _useCases = Substitute.For<IUseCaseProjectionProgress>();
    private readonly IClientProxy _clients = Substitute.For<IClientProxy>();
    private readonly List<IReadOnlyList<ConsumptionProgressDTO>> _sent = [];

    public ProgressBroadcastWorkerTests()
    {
        _guidelines.Current.Returns(new GuidelineProjectionProgress());
        _useCases.Current.Returns(new UseCaseProjectionProgress());
        _clients.SendCoreAsync(ProgressHub.ProgressChangedEvent, Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lock (_sent)
                    _sent.Add((IReadOnlyList<ConsumptionProgressDTO>)call.Arg<object?[]>()[0]!);
                return Task.CompletedTask;
            });
    }

    [Fact]
    public void Snapshot_MapsEveryProjection()
    {
        _guidelines.Current.Returns(TestProgress.Guidelines(caughtUp: false, pending: 5, rebuilding: true, position: 42));
        _useCases.Current.Returns(TestProgress.UseCases(caughtUp: false, pending: 2, position: 17));

        var snapshot = new ConsumptionProgress(_guidelines, _useCases, new RightsPublicationProgress()).Snapshot();

        snapshot.ShouldBe(
        [
            new ConsumptionProgressDTO("guidelines", 5, 42, null, false, Rereading: true),
            new ConsumptionProgressDTO("useCases", 2, 17, null, false),
            new ConsumptionProgressDTO("rights", 0, 0, null, false),
        ]);
    }

    [Fact]
    public async Task ExecuteAsync_SendsWhenAStreamReportsAChange()
    {
        var rights = new RightsPublicationProgress();
        await using var worker = await StartAsync(rights);

        // Changed, but not reported: nothing is sent, nothing is compared on a timer.
        _guidelines.Current.Returns(TestProgress.Guidelines(caughtUp: false, pending: 2));
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);
        Sent().ShouldBeEmpty();

        rights.Preparing(UseCase, Group);
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        var sent = Sent().ShouldHaveSingleItem();
        sent[0].ShouldBe(new ConsumptionProgressDTO("guidelines", 2, 0, null, false));
        sent[2].ShouldBe(new ConsumptionProgressDTO("rights", 0, 0, $"{UseCase}/{Group}", false, Preparing: true));
    }

    [Fact]
    public async Task ExecuteAsync_GuidelinesReportAChange_SendsOneMessage()
    {
        await using var worker = await StartAsync(new RightsPublicationProgress());

        _guidelines.Current.Returns(TestProgress.Guidelines(caughtUp: false, pending: 2, position: 7));
        _guidelines.Changed += Raise.Event();
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        var sent = Sent().ShouldHaveSingleItem();
        sent[0].ShouldBe(new ConsumptionProgressDTO("guidelines", 2, 7, null, false));
    }

    [Fact]
    public async Task ExecuteAsync_UseCasesReportAChange_SendsOneMessage()
    {
        await using var worker = await StartAsync(new RightsPublicationProgress());

        _useCases.Current.Returns(TestProgress.UseCases(caughtUp: false, pending: 3, position: 5));
        _useCases.Changed += Raise.Event();
        await WaitUntilAsync(() => Sent().Count == 1);
        await Task.Delay(ProgressBroadcastWorker.Interval * 3, TestContext.Current.CancellationToken);

        var sent = Sent().ShouldHaveSingleItem();
        sent[1].ShouldBe(new ConsumptionProgressDTO("useCases", 3, 5, null, false));
    }

    [Fact]
    public async Task ExecuteAsync_ReportedWithoutVisibleChange_SendsNothing()
    {
        var rights = new RightsPublicationProgress();
        await using var worker = await StartAsync(rights);

        // Nothing was being prepared: reported, but the state is what was sent.
        rights.Prepared();
        await Task.Delay(ProgressBroadcastWorker.Interval * 2, TestContext.Current.CancellationToken);

        Sent().ShouldBeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_ManyChanges_SendsAtMostOncePerInterval_AndTheLastState()
    {
        var rights = new RightsPublicationProgress();
        await using var worker = await StartAsync(rights);

        rights.Begin(UseCase, Group, total: 1000, batchEvents: 0);
        var started = DateTime.UtcNow;
        for (var i = 0; i < 1000; i++)
        {
            rights.Advance();
            if (i % 100 == 0)
                await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        var elapsed = DateTime.UtcNow - started;
        await WaitUntilAsync(() => Sent().LastOrDefault()?[2].Applied == 1000);

        // The first change goes out at once, then at most one message per interval.
        Sent().Count.ShouldBeLessThanOrEqualTo(2 + (int)(elapsed / ProgressBroadcastWorker.Interval));
        Sent()[^1][2].ShouldBe(new ConsumptionProgressDTO("rights", 0, 1000, $"{UseCase}/{Group}", false, BatchOpen: true, BatchEvents: 1000));
    }

    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Group = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private async Task<RunningWorker> StartAsync(RightsPublicationProgress rights)
    {
        var hub = Substitute.For<IHubContext<ProgressHub>>();
        hub.Clients.All.Returns(_clients);
        var worker = new ProgressBroadcastWorker(new ConsumptionProgress(_guidelines, _useCases, rights), hub, NullLogger<ProgressBroadcastWorker>.Instance);
        await worker.StartAsync(TestContext.Current.CancellationToken);
        // The worker takes its first snapshot and subscribes on a thread of its own.
        await Task.Delay(ProgressBroadcastWorker.Interval, TestContext.Current.CancellationToken);
        return new RunningWorker(worker);
    }

    private sealed class RunningWorker(ProgressBroadcastWorker worker) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await worker.StopAsync(CancellationToken.None);
    }

    private List<IReadOnlyList<ConsumptionProgressDTO>> Sent()
    {
        lock (_sent)
            return [.. _sent];
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition did not become true in time.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
