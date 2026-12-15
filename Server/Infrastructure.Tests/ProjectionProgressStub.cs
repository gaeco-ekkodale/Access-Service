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
using Microsoft.Extensions.DependencyInjection;

namespace Gaeco.Access.Infrastructure.Tests;

/// <summary>
/// The progress of the guideline and use case projections as a test sets it; caught up unless changed.
/// Tests apply events through the projectors, so the packages' consumers never report progress; a test
/// reports it with <see cref="ReportGuidelines"/> and <see cref="ReportUseCases"/>.
/// </summary>
public sealed class ProjectionProgressStub : IGuidelineProjectionProgress, IUseCaseProjectionProgress
{
    private EventHandler? _guidelinesChanged;
    private EventHandler? _useCasesChanged;

    public GuidelineProjectionProgress Guidelines { get; set; } = TestProgress.Guidelines();

    public UseCaseProjectionProgress UseCases { get; set; } = TestProgress.UseCases();

    GuidelineProjectionProgress IGuidelineProjectionProgress.Current => Guidelines;

    UseCaseProjectionProgress IUseCaseProjectionProgress.Current => UseCases;

    event EventHandler? IGuidelineProjectionProgress.Changed
    {
        add => _guidelinesChanged += value;
        remove => _guidelinesChanged -= value;
    }

    event EventHandler? IUseCaseProjectionProgress.Changed
    {
        add => _useCasesChanged += value;
        remove => _useCasesChanged -= value;
    }

    /// <summary>Sets the progress of the guideline projection and raises its change, as its reader does.</summary>
    public void ReportGuidelines(GuidelineProjectionProgress progress)
    {
        Guidelines = progress;
        _guidelinesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sets the progress of the use case projection and raises its change, as its reader does.</summary>
    public void ReportUseCases(UseCaseProjectionProgress progress)
    {
        UseCases = progress;
        _useCasesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces the packages' progress with a new stub, registered as itself as well.</summary>
    public static void Register(IServiceCollection services)
    {
        var stub = new ProjectionProgressStub();
        services.AddSingleton(stub);
        services.AddSingleton<IGuidelineProjectionProgress>(stub);
        services.AddSingleton<IUseCaseProjectionProgress>(stub);
    }
}
