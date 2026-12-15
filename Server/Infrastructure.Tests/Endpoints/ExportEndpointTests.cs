// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Text.Json.Nodes;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using Gaeco.Guideline.Projection.Testing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.Endpoints;

/// <summary>The export names guidelines, classes and properties as the rights explorer does.</summary>
public sealed class ExportEndpointTests : IClassFixture<ApiWithPostgresFixture>
{
    private static readonly Guid Ifc = Guid.Parse("1fc00000-0000-0000-0000-000000000001");
    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Group = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private readonly ApiWithPostgresFixture _fixture;

    public ExportEndpointTests(ApiWithPostgresFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Export_NamesAPropertyByItsName_ElseItsCode_ElseItsId()
    {
        using (var scope = _fixture.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuidelineProjector>().ApplyAsync(new ClassificationUpserted
            {
                GuidelineId = Ifc,
                Classification = new ClassificationContent
                {
                    Identifier = "IfcWall",
                    Code = "IfcWall",
                    Properties =
                    [
                        Cp(new PropertyContent { Identifier = "FireRating", Name = "Fire rating" }),
                        Cp(new PropertyContent { Identifier = "IsExternal", Name = " ", Code = "Is external" }),
                        Cp(new PropertyContent { Identifier = "Tag" }),
                    ],
                },
            }, Ct);

            var db = scope.ServiceProvider.GetRequiredService<AccessRightDbContext>();
            db.AccessRules.AddRange(
                new AccessRule(UseCase, Group, AccessRuleTarget.Of(Ifc, "IfcWall"), PropertyRight.Read),
                new AccessRule(UseCase, Group, AccessRuleTarget.Of(Ifc, "IfcWall", "FireRating"), PropertyRight.Write),
                new AccessRule(UseCase, Group, AccessRuleTarget.Of(Ifc, "IfcWall", "IsExternal"), PropertyRight.Write),
                new AccessRule(UseCase, Group, AccessRuleTarget.Of(Ifc, "IfcWall", "Tag"), PropertyRight.None));
            await db.SaveChangesAsync(Ct);
        }
        using var client = _fixture.CreateClient();

        var response = await client.GetAsync($"/api/AccessRights/usecase/{UseCase}/usergroup/{Group}/export", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rules = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!["rules"]!.AsArray();
        rules.Select(r => (r!["className"]?.GetValue<string>(), r["propertyName"]?.GetValue<string>()))
            .ShouldBe([("Wall", null), ("Wall", "Fire rating"), ("Wall", "Is external"), ("Wall", "Tag")], ignoreOrder: true);
    }

    private static ClassificationPropertyContent Cp(PropertyContent property) => new() { Identifier = property.Identifier, Property = property };
}
