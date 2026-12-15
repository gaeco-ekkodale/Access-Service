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
using Gaeco.Access.Api.Mapping;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Mapping;

/// <summary>
/// Pins the Mapperly mappings to the behaviour of the former AutoMapper profiles: every member maps by name.
/// </summary>
public class MapperTests
{
    private static readonly Guid UserGroupId = Guid.NewGuid();
    private static readonly Guid UseCaseId = Guid.NewGuid();

    [Fact]
    public void AccessRight_ToDto_MapsEveryMember()
    {
        var entity = new AccessRight("id-1", "Name", "cls-1", UserGroupId, UseCaseId, "cls-1/p1", PropertyRight.Write);

        var dto = entity.ToDto();

        dto.ShouldSatisfyAllConditions(
            () => dto.Id.ShouldBe("id-1"),
            () => dto.Name.ShouldBe("Name"),
            () => dto.GuidelineClassificationId.ShouldBe("cls-1"),
            () => dto.UserGroupId.ShouldBe(UserGroupId),
            () => dto.UseCaseId.ShouldBe(UseCaseId),
            () => dto.GuidlineClassificationPropertyId.ShouldBe("cls-1/p1"),
            () => dto.Right.ShouldBe(PropertyRight.Write),
            () => dto.OrphanReason.ShouldBeNull());
    }

    [Fact]
    public void AccessRight_ToDtosWithOrphanReasons_SetsTheReasonOfTheOrphanedOnes()
    {
        AccessRight[] entities =
        [
            new("active", "Name", "cls-1", UserGroupId, UseCaseId, "p1", PropertyRight.Write),
            new("orphaned", "Name", "cls-2", UserGroupId, UseCaseId, "p1", PropertyRight.Read),
        ];

        var dtos = entities.ToDtos(new Dictionary<string, AccessRightOrphanReason> { ["orphaned"] = AccessRightOrphanReason.ClassificationMissing });

        dtos.Select(d => (d.Id, d.OrphanReason)).ShouldBe([("active", null), ("orphaned", AccessRightOrphanReason.ClassificationMissing)]);
    }

    [Fact]
    public void AccessRightDto_ToEntity_MapsEveryMember()
    {
        var dto = new AccessRightDTO
        {
            Id = "id-1",
            Name = "Name",
            GuidelineClassificationId = "cls-1",
            UserGroupId = UserGroupId,
            UseCaseId = UseCaseId,
            GuidlineClassificationPropertyId = "cls-1/p1",
            Right = PropertyRight.Read
        };

        var entity = dto.ToEntity();

        entity.ShouldSatisfyAllConditions(
            () => entity.Id.ShouldBe("id-1"),
            () => entity.Name.ShouldBe("Name"),
            () => entity.GuidelineClassificationId.ShouldBe("cls-1"),
            () => entity.UserGroupId.ShouldBe(UserGroupId),
            () => entity.UseCaseId.ShouldBe(UseCaseId),
            () => entity.GuidlineClassificationPropertyId.ShouldBe("cls-1/p1"),
            () => entity.Right.ShouldBe(PropertyRight.Read));
    }

    [Fact]
    public void AccessRight_ToDtos_KeepsOrder()
    {
        var entities = new[]
        {
            new AccessRight("b", "B", "c", UserGroupId, UseCaseId, "p", PropertyRight.Read),
            new AccessRight("a", "A", "c", UserGroupId, UseCaseId, "p", PropertyRight.None),
        };

        entities.ToDtos().Select(d => d.Id).ShouldBe(["b", "a"]);
    }

    [Fact]
    public void UserGroup_MapsBothWays()
    {
        var group = new UserGroup { Id = Guid.NewGuid(), Name = "Group", Path = "/Planners/Group" };

        var dto = group.ToDto();
        var back = dto.ToEntity();

        dto.Id.ShouldBe(group.Id);
        dto.Name.ShouldBe("Group");
        back.Id.ShouldBe(group.Id);
        back.Name.ShouldBe("Group");
        new[] { group }.ToDtos().Single().Name.ShouldBe("Group");
    }

    [Theory]
    [InlineData(PropertyRight.None, PropertyRightDto.None)]
    [InlineData(PropertyRight.Write, PropertyRightDto.Write)]
    [InlineData(PropertyRight.Read, PropertyRightDto.Read)]
    public void PropertyRight_MapsByValue(PropertyRight right, PropertyRightDto expected)
    {
        right.ToDto().ShouldBe(expected);
        expected.ToDomain().ShouldBe(right);
    }
}
