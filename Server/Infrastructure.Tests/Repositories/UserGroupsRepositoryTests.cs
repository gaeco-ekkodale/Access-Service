// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Bogus;
using Shouldly;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gaeco.Access.Infrastructure.Tests.Repositories;

public class UserGroupsRepositoryTests : IDisposable
{
    private static Faker<UserGroup> FakerUserGroup => new Faker<UserGroup>()
        .RuleFor(g => g.Id, f => Guid.NewGuid())
        .RuleFor(g => g.Name, f => f.Commerce.Department())
        .RuleFor(g => g.Path, (f, g) => "/" + g.Name);

    private readonly AccessRightDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly HttpClient _httpClient;
    private readonly HttpMessageHandlerMock _handlerMock;
    private readonly UserGroupsRepository _repo;

    public UserGroupsRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<AccessRightDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _context = new AccessRightDbContext(options);

        // Mock configuration
        _configuration = Substitute.For<IConfiguration>();
        _configuration["Keycloak:ServerUrl"].Returns("https://keycloak-server");
        _configuration["Keycloak:Realm"].Returns("test-realm");
        _configuration["KEYCLOAK_CLIENT_ID"].Returns("test-client");
        _configuration["KEYCLOAK_CLIENT_SECRET"].Returns("test-secret");

        // Setup HTTP mock
        _handlerMock = new HttpMessageHandlerMock();
        _httpClient = new HttpClient(_handlerMock);

