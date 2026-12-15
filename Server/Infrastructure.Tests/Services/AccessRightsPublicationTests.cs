// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gaeco.Access.Api.Options;
using Gaeco.Access.Api.Producer;
using Gaeco.Access.Api.Services;
using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.Access.Infrastructure.Tests.Repositories;
using Gaeco.Access.Contracts;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;
using Gaeco.UseCase.Projection.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Services;

/// <summary>
/// The publication of the rights and the user groups against an in-memory broker, with the guideline and
/// use case projections backing the rights.
/// </summary>
public class AccessRightsPublicationTests : IClassFixture<PostgresFixture>
{
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");

    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Group = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherGroup = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private readonly PostgresFixture _fixture;
    private readonly FakeBroker _broker = new();

    public AccessRightsPublicationTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The committed messages on the rights topic.</summary>
    private List<StoredMessage> Rights => _broker.Events(AccessTopics.ClassificationRights);

    /// <summary>Every record on the rights topic, transaction markers and aborted messages included.</summary>
    private List<StoredMessage> RightsLog => _broker.Log(AccessTopics.ClassificationRights);

    /// <summary>The committed messages on the user group topic.</summary>
    private List<StoredMessage> Groups => _broker.Events(AccessTopics.UserGroups);

    [Fact]
    public async Task FirstPublish_SendsOneEventPerClassificationRecordsItAndClosesTheRequest()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group,
            Right("IfcWall", "FireRating", PropertyRight.Write),
            Right("IfcWall", "IsExternal", PropertyRight.Read),
            Right("IfcDoor", "Width", PropertyRight.Read),
            Right("IfcSlab", "Depth", PropertyRight.None));

        await PublishRightsAsync(services);

        Rights.Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcDoor")),
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcWall")),
        ]);
        var wall = AccessEventJson.Deserialize<ClassificationRightsUpserted>(Rights[1].Body)!;
        wall.Properties!.Select(p => (p.PropertyIdentifier, p.Right)).ShouldBe([("FireRating", AccessRights.Write), ("IsExternal", AccessRights.Read)]);

        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
        (await PublishedAsync()).ShouldBe(new Dictionary<string, string>
        {
            ["IfcDoor"] = _broker.HashOf(AccessTopics.ClassificationRights, 0),
            ["IfcWall"] = _broker.HashOf(AccessTopics.ClassificationRights, 1),
        });
        var position = await PositionAsync(AccessTopics.ClassificationRights);
        (position.TopicId, position.NextOffset).ShouldBe((_broker.TopicId, 3L));

        // One transaction: both events, then its commit marker.
        RightsLog[2].IsMarker.ShouldBeTrue();
        var headers = Rights[1].Headers;
        headers.Keys.ShouldBe(
            [AccessEventHeaders.SpecVersion, AccessEventHeaders.Type, AccessEventHeaders.Id, AccessEventHeaders.Source, AccessEventHeaders.Time, AccessEventHeaders.ContentType],
            ignoreOrder: true);
        headers[AccessEventHeaders.SpecVersion].ShouldBe("1.0");
        headers[AccessEventHeaders.Type].ShouldBe(AccessEventTypes.ClassificationRightsUpserted);
        headers[AccessEventHeaders.Source].ShouldBe("core-access");
        headers[AccessEventHeaders.ContentType].ShouldBe("application/json");
        Guid.TryParse(headers[AccessEventHeaders.Id], out _).ShouldBeTrue();
        headers[AccessEventHeaders.Id].ShouldNotBe(Rights[0].Headers[AccessEventHeaders.Id]);
        headers[AccessEventHeaders.Time].ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$");
        Encoding.UTF8.GetString(Rights[1].Body!).ShouldStartWith($$"""{"UseCaseId":"{{UseCase}}","UserGroupId":"{{Group}}","ClassificationIdentifier":"IfcWall","Properties":[""");
    }

    [Fact]
    public async Task SeveralPairsPending_AreOneTransaction()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await CommitAsync(services, OtherGroup, Right("IfcDoor", "Width", PropertyRight.Read), Right("IfcWall", "FireRating", PropertyRight.Read));

        var result = await PublishRightsAsync(services);

        result.Published.Count.ShouldBe(2);
        Rights.Count.ShouldBe(3);
        RightsLog.Count(m => m.IsMarker).ShouldBe(1);
        RightsLog[^1].IsMarker.ShouldBeTrue();
    }

    [Fact]
    public async Task NothingChanged_SendsNothing()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishRightsAsync(services);

        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        var result = await PublishRightsAsync(services);

        result.Published.Single().UserGroupId.ShouldBe(Group);
        RightsLog.Count.ShouldBe(2);
        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Rules_AreExpandedFirst_AndOnlyTheClassesWhoseRightsChangedAreSent()
    {
        await using var services = await CreateServicesAsync();
        await CommitRulesAsync(services,
            new AccessRuleChange(AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Read),
            new AccessRuleChange(AccessRuleTarget.Of(Ifc, "IfcDoor"), PropertyRight.Read),
            new AccessRuleChange(AccessRuleTarget.Of(Ifc, "IfcSlab"), PropertyRight.Read));
        await PublishRightsAsync(services);
        Rights.Select(m => m.Key).ShouldBe([Key("IfcDoor"), Key("IfcSlab"), Key("IfcWall")]);

        // A class exception changes one class; a property exception that takes the last right of a class deletes it.
        await CommitRulesAsync(services,
            new AccessRuleChange(AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Write),
            new AccessRuleChange(AccessRuleTarget.Of(Ifc, "IfcDoor", "Width"), PropertyRight.None));
        await PublishRightsAsync(services);

        Rights.Skip(3).Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcWall")),
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcDoor")),
        ]);
        AccessEventJson.Deserialize<ClassificationRightsUpserted>(Rights[3].Body)!.Properties!.ShouldAllBe(p => p.Right == AccessRights.Write);

        // Setting what is already effective changes no right, so nothing is sent.
        await CommitRulesAsync(services, new AccessRuleChange(AccessRuleTarget.Of(Ifc, "IfcSlab"), PropertyRight.Read));
        await PublishRightsAsync(services);
        Rights.Count.ShouldBe(5);
    }

    [Fact]
    public async Task SecondCommit_SendsOnlyTheChangedClassificationAndDeletesTheDroppedOne()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group,
            Right("IfcWall", "FireRating", PropertyRight.Write),
            Right("IfcDoor", "Width", PropertyRight.Read),
            Right("IfcSlab", "Depth", PropertyRight.Read));
        await PublishRightsAsync(services);

        await CommitAsync(services, Group,
            Right("IfcWall", "FireRating", PropertyRight.Write),
            Right("IfcDoor", "Width", PropertyRight.Write));
        await PublishRightsAsync(services);

        Rights.Skip(3).Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcDoor")),
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcSlab")),
        ]);
        // A tombstone: no value, the same headers without content-type.
        Rights[4].Body.ShouldBeNull();
        Rights[4].Headers.Keys.ShouldNotContain(AccessEventHeaders.ContentType);
        Rights[4].Headers[AccessEventHeaders.Source].ShouldBe("core-access");
        (await PublishedAsync()).Keys.ShouldBe(["IfcDoor", "IfcWall"], ignoreOrder: true);
    }

    [Fact]
    public async Task FailedSend_AbortsTheTransactionRecordsNothingOfItAndGoesOnWithTheNextPairInANewOne()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group,
            Right("IfcDoor", "Width", PropertyRight.Read),
            Right("IfcWall", "FireRating", PropertyRight.Write));
        await CommitAsync(services, OtherGroup, Right("IfcDoor", "Width", PropertyRight.Read));
        _broker.FailBeforeStoring = Key("IfcWall");

        var result = await PublishRightsAsync(services);

        result.Failed.Single().Pair.UserGroupId.ShouldBe(Group);
        result.Published.Single().UserGroupId.ShouldBe(OtherGroup);
        await using (var read = _fixture.CreateContext())
            (await read.RightsPublicationRequests.Select(r => r.UserGroupId).Distinct().ToListAsync(Ct)).ShouldBe([Group]);
        // The door went out in an aborted transaction: invisible, and not recorded.
        (await PublishedAsync()).ShouldBeEmpty();
        RightsLog.Select(m => (m.Key, m.IsMarker, m.Aborted)).ShouldBe(
            [(Key("IfcDoor"), false, true), ("", true, false), (Key("IfcDoor", OtherGroup), false, false), ("", true, false)]);
        Rights.Select(m => m.Key).ShouldBe([Key("IfcDoor", OtherGroup)]);

        _broker.FailBeforeStoring = null;
        await PublishRightsAsync(services);
        Rights.Select(m => m.Key).ShouldBe([Key("IfcDoor", OtherGroup), Key("IfcDoor"), Key("IfcWall")]);
        (await PublishedAsync()).Keys.ShouldBe(["IfcDoor", "IfcWall"], ignoreOrder: true);
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(_broker.HighWatermark(AccessTopics.ClassificationRights));
    }

    [Fact]
    public async Task CycleWithNothingToSend_MakesNoBrokerCall()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishUserGroupsAsync(services);
        await PublishRightsAsync(services);
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        var calls = _broker.Calls;

        await PublishUserGroupsAsync(services, checkTopic: false);
        await PublishRightsAsync(services, checkTopic: false);

        _broker.Calls.ShouldBe(calls);
        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task PublicationsAfterEachOther_ReadNothingBack_TheirOffsetsContinueTheRecord()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);
        _broker.Reads.Clear();

        foreach (var right in new[] { PropertyRight.Write, PropertyRight.Read })
        {
            await CommitAsync(services, Group, Right("IfcWall", "FireRating", right));
            await PublishRightsAsync(services, checkTopic: false);
        }

        _broker.Reads.ShouldBeEmpty();
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(6);
    }

    [Fact]
    public async Task TopicRecreatedWhileRunning_IsFoundAtTheNextSend_AbortedAndReadBack()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);

        _broker.Recreate(AccessTopics.ClassificationRights);
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read), Right("IfcDoor", "Width", PropertyRight.Read));
        (await PublishRightsAsync(services, checkTopic: false)).Failed.ShouldBeEmpty();

        // The wall went to offset 0 where 3 was next: aborted, the empty topic read back, everything sent.
        RightsLog[0].Aborted.ShouldBeTrue();
        _broker.Reads.ShouldContain((AccessTopics.ClassificationRights, 0L, 2L));
        Rights.Select(m => m.Key).ShouldBe([Key("IfcDoor"), Key("IfcWall")]);
        var position = await PositionAsync(AccessTopics.ClassificationRights);
        (position.TopicId, position.NextOffset).ShouldBe((_broker.TopicId, _broker.HighWatermark(AccessTopics.ClassificationRights)));
    }

    [Fact]
    public async Task TopicRecreated_ReadsTheEmptyTopicBackAndSendsEverything()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);

        _broker.Recreate(AccessTopics.ClassificationRights);
        await PublishRightsAsync(services);

        Rights.Select(m => m.Key).ShouldBe([Key("IfcDoor"), Key("IfcWall")]);
        var position = await PositionAsync(AccessTopics.ClassificationRights);
        (position.TopicId, position.NextOffset).ShouldBe((_broker.TopicId, 3L));
    }

    [Fact]
    public async Task TopicLostItsLastMessages_SendsWhatItLacksAndDeletesWhatItHasButTheDatabaseNot()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read), Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishRightsAsync(services);

        // Restored from a backup taken after the first publication: the change and the delete are gone.
        _broker.Truncate(AccessTopics.ClassificationRights, 3);
        await PublishRightsAsync(services);

        Rights.Skip(2).Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcWall")),
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcDoor")),
        ]);
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(6);
    }

    [Fact]
    public async Task DatabaseRestoredFromABackup_SendsTheCorrectionsAndDeletesWhatWasGrantedAfterIt()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read), Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);
        await BackUpAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcSlab", "Depth", PropertyRight.Read));
        await PublishRightsAsync(services);
        var end = Rights.Count;

        await RestoreAsync();
        await PublishRightsAsync(services);

        // The topic says: wall changed, door deleted, slab granted. The database: wall and door as before.
        Rights.Skip(end).Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcDoor")),
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcWall")),
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcSlab")),
        ]);
        (await PublishedAsync()).Keys.ShouldBe(["IfcDoor", "IfcWall"], ignoreOrder: true);
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(_broker.HighWatermark(AccessTopics.ClassificationRights));
    }

    [Fact]
    public async Task ForeignMessages_AreReadBackAndSkipped()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);

        _broker.Append(AccessTopics.ClassificationRights, "someone else", "SomethingNewer", "{}");
        await PublishRightsAsync(services);

        Rights.Count.ShouldBe(2);
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(3);
    }

    [Fact]
    public async Task AcknowledgementLost_AbortsAndTheNextCallReadsOnlyTheTailAndSendsItAgain()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));

        // Stored, but the acknowledgement never arrives: the transaction is aborted.
        _broker.FailAfterStoring = Key("IfcWall");
        _broker.Reads.Clear();
        (await PublishRightsAsync(services, checkTopic: false)).Failed.ShouldNotBeEmpty();
        _broker.FailAfterStoring = null;
        await PublishRightsAsync(services, checkTopic: false);

        // The topic grew by the aborted transaction only: read from the recorded end at once, nothing found.
        _broker.Reads.ShouldBe([(AccessTopics.ClassificationRights, 2L, 4L)]);
        Rights.Count.ShouldBe(2);
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(6);
        (await PublishedAsync())["IfcWall"].ShouldBe(_broker.HashOf(AccessTopics.ClassificationRights, 4));
    }

    [Fact]
    public async Task CrashAfterTheCommit_ReadsTheTailAndSendsNothingAgain()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);
        await BackUpAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishRightsAsync(services);

        // The commit went through, but the record of it is lost.
        await RestoreAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishRightsAsync(services);

        Rights.Count.ShouldBe(2);
        (await PublishedAsync())["IfcWall"].ShouldBe(_broker.HashOf(AccessTopics.ClassificationRights, 2));
        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task AcknowledgementOutOfSequence_AbortsAndReadsTheTopicBackInTheSameCall()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read), Right("IfcDoor", "Width", PropertyRight.Read));
        await CommitAsync(services, OtherGroup, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Write));

        // Before the second send the broker is restored from a backup with only the first message.
        _broker.BeforeStoring = key =>
        {
            if (key != Key("IfcWall"))
                return;
            _broker.BeforeStoring = null;
            _broker.Truncate(AccessTopics.ClassificationRights, 1);
        };
        var result = await PublishRightsAsync(services);

        result.Failed.ShouldBeEmpty();
        // Read back, the topic holds the old door only: everything goes again in a new transaction.
        Rights.Skip(1).Select(m => m.Key).ShouldBe([Key("IfcDoor"), Key("IfcWall"), Key("IfcWall", OtherGroup)]);
        RightsLog[^1].IsMarker.ShouldBeTrue();
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(_broker.HighWatermark(AccessTopics.ClassificationRights));
    }

    [Fact]
    public async Task CommitTheBrokerRequiresToAbort_IsAbortedAndAllItsPairsGoAgainInANewTransaction_RecordedOnce()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await CommitAsync(services, OtherGroup, Right("IfcDoor", "Width", PropertyRight.Read));
        _broker.CommitFailures.Enqueue(CommitFailure.RequiresAbort);

        var result = await PublishRightsAsync(services);

        result.Failed.ShouldBeEmpty();
        result.Published.Count.ShouldBe(2);
        // The aborted transaction and its marker, then both pairs again.
        RightsLog.Select(m => (m.IsMarker, m.Aborted)).ShouldBe([(false, true), (false, true), (true, false), (false, false), (false, false), (true, false)]);
        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall"), Key("IfcDoor", OtherGroup)], ignoreOrder: true);
        await using var read = _fixture.CreateContext();
        (await read.ClassificationRightsPublications.CountAsync(Ct)).ShouldBe(2);
        (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(6);
    }

    [Fact]
    public async Task CommitTheBrokerRequiresToAbortEveryTime_ThePairsFailWithNothingRecorded()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        for (var i = 0; i <= AccessRightsPublisher.MaxCommitAborts; i++)
            _broker.CommitFailures.Enqueue(CommitFailure.RequiresAbort);

        var result = await PublishRightsAsync(services);

        result.Published.ShouldBeEmpty();
        result.Failed.Single().Error.ShouldBeOfType<KafkaTransactionAbortedException>();
        Rights.ShouldBeEmpty();
        (await PublishedAsync()).ShouldBeEmpty();
        await using (var read = _fixture.CreateContext())
            (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeTrue();

        await PublishRightsAsync(services);
        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall")]);
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(_broker.HighWatermark(AccessTopics.ClassificationRights));
    }

    [Theory]
    [InlineData(CommitFailure.UnknownCommitted)]
    [InlineData(CommitFailure.UnknownAborted)]
    public async Task CommitOutcomeUnknown_RecordsNothing_AndTheNextCycleReadsTheTopicBackFirst(CommitFailure failure)
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        _broker.CommitFailures.Enqueue(failure);

        await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => TryPublishRightsAsync(services, checkTopic: false));

        (await PublishedAsync())["IfcWall"].ShouldBe(_broker.HashOf(AccessTopics.ClassificationRights, 0));
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(2);
        await using (var read = _fixture.CreateContext())
            (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeTrue();

        // The next cycle initializes a producer and compares the topic with the record before it sends.
        var initializations = _broker.Initializations;
        _broker.Reads.Clear();
        await PublishRightsAsync(services, checkTopic: true);

        _broker.Initializations.ShouldBe(initializations + 1);
        _broker.Reads.ShouldBe([(AccessTopics.ClassificationRights, 2L, 4L)]);
        // A committed write is taken from the topic; one that did not commit goes again.
        Rights.Count.ShouldBe(2);
        (await PublishedAsync())["IfcWall"].ShouldBe(_broker.HashOf(AccessTopics.ClassificationRights, failure == CommitFailure.UnknownCommitted ? 2 : 4));
        (await PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(_broker.HighWatermark(AccessTopics.ClassificationRights));
        await using (var read = _fixture.CreateContext())
            (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task FailedSend_AndTheAbortFails_RecordsNothingAndFailsTheCall()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await CommitAsync(services, OtherGroup, Right("IfcDoor", "Width", PropertyRight.Read));
        _broker.FailBeforeStoring = Key("IfcWall");
        _broker.FailAbort = true;

        await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => TryPublishRightsAsync(services));

        Rights.ShouldBeEmpty();
        await using (var read = _fixture.CreateContext())
        {
            (await read.ClassificationRightsPublications.AnyAsync(Ct)).ShouldBeFalse();
            (await read.RightsPublicationRequests.Select(r => r.UserGroupId).Distinct().CountAsync(Ct)).ShouldBe(2);
        }

        _broker.FailBeforeStoring = null;
        _broker.FailAbort = false;
        await PublishRightsAsync(services);
        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall"), Key("IfcDoor", OtherGroup)], ignoreOrder: true);
    }

    [Fact]
    public async Task RightsTheProjectionsDoNotBack_AreNotPublished()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group,
            Right("IfcWall", "FireRating", PropertyRight.Write),
            Right("IfcWall", "Unknown", PropertyRight.Write),
            Right("IfcWindow", "Width", PropertyRight.Read));
        await CommitAsync(services, Group, Guid.NewGuid(), Right("IfcDoor", "Width", PropertyRight.Read));

        await PublishRightsAsync(services);

        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall")]);
        var wall = AccessEventJson.Deserialize<ClassificationRightsUpserted>(Rights.Single().Body)!;
        wall.Properties!.Select(p => p.PropertyIdentifier).ShouldBe(["FireRating"]);
    }

    [Fact]
    public async Task ProjectionsNotCaughtUp_PublishNothing()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        var progress = services.GetRequiredService<ProjectionProgressStub>();
        var guidelinesCaughtUp = progress.Guidelines;
        var useCasesCaughtUp = progress.UseCases;

        foreach (var (name, guidelines, useCases) in new[]
        {
            ("guidelines starting", new GuidelineProjectionProgress(), TestProgress.UseCases(caughtUp: false, pending: 1)),
            ("guidelines pending", TestProgress.Guidelines(caughtUp: false, pending: 3), new UseCaseProjectionProgress()),
            ("guidelines pending, use cases caught up", TestProgress.Guidelines(caughtUp: false, pending: 3), useCasesCaughtUp),
            ("guidelines rebuilding", TestProgress.Guidelines(caughtUp: false, pending: 3, rebuilding: true), useCasesCaughtUp),
        })
        {
            progress.Guidelines = guidelines;
            progress.UseCases = useCases;
            (await TryPublishRightsAsync(services)).ShouldBeNull(name);
            Rights.ShouldBeEmpty(name);
        }

        progress.Guidelines = guidelinesCaughtUp;
        await PublishRightsAsync(services);

        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall")]);
        await using var read = _fixture.CreateContext();
        (await read.RightsPublicationRequests.AnyAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task ProjectionsBehindAfterTheyCaughtUpOnce_PublishNothingUntilTheyCaughtUpAgain()
    {
        await using var services = await CreateServicesAsync();
        var progress = services.GetRequiredService<ProjectionProgressStub>();
        var guidelinesCaughtUp = progress.Guidelines;
        var useCasesCaughtUp = progress.UseCases;
        await PublishRightsAsync(services);

        // A guideline publication is being applied: the projection may hold part of it.
        progress.Guidelines = TestProgress.Guidelines(caughtUp: false, pending: 50_000);
        progress.UseCases = new UseCaseProjectionProgress();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        (await TryPublishRightsAsync(services)).ShouldBeNull();
        Rights.ShouldBeEmpty();

        progress.Guidelines = guidelinesCaughtUp;
        progress.UseCases = useCasesCaughtUp;
        await PublishRightsAsync(services);

        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall")]);
    }

    [Fact]
    public async Task Progress_CountsTheClassesOfThePairBeingSent()
    {
        await using var services = await CreateServicesAsync();
        var progress = services.GetRequiredService<RightsPublicationProgress>();
        var projections = services.GetRequiredService<ProjectionProgressStub>();
        var caughtUp = projections.Guidelines;
        await CommitAsync(services, Group,
            Right("IfcWall", "FireRating", PropertyRight.Write),
            Right("IfcDoor", "Width", PropertyRight.Read));

        projections.Guidelines = TestProgress.Guidelines(caughtUp: false, pending: 3);
        (await TryPublishRightsAsync(services)).ShouldBeNull();

        projections.Guidelines = caughtUp;
        var whileSending = new List<PairPublication?>();
        var batchWhileSending = new List<(bool Open, long Events)>();
        _broker.BeforeStoring = _ =>
        {
            whileSending.Add(progress.Current);
            var stream = progress.Stream();
            batchWhileSending.Add((stream.BatchOpen, stream.BatchEvents));
        };
        await PublishRightsAsync(services);

        whileSending.ShouldBe([new PairPublication(UseCase, Group, 0, 2), new PairPublication(UseCase, Group, 0, 2)]);
        batchWhileSending.ShouldBe([(true, 0L), (true, 0L)]);
        progress.Current.ShouldBeNull();
        progress.Stream().ShouldBe(new Gaeco.Access.Api.DTOs.ConsumptionProgressDTO("rights", 0, 2, $"{UseCase}/{Group}", false));

        // Only what differs from the topic counts: one class changed, one deleted.
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await PublishRightsAsync(services);
        progress.Stream().Applied.ShouldBe(2);
        Rights.Count.ShouldBe(4);
    }

    [Fact]
    public async Task ProjectionRebuilding_PublishesNothingUntilTheRebuildEnds()
    {
        await using var services = await CreateServicesAsync();
        var progress = services.GetRequiredService<ProjectionProgressStub>();
        await PublishRightsAsync(services);
        var guidelinesCaughtUp = progress.Guidelines;
        var useCasesCaughtUp = progress.UseCases;
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));

        foreach (var (name, guidelines, useCases) in new[]
        {
            ("guidelines rebuilding", TestProgress.Guidelines(caughtUp: false, pending: 10, rebuilding: true), useCasesCaughtUp),
            ("use cases rebuilding", guidelinesCaughtUp, TestProgress.UseCases(pending: 2, rebuilding: true)),
        })
        {
            progress.Guidelines = guidelines;
            progress.UseCases = useCases;
            (await TryPublishRightsAsync(services)).ShouldBeNull(name);
            Rights.ShouldBeEmpty(name);
        }

        // The rebuild is over and the projection has caught up.
        progress.UseCases = useCasesCaughtUp;
        await PublishRightsAsync(services);

        Rights.Select(m => m.Key).ShouldBe([Key("IfcWall")]);
    }

    [Fact]
    public async Task ClassificationDeletedAndBack_KeepsTheRightsDeletesThemOnTheTopicAndPublishesThemAgain()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);

        await ApplyAsync(services, new ClassificationDeleted { GuidelineId = Ifc, ClassificationIdentifier = "IfcWall" });
        await PublishRightsAsync(services);

        Rights.Skip(2).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.ClassificationRightsDeleted, Key("IfcWall"))]);
        (await RightIdsAsync()).Count.ShouldBe(2);
        (await PublishedAsync()).Keys.ShouldBe(["IfcDoor"]);

        await ApplyAsync(services, Classification("IfcWall", "FireRating", "IsExternal"));
        await PublishRightsAsync(services);

        Rights.Skip(3).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.ClassificationRightsUpserted, Key("IfcWall"))]);
        Rights[3].Body.ShouldBe(Rights[1].Body);
        (await PublishedAsync()).Keys.ShouldBe(["IfcDoor", "IfcWall"], ignoreOrder: true);
    }

    [Fact]
    public async Task PropertyRemovedAndBack_PublishesTheClassificationWithoutItAndWithItAgain()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcWall", "IsExternal", PropertyRight.Read));
        await PublishRightsAsync(services);

        await ApplyAsync(services, Classification("IfcWall", "FireRating"));
        await PublishRightsAsync(services);
        await ApplyAsync(services, Classification("IfcWall", "FireRating", "IsExternal"));
        await PublishRightsAsync(services);

        Rights.Select(m => m.EventType).ShouldAllBe(t => t == AccessEventTypes.ClassificationRightsUpserted);
        Rights.Select(m => AccessEventJson.Deserialize<ClassificationRightsUpserted>(m.Body)!.Properties!.Select(p => p.PropertyIdentifier).ToList())
            .ShouldBe([["FireRating", "IsExternal"], ["FireRating"], ["FireRating", "IsExternal"]]);
        (await RightIdsAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task UseCaseDeletedAndBack_DeletesTheRightsOnTheTopic_AndStartsWithoutRights()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Read));
        await CommitAsync(services, OtherGroup, Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);

        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = UseCase });
        await PublishRightsAsync(services);

        Rights.Skip(3).Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcDoor")),
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcWall")),
            (AccessEventTypes.ClassificationRightsDeleted, Key("IfcDoor", OtherGroup)),
        ], ignoreOrder: true);
        // The use case's rights of both groups go as one transaction.
        RightsLog.Skip(4).Count(m => m.IsMarker).ShouldBe(1);
        RightsLog[^1].IsMarker.ShouldBeTrue();

        // The cleanup removes the rights.
        await ActivatorUtilities.CreateInstance<UseCaseCleanupHostedService>(services).CleanUpAsync(Ct);
        (await RightIdsAsync()).ShouldBeEmpty();

        await ApplyAsync(services, new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire protection" });
        await PublishRightsAsync(services);

        Rights.Count.ShouldBe(6);
    }

    [Fact]
    public async Task UseCaseDeletedAndBackBeforeTheCleanup_StartsWithoutRights()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishRightsAsync(services);

        await ApplyAsync(services, new UseCaseDeleted { UseCaseId = UseCase });
        await ApplyAsync(services, new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire protection" });
        await PublishRightsAsync(services);

        (await RightIdsAsync()).ShouldBeEmpty();
        Rights.Skip(1).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.ClassificationRightsDeleted, Key("IfcWall"))]);
    }

    [Fact]
    public async Task ClassificationDeletedAndBackBeforeTheNextPublication_SendsNothing()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await PublishRightsAsync(services);

        await ApplyAsync(services, new ClassificationDeleted { GuidelineId = Ifc, ClassificationIdentifier = "IfcWall" });
        await ApplyAsync(services, Classification("IfcWall", "FireRating", "IsExternal"));
        var result = await PublishRightsAsync(services);

        result.Published.Single().UserGroupId.ShouldBe(Group);
        Rights.Count.ShouldBe(1);
    }

    [Fact]
    public async Task CommitWithoutTheOrphanedRight_KeepsItAndSendsNothingForIt()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Read));
        await ApplyAsync(services, new ClassificationDeleted { GuidelineId = Ifc, ClassificationIdentifier = "IfcWall" });
        await PublishRightsAsync(services);

        // The client shows only the door and changes it.
        await CommitAsync(services, Group, Right("IfcDoor", "Width", PropertyRight.Write));
        await PublishRightsAsync(services);

        Rights.Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcDoor")),
            (AccessEventTypes.ClassificationRightsUpserted, Key("IfcDoor")),
        ]);
        (await RightIdsAsync()).Count.ShouldBe(2);

        // Back in the projection, the kept right is published again.
        await ApplyAsync(services, Classification("IfcWall", "FireRating"));
        await PublishRightsAsync(services);
        Rights.Skip(2).Select(m => m.Key).ShouldBe([Key("IfcWall")]);
    }

    [Fact]
    public async Task OrphanedRightsDeleted_PublishesNothingNew()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write), Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishRightsAsync(services);
        await ApplyAsync(services, new ClassificationDeleted { GuidelineId = Ifc, ClassificationIdentifier = "IfcWall" });
        await PublishRightsAsync(services);
        var end = Rights.Count;

        int deleted;
        await using (var scope = services.CreateAsyncScope())
            deleted = await scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>().DeleteOrphanedAccessRightsAsync(UseCase, Group, Ct);
        var result = await PublishRightsAsync(services);

        deleted.ShouldBe(1);
        result.Published.Single().UserGroupId.ShouldBe(Group);
        Rights.Count.ShouldBe(end);
        (await RightIdsAsync()).Count.ShouldBe(1);

        // Back in the projection, the deleted right stays deleted.
        await ApplyAsync(services, Classification("IfcWall", "FireRating"));
        await PublishRightsAsync(services);
        Rights.Count.ShouldBe(end);
    }

    [Fact]
    public async Task AnotherPublicationHoldsTheLock_SkipsWithoutSending()
    {
        await using var services = await CreateServicesAsync();
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Read));
        await using var other = services.CreateAsyncScope();
        await using (var held = await other.ServiceProvider.GetRequiredService<IRightsPublicationRepository>().TryLockPublishingAsync(Ct))
        {
            held.ShouldNotBeNull();

            await using var scope = services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<AccessRightsPublisher>().PublishAsync(checkTopic: true, ct: Ct)).ShouldBeNull();
            Rights.ShouldBeEmpty();
        }

        await PublishRightsAsync(services);
        Rights.Count.ShouldBe(1);
    }

    [Fact]
    public void Fold_KeepsTheHashOfTheLastUpsertOfEveryKey_NullAfterATombstone_AndSkipsWhatIsNoneOfTheContract()
    {
        var publisher = new AccessRightsPublisher(null!, null!, null!, null!, null!, null!, new RightsPublicationProgress(),
            Options.Create(new KafkaOptions { Address = "unused:9092" }), NullLogger<AccessRightsPublisher>.Instance);
        var onTopic = new Dictionary<ClassificationRightsKey, string?>();
        var first = Upserted("IfcWall", AccessRights.Read);
        var second = Upserted("IfcWall", AccessRights.Write);
        var door = Upserted("IfcDoor", AccessRights.Read);

        foreach (var (offset, key, eventType, body) in new (long, string, string, byte[]?)[]
        {
            (0L, Key("IfcWall"), AccessEventTypes.ClassificationRightsUpserted, first),
            (1L, Key("IfcDoor"), AccessEventTypes.ClassificationRightsUpserted, door),
            (2L, Key("IfcWall"), "SomethingNewer", "{}"u8.ToArray()),
            (3L, Key("IfcWall"), AccessEventTypes.ClassificationRightsUpserted, second),
            (4L, Key("IfcDoor"), AccessEventTypes.ClassificationRightsDeleted, null),
            (5L, "no/key", AccessEventTypes.ClassificationRightsUpserted, door),
        })
        {
            publisher.Fold(onTopic, new TopicMessage(offset, key, new Dictionary<string, string> { [AccessEventHeaders.Type] = eventType }, body));
        }

        onTopic.ShouldBe(new Dictionary<ClassificationRightsKey, string?>
        {
            [new(UseCase, Group, "IfcWall")] = Convert.ToHexStringLower(SHA256.HashData(second)),
            [new(UseCase, Group, "IfcDoor")] = null,
        });
    }

    [Fact]
    public async Task UserGroupMissingInKeycloakAndBack_KeepsItsRightsDeletesThemOnTheTopicAndPublishesThemAgain()
    {
        await using var services = await CreateServicesAsync();
        await SyncKeycloakGroupsAsync((Group, "/Planners"), (OtherGroup, "/Facility"));
        await CommitAsync(services, Group, Right("IfcWall", "FireRating", PropertyRight.Write));
        await CommitAsync(services, OtherGroup, Right("IfcDoor", "Width", PropertyRight.Read));
        await PublishUserGroupsAsync(services);
        await PublishRightsAsync(services);

        // Keycloak lost the planners.
        await SyncKeycloakGroupsAsync((OtherGroup, "/Facility"));
        await PublishUserGroupsAsync(services);
        await PublishRightsAsync(services);

        Rights.Skip(2).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.ClassificationRightsDeleted, Key("IfcWall"))]);
        Groups.Skip(2).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.UserGroupDeleted, AccessEventKeys.UserGroup(Group))]);
        (await RightIdsAsync()).Count.ShouldBe(2);
        await using (var scope = services.CreateAsyncScope())
        {
            var reasons = await scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>().GetOrphanReasonsAsync(null, Ct);
            reasons.Values.ShouldBe([AccessRightOrphanReason.UserGroupMissing]);
        }

        // Back with the same id.
        await SyncKeycloakGroupsAsync((Group, "/Planners"), (OtherGroup, "/Facility"));
        await PublishUserGroupsAsync(services);
        await PublishRightsAsync(services);

        Rights.Skip(3).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.ClassificationRightsUpserted, Key("IfcWall"))]);
        Rights[3].Body.ShouldBe(Rights[0].Body);
        Groups.Skip(3).Select(m => (m.EventType, m.Key)).ShouldBe([(AccessEventTypes.UserGroupUpserted, AccessEventKeys.UserGroup(Group))]);
        await using (var scope = services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<IAccessRightsRepository>().GetOrphanReasonsAsync(null, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task UserGroups_PublishedOnceThenOnlyWhenChangedOrGone()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");

        await PublishUserGroupsAsync(services);
        await PublishUserGroupsAsync(services);

        var upserted = AccessEventJson.Deserialize<UserGroupUpserted>(Groups.Single().Body)!;
        (upserted.UserGroupId, upserted.Path).ShouldBe((Group, "/Planners"));
        Groups.Single().Key.ShouldBe(AccessEventKeys.UserGroup(Group));

        await using (var change = _fixture.CreateContext())
        {
            change.UserGroups.Remove(await change.UserGroups.SingleAsync(Ct));
            await change.SaveChangesAsync(Ct);
        }
        await PublishUserGroupsAsync(services);

        Groups.Select(m => m.EventType).ShouldBe([AccessEventTypes.UserGroupUpserted, AccessEventTypes.UserGroupDeleted]);
        Groups[1].Body.ShouldBeNull();
        await using var read = _fixture.CreateContext();
        (await read.UserGroupPublications.AnyAsync(Ct)).ShouldBeFalse();
        (await PositionAsync(AccessTopics.UserGroups)).NextOffset.ShouldBe(4);
    }

    [Fact]
    public async Task UserGroups_TheChangesOfACall_AreOneTransaction()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        await AddGroupAsync(OtherGroup, "/Facility");

        await PublishUserGroupsAsync(services);
        await using (var change = _fixture.CreateContext())
        {
            change.UserGroups.Remove(await change.UserGroups.SingleAsync(g => g.Id == OtherGroup, Ct));
            await change.SaveChangesAsync(Ct);
        }
        await PublishUserGroupsAsync(services);

        _broker.Log(AccessTopics.UserGroups).Select(m => m.IsMarker ? "marker" : m.EventType).ShouldBe([
            AccessEventTypes.UserGroupUpserted, AccessEventTypes.UserGroupUpserted, "marker", AccessEventTypes.UserGroupDeleted, "marker"]);
        Groups[2].Key.ShouldBe(AccessEventKeys.UserGroup(OtherGroup));
        Groups[2].Headers.Keys.ShouldNotContain(AccessEventHeaders.ContentType);
        (await PositionAsync(AccessTopics.UserGroups)).NextOffset.ShouldBe(5);
    }

    [Fact]
    public async Task UserGroups_FailedSend_AbortsAndTheNextCallSendsEverything()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        await AddGroupAsync(OtherGroup, "/Facility");
        _broker.FailBeforeStoring = AccessEventKeys.UserGroup(OtherGroup);

        await using (var scope = services.CreateAsyncScope())
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<UserGroupsPublisher>().PublishAsync(checkTopic: true, Ct));
        _broker.FailBeforeStoring = null;
        await PublishUserGroupsAsync(services);

        Groups.Select(m => m.Key).ShouldBe([AccessEventKeys.UserGroup(Group), AccessEventKeys.UserGroup(OtherGroup)]);
        _broker.Log(AccessTopics.UserGroups)[0].Aborted.ShouldBeTrue();
        await using var read = _fixture.CreateContext();
        (await read.UserGroupPublications.CountAsync(Ct)).ShouldBe(2);
    }

    [Fact]
    public async Task UserGroups_CommitTheBrokerRequiresToAbort_IsAbortedAndSentAgainInANewTransaction()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        _broker.CommitFailures.Enqueue(CommitFailure.RequiresAbort);

        await PublishUserGroupsAsync(services);

        _broker.Log(AccessTopics.UserGroups).Select(m => (m.IsMarker, m.Aborted)).ShouldBe([(false, true), (true, false), (false, false), (true, false)]);
        Groups.Single().Key.ShouldBe(AccessEventKeys.UserGroup(Group));
        await using var read = _fixture.CreateContext();
        (await read.UserGroupPublications.CountAsync(Ct)).ShouldBe(1);
        (await PositionAsync(AccessTopics.UserGroups)).NextOffset.ShouldBe(4);
    }

    [Fact]
    public async Task UserGroups_CommitTheBrokerRequiresToAbortEveryTime_FailsTheCallWithNothingRecorded()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        for (var i = 0; i <= UserGroupsPublisher.MaxCommitAborts; i++)
            _broker.CommitFailures.Enqueue(CommitFailure.RequiresAbort);

        await using (var scope = services.CreateAsyncScope())
            await Should.ThrowAsync<KafkaTransactionAbortedException>(() => scope.ServiceProvider.GetRequiredService<UserGroupsPublisher>().PublishAsync(checkTopic: true, Ct));

        Groups.ShouldBeEmpty();
        await using (var read = _fixture.CreateContext())
            (await read.UserGroupPublications.AnyAsync(Ct)).ShouldBeFalse();
        await PublishUserGroupsAsync(services);
        Groups.Single().Key.ShouldBe(AccessEventKeys.UserGroup(Group));
    }

    [Theory]
    [InlineData(CommitFailure.UnknownCommitted)]
    [InlineData(CommitFailure.UnknownAborted)]
    public async Task UserGroups_CommitOutcomeUnknown_RecordsNothing_AndTheNextCycleReadsTheTopicBackFirst(CommitFailure failure)
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        _broker.CommitFailures.Enqueue(failure);

        await using (var scope = services.CreateAsyncScope())
            await Should.ThrowAsync<TransactionOutcomeUnknownException>(() => scope.ServiceProvider.GetRequiredService<UserGroupsPublisher>().PublishAsync(checkTopic: true, Ct));

        await using (var read = _fixture.CreateContext())
            (await read.UserGroupPublications.AnyAsync(Ct)).ShouldBeFalse();
        (await PositionAsync(AccessTopics.UserGroups)).NextOffset.ShouldBe(0);

        // The next cycle initializes a producer and compares the topic with the record before it sends.
        var initializations = _broker.Initializations;
        _broker.Reads.Clear();
        await PublishUserGroupsAsync(services, checkTopic: true);

        _broker.Initializations.ShouldBe(initializations + 1);
        _broker.Reads.ShouldBe([(AccessTopics.UserGroups, 0L, 2L)]);
        // A committed write is taken from the topic; one that did not commit goes again.
        Groups.Single().Key.ShouldBe(AccessEventKeys.UserGroup(Group));
        _broker.Log(AccessTopics.UserGroups).Count.ShouldBe(failure == CommitFailure.UnknownCommitted ? 2 : 4);
        await using (var read = _fixture.CreateContext())
            (await read.UserGroupPublications.CountAsync(Ct)).ShouldBe(1);
        (await PositionAsync(AccessTopics.UserGroups)).NextOffset.ShouldBe(_broker.HighWatermark(AccessTopics.UserGroups));
    }

    [Fact]
    public async Task UserGroups_DatabaseRestoredFromABackup_DeletesTheGroupCreatedAfterIt()
    {
        await using var services = await CreateServicesAsync();
        await AddGroupAsync(Group, "/Planners");
        await PublishUserGroupsAsync(services);
        await BackUpAsync();
        await AddGroupAsync(OtherGroup, "/Facility");
        await PublishUserGroupsAsync(services);

        await RestoreAsync();
        await PublishUserGroupsAsync(services);

        Groups.Select(m => (m.EventType, m.Key)).ShouldBe(
        [
            (AccessEventTypes.UserGroupUpserted, AccessEventKeys.UserGroup(Group)),
            (AccessEventTypes.UserGroupUpserted, AccessEventKeys.UserGroup(OtherGroup)),
            (AccessEventTypes.UserGroupDeleted, AccessEventKeys.UserGroup(OtherGroup)),
        ]);
    }

    /// <summary>The services, with the projections holding <see cref="UseCase"/> and the classifications the tests grant rights on.</summary>
    private async Task<ServiceProvider> CreateServicesAsync()
    {
        var services = await _fixture.CreateServicesAsync(s =>
        {
            s.AddScoped<IRightsPublicationRepository, RightsPublicationRepository>();
            s.AddScoped<IUserGroupPublicationRepository, UserGroupPublicationRepository>();
            s.AddSingleton<IKafkaTransactions>(_broker);
            s.AddSingleton(Options.Create(new KafkaOptions { Address = "unused:9092", ClientId = "core-access" }));
            s.AddSingleton<ITopicAdmin>(_broker);
            s.AddSingleton<ITopicReader>(_broker);
            s.AddSingleton<PublicationGate>();
            s.AddSingleton<RightsPublicationProgress>();
            s.AddScoped<AccessRightsPublisher>();
            s.AddScoped<UserGroupsPublisher>();
        });
        await ApplyAsync(services, new UseCaseUpserted { UseCaseId = UseCase, Name = "Fire protection" });
        await ApplyAsync(services,
            Classification("IfcWall", "FireRating", "IsExternal"),
            Classification("IfcDoor", "Width"),
            Classification("IfcSlab", "Depth"));
        return services;
    }

    private static Task CommitAsync(IServiceProvider services, Guid userGroupId, params AccessRight[] rights) =>
        CommitAsync(services, userGroupId, UseCase, rights);

    private static async Task CommitAsync(IServiceProvider services, Guid userGroupId, Guid useCaseId, params AccessRight[] rights)
    {
        await RightsRows.ReplaceAsync(services, useCaseId, userGroupId, rights, Ct);
    }

    private static async Task CommitRulesAsync(IServiceProvider services, params AccessRuleChange[] changes)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAccessRulesRepository>().ApplyAsync(UseCase, Group, changes, removeOthers: false, Ct);
    }

    private static async Task ApplyAsync(IServiceProvider services, params GuidelineEvent[] guidelineEvents)
    {
        foreach (var guidelineEvent in guidelineEvents)
        {
            // One scope per event, like the package's consumer.
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(guidelineEvent, Ct);
        }
    }

    private static async Task ApplyAsync(IServiceProvider services, params UseCaseEvent[] useCaseEvents)
    {
        foreach (var useCaseEvent in useCaseEvents)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IUseCaseProjector>().ApplyAsync(useCaseEvent, Ct);
        }
    }

    private static ClassificationUpserted Classification(string identifier, params string[] propertyIds) => new()
    {
        GuidelineId = Ifc,
        Classification = new ClassificationContent
        {
            Identifier = identifier,
            Name = identifier,
            Properties = propertyIds.Select(id => new ClassificationPropertyContent
            {
                Identifier = id,
                Property = new PropertyContent { Identifier = id, Name = id, StorageType = nameof(StorageType.String) },
            }).ToList(),
        },
    };

    /// <summary>Synchronizes the user groups with a Keycloak that has exactly <paramref name="groups"/>.</summary>
    private async Task SyncKeycloakGroupsAsync(params (Guid Id, string Path)[] groups)
    {
        var keycloak = new HttpMessageHandlerMock();
        keycloak.SetupResponse(HttpMethod.Post, "http://keycloak/realms/gaeco/protocol/openid-connect/token",
            JsonSerializer.Serialize(new { access_token = "token" }), HttpStatusCode.OK);
        keycloak.SetupResponse(HttpMethod.Get, "http://keycloak/admin/realms/gaeco/groups",
            JsonSerializer.Serialize(groups.Select(g => new { g.Id, Name = g.Path.TrimStart('/'), g.Path })), HttpStatusCode.OK);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Keycloak:ServerUrl"] = "http://keycloak",
            ["Keycloak:Realm"] = "gaeco",
            ["KEYCLOAK_CLIENT_ID"] = "core-access",
            ["KEYCLOAK_CLIENT_SECRET"] = "secret",
        }).Build();
        await using var context = _fixture.CreateContext();
        using var http = new HttpClient(keycloak);
        await new UserGroupsRepository(http, configuration, context).GetKeycloakGroups();
    }

    private async Task AddGroupAsync(Guid id, string path)
    {
        await using var seed = _fixture.CreateContext();
        seed.UserGroups.Add(new UserGroup { Id = id, Name = path.TrimStart('/'), Path = path });
        await seed.SaveChangesAsync(Ct);
    }

    /// <summary>One call of the rights publication; by default the first after a start, which compares the topic with its record.</summary>
    private static async Task<RightsPublicationResult> PublishRightsAsync(IServiceProvider services, bool checkTopic = true)
    {
        var result = await TryPublishRightsAsync(services, checkTopic);
        result.ShouldNotBeNull();
        return result;
    }

    private static async Task<RightsPublicationResult?> TryPublishRightsAsync(IServiceProvider services, bool checkTopic = true)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccessRightsPublisher>().PublishAsync(checkTopic, ct: Ct);
    }

    private static async Task PublishUserGroupsAsync(IServiceProvider services, bool checkTopic = true)
    {
        await using var scope = services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<UserGroupsPublisher>().PublishAsync(checkTopic, Ct)).ShouldBeTrue();
    }

    private async Task<List<string>> RightIdsAsync()
    {
        await using var read = _fixture.CreateContext();
        return await read.AccessRights.Select(r => r.Id).ToListAsync(Ct);
    }

    /// <summary>The publication records of <see cref="Group"/>: hash by classification.</summary>
    private async Task<Dictionary<string, string>> PublishedAsync()
    {
        await using var read = _fixture.CreateContext();
        return await read.ClassificationRightsPublications.Where(p => p.UserGroupId == Group)
            .ToDictionaryAsync(p => p.ClassificationIdentifier, p => p.Hash, Ct);
    }

    private async Task<TopicPosition> PositionAsync(string topic)
    {
        await using var read = _fixture.CreateContext();
        return await read.TopicPositions.AsNoTracking().SingleAsync(p => p.Topic == topic, Ct);
    }

    /// <summary>Copies the producer's tables, like a database backup.</summary>
    private Task BackUpAsync() => SqlAsync(t => $"DROP TABLE IF EXISTS backup_{t}; CREATE TABLE backup_{t} AS SELECT * FROM {t};");

    /// <summary>Puts the copied tables back, like restoring the backup.</summary>
    private Task RestoreAsync() => SqlAsync(t => $"DELETE FROM {t}; INSERT INTO {t} SELECT * FROM backup_{t};");

    private async Task SqlAsync(Func<string, string> sql)
    {
        await using var db = _fixture.CreateContext();
        foreach (var table in PostgresFixture.ProducerTables)
            await db.Database.ExecuteSqlRawAsync(sql(table), Ct);
    }

    private static string Key(string classification, Guid? userGroupId = null) =>
        AccessEventKeys.ClassificationRights(UseCase, userGroupId ?? Group, classification);

    private static byte[] Upserted(string classification, string right) => AccessEventJson.SerializeToUtf8Bytes(new ClassificationRightsUpserted
    {
        UseCaseId = UseCase,
        UserGroupId = Group,
        ClassificationIdentifier = classification,
        Properties = [new PropertyRightContent { PropertyIdentifier = "P", Right = right }],
    });

    private static AccessRight Right(string classification, string property, PropertyRight right) =>
        new(string.Empty, property, classification, Group, UseCase, property, right);
}

