// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Contracts;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Infrastructure.Tests;

/// <summary>
/// The progress of the guideline and use case projections as their readers report it: one topic each.
/// A progress without topics (<c>new()</c>) is a reader that has not started.
/// </summary>
public static class TestProgress
{
    public static GuidelineProjectionProgress Guidelines(bool caughtUp = true, long pending = 0, bool rebuilding = false, long position = 0) => new()
    {
        Topics = new Dictionary<string, GuidelineTopicProgress>
        {
            [GuidelineTopics.Guidelines] = new() { CaughtUp = caughtUp, Pending = pending, Rebuilding = rebuilding, Position = position },
        },
    };

    public static UseCaseProjectionProgress UseCases(bool caughtUp = true, long pending = 0, bool rebuilding = false, long position = 0) => new()
    {
        Topics = new Dictionary<string, UseCaseTopicProgress>
        {
            [UseCaseTopics.UseCases] = new() { CaughtUp = caughtUp, Pending = pending, Rebuilding = rebuilding, Position = position },
        },
    };
}