        _repo = new UserGroupsRepository(_httpClient, _configuration, _context);
    }

    [Fact]
    public async Task GetAllUserGroupsAsync_ShouldReturnAllGroups()
    {
        // Arrange
        var groups = FakerUserGroup.Generate(3);
        await _context.UserGroups.AddRangeAsync(groups, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var result = await _repo.GetAllUserGroupsAsync();

        // Assert
        result.Count().ShouldBe(3);
        result.Select(g => g.Id).ShouldBe(groups.Select(g => g.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task GetUserGroupByIdAsync_WhenGroupExists_ShouldReturnGroup()
    {
        // Arrange
        var group = FakerUserGroup.Generate();
        await _context.UserGroups.AddAsync(group, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Act
        var result = await _repo.GetUserGroupByIdAsync(group.Id);

        // Assert
        result.ShouldNotBeNull();
        result.Id.ShouldBe(group.Id);
        result.Name.ShouldBe(group.Name);
    }

    [Fact]
    public async Task GetUserGroupByIdAsync_WhenGroupDoesNotExist_ShouldThrowException()
    {
        // Arrange
        var nonExistentId = Guid.NewGuid();

        // Act
        var act = async () => await _repo.GetUserGroupByIdAsync(nonExistentId);

        // Assert
        // Shouldly reports a canceled task as "A task was canceled." and loses the message, so the
        // exception is caught by xUnit, which rethrows the original OperationCanceledException.
        (await Assert.ThrowsAsync<OperationCanceledException>(act)).Message.ShouldBe($"User group with ID {nonExistentId} not found.");
    }

    [Fact]
    public async Task GetKeycloakGroups_ShouldFetchGroupsAndSyncWithDatabase()
    {
        // Arrange
        var keycloakGroups = FakerUserGroup.Generate(3);

        // Mock token response
        var tokenResponse = new { access_token = "test-token", expires_in = 300, token_type = "Bearer" };
        _handlerMock.SetupResponse(HttpMethod.Post, "https://keycloak-server/realms/test-realm/protocol/openid-connect/token",
            JsonSerializer.Serialize(tokenResponse), HttpStatusCode.OK);

        // Mock groups response
        _handlerMock.SetupResponse(HttpMethod.Get, "https://keycloak-server/admin/realms/test-realm/groups",
            JsonSerializer.Serialize(keycloakGroups), HttpStatusCode.OK);

        // Act
        var result = await _repo.GetKeycloakGroups();

        // Assert
        result.Count().ShouldBe(3);
        result.Select(g => g.Id).ShouldBe(keycloakGroups.Select(g => g.Id), ignoreOrder: true);

        // Verify database sync
        var dbGroups = await _context.UserGroups.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        dbGroups.Count().ShouldBe(3);
        dbGroups.Select(g => g.Id).ShouldBe(keycloakGroups.Select(g => g.Id), ignoreOrder: true);

        dbGroups.Select(g => g.Path).ShouldBe(keycloakGroups.Select(g => g.Path), ignoreOrder: true);
    }

    [Fact]
    public async Task GetKeycloakGroups_WhenGroupsChange_ShouldUpdateNameAndPath()
    {
        // Arrange - Add initial groups to the database
        var existingGroups = FakerUserGroup.Generate(2);
        await _context.UserGroups.AddRangeAsync(existingGroups, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // One group will remain unchanged, one will be updated, and one new group will be added
        var unchangedGroup = existingGroups[0];
        var updatedGroup = new UserGroup { Id = existingGroups[1].Id, Name = "Updated Name", Path = "/Parent/Updated Name" };
        var newGroup = FakerUserGroup.Generate();

        var keycloakGroups = new List<UserGroup> { unchangedGroup, updatedGroup, newGroup };

        // Mock token response
        var tokenResponse = new { access_token = "test-token", expires_in = 300, token_type = "Bearer" };
        _handlerMock.SetupResponse(HttpMethod.Post, "https://keycloak-server/realms/test-realm/protocol/openid-connect/token",
            JsonSerializer.Serialize(tokenResponse), HttpStatusCode.OK);

        // Mock groups response
        _handlerMock.SetupResponse(HttpMethod.Get, "https://keycloak-server/admin/realms/test-realm/groups",
            JsonSerializer.Serialize(keycloakGroups), HttpStatusCode.OK);

        // Act
        var result = await _repo.GetKeycloakGroups();

        // Assert
        result.Count().ShouldBe(3);

        // Verify database sync
        var dbGroups = await _context.UserGroups.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        dbGroups.Count().ShouldBe(3);
        dbGroups.Select(g => g.Id).ShouldBe(keycloakGroups.Select(g => g.Id), ignoreOrder: true);

        // Verify the updated name
        var updatedDbGroup = await _context.UserGroups.FindAsync(new object?[] { updatedGroup.Id }, TestContext.Current.CancellationToken);
        updatedDbGroup.Name.ShouldBe("Updated Name");
        updatedDbGroup.Path.ShouldBe("/Parent/Updated Name");
    }

    [Fact]
    public async Task GetKeycloakGroups_WithRemovedGroups_KeepsThemAsMissingWithTheirAccessRights()
    {
        // Arrange - Add initial groups to the database
        var existingGroups = FakerUserGroup.Generate(3);
        var useCaseId = Guid.NewGuid();
        _context.AccessRights.AddRange(
            new AccessRight("kept", "p", "c", existingGroups[0].Id, useCaseId, "p", Gaeco.Access.Domain.Models.Enums.PropertyRight.Read),
            new AccessRight("orphaned", "p", "c", existingGroups[1].Id, useCaseId, "p", Gaeco.Access.Domain.Models.Enums.PropertyRight.Read));
        await _context.UserGroups.AddRangeAsync(existingGroups, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Return only one of the groups from Keycloak, simulating that two were deleted
        var remainingGroup = existingGroups[0];
        SetupKeycloakGroups(remainingGroup);

        // Act
        var result = await _repo.GetKeycloakGroups();

        // Assert
        result.Count().ShouldBe(1);

        // The removed groups are kept as missing and no longer listed
        var dbGroups = await _context.UserGroups.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        dbGroups.Where(g => g.MissingSince is null).Select(g => g.Id).ShouldBe([remainingGroup.Id]);
        dbGroups.Where(g => g.MissingSince is not null).Select(g => g.Id).ShouldBe([existingGroups[1].Id, existingGroups[2].Id], ignoreOrder: true);
        (await _repo.GetAllUserGroupsAsync()).Select(g => g.Id).ShouldBe([remainingGroup.Id]);
        await Assert.ThrowsAsync<OperationCanceledException>(() => _repo.GetUserGroupByIdAsync(existingGroups[1].Id));

        // Their rights are kept, and the pair is published again (without them)
        (await _context.AccessRights.Select(ar => ar.Id).ToListAsync(TestContext.Current.CancellationToken)).ShouldBe(["kept", "orphaned"], ignoreOrder: true);
        var request = await _context.RightsPublicationRequests.SingleAsync(TestContext.Current.CancellationToken);
        (request.UseCaseId, request.UserGroupId).ShouldBe((useCaseId, existingGroups[1].Id));
    }

    [Fact]
    public async Task GetKeycloakGroups_WithAGroupStillMissing_RequestsNothingAgain()
    {
        // Arrange - a group missing since an earlier sync, with a right
        var group = FakerUserGroup.Generate();
        group.MissingSince = DateTimeOffset.UtcNow.AddHours(-1);
        _context.AccessRights.Add(new AccessRight("orphaned", "p", "c", group.Id, Guid.NewGuid(), "p", Gaeco.Access.Domain.Models.Enums.PropertyRight.Read));
        await _context.UserGroups.AddAsync(group, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        SetupKeycloakGroups();

        // Act
        await _repo.GetKeycloakGroups();

        // Assert
        (await _context.UserGroups.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).MissingSince.ShouldBe(group.MissingSince);
        (await _context.RightsPublicationRequests.AnyAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task GetKeycloakGroups_WithAMissingGroupBack_ActivatesItAndRequestsItsRights()
    {
        // Arrange - a missing group with a right comes back with the same id and a new name
        var group = FakerUserGroup.Generate();
        group.MissingSince = DateTimeOffset.UtcNow.AddHours(-1);
        var useCaseId = Guid.NewGuid();
        _context.AccessRights.Add(new AccessRight("back", "p", "c", group.Id, useCaseId, "p", Gaeco.Access.Domain.Models.Enums.PropertyRight.Read));
        await _context.UserGroups.AddAsync(group, TestContext.Current.CancellationToken);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        SetupKeycloakGroups(new UserGroup { Id = group.Id, Name = "Renamed", Path = "/Renamed" });

        // Act
        await _repo.GetKeycloakGroups();

        // Assert
        var stored = await _context.UserGroups.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        stored.MissingSince.ShouldBeNull();
        stored.Name.ShouldBe("Renamed");
        (await _repo.GetAllUserGroupsAsync()).Select(g => g.Id).ShouldBe([group.Id]);
        var request = await _context.RightsPublicationRequests.SingleAsync(TestContext.Current.CancellationToken);
        (request.UseCaseId, request.UserGroupId).ShouldBe((useCaseId, group.Id));
    }

    private void SetupKeycloakGroups(params UserGroup[] groups)
    {
        var tokenResponse = new { access_token = "test-token", expires_in = 300, token_type = "Bearer" };
        _handlerMock.SetupResponse(HttpMethod.Post, "https://keycloak-server/realms/test-realm/protocol/openid-connect/token",
            JsonSerializer.Serialize(tokenResponse), HttpStatusCode.OK);
        _handlerMock.SetupResponse(HttpMethod.Get, "https://keycloak-server/admin/realms/test-realm/groups",
            JsonSerializer.Serialize(groups.Select(g => new { g.Id, g.Name, g.Path })), HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetKeycloakGroupsByUserId_ShouldReturnUserGroups()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var userGroups = FakerUserGroup.Generate(2);

        // Mock token response
        var tokenResponse = new { access_token = "test-token", expires_in = 300, token_type = "Bearer" };
        _handlerMock.SetupResponse(HttpMethod.Post, "https://keycloak-server/realms/test-realm/protocol/openid-connect/token",
            JsonSerializer.Serialize(tokenResponse), HttpStatusCode.OK);

        // Mock user groups response
        _handlerMock.SetupResponse(HttpMethod.Get, $"https://keycloak-server/admin/realms/test-realm/users/{userId}/groups",
            JsonSerializer.Serialize(userGroups), HttpStatusCode.OK);

        // Act
        var result = await _repo.GetKeycloakGroupsByUserId(userId);

        // Assert
        result.Count().ShouldBe(2);
        result.Select(g => g.Id).ShouldBe(userGroups.Select(g => g.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task GetKeycloakGroups_WhenHttpRequestFails_ShouldThrowException()
    {
        // Arrange
        // Mock token response
        var tokenResponse = new { access_token = "test-token", expires_in = 300, token_type = "Bearer" };
        _handlerMock.SetupResponse(HttpMethod.Post, "https://keycloak-server/realms/test-realm/protocol/openid-connect/token",
            JsonSerializer.Serialize(tokenResponse), HttpStatusCode.OK);

        // Mock groups response with error
        _handlerMock.SetupResponse(HttpMethod.Get, "https://keycloak-server/admin/realms/test-realm/groups",
            "Error", HttpStatusCode.InternalServerError);

        // Act
        var act = async () => await _repo.GetKeycloakGroups();

        // Assert
        await Should.ThrowAsync<HttpRequestException>(act);
    }

    public void Dispose()
    {
        _context.Dispose();
        _httpClient.Dispose();
    }
}

/// <summary>
/// Mock HttpMessageHandler for testing HTTP requests
/// </summary>
public class HttpMessageHandlerMock : HttpMessageHandler
{
    private readonly Dictionary<string, (HttpStatusCode StatusCode, string Content)> _responses = new();

    public void SetupResponse(HttpMethod method, string requestUri, string content, HttpStatusCode statusCode)
    {
        _responses[$"{method}:{requestUri}"] = (statusCode, content);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = $"{request.Method}:{request.RequestUri}";

        if (_responses.TryGetValue(key, out var response))
        {
            var responseMessage = new HttpResponseMessage(response.StatusCode)
            {
                Content = new StringContent(response.Content)
            };

            // Set content type to application/json
            responseMessage.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

            return Task.FromResult(responseMessage);
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }
}