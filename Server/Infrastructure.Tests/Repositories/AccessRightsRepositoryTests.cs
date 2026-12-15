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
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Domain.Repositories;
using Gaeco.Access.Infrastructure.Repositories;
using Bogus;
using Shouldly;
using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Infrastructure.Tests.Repositories;

public class AccessRightsRepositoryTests : IDisposable
{
    private static Faker<AccessRight> FakerAccessRight => new Faker<AccessRight>()
        .CustomInstantiator(f => new AccessRight(
            f.Random.AlphaNumeric(10),
            f.Lorem.Word(),
            f.Random.AlphaNumeric(8),
            Guid.NewGuid(),
            Guid.NewGuid(),
            f.Random.AlphaNumeric(8),
            (PropertyRight)f.Random.Int(0, 2)));

    private readonly AccessRightDbContext _context;
    private readonly AccessRightsRepository _repo;

    public AccessRightsRepositoryTests()
    {
        var options = new DbContextOptionsBuilder<AccessRightDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _context = new AccessRightDbContext(options);
        _repo = new AccessRightsRepository(_context);
    }

    private async Task<List<AccessRight>> ListAsync(Guid? useCaseId, Guid? userGroupId)
    {
        var rights = new List<AccessRight>();
        await foreach (var listed in _repo.StreamAccessRightsAsync(useCaseId, userGroupId).WithCancellation(TestContext.Current.CancellationToken))
            rights.Add(listed.AccessRight);
        return rights;
    }

    [Fact]
    public async Task When_GettingAllAccessRights_Then_ReturnsAllPersisted()
    {
        var list = FakerAccessRight.Generate(3);
        foreach (var ar in list)
        {
            _context.AccessRights.Add(ar);
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var all = await ListAsync(null, null);
        all.Count().ShouldBe(3);
        all.Select(a => a.Id).ShouldBe(list.Select(l => l.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task When_GettingNonExistingAccessRight_Then_ThrowsOperationCanceledException()
    {
        var act = async () => await _repo.GetAccessRightAsync(Guid.NewGuid().ToString("N"));

        // Shouldly reports a canceled task as "A task was canceled." and loses the message, so the
        // exception is caught by xUnit, which rethrows the original OperationCanceledException.
        (await Assert.ThrowsAsync<OperationCanceledException>(act)).Message.ShouldBe("Access Right not found");
    }

    [Fact]
    public async Task When_GettingAccessRightsByUseCase_Then_ReturnsMatchingAccessRights()
    {
        // Create access rights with different use case IDs
        var useCaseId = Guid.NewGuid();
        var matchingAccessRights = FakerAccessRight.Clone()
            .RuleFor(ar => ar.UseCaseId, useCaseId)
            .Generate(2);

        var nonMatchingAccessRights = FakerAccessRight.Generate(2);

        foreach (var ar in matchingAccessRights.Concat(nonMatchingAccessRights))
        {
            _context.AccessRights.Add(ar);
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await ListAsync(useCaseId, null);

        result.Count().ShouldBe(2);
        result.Select(r => r.Id).ShouldBe(matchingAccessRights.Select(m => m.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task When_GettingAccessRightsByUserGroup_Then_ReturnsMatchingAccessRights()
    {
        // Create access rights with different user group IDs
        var userGroupId = Guid.NewGuid();
        var matchingAccessRights = FakerAccessRight.Clone()
            .RuleFor(ar => ar.UserGroupId, userGroupId)
            .Generate(2);

        var nonMatchingAccessRights = FakerAccessRight.Generate(2);

        foreach (var ar in matchingAccessRights.Concat(nonMatchingAccessRights))
        {
            _context.AccessRights.Add(ar);
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await ListAsync(null, userGroupId);

        result.Count().ShouldBe(2);
        result.Select(r => r.Id).ShouldBe(matchingAccessRights.Select(m => m.Id), ignoreOrder: true);
    }

    [Fact]
    public async Task When_GettingAccessRightsByUseCaseAndUserGroup_Then_ReturnsMatchingAccessRights()
    {
        var useCaseId = Guid.NewGuid();
        var userGroupId = Guid.NewGuid();

        // Create access rights with the specific use case and user group
        var matchingAccessRights = FakerAccessRight.Clone()
            .RuleFor(ar => ar.UseCaseId, useCaseId)
            .RuleFor(ar => ar.UserGroupId, userGroupId)
            .Generate(2);

        // Create access rights with only matching use case
        var matchingUseCaseOnly = FakerAccessRight.Clone()
            .RuleFor(ar => ar.UseCaseId, useCaseId)
            .Generate(1);

        // Create access rights with only matching user group
        var matchingUserGroupOnly = FakerAccessRight.Clone()
            .RuleFor(ar => ar.UserGroupId, userGroupId)
            .Generate(1);

        // Create completely non-matching access rights
        var nonMatchingAccessRights = FakerAccessRight.Generate(1);

        foreach (var ar in matchingAccessRights
            .Concat(matchingUseCaseOnly)
            .Concat(matchingUserGroupOnly)
            .Concat(nonMatchingAccessRights))
        {
            _context.AccessRights.Add(ar);
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = (await _repo.GetAccessRightsByUseCaseUserGroupAsync(
            useCaseId.ToString(), userGroupId.ToString())).ToList();

        result.Count().ShouldBe(2);
        result.Select(r => r.Id).ShouldBe(matchingAccessRights.Select(m => m.Id), ignoreOrder: true);
    }

    public void Dispose()
    {
        _context.Dispose();
    }
}
