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
using FluentValidation;

namespace Gaeco.Access.Api.Endpoints;

/// <summary>A rule target needs its guideline as a GUID, and a property rule its class.</summary>
public sealed class AccessRuleTargetValidator : AbstractValidator<IAccessRuleTarget>
{
    /// <summary>Initializes a new instance of the <see cref="AccessRuleTargetValidator"/> class.</summary>
    public AccessRuleTargetValidator()
    {
        RuleFor(r => r.GuidelineId).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(ValidationMessages.Required(nameof(IAccessRuleTarget.GuidelineId)))
            .Must(id => Guid.TryParse(id, out _)).WithMessage($"The {nameof(IAccessRuleTarget.GuidelineId)} must be a GUID.");
        RuleFor(r => r.ClassificationId).NotEmpty()
            .WithMessage("A property rule needs its class.")
            .When(r => !string.IsNullOrEmpty(r.PropertyId));
    }
}
