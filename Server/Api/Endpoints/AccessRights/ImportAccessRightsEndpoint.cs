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
using Gaeco.UseCase.Projection;

namespace Gaeco.Access.Api.Endpoints.AccessRights;

public sealed class ImportAccessRightsRequest
{
    /// <summary>Gets or sets the identifier of the use case to import into.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>Gets or sets the identifier of the user group to import into.</summary>
    public Guid UserGroupId { get; set; }

    /// <summary>Gets or sets whether the file replaces the current rules or is merged into them.</summary>
    [QueryParam]
    public AccessRightsImportMode Mode { get; set; } = AccessRightsImportMode.Replace;

    /// <summary>Gets or sets the exported file.</summary>
    [FromBody]
    public AccessRightsExportDTO Body { get; set; } = null!;
}

public sealed class ImportAccessRightsRequestValidator : Validator<ImportAccessRightsRequest>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ImportAccessRightsRequestValidator"/> class.
    /// </summary>
    public ImportAccessRightsRequestValidator()
    {
        RuleFor(x => x.Body).NotNull().WithMessage(ValidationMessages.NonEmptyBodyRequired);

        When(x => x.Body is not null, () =>
        {
            RuleFor(x => x.Body.Format).Equal(AccessRightsExportDTO.FormatName)
                .WithMessage($"The file is not an access rights export (format must be '{AccessRightsExportDTO.FormatName}').");
            RuleFor(x => x.Body.Version)
                .Must(v => v is AccessRightsExportDTO.CurrentVersion or AccessRightsExportDTO.RightsVersion)
                .WithMessage($"Only versions {AccessRightsExportDTO.RightsVersion} and {AccessRightsExportDTO.CurrentVersion} of the access rights export are supported.");
            RuleFor(x => x.Body.Rules).NotNull()
                .WithMessage(ValidationMessages.Required(nameof(AccessRightsExportDTO.Rules)))
                .When(x => x.Body.Version == AccessRightsExportDTO.CurrentVersion);
            RuleFor(x => x.Body.AccessRights).NotNull()
                .WithMessage(ValidationMessages.Required(nameof(AccessRightsExportDTO.AccessRights)))
                .When(x => x.Body.Version == AccessRightsExportDTO.RightsVersion);
        });

        When(x => x.Body?.Version == AccessRightsExportDTO.CurrentVersion && x.Body.Rules is not null, () =>
        {
            RuleForEach(x => x.Body.Rules).SetValidator(new AccessRuleTargetValidator());
            RuleFor(x => x.Body.Rules!)
                .Must(rules => rules.GroupBy(r => r.ToTarget()).All(g => g.Count() == 1))
                .WithMessage("The file lists a rule target more than once.")
                .When(x => x.Body.Rules!.All(r => r.HasGuidelineGuid()));
        });

        When(x => x.Body?.Version == AccessRightsExportDTO.RightsVersion && x.Body.AccessRights is not null, () =>
        {
            RuleForEach(x => x.Body.AccessRights).ChildRules(accessRight =>
            {
                accessRight.RuleFor(a => a.ClassificationId).NotEmpty()
                    .WithMessage(ValidationMessages.Required(nameof(ExportedAccessRightDTO.ClassificationId)));
                accessRight.RuleFor(a => a.PropertyId).NotEmpty()
                    .WithMessage(ValidationMessages.Required(nameof(ExportedAccessRightDTO.PropertyId)));
            });
            RuleFor(x => x.Body.AccessRights!)
                .Must(accessRights => accessRights
                    .GroupBy(a => (a.ClassificationId, a.PropertyId))
                    .All(g => g.Count() == 1))
                .WithMessage("The file lists a classification and property more than once.");
        });
    }
}

public sealed class ImportAccessRightsEndpoint : Endpoint<ImportAccessRightsRequest, AccessRightsImportResultDTO>
{
    private readonly IAccessRightsService _service;
    private readonly IUseCaseCatalog _useCaseCatalog;
    private readonly IUserGroupsRepository _userGroupsRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="ImportAccessRightsEndpoint"/> class.
    /// </summary>
    public ImportAccessRightsEndpoint(
        IAccessRightsService service,
        IUseCaseCatalog useCaseCatalog,
        IUserGroupsRepository userGroupsRepository)
    {
        _service = service;
        _useCaseCatalog = useCaseCatalog;
        _userGroupsRepository = userGroupsRepository;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Post(AccessRightsRoutes.Base + "/usecase/{useCaseId}/usergroup/{userGroupId}/import");
        Policies(AuthorizationPolicies.Admin);
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("ImportAccessRightsAsync")
            .Produces<string>(StatusCodes.Status400BadRequest)
            .Produces<string>(StatusCodes.Status404NotFound)
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "Imports a rights file into the use case and user group. A file of version 2 holds rules: Replace makes them all rules "
            + "of the group, Merge sets them over the rules there are. A file of version 1 holds rights per property: they are turned "
            + "into rules that give the same rights (Merge first lays them over the rights the group has now). Rules and rights "
            + "whose target no guideline holds are skipped.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(ImportAccessRightsRequest req, CancellationToken ct)
    {
        if (await _useCaseCatalog.FindUseCaseAsync(req.UseCaseId, ct) is null)
        {
            await Send.ResultAsync(TypedResults.NotFound("Use case not found"));
            return;
        }

        var userGroups = await _userGroupsRepository.GetAllUserGroupsAsync();
        if (!userGroups.Any(g => g.Id == req.UserGroupId))
        {
            await Send.ResultAsync(TypedResults.NotFound("User group not found"));
            return;
        }

        var merge = req.Mode == AccessRightsImportMode.Merge;
        int imported, skipped;
        if (req.Body.Version == AccessRightsExportDTO.RightsVersion)
        {
            var rights = req.Body.AccessRights!
                .Select(a => new AccessRightChange(a.ClassificationId, a.PropertyId, a.Right))
                .ToList();
            (_, skipped) = await _service.ImportRightsAsync(req.UseCaseId, req.UserGroupId, rights, merge, ct);
            imported = rights.Count - skipped;
        }
        else
        {
            var rules = req.Body.Rules!.Select(r => (r.ToTarget(), r.Right)).ToList();
            (_, skipped) = await _service.ImportRulesAsync(req.UseCaseId, req.UserGroupId, rules, merge, ct);
            imported = rules.Count - skipped;
        }

        await Send.OkAsync(new AccessRightsImportResultDTO
        {
            ImportedCount = imported,
            SkippedCount = skipped,
        }, ct);
    }
}
