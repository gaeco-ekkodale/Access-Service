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
using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Api.Options;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Guideline.Projection;
using Gaeco.UseCase.Projection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// Contract tests of the classification, guideline, use case and user group routes, plus swagger and health.
/// </summary>
public sealed class ReadEndpointsTests(AccessServiceApp app) : EndpointTestBase(app)
{
    #region api/Classifications

    [Fact]
    public async Task GetClassifications_ReturnsListSet()
    {
        App.ClassificationsService.GetClassificationsAsync(Arg.Any<CancellationToken>()).Returns(new ClassificationsListSet
        {
            Classifications = [new ClassificationList { Id = "cls-1", Name = "Wall", PropertyCount = 3 }]
        });

        var response = await Client.GetAsync("/api/Classifications", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var classification = (await ReadJsonAsync(response)).GetProperty("classifications")[0];
        classification.GetProperty("id").GetString().ShouldBe("cls-1");
        classification.GetProperty("propertyCount").GetInt32().ShouldBe(3);
        classification.GetProperty("code").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task GetClassifications_WhenServiceReturnsNull_ReturnsEmptyListSet()
    {
        App.ClassificationsService.GetClassificationsAsync(Arg.Any<CancellationToken>()).Returns((ClassificationsListSet?)null);

        var response = await Client.GetAsync("/api/Classifications", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("classifications").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task GetClassifications_WhenServiceThrows_ReturnsInternalServerError()
    {
        App.ClassificationsService.GetClassificationsAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new Exception("boom"));

        var response = await Client.GetAsync("/api/Classifications", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task GetPropertiesByClassificationId_ReturnsPropertiesWithStorageTypeAsString()
    {
        App.ClassificationsService.GetPropertiesByClassificationIdAsync("cls-1", Arg.Any<CancellationToken>()).Returns(
        [
            new ClassificationPropertyDTO { Id = "p1", Name = "Height", StorageType = StorageType.Integer, PropertySetId = "ps", PropertySetName = "Set" }
        ]);

        var response = await Client.GetAsync("/api/Classifications/classification/cls-1/properties", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var property = (await ReadJsonAsync(response))[0];
        property.GetProperty("id").GetString().ShouldBe("p1");
        property.GetProperty("storageType").GetString().ShouldBe(nameof(StorageType.Integer));
        property.GetProperty("propertySetName").GetString().ShouldBe("Set");
    }

    #endregion

    #region api/Guidelines

    [Fact]
    public async Task GetGuidelines_ReturnsGuidelines()
    {
        App.ClassificationsService.GetGuidelinesAsync(Arg.Any<CancellationToken>()).Returns(
            [new GuidelineDTO { Id = "g1", Name = "IBPDI", Identifier = "ibpdi", Version = "1.0" }]);

        var response = await Client.GetAsync("/api/Guidelines", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var guideline = (await ReadJsonAsync(response))[0];
        guideline.GetProperty("identifier").GetString().ShouldBe("ibpdi");
        guideline.GetProperty("version").GetString().ShouldBe("1.0");
    }

    [Fact]
    public async Task GetClassificationsByGuideline_ReturnsListSet()
    {
        App.ClassificationsService.GetClassificationsByGuidelineAsync("g1", Arg.Any<CancellationToken>())
            .Returns(new ClassificationsListSet { Classifications = [new ClassificationList { Id = "cls-1", Name = "Wall" }] });

        var response = await Client.GetAsync("/api/Guidelines/g1/classifications", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("classifications").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task GetClassificationsByGuideline_WhenUnknown_ReturnsNotFoundProblem()
    {
        App.ClassificationsService.GetClassificationsByGuidelineAsync("unknown", Arg.Any<CancellationToken>())
            .Returns((ClassificationsListSet?)null);

        var response = await Client.GetAsync("/api/Guidelines/unknown/classifications", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await ReadJsonAsync(response);
        problem.GetProperty("status").GetInt32().ShouldBe(404);
        problem.GetProperty("title").GetString().ShouldBe("Not Found");
    }

    [Fact]
    public async Task GetClassificationDetail_ReturnsDetail()
    {
        App.ClassificationsService.GetClassificationDetailByGuidelineAsync("g1", "cls-1", Arg.Any<CancellationToken>())
            .Returns(new ClassificationDetailDTO
            {
                Id = "cls-1",
                Name = "Wall",
                PropertySets = [new PropertySetDetailDTO { Id = "ps", Name = "Set", Properties = [new PropertyDetailDTO { Id = "p1", Name = "Height", StorageType = StorageType.String }] }]
            });

        var response = await Client.GetAsync("/api/Guidelines/g1/classifications/cls-1/detail", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var detail = await ReadJsonAsync(response);
        detail.GetProperty("propertySets")[0].GetProperty("properties")[0].GetProperty("storageType").GetString().ShouldBe(nameof(StorageType.String));
        detail.GetProperty("standaloneProperties").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task GetClassificationDetail_WhenUnknown_ReturnsNotFound()
    {
        App.ClassificationsService.GetClassificationDetailByGuidelineAsync("g1", "unknown", Arg.Any<CancellationToken>())
            .Returns((ClassificationDetailDTO?)null);

        var response = await Client.GetAsync("/api/Guidelines/g1/classifications/unknown/detail", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    #endregion

    #region api/UseCases

    [Fact]
    public async Task GetUseCases_ReturnsTheProjectedUseCasesInCatalogOrder()
    {
        var fire = new UseCaseInfo(Guid.NewGuid(), "Fire protection", "Fire ratings of walls and doors");
        var energy = new UseCaseInfo(Guid.NewGuid(), "Energy", null);
        App.UseCaseCatalog.GetUseCasesAsync(Arg.Any<CancellationToken>()).Returns([energy, fire]);

        var response = await Client.GetAsync("/api/UseCases", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetArrayLength().ShouldBe(2);
        body[0].GetProperty("id").GetGuid().ShouldBe(energy.UseCaseId);
        body[0].GetProperty("name").GetString().ShouldBe("Energy");
        body[0].GetProperty("description").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        body[1].GetProperty("id").GetGuid().ShouldBe(fire.UseCaseId);
        body[1].GetProperty("description").GetString().ShouldBe("Fire ratings of walls and doors");
    }

    [Fact]
    public async Task GetUseCases_WithoutUseCases_ReturnsAnEmptyList()
    {
        App.UseCaseCatalog.GetUseCasesAsync(Arg.Any<CancellationToken>()).Returns([]);

        var response = await Client.GetAsync("/api/UseCases", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task GetUseCases_WhenCatalogThrows_ReturnsInternalServerError()
    {
        App.UseCaseCatalog.GetUseCasesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new Exception("boom"));

        var response = await Client.GetAsync("/api/UseCases", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task GetUseCases_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.GetAsync("/api/UseCases", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await App.UseCaseCatalog.DidNotReceive().GetUseCasesAsync(Arg.Any<CancellationToken>());
    }

    #endregion

    #region api/UserGroups

    [Fact]
    public async Task GetUserGroups_ReturnsStoredGroups()
    {
        var groups = new List<UserGroup> { new() { Id = Guid.NewGuid(), Name = "Group1" }, new() { Id = Guid.NewGuid(), Name = "Group2" } };
        App.UserGroupsRepository.GetAllUserGroupsAsync().Returns(groups);

        var response = await Client.GetAsync("/api/UserGroups", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetArrayLength().ShouldBe(2);
        body[0].GetProperty("id").GetGuid().ShouldBe(groups[0].Id);
        body[1].GetProperty("name").GetString().ShouldBe("Group2");
    }

    [Fact]
    public async Task GetUserGroups_WhenRepositoryThrows_ReturnsInternalServerError()
    {
        App.UserGroupsRepository.GetAllUserGroupsAsync().ThrowsAsync(new Exception("Test Exception"));

        var response = await Client.GetAsync("/api/UserGroups", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task GetUserGroupsByUser_PassesUserIdToRepository()
    {
        var userId = Guid.NewGuid();
        App.UserGroupsRepository.GetKeycloakGroupsByUserId(userId).Returns([new UserGroup { Id = Guid.NewGuid(), Name = "Group1" }]);

        var response = await Client.GetAsync($"/api/UserGroups/user/{userId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response))[0].GetProperty("name").GetString().ShouldBe("Group1");
    }

    [Fact]
    public async Task GetUserGroupsByUser_WithInvalidGuid_ReturnsBadRequest()
    {
        var response = await Client.GetAsync("/api/UserGroups/user/not-a-guid", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await App.UserGroupsRepository.DidNotReceiveWithAnyArgs().GetKeycloakGroupsByUserId(default);
    }

    [Fact]
    public async Task GetUserGroups_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.GetAsync("/api/UserGroups", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    #endregion

    #region swagger / health

    [Fact]
    public async Task SwaggerJson_IsServedAtTheFormerPath_WithTheFormerOperations()
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.GetAsync("/swagger/v1/swagger.json", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var document = await ReadJsonAsync(response);
        var paths = document.GetProperty("paths");
        string[] expectedPaths =
        [
            "/api/AccessRights",
            "/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/export",
            "/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/import",
            "/api/AccessRights/{id}",
            "/api/AccessRights/usecase/{useCaseId}",
            "/api/AccessRights/usergroup/{userGroupId}",
            "/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}",
            "/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/classification/{classificationId}",
            "/api/AccessRights/orphaned",
            "/api/AccessRules/usecases",
            "/api/AccessRules/usecase/{useCaseId}",
            "/api/AccessRules/usecase/{useCaseId}/usergroup/{userGroupId}",
            "/api/Classifications",
            "/api/Classifications/classification/{classificationId}/properties",
            "/api/Guidelines",
            "/api/Guidelines/search",
            "/api/Guidelines/{guidelineId}/classes",
            "/api/Guidelines/{guidelineId}/classes/properties",
            "/api/Guidelines/{guidelineId}/classifications",
            "/api/Guidelines/{guidelineId}/classifications/{classificationId}/detail",
            "/api/UseCases",
            "/api/UserGroups",
            "/api/UserGroups/user/{userId}",
        ];
        paths.EnumerateObject().Select(p => p.Name).ShouldBe(expectedPaths, ignoreOrder: true);
        paths.GetProperty("/api/AccessRules/usecase/{useCaseId}")
            .GetProperty("get").GetProperty("operationId").GetString().ShouldBe("GetAccessRulesAsync");
        paths.GetProperty("/api/AccessRules/usecase/{useCaseId}/usergroup/{userGroupId}")
            .GetProperty("patch").GetProperty("operationId").GetString().ShouldBe("CommitAccessRulesAsync");
        paths.GetProperty("/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/export")
            .GetProperty("get").GetProperty("operationId").GetString().ShouldBe("ExportAccessRightsAsync");
        paths.GetProperty("/api/AccessRights/usecase/{useCaseId}/usergroup/{userGroupId}/import")
            .GetProperty("post").GetProperty("operationId").GetString().ShouldBe("ImportAccessRightsAsync");
        paths.GetProperty("/api/Guidelines/{guidelineId}/classes")
            .GetProperty("get").GetProperty("operationId").GetString().ShouldBe("GetGuidelineClassesAsync");
        paths.GetProperty("/api/Guidelines/{guidelineId}/classes/properties")
            .GetProperty("get").GetProperty("operationId").GetString().ShouldBe("GetClassPropertiesAsync");
        paths.GetProperty("/api/Guidelines/search")
            .GetProperty("get").GetProperty("operationId").GetString().ShouldBe("SearchGuidelinesAsync");
        paths.GetProperty("/api/AccessRights").GetProperty("get").GetProperty("tags")[0].GetString().ShouldBe("AccessRights");
        paths.GetProperty("/api/UseCases").GetProperty("get").GetProperty("operationId").GetString().ShouldBe("GetUseCases");
        var deleteOrphaned = paths.GetProperty("/api/AccessRights/orphaned").GetProperty("delete");
        deleteOrphaned.GetProperty("operationId").GetString().ShouldBe("DeleteOrphanedAccessRightsAsync");
        deleteOrphaned.GetProperty("parameters").EnumerateArray().Select(p => (p.GetProperty("name").GetString(), p.GetProperty("in").GetString()))
            .ShouldBe([("useCaseId", "query"), ("userGroupId", "query")], ignoreOrder: true);
        document.GetProperty("components").GetProperty("schemas").GetProperty("UseCaseDTO").GetProperty("required").EnumerateArray()
            .Select(r => r.GetString()).ShouldBe(["id", "name"], ignoreOrder: true);
        document.GetProperty("components").GetProperty("schemas").TryGetProperty("AccessRightDTO", out _).ShouldBeTrue();
        document.GetProperty("servers")[0].GetProperty("url").GetString().ShouldBe("http://localhost");
    }

    [Fact]
    public async Task SwaggerUi_IsServedAnonymously()
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.GetAsync("/swagger/index.html", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Health_IsServedAnonymously()
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.GetAsync("/health", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    #endregion

    #region configuration

    /// <summary>The guideline projection gets the broker address and the login from <see cref="KafkaOptions"/>.</summary>
    [Fact]
    public void GuidelineProjection_GetsTheAddressOfTheServiceKafkaOptions()
    {
        var kafka = App.Services.GetRequiredService<IOptions<KafkaOptions>>().Value;
        var projection = App.Services.GetRequiredService<IOptions<GuidelineProjectionOptions>>().Value;

        projection.BootstrapServers.ShouldBe("localhost:9092");
        projection.BootstrapServers.ShouldBe(kafka.Address);
        projection.ConsumerGroup.ShouldBe("core-access.guideline");
        projection.ConfigureKafka.ShouldNotBeNull();
    }

    /// <summary>The use case projection gets the broker address and the login from <see cref="KafkaOptions"/>.</summary>
    [Fact]
    public void UseCaseProjection_GetsTheAddressOfTheServiceKafkaOptions()
    {
        var kafka = App.Services.GetRequiredService<IOptions<KafkaOptions>>().Value;
        var projection = App.Services.GetRequiredService<IOptions<UseCaseProjectionOptions>>().Value;

        projection.BootstrapServers.ShouldBe(kafka.Address);
        projection.ConsumerGroup.ShouldBe("core-access.usecase");
        projection.ConfigureKafka.ShouldNotBeNull();
    }

    #endregion
}