/// <summary>A record of an in-memory topic: a message, or the marker of a transaction.</summary>
public sealed record StoredMessage(string Key, string EventType, IReadOnlyDictionary<string, string> Headers, byte[]? Body)
{
    /// <summary>The transaction it was sent in, or null for a message outside of one.</summary>
    public FakeTransaction? Transaction { get; init; }

    /// <summary>A commit or abort marker, which takes an offset but carries no message.</summary>
    public bool IsMarker { get; init; }

    /// <summary>Sent in a transaction that was aborted.</summary>
    public bool Aborted => Transaction?.Aborted == true;

    /// <summary>What a read_committed reader sees.</summary>
    public bool Visible => !IsMarker && (Transaction is null || Transaction.Committed);
}

/// <summary>Topics with one partition each in memory, with transactions, and the admin client and reader for them.</summary>
public sealed class FakeBroker : IKafkaTransactions, ITopicAdmin, ITopicReader
{
    private readonly Dictionary<string, List<StoredMessage>> _logs = [];
    private readonly Dictionary<string, int> _generations = [];

    /// <summary>The id of the rights topic.</summary>
    public string TopicId => IdOf(AccessTopics.ClassificationRights);

    /// <summary>A send for this key fails without storing the message.</summary>
    public string? FailBeforeStoring { get; set; }

