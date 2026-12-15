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
using Gaeco.Access.Api.Services;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Repositories;
using FastEndpoints;
using Gaeco.Guideline.Projection;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Api.Endpoints.AccessRights;

public sealed class ExportAccessRightsRequest
{
    /// <summary>Gets or sets the use case identifier.</summary>
    public Guid UseCaseId { get; set; }

    /// <summary>Gets or sets the user group identifier.</summary>
    public Guid UserGroupId { get; set; }
}

public sealed class ExportAccessRightsEndpoint : Endpoint<ExportAccessRightsRequest, AccessRightsExportDTO>
{
    private readonly IAccessRulesRepository _rules;
    private readonly IGuidelineQueries _guidelines;

    /// <summary>
    /// Initializes a new instance of the <see cref="ExportAccessRightsEndpoint"/> class.
    /// </summary>
    public ExportAccessRightsEndpoint(IAccessRulesRepository rules, IGuidelineQueries guidelines)
    {
        _rules = rules;
        _guidelines = guidelines;
    }

    /// <inheritdoc/>
    public override void Configure()
    {
        Get(AccessRightsRoutes.Base + "/usecase/{useCaseId}/usergroup/{userGroupId}/export");
        Description(b => b
            .WithTags(AccessRightsRoutes.Tag)
            .WithName("ExportAccessRightsAsync")
            .Produces<string>(StatusCodes.Status500InternalServerError));
        Summary(s => s.Description =
            "Exports the rules of a use case and user group (file version 2), without the use case and user group, with the "
            + "names of guidelines, classes and properties for reading. Rules whose class or property the guideline no longer has are left out.");
    }

    /// <inheritdoc/>
    public override async Task HandleAsync(ExportAccessRightsRequest req, CancellationToken ct)
    {
        var rules = (await _rules.GetRulesAsync(req.UseCaseId, req.UserGroupId, ct)).Where(r => !r.IsOrphaned).ToList();
        var guidelineIds = rules.Select(r => r.Target.GuidelineId).Distinct().ToList();
        var classIds = rules.Where(r => r.Target.Kind != AccessRuleKind.Guideline).Select(r => r.Target.ClassificationIdentifier).Distinct().ToList();
        var propertyIds = rules.Where(r => r.Target.Kind == AccessRuleKind.Property).Select(r => r.Target.PropertyIdentifier).Distinct().ToList();

        var guidelineNames = await _guidelines.Guidelines
            .Where(g => guidelineIds.Contains(g.GuidelineId))
            .ToDictionaryAsync(g => g.GuidelineId, g => g.Name, ct);
        var classNames = (await _guidelines.Classifications
                .Where(c => guidelineIds.Contains(c.GuidelineId) && classIds.Contains(c.Identifier))
                .Select(c => new { c.GuidelineId, c.Identifier, c.Name, c.Code })
                .ToListAsync(ct))
            .ToDictionary(c => (c.GuidelineId, c.Identifier), c => GuidelineClassesService.ReadableName(c.Name, c.Code, c.Identifier));
        var propertyNames = (await _guidelines.Properties
                .Where(p => guidelineIds.Contains(p.GuidelineId) && propertyIds.Contains(p.Identifier))
                .Select(p => new { p.GuidelineId, p.Identifier, p.Name, p.Code })
                .ToListAsync(ct))
            .ToDictionary(p => (p.GuidelineId, p.Identifier), p => GuidelineClassesService.PropertyName(p.Name, p.Code, p.Identifier));

        await Send.OkAsync(new AccessRightsExportDTO
        {
            ExportedAt = DateTimeOffset.UtcNow,
            Rules = rules
                .Select(r => new ExportedAccessRuleDTO
                {
                    GuidelineId = r.Target.GuidelineId.ToString("D"),
                    GuidelineName = guidelineNames.GetValueOrDefault(r.Target.GuidelineId),
                    ClassificationId = r.Target.Kind == AccessRuleKind.Guideline ? null : r.Target.ClassificationIdentifier,
                    ClassName = classNames.GetValueOrDefault((r.Target.GuidelineId, r.Target.ClassificationIdentifier)),
                    PropertyId = r.Target.Kind == AccessRuleKind.Property ? r.Target.PropertyIdentifier : null,
                    PropertyName = r.Target.Kind == AccessRuleKind.Property ? propertyNames.GetValueOrDefault((r.Target.GuidelineId, r.Target.PropertyIdentifier)) : null,
                    Right = r.Right,
                })
                .ToList(),
        }, ct);
    }
}
