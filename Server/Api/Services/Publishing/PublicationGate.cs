// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Services.Publishing;

/// <summary>
/// Whether the access rights may be published, from the progress of the guideline and use case
/// projections they depend on (only the rights the projections back are published).
/// </summary>
/// <remarks>
/// Open only while both projections have caught up. Before that, a projection may hold part of a
/// guideline or use case publication: a poll can split a transaction, e.g. the republish after a restore
/// that deletes a guideline and adds another defining the same classifications. Publishing then would
/// delete on the topic the rights of a classification that is missing only for the moment. Closed while
/// either projection rebuilds from its topic.
/// </remarks>
public sealed class PublicationGate(IGuidelineProjectionProgress guidelines, IUseCaseProjectionProgress useCases)
{
    /// <summary>Why the rights may not be published now, or null if they may.</summary>
    public string? Closed()
    {
        var guideline = guidelines.Current;
        var useCase = useCases.Current;
        if (guideline.Rebuilding)
            return "the guideline projection rebuilds from its topic";
        if (useCase.Rebuilding)
            return "the use case projection rebuilds from its topic";
        if (!guideline.CaughtUp)
            return "the guideline projection has not caught up";
        if (!useCase.CaughtUp)
            return "the use case projection has not caught up";
        return null;
    }
}
