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
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Services;

/// <summary>The progress of every event stream the service consumes, and of the rights it publishes.</summary>
public class ConsumptionProgress(
    IGuidelineProjectionProgress guidelines,
    IUseCaseProjectionProgress useCases,
    RightsPublicationProgress rights)
{
    /// <summary>
    /// Raised after a stream changed, on the thread that changed it: a handler returns at once and does
    /// not throw.
    /// </summary>
    public event EventHandler? Changed
    {
        add
        {
            guidelines.Changed += value;
            useCases.Changed += value;
            rights.Changed += value;
        }
        remove
        {
            guidelines.Changed -= value;
            useCases.Changed -= value;
            rights.Changed -= value;
        }
    }

    /// <summary>The current state of each stream.</summary>
    public IReadOnlyList<ConsumptionProgressDTO> Snapshot()
    {
        var guideline = guidelines.Current;
        var useCase = useCases.Current;
        return
        [
            Reading("guidelines", guideline.Pending, guideline.Rebuilding, guideline.Topics.Values.Sum(t => t.Position)),
            Reading("useCases", useCase.Pending, useCase.Rebuilding, useCase.Topics.Values.Sum(t => t.Position)),
            rights.Stream(),
        ];
    }

    /// <summary>
    /// A projection that rebuilds in place (mark and sweep): what is pending, whether it reads its topic
    /// again, and its saved read position as <c>applied</c>, which moves whenever it applied something.
    /// </summary>
    private static ConsumptionProgressDTO Reading(string source, long pending, bool rebuilding, long position) =>
        new(source, pending, Applied: position, SubjectId: null, Retrying: false, Rereading: rebuilding);
}
