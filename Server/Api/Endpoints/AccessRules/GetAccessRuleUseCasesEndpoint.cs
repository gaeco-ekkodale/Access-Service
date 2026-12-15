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
using Gaeco.Access.Domain.Repositories;
using FastEndpoints;
using Microsoft.AspNetCore.Authorization;

namespace Gaeco.Access.Api.Endpoints.AccessRules;

public sealed class GetAccessRuleUseCasesEndpoint : EndpointWithoutRequest<AccessRuleUseCasesDTO>
{
    /// <summary>The claim the Keycloak group membership mapper writes the full group paths in, e.g. <c>/Planners</c>.</summary>
    public const string GroupsClaim = "groups";

    private readonly IAccessRulesRepository _rules;
    private readonly IAuthorizationService _authorization;

    /// <summary>Initializes a new instance of the <see cref="GetAccessRuleUseCasesEndpoint"/> class.</summary>
    public GetAccessRuleUseCasesEndpoint(IAccessRulesRepository rules, IAuthorizationService authorization)
    {
        _rules = rules;
        _authorization = authorization;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRulesRoutes.Base + "/usecases");
        Description(b => b
            .WithTags(AccessRulesRoutes.Tag)
            .WithName("GetAccessRuleUseCasesAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "The use cases in which rules are set up: for an admin those in which any user group has a rule, for everyone else "
            + "those in which one of the caller's user groups (the groups claim of the token) has one. Counts use cases the "
            + "service knows and user groups Keycloak still has; a rule counts also while its guideline, class or property is "
            + "gone. Answered in the database without reading the rights.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(CancellationToken ct)
    {
        var isAdmin = (await _authorization.AuthorizeAsync(User, AuthorizationPolicies.Admin)).Succeeded;
        var groupPaths = isAdmin ? null : User.FindAll(GroupsClaim).Select(c => c.Value).Distinct().ToList();

        IReadOnlyList<Guid> useCaseIds = groupPaths is { Count: 0 } ? [] : await _rules.GetUseCasesWithRulesAsync(groupPaths, ct);
        await Send.OkAsync(new AccessRuleUseCasesDTO { IsAdmin = isAdmin, UseCaseIds = [.. useCaseIds] }, ct);
    }
}