    /// <summary>A send for this key stores the message but fails to report it.</summary>
    public string? FailAfterStoring { get; set; }

    /// <summary>Runs before a message is stored, with its key.</summary>
    public Action<string>? BeforeStoring { get; set; }

    /// <summary>How the next commits fail, one per commit; an empty queue commits.</summary>
    public Queue<CommitFailure> CommitFailures { get; } = [];

    /// <summary>An abort fails, leaving the transaction to the next producer.</summary>
    public bool FailAbort { get; set; }

    /// <summary>The producer initializations, as at the start and after the producer was lost.</summary>
    public int Initializations { get; private set; }

    /// <summary>The reads back: topic, from, until.</summary>
    public List<(string Topic, long From, long Until)> Reads { get; } = [];

    /// <summary>Every call of the producer, the admin client and the reader.</summary>
    public int Calls { get; private set; }

    /// <summary>The records of a topic, at their offsets.</summary>
    public List<StoredMessage> Log(string topic) => _logs.TryGetValue(topic, out var log) ? log : _logs[topic] = [];

    public long HighWatermark(string topic) => Log(topic).Count;

    public void Recreate(string topic)
    {
        _generations[topic] = _generations.GetValueOrDefault(topic) + 1;
        Log(topic).Clear();
    }

    public void Truncate(string topic, int count) => Log(topic).RemoveRange(count, Log(topic).Count - count);

