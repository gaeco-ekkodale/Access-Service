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
using Gaeco.UseCase.Projection;
using Microsoft.Extensions.Logging;

namespace Gaeco.Access.Api.Tests.Services;

public class AccessRightsServiceTests
{
    private static readonly Guid UseCaseId = Guid.NewGuid();
    private static readonly Guid UserGroupId = Guid.NewGuid();
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");

    private readonly IAccessRightsRepository _accessRightsRepository = Substitute.For<IAccessRightsRepository>();
    private readonly IAccessRulesRepository _rules = Substitute.For<IAccessRulesRepository>();
    private readonly IUseCaseCatalog _useCases = Substitute.For<IUseCaseCatalog>();
    private readonly AccessRightsPublicationSignal _publication = new();
    private readonly UseCaseCleanupSignal _cleanup = new();
    private readonly AccessRightsService _sut;

    public AccessRightsServiceTests()
    {
        _useCases.FindUseCaseAsync(UseCaseId, Arg.Any<CancellationToken>()).Returns(new UseCaseInfo(UseCaseId, "Fire protection", null));
        _sut = new AccessRightsService(_accessRightsRepository, _rules, _publication, _useCases, _cleanup, Substitute.For<ILogger<AccessRightsService>>());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CommitRulesAsync_SavesThroughTheRepository()
    {
        AccessRuleChange[] changes = [new(AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Read)];
        _rules.GetUnheldAsync(default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs([]);
        _rules.ApplyAsync(UseCaseId, UserGroupId, changes, false, Arg.Any<CancellationToken>()).Returns(new AccessRuleCommitResult(1, 0, 0));

        var result = await _sut.CommitRulesAsync(UseCaseId, UserGroupId, changes, CancellationToken.None);

        Assert.Equal(new AccessRuleCommitResult(1, 0, 0), result);
        Assert.True(await _publication.WaitAsync(TimeSpan.FromSeconds(1), Ct));
        Assert.False(await _cleanup.WaitAsync(TimeSpan.FromMilliseconds(100), Ct));
    }

    [Fact]
    public async Task CommitRulesAsync_WithoutChanges_WakesNothingUp()
    {
        _rules.GetUnheldAsync(default!, Ct).ReturnsForAnyArgs([]);
        _rules.ApplyAsync(default, default, default!, default, Ct).ReturnsForAnyArgs(new AccessRuleCommitResult(0, 0, 0));

        await _sut.CommitRulesAsync(UseCaseId, UserGroupId, [], CancellationToken.None);

        Assert.False(await _publication.WaitAsync(TimeSpan.FromMilliseconds(100), Ct));
        Assert.False(await _cleanup.WaitAsync(TimeSpan.FromMilliseconds(100), Ct));
    }

    [Fact]
    public async Task Saving_ForAUseCaseTheProjectionDoesNotHold_WakesTheCleanupUp()
    {
        var unknown = Guid.NewGuid();
        _rules.GetUnheldAsync(default!, Ct).ReturnsForAnyArgs([]);
        _rules.ApplyAsync(default, default, default!, default, Ct).ReturnsForAnyArgs(new AccessRuleCommitResult(1, 0, 0));
        _rules.ImportRightsAsync(default, default, default!, default, Ct).ReturnsForAnyArgs((1, 0));

        await _sut.CommitRulesAsync(unknown, UserGroupId, [new(AccessRuleTarget.Of(Ifc), PropertyRight.Read)], CancellationToken.None);
        Assert.True(await _cleanup.WaitAsync(TimeSpan.FromSeconds(1), Ct));
        await _sut.ImportRulesAsync(unknown, UserGroupId, [(AccessRuleTarget.Of(Ifc), PropertyRight.Read)], merge: true, CancellationToken.None);
        Assert.True(await _cleanup.WaitAsync(TimeSpan.FromSeconds(1), Ct));
        await _sut.ImportRightsAsync(unknown, UserGroupId, [new("IfcWall", "Height", PropertyRight.Read)], merge: true, CancellationToken.None);
        Assert.True(await _cleanup.WaitAsync(TimeSpan.FromSeconds(1), Ct));
    }

    [Fact]
    public async Task CommitRulesAsync_AboveTheLimit_Throws()
    {
        _rules.GetUnheldAsync(default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs([]);
        _rules.ApplyAsync(default, default, default!, default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(
            Task.FromException<AccessRuleCommitResult>(new AccessRuleLimitException(Ifc, 501)));

        await Assert.ThrowsAsync<AccessRuleLimitException>(() => _sut.CommitRulesAsync(UseCaseId, UserGroupId, [], CancellationToken.None));
    }

    [Fact]
    public async Task CommitRulesAsync_SettingARuleOnATargetTheProjectionDoesNotHold_IsRefused_RemovingItIsNot()
    {
        var unknown = AccessRuleTarget.Of(Ifc, "IfcUnknown");
        AccessRuleChange[] changes = [new(unknown, PropertyRight.Read), new(AccessRuleTarget.Of(Ifc, "IfcGone"), null)];
        _rules.GetUnheldAsync(Arg.Is<IReadOnlyCollection<AccessRuleTarget>>(t => t.SequenceEqual(new[] { unknown })), Arg.Any<CancellationToken>()).Returns([unknown]);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => _sut.CommitRulesAsync(UseCaseId, UserGroupId, changes, CancellationToken.None));

        Assert.StartsWith("The guideline projection holds no class IfcUnknown.", exception.Message);
        await _rules.DidNotReceiveWithAnyArgs().ApplyAsync(default, default, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ImportRulesAsync_SkipsTheTargetsTheProjectionDoesNotHold_AndReplacesUnlessMerging()
    {
        var unknown = AccessRuleTarget.Of(Ifc, "IfcUnknown");
        var wall = AccessRuleTarget.Of(Ifc, "IfcWall");
        _rules.GetUnheldAsync(default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs([unknown]);
        _rules.ApplyAsync(default, default, default!, default, TestContext.Current.CancellationToken).ReturnsForAnyArgs(new AccessRuleCommitResult(1, 0, 2));

        var (result, skipped) = await _sut.ImportRulesAsync(UseCaseId, UserGroupId, [(unknown, PropertyRight.Read), (wall, PropertyRight.Write)], merge: false, CancellationToken.None);

        Assert.Equal((new AccessRuleCommitResult(1, 0, 2), 1), (result, skipped));
        await _rules.Received(1).ApplyAsync(UseCaseId, UserGroupId,
            Arg.Is<IReadOnlyCollection<AccessRuleChange>>(c => c.SequenceEqual(new[] { new AccessRuleChange(wall, PropertyRight.Write) })), true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportRightsAsync_DerivesTheRulesThroughTheRepository()
    {
        AccessRightChange[] rights = [new("IfcWall", "Height", PropertyRight.Read)];
        _rules.ImportRightsAsync(UseCaseId, UserGroupId, rights, true, Arg.Any<CancellationToken>()).Returns((2, 0));

        var result = await _sut.ImportRightsAsync(UseCaseId, UserGroupId, rights, true, CancellationToken.None);

        Assert.Equal((2, 0), result);
    }

    [Fact]
    public async Task DeleteOrphanedAccessRightsAsync_DeletesThroughTheRepositoryAndReturnsTheCount()
    {
        _accessRightsRepository.DeleteOrphanedAccessRightsAsync(UseCaseId, null, Arg.Any<CancellationToken>()).Returns(2);

        var deleted = await _sut.DeleteOrphanedAccessRightsAsync(UseCaseId, null, CancellationToken.None);

        Assert.Equal(2, deleted);
        await _accessRightsRepository.Received(1).DeleteOrphanedAccessRightsAsync(UseCaseId, null, Arg.Any<CancellationToken>());
    }
}
