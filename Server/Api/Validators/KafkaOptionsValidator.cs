// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Options;
using Gaeco.Access.Infrastructure;
using FluentValidation;

namespace Gaeco.Access.Api.Validators;

/// <summary>
/// Represents a validator for the <see cref="KafkaOptions"/>.
/// </summary>
public class KafkaOptionsValidator : AbstractValidator<KafkaOptions>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="KafkaOptionsValidator"/> class
    /// and sets up the validation rules.
    /// </summary>
    public KafkaOptionsValidator()
    {
        RuleFor(x => x.Address).NotEmpty().WithMessage("Kafka Address is required");
        // The broker accepts only logged-in apps.
        RuleFor(x => x.ClientId).NotEmpty().WithMessage($"{AppClient.IdKey} is required");
        RuleFor(x => x.ClientSecret).NotEmpty().WithMessage($"{AppClient.SecretKey} is required");
        RuleFor(x => x.TokenEndpoint).NotEmpty().WithMessage("Kafka TokenEndpoint is required");
    }
}