    /// <summary>A message outside of any transaction, e.g. of another writer.</summary>
    public void Append(string topic, string key, string eventType, string body) =>
        Log(topic).Add(new StoredMessage(key, eventType, new Dictionary<string, string> { [AccessEventHeaders.Type] = eventType }, Encoding.UTF8.GetBytes(body)));

    /// <summary>The committed messages of a topic.</summary>
    public List<StoredMessage> Events(string topic) => Log(topic).Where(m => m.Visible).ToList();

    /// <summary>The hash of the value at <paramref name="offset"/>, as the publication records it.</summary>
    public string HashOf(string topic, int offset) => Convert.ToHexStringLower(SHA256.HashData(Log(topic)[offset].Body!));

    public Task InitializeAsync(string topic, CancellationToken ct = default)
    {
        Calls++;
        Initializations++;
        return Task.CompletedTask;
    }

    public Task<IKafkaTransaction> BeginAsync(string topic, CancellationToken ct = default)
    {
        Calls++;
        return Task.FromResult<IKafkaTransaction>(new FakeTransaction(this, topic));
    }

    public Task<TopicState> EnsureTopicAsync(string topic, CancellationToken ct = default)
    {
        Calls++;
        return Task.FromResult(new TopicState(IdOf(topic), HighWatermark(topic)));
    }

