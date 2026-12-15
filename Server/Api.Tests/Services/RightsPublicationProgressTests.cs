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
using Gaeco.Access.Api.Services.Publishing;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Services;

/// <summary>The publication of the rights as a stream of the progress hub.</summary>
public class RightsPublicationProgressTests
{
    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Group = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void EveryChangeOfTheStream_RaisesChanged_AfterIt()
    {
        var progress = new RightsPublicationProgress();
        var seen = new List<ConsumptionProgressDTO>();
        progress.Changed += (_, _) => seen.Add(progress.Stream());

        progress.Preparing(UseCase, Group);
        progress.Prepared();
        progress.Begin(UseCase, Group, 1, 0);
        progress.Advance();
        progress.End();
        progress.EndBatch();
        progress.Failed(UseCase, Group);
        progress.Succeeded(UseCase, Group);
        progress.Succeeded(UseCase, Group);

        seen.Count.ShouldBe(8);
        seen[0].Preparing.ShouldBeTrue();
        seen[3].Applied.ShouldBe(1);
        seen[6].Retrying.ShouldBeTrue();
        seen[7].Retrying.ShouldBeFalse();
    }

    [Fact]
    public void BeforeAnyPublication_IsCaughtUp()
    {
        new RightsPublicationProgress().Stream().ShouldBe(new ConsumptionProgressDTO("rights", 0, 0, null, false));
    }

    [Fact]
    public void WhilePublishing_CountsTheClassesLeftAndSent_ThenKeepsTheSizeOfTheLastPair()
    {
        var progress = new RightsPublicationProgress();

        progress.Begin(UseCase, Group, 3, 0);
        progress.Advance();
        var during = progress.Stream();
        progress.Advance();
        progress.Advance();
        progress.End();
        var betweenPairs = progress.Stream();
        progress.EndBatch();

        during.ShouldBe(new ConsumptionProgressDTO("rights", 2, 1, $"{UseCase}/{Group}", false, BatchOpen: true, BatchEvents: 1));
        betweenPairs.ShouldBe(new ConsumptionProgressDTO("rights", 0, 3, $"{UseCase}/{Group}", false, BatchOpen: true, BatchEvents: 3));
        progress.Stream().ShouldBe(new ConsumptionProgressDTO("rights", 0, 3, $"{UseCase}/{Group}", false));
        progress.Current.ShouldBeNull();
    }

    [Fact]
    public void WhilePreparing_NamesThePair_UntilItIsPrepared()
    {
        var progress = new RightsPublicationProgress();
        var other = Guid.NewGuid();
        progress.Begin(UseCase, Group, 1, 0);
        progress.Advance();
        progress.End();

        progress.Preparing(UseCase, other);
        var preparing = progress.Stream();
        progress.Prepared();

        preparing.ShouldBe(new ConsumptionProgressDTO("rights", 0, 1, $"{UseCase}/{other}", false, BatchOpen: true, BatchEvents: 1, Preparing: true));
        progress.Stream().ShouldBe(new ConsumptionProgressDTO("rights", 0, 1, $"{UseCase}/{Group}", false, BatchOpen: true, BatchEvents: 1));
    }

    [Fact]
    public void TheEventsOfATransaction_AddUpOverItsPairs()
    {
        var progress = new RightsPublicationProgress();
        var other = Guid.NewGuid();

        progress.Begin(UseCase, Group, 2, 0);
        progress.Advance();
        progress.Advance();
        progress.End();
        progress.Begin(UseCase, other, 5, 2);
        progress.Advance();

        var stream = progress.Stream();
        stream.BatchEvents.ShouldBe(3);
        stream.Pending.ShouldBe(4);
        stream.Applied.ShouldBe(1);
    }

    [Fact]
    public void AFailedPair_WaitsLongerAfterEachFailure_AndIsRetrying_UntilPublished()
    {
        var progress = new RightsPublicationProgress();

        var first = progress.Failed(UseCase, Group);
        var second = progress.Failed(UseCase, Group);
        var failed = progress.Stream();
        var dueWhileWaiting = progress.IsDue(UseCase, Group);
        progress.Succeeded(UseCase, Group);

        first.ShouldBe((1, RightsPublicationProgress.FirstRetryDelay));
        second.ShouldBe((2, 2 * RightsPublicationProgress.FirstRetryDelay));
        failed.Retrying.ShouldBeTrue();
        dueWhileWaiting.ShouldBeFalse();
        progress.IsDue(UseCase, Group).ShouldBeTrue();
        progress.Stream().Retrying.ShouldBeFalse();
    }

    [Fact]
    public void TheWaitAfterAFailure_StopsGrowingAtTheMaximum()
    {
        var progress = new RightsPublicationProgress();

        for (var i = 0; i < 20; i++)
            progress.Failed(UseCase, Group);

        progress.Failed(UseCase, Group).Delay.ShouldBe(RightsPublicationProgress.MaxRetryDelay);
    }

    [Fact]
    public void NextRetry_IsWhenTheFirstPairNotDueYetIsDue_AndNoneWithoutOne()
    {
        var progress = new RightsPublicationProgress();
        var other = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var before = DateTimeOffset.UtcNow;
        progress.NextRetry(after: before).ShouldBeNull();

        progress.Failed(UseCase, Group);
        progress.Failed(UseCase, other);
        progress.Failed(UseCase, other);
        var first = progress.NextRetry(after: before);
        var second = progress.NextRetry(after: first!.Value);
        var none = progress.NextRetry(after: before + 3 * RightsPublicationProgress.FirstRetryDelay);
        progress.Succeeded(UseCase, Group);
        progress.Succeeded(UseCase, other);

        first.Value.ShouldBeInRange(before + RightsPublicationProgress.FirstRetryDelay, DateTimeOffset.UtcNow + RightsPublicationProgress.FirstRetryDelay);
        second!.Value.ShouldBeGreaterThanOrEqualTo(before + 2 * RightsPublicationProgress.FirstRetryDelay);
        none.ShouldBeNull();
        progress.NextRetry(after: before).ShouldBeNull();
    }
}
