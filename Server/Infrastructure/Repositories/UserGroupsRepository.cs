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
using Gaeco.Access.Infrastructure.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Serilog;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>
/// Repository for managing user groups by interacting with Keycloak and a local database.
/// </summary>
public class UserGroupsRepository : IUserGroupsRepository
{
    private readonly HttpClient _httpClient;
    private readonly AccessRightDbContext _dbContext;
    private readonly IConfiguration _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserGroupsRepository"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client for making API requests to Keycloak.</param>
    /// <param name="configuration">The application configuration for Keycloak settings.</param>
    /// <param name="dbContext">The database context for user group data.</param>
    public UserGroupsRepository(HttpClient httpClient, IConfiguration configuration, AccessRightDbContext dbContext)
    {
        _httpClient = httpClient;
        _dbContext = dbContext;
        _configuration = configuration;
    }

    /// <summary>
    /// API call to get all User Groups from Keycloak.
    /// </summary>
    /// <returns>A list of all user groups.</returns>
    public async Task<IEnumerable<UserGroup>> GetKeycloakGroups()
    {
        try
        {
            var token = await GetAccessToken();

            var groups = await GetUserGroupsAsync(token);

            // Store groups in the database
            await SyncGroupsWithDatabase(groups);

            return groups;
        }
        catch (Exception ex)
        {
            Log.Error(ex.Message);
            throw;
        }
    }

    /// <summary>
    /// API call to get all groups of a specific user by user ID from Keycloak.
    /// </summary>
    /// <param name="userId">The ID of the user.</param>
    /// <returns>A list of all groups the user belongs to.</returns>
    public async Task<IEnumerable<UserGroup>> GetKeycloakGroupsByUserId(Guid userId)
    {
        try
        {
            var token = await GetAccessToken();
            var groups = await GetUserGroupsByUserIdAsync(token, userId);

            return groups;
        }
        catch (Exception ex)
        {
            Log.Error(ex.Message);
            throw;
        }
    }

    /// <summary>
    /// Retrieves all user groups from the database.
    /// </summary>
    /// <returns>A list of all user groups stored in the database.</returns>
    public async Task<IEnumerable<UserGroup>> GetAllUserGroupsAsync()
    {
        return await _dbContext.UserGroups.Where(g => g.MissingSince == null).ToListAsync();
    }

    /// <summary>
    /// Gets a user group by its ID from the database.
    /// </summary>
    /// <param name="id">The ID of the user group.</param>
    /// <returns>The user group with the specified ID.</returns>
    public async Task<UserGroup> GetUserGroupByIdAsync(Guid id)
    {
        var userGroup = await _dbContext.UserGroups.FirstOrDefaultAsync(g => g.Id == id && g.MissingSince == null);
        if (userGroup == null)
        {
            throw new OperationCanceledException($"User group with ID {id} not found.");
        }
        return userGroup;
    }

    /// <summary>
    /// Synchronizes the groups from Keycloak with the database. A group Keycloak no longer has is marked
    /// missing (<see cref="UserGroup.MissingSince"/>) instead of deleted: its access rights are kept as
    /// orphaned and become active again if the group returns with the same id. Both request the
    /// publication of the group's rights; the groups themselves are published from this table by the
    /// access rights publication.
    /// </summary>
    /// <param name="keycloakGroups">The groups retrieved from Keycloak.</param>
    private async Task SyncGroupsWithDatabase(IEnumerable<UserGroup> keycloakGroups)
    {
        var current = keycloakGroups.ToList();
        var currentIds = current.Select(g => g.Id).ToHashSet();
        var existingGroups = await _dbContext.UserGroups.ToDictionaryAsync(g => g.Id);
        var changedIds = new List<Guid>();

        foreach (var group in current)
        {
            if (existingGroups.TryGetValue(group.Id, out var existing))
            {
                existing.Name = group.Name;
                existing.Path = group.Path;
                if (existing.MissingSince is not null)
                {
                    existing.MissingSince = null;
                    changedIds.Add(existing.Id);
                }
            }
            else
            {
                group.MissingSince = null;
                await _dbContext.UserGroups.AddAsync(group);
            }
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var missing in existingGroups.Values.Where(g => g.MissingSince is null && !currentIds.Contains(g.Id)))
        {
            missing.MissingSince = now;
            changedIds.Add(missing.Id);
        }

        if (changedIds.Count > 0)
        {
            var pairs = await _dbContext.AccessRights
                .Where(ar => changedIds.Contains(ar.UserGroupId))
                .Select(ar => new { ar.UseCaseId, ar.UserGroupId })
                .Distinct()
                .ToListAsync();
            foreach (var pair in pairs)
                _dbContext.RightsPublicationRequests.Add(new RightsPublicationRequest(pair.UseCaseId, pair.UserGroupId));
        }

        await _dbContext.SaveChangesAsync();
    }

    /// <summary>
    /// API call to get access token from Keycloak.
    /// </summary>
    /// <returns>Access Token</returns>
    private async Task<string> GetAccessToken()
    {
        var tokenEndpoint = $"{_configuration["Keycloak:ServerUrl"]}/realms/{_configuration["Keycloak:Realm"]}/protocol/openid-connect/token";
        var clientCredentials = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = AppClient.Id(_configuration),
            ["client_secret"] = AppClient.Secret(_configuration)
        };

        var tokenResponse = await _httpClient.PostAsync(tokenEndpoint, new FormUrlEncodedContent(clientCredentials));
        tokenResponse.EnsureSuccessStatusCode();

        var tokenContent = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>();
        return tokenContent.AccessToken;
    }

    /// <summary>
    /// API call to retrieve all user groups with the access token from Keycloak.
    /// </summary>
    /// <param name="accessToken">The access token for authorization.</param>
    /// <returns>A list of all user groups.</returns>
    private async Task<IEnumerable<UserGroup>> GetUserGroupsAsync(string accessToken)
    {
        var groupsEndpoint = $"{_configuration["Keycloak:ServerUrl"]}/admin/realms/{_configuration["Keycloak:Realm"]}/groups";
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var groupsResponse = await _httpClient.GetAsync(groupsEndpoint);
        groupsResponse.EnsureSuccessStatusCode();

        var groups = await groupsResponse.Content.ReadFromJsonAsync<IEnumerable<UserGroup>>();
        return groups;
    }

    /// <summary>
    /// API call to retrieve all groups of a specific user with the access token from Keycloak.
    /// </summary>
    /// <param name="accessToken">The access token for authorization.</param>
    /// <param name="userId">The ID of the user whose groups are to be retrieved.</param>
    /// <returns>A list of all groups the user belongs to.</returns>
    private async Task<IEnumerable<UserGroup>> GetUserGroupsByUserIdAsync(string accessToken, Guid userId)
    {
        var userGroupsEndpoint = $"{_configuration["Keycloak:ServerUrl"]}/admin/realms/{_configuration["Keycloak:Realm"]}/users/{userId.ToString()}/groups";
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var userGroupsResponse = await _httpClient.GetAsync(userGroupsEndpoint);
        userGroupsResponse.EnsureSuccessStatusCode();

        var userGroups = await userGroupsResponse.Content.ReadFromJsonAsync<IEnumerable<UserGroup>>();
        return userGroups;
    }

}