    public Task ReadAsync(string topic, long from, long until, Action<TopicMessage> onMessage, CancellationToken ct = default)
    {
        Calls++;
        Reads.Add((topic, from, until));
        var log = Log(topic);
        for (var offset = (int)from; offset < until; offset++)
        {
            if (log[offset].Visible)
                onMessage(new TopicMessage(offset, log[offset].Key, log[offset].Headers, log[offset].Body));
        }
        return Task.CompletedTask;
    }

    private string IdOf(string topic) => $"{topic}-{_generations.GetValueOrDefault(topic)}";

    /// <summary>Stores a message of a transaction, or fails as configured.</summary>
    internal Task<long> StoreAsync(FakeTransaction transaction, string topic, string key, byte[]? value, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        if (key == FailBeforeStoring)
            return Task.FromException<long>(new InvalidOperationException("Simulated broker failure."));
        BeforeStoring?.Invoke(key);
        var log = Log(topic);
        var map = headers.ToDictionary(h => h.Key, h => h.Value);
        log.Add(new StoredMessage(key, map[AccessEventHeaders.Type], map, value) { Transaction = transaction });
        if (key == FailAfterStoring)
            return Task.FromException<long>(new InvalidOperationException("Simulated lost acknowledgement."));
        return Task.FromResult((long)log.Count - 1);
    }

