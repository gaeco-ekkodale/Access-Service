// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Net;
using System.Text.Json;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Endpoints;

/// <summary>
/// Contract tests of the routes reading the access right rows, and of deleting orphaned rows.
/// </summary>
public sealed class AccessRightsEndpointsTests(AccessServiceApp app) : EndpointTestBase(app)
{
    private static readonly Guid UseCaseId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid UserGroupId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    private static AccessRight Entity(string id, PropertyRight right = PropertyRight.Read)
        => new(id, "Test Right", $"gcid-{id}", UserGroupId, UseCaseId, $"gcpid-{id}", right);

    private static IAsyncEnumerable<ListedAccessRight> Listed(params ListedAccessRight[] rights) => rights.ToAsyncEnumerable();

    private static ListedAccessRight Active(string id, PropertyRight right = PropertyRight.Read) => new(Entity(id, right), null);

    /// <summary>Rights whose read fails on the first row, as a lost database connection does.</summary>
    private static async IAsyncEnumerable<ListedAccessRight> Failing()
    {
        await Task.Yield();
        throw new Exception("Test exception");
#pragma warning disable CS0162 // The yield only makes the method an iterator.
        yield break;
#pragma warning restore CS0162
    }

    #region GET

    [Fact]
    public async Task GetAll_ReturnsMappedAccessRights()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(null, null)
            .Returns(Listed(Active("1"), new ListedAccessRight(Entity("2", PropertyRight.Write), AccessRightOrphanReason.PropertyMissing)));

        var response = await Client.GetAsync("/api/AccessRights", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetArrayLength().ShouldBe(2);
        body[0].EnumerateObject().Select(p => p.Name).ShouldBe(
            ["id", "name", "guidelineClassificationId", "userGroupId", "useCaseId", "guidlineClassificationPropertyId", "right", "orphanReason"],
            ignoreOrder: true);
        body[0].GetProperty("orphanReason").ValueKind.ShouldBe(JsonValueKind.Null);
        body[1].GetProperty("right").GetString().ShouldBe("Write");
        body[1].GetProperty("orphanReason").GetString().ShouldBe("PropertyMissing");
    }

    [Fact]
    public async Task GetAll_WithoutAccessRights_ReturnsEmptyArray()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(null, null).Returns(Listed());

        var response = await Client.GetAsync("/api/AccessRights", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task GetAll_WhenRepositoryThrows_ReturnsInternalServerError()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(null, null).Returns(Failing());

        var response = await Client.GetAsync("/api/AccessRights", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task GetById_ReturnsAccessRight()
    {
        App.AccessRightsRepository.GetAccessRightAsync("1").Returns(Entity("1"));

        var response = await Client.GetAsync("/api/AccessRights/1", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetProperty("id").GetString().ShouldBe("1");
        body.GetProperty("name").GetString().ShouldBe("Test Right");
        body.GetProperty("guidelineClassificationId").GetString().ShouldBe("gcid-1");
    }

    [Fact]
    public async Task GetById_WhenNotFound_ReturnsNotFoundWithMessage()
    {
        App.AccessRightsRepository.GetAccessRightAsync("1").Returns((AccessRight)null!);

        var response = await Client.GetAsync("/api/AccessRights/1", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ReadJsonAsync(response)).GetString().ShouldBe("Access right not found");
    }

    [Fact]
    public async Task GetByUseCase_PassesRouteValueToRepository()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(UseCaseId, null).Returns(Listed(Active("1")));

        var response = await Client.GetAsync($"/api/AccessRights/usecase/{UseCaseId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task GetByUserGroup_PassesRouteValueToRepository()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(null, UserGroupId).Returns(Listed(Active("1")));

        var response = await Client.GetAsync($"/api/AccessRights/usergroup/{UserGroupId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task GetByUseCaseUserGroup_PassesRouteValuesToRepository()
    {
        App.AccessRightsRepository.GetAccessRightsByUseCaseUserGroupAsync(UseCaseId.ToString(), UserGroupId.ToString())
            .Returns([Entity("1"), Entity("2")]);

        var response = await Client.GetAsync($"/api/AccessRights/usecase/{UseCaseId}/usergroup/{UserGroupId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task GetByUseCaseUserGroup_MarksTheOrphanedRightsWithTheirReason()
    {
        App.AccessRightsRepository.GetAccessRightsByUseCaseUserGroupAsync(UseCaseId.ToString(), UserGroupId.ToString())
            .Returns([Entity("1"), Entity("2"), Entity("3")]);
        App.AccessRightsRepository
            .GetOrphanReasonsAsync(Arg.Is<IReadOnlyCollection<string>>(ids => ids.SequenceEqual(new[] { "1", "2", "3" })), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, AccessRightOrphanReason>
            {
                ["2"] = AccessRightOrphanReason.ClassificationMissing,
                ["3"] = AccessRightOrphanReason.UseCaseMissing,
            });

        var response = await Client.GetAsync($"/api/AccessRights/usecase/{UseCaseId}/usergroup/{UserGroupId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.EnumerateArray().Select(r => r.GetProperty("orphanReason").ValueKind == JsonValueKind.Null ? null : r.GetProperty("orphanReason").GetString())
            .ShouldBe([null, "ClassificationMissing", "UseCaseMissing"]);
    }

    [Fact]
    public async Task GetByUseCaseUserGroupClassification_PassesRouteValuesToRepository()
    {
        App.AccessRightsRepository
            .GetAccessRightsByUseCaseUserGroupClassificationAsync(UseCaseId.ToString(), UserGroupId.ToString(), "cls-1")
            .Returns([Entity("1")]);

        var response = await Client.GetAsync($"/api/AccessRights/usecase/{UseCaseId}/usergroup/{UserGroupId}/classification/cls-1", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task DeleteOrphaned_OfAUseCaseAndUserGroup_PassesTheQueryAndReturnsTheCount()
    {
        App.AccessRightsService.DeleteOrphanedAccessRightsAsync(UseCaseId, UserGroupId, Arg.Any<CancellationToken>()).Returns(3);

        var response = await Client.DeleteAsync($"/api/AccessRights/orphaned?useCaseId={UseCaseId}&userGroupId={UserGroupId}", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("deleted").GetInt32().ShouldBe(3);
    }

    [Fact]
    public async Task DeleteOrphaned_WithoutQuery_DeletesAllOrphanedRights()
    {
        App.AccessRightsService.DeleteOrphanedAccessRightsAsync(null, null, Arg.Any<CancellationToken>()).Returns(7);

        var response = await Client.DeleteAsync("/api/AccessRights/orphaned", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("deleted").GetInt32().ShouldBe(7);
    }

    [Fact]
    public async Task DeleteOrphaned_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var anonymous = App.CreateClient();

        var response = await anonymous.DeleteAsync("/api/AccessRights/orphaned", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await App.AccessRightsService.DidNotReceiveWithAnyArgs().DeleteOrphanedAccessRightsAsync(default, default, Ct);
    }

    [Fact]
    public async Task Routes_AreCaseInsensitive_LikeMvc()
    {
        App.AccessRightsRepository.StreamAccessRightsAsync(null, null).Returns(Listed());

        var response = await Client.GetAsync("/api/accessrights", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    #endregion
}
