// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Authorization;
using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Api.Services;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Repositories;
using FastEndpoints;
using FluentValidation;

namespace Gaeco.Access.Api.Endpoints.AccessRules;

public sealed class GetAccessRulesRequest
{
    /// <summary>Gets or sets the use case.</summary>
    public Guid UseCaseId { get; set; }
}

public sealed class GetAccessRulesEndpoint : Endpoint<GetAccessRulesRequest, AccessRulesDTO>
{
    private readonly IAccessRulesRepository _rules;

    /// <summary>Initializes a new instance of the <see cref="GetAccessRulesEndpoint"/> class.</summary>
    public GetAccessRulesEndpoint(IAccessRulesRepository rules)
    {
        _rules = rules;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRulesRoutes.Base + "/usecase/{useCaseId}");
        Description(b => b
            .WithTags(AccessRulesRoutes.Tag)
            .WithName("GetAccessRulesAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "The rules of every user group in the use case: on a guideline (for all its classes, also those that arrive later), "
            + "on classes (for the class and the classes below it) and on properties of a class. The nearest rule wins; without "
            + "any rule a class has None. isOrphaned marks a rule whose guideline, class or property the projection no longer has; "
            + "it is kept and applies again once its target returns.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(GetAccessRulesRequest req, CancellationToken ct)
    {
        var rules = await _rules.GetRulesAsync(req.UseCaseId, null, ct);
        await Send.OkAsync(new AccessRulesDTO { Rules = rules.Select(ToDto).ToList() }, ct);
    }

    /// <summary>The DTO of a rule.</summary>
    public static AccessRuleDTO ToDto(AccessRuleState rule) => new()
    {
        UserGroupId = rule.UserGroupId,
        GuidelineId = rule.Target.GuidelineId.ToString("D"),
        ClassificationId = rule.Target.Kind == AccessRuleKind.Guideline ? null : rule.Target.ClassificationIdentifier,
        PropertyId = rule.Target.Kind == AccessRuleKind.Property ? rule.Target.PropertyIdentifier : null,
        Right = rule.Right,
        IsOrphaned = rule.IsOrphaned,
    };
}