    /// <summary>Writes the marker that ends a transaction.</summary>
    internal void Mark(string topic) => Log(topic).Add(new StoredMessage("", "", new Dictionary<string, string>(), null) { IsMarker = true });
}

/// <summary>How a commit of the <see cref="FakeBroker"/> fails.</summary>
public enum CommitFailure
{
    /// <summary>The broker requires an abort: the transaction is aborted, <see cref="KafkaTransactionAbortedException"/>.</summary>
    RequiresAbort,

    /// <summary>The commit went through, but the producer failed: <see cref="TransactionOutcomeUnknownException"/>.</summary>
    UnknownCommitted,

    /// <summary>The commit did not go through and the producer failed: <see cref="TransactionOutcomeUnknownException"/>.</summary>
    UnknownAborted,
}

/// <summary>A transaction of the <see cref="FakeBroker"/>: its messages are visible once committed.</summary>
public sealed class FakeTransaction(FakeBroker broker, string topic) : IKafkaTransaction
{
    private bool _sent;

    public bool Committed { get; private set; }

    public bool Aborted { get; private set; }

    public Task<long> ProduceAsync(string key, byte[]? value, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken ct = default)
    {
        _sent = true;
        return broker.StoreAsync(this, topic, key, value, headers);
    }

    public Task CommitAsync(CancellationToken ct = default)
    {
        if (!broker.CommitFailures.TryDequeue(out var failure))
        {
            End(committed: true);
            return Task.CompletedTask;
        }
        var cause = new InvalidOperationException($"Simulated commit failure: {failure}.");
        End(committed: failure == CommitFailure.UnknownCommitted);
        return Task.FromException(failure == CommitFailure.RequiresAbort
            ? new KafkaTransactionAbortedException("fake", cause)
            : new TransactionOutcomeUnknownException("fake", cause));
    }

    public Task AbortAsync(CancellationToken ct = default)
    {
        if (Committed || Aborted)
            return Task.CompletedTask;
        if (broker.FailAbort)
        {
            // The next producer's initialization aborts it.
            End(committed: false);
            return Task.FromException(new TransactionOutcomeUnknownException("fake", new InvalidOperationException("Simulated abort failure.")));
        }
        End(committed: false);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await AbortAsync();
        }
        catch (TransactionOutcomeUnknownException)
        {
            // Like the real producers: logged, the producer is created anew.
        }
    }

    private void End(bool committed)
    {
        Committed = committed;
        Aborted = !committed;
        if (_sent)
            broker.Mark(topic);
    }
}
