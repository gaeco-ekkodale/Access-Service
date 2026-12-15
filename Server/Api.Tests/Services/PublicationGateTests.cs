// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Services;

public sealed class PublicationGateTests
{
    private static readonly GuidelineProjectionProgress GuidelinesCaughtUp = TestProgress.Guidelines();
    private static readonly UseCaseProjectionProgress UseCasesCaughtUp = TestProgress.UseCases();

    private readonly IGuidelineProjectionProgress _guidelines = Substitute.For<IGuidelineProjectionProgress>();
    private readonly IUseCaseProjectionProgress _useCases = Substitute.For<IUseCaseProjectionProgress>();
    private readonly PublicationGate _gate;

    public PublicationGateTests()
    {
        _guidelines.Current.Returns(GuidelinesCaughtUp);
        _useCases.Current.Returns(UseCasesCaughtUp);
        _gate = new PublicationGate(_guidelines, _useCases);
    }

    [Fact]
    public void BothCaughtUp_IsOpen()
    {
        _gate.Closed().ShouldBeNull();
    }

    [Fact]
    public void WhileTheGuidelinesAreBehind_IsClosed_AlsoAfterTheyCaughtUpOnce()
    {
        _guidelines.Current.Returns(new GuidelineProjectionProgress());
        _gate.Closed().ShouldBe("the guideline projection has not caught up");

        _guidelines.Current.Returns(GuidelinesCaughtUp);
        _gate.Closed().ShouldBeNull();

        // A batch may hold part of a guideline publication.
        _guidelines.Current.Returns(TestProgress.Guidelines(caughtUp: false, pending: 3));
        _gate.Closed().ShouldBe("the guideline projection has not caught up");
    }

    [Fact]
    public void WhileTheUseCasesAreBehind_IsClosed()
    {
        _useCases.Current.Returns(TestProgress.UseCases(caughtUp: false, pending: 1));

        _gate.Closed().ShouldBe("the use case projection has not caught up");
    }

    [Fact]
    public void WhileAProjectionRebuilds_IsClosed()
    {
        _guidelines.Current.Returns(TestProgress.Guidelines(caughtUp: false, rebuilding: true));
        _gate.Closed().ShouldBe("the guideline projection rebuilds from its topic");

        _guidelines.Current.Returns(GuidelinesCaughtUp);
        _useCases.Current.Returns(TestProgress.UseCases(caughtUp: false, pending: 4, rebuilding: true));
        _gate.Closed().ShouldBe("the use case projection rebuilds from its topic");

        _useCases.Current.Returns(UseCasesCaughtUp);
        _gate.Closed().ShouldBeNull();
    }
}
