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

public sealed class CommitAccessRulesRequest
{
    /// <summary>Gets or sets the use case.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>Gets or sets the user group.</summary>
    public Guid UserGroupId { get; set; }

    /// <summary>Gets or sets the changes.</summary>
    [FromBody]
    public AccessRuleChangesRequestDTO Body { get; set; } = null!;
}

public sealed class CommitAccessRulesRequestValidator : Validator<CommitAccessRulesRequest>
{
    /// <summary>The most changes one save takes: every class and property rule of a guideline twice over.</summary>
    public const int MaxChanges = 2 * AccessRuleLimits.Max + 100;

    /// <summary>Initializes a new instance of the <see cref="CommitAccessRulesRequestValidator"/> class.</summary>
    public CommitAccessRulesRequestValidator()
    {
        RuleFor(x => x.Body).NotNull().WithMessage(ValidationMessages.NonEmptyBodyRequired);
        RuleFor(x => x.Body.Changes).NotNull()
            .WithMessage(ValidationMessages.Required(nameof(AccessRuleChangesRequestDTO.Changes)))
            .When(x => x.Body is not null);
        RuleFor(x => x.Body.Changes.Count).LessThanOrEqualTo(MaxChanges)
            .WithMessage($"At most {MaxChanges} rules can be saved at once.")
            .When(x => x.Body?.Changes is not null);
        RuleForEach(x => x.Body.Changes).SetValidator(new AccessRuleTargetValidator())
            .When(x => x.Body?.Changes is not null);
        RuleFor(x => x.Body.Changes)
            .Must(changes => changes.Select(c => c.ToTarget()).Distinct().Count() == changes.Count)
            .WithMessage("Every target may be changed only once.")
            .When(x => x.Body?.Changes is not null && x.Body.Changes.All(c => c.HasGuidelineGuid()));
    }
}

public sealed class CommitAccessRulesEndpoint : Endpoint<CommitAccessRulesRequest, AccessRuleCommitResultDTO>
{
    private readonly IAccessRightsService _service;

    /// <summary>Initializes a new instance of the <see cref="CommitAccessRulesEndpoint"/> class.</summary>
    public CommitAccessRulesEndpoint(IAccessRightsService service)
    {
        _service = service;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Patch(AccessRulesRoutes.Base + "/usecase/{useCaseId}/usergroup/{userGroupId}");
        Policies(AuthorizationPolicies.Admin);
        Description(b => b
            .WithTags(AccessRulesRoutes.Tag)
            .WithName("CommitAccessRulesAsync")
            .Produces<string>(StatusCodes.Status400BadRequest)
            .Produces<string>(StatusCodes.Status404NotFound)
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "Sets and removes rules of a user group in a use case, in one transaction: a change with a right sets the rule of "
            + "its guideline, class or class property; one without removes it, so the target inherits again. Rules not named "
            + $"stay. A guideline may have at most {AccessRuleLimits.Max} class and property rules per group. The rights are "
            + "then expanded and published, one event per class whose rights changed. 404 if the use case was deleted.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CommitAccessRulesRequest req, CancellationToken ct)
    {
        var changes = req.Body.Changes
            .Select(c => new AccessRuleChange(c.ToTarget(), c.Right))
            .ToList();

        var result = await _service.CommitRulesAsync(req.UseCaseId, req.UserGroupId, changes, ct);
        await Send.OkAsync(new AccessRuleCommitResultDTO { Added = result.Added, Changed = result.Changed, Removed = result.Removed }, ct);
    }
}
