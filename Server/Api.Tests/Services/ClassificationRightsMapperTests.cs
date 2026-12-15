// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Api.Services.Publishing;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Contracts;
using Shouldly;

namespace Gaeco.Access.Api.Tests.Services;

public class ClassificationRightsMapperTests
{
    private static readonly Guid UseCase = Guid.NewGuid();
    private static readonly Guid Group = Guid.NewGuid();

    [Fact]
    public void Map_Rights_OneOrderedEventPerClassificationWithoutNone()
    {
        var events = ClassificationRightsMapper.Map(UseCase, Group,
        [
            Right("IfcWall", "IsExternal", PropertyRight.Read),
            Right("IfcDoor", "Width", PropertyRight.Write),
            Right("IfcWall", "FireRating", PropertyRight.Write),
            Right("IfcSlab", "Depth", PropertyRight.None),
        ]);

        events.Select(e => e.ClassificationIdentifier).ShouldBe(["IfcDoor", "IfcWall"]);
        var wall = AccessEventJson.Deserialize<ClassificationRightsUpserted>(events[1].Body)!;
        (wall.UseCaseId, wall.UserGroupId, wall.ClassificationIdentifier).ShouldBe((UseCase, Group, "IfcWall"));
        wall.Properties!.Select(p => (p.PropertyIdentifier, p.Right)).ShouldBe([("FireRating", AccessRights.Write), ("IsExternal", AccessRights.Read)]);
    }

    [Fact]
    public void Map_PropertyListedTwice_KeepsTheStrongestRight()
    {
        var events = ClassificationRightsMapper.Map(UseCase, Group,
            [Right("IfcWall", "FireRating", PropertyRight.Read), Right("IfcWall", "FireRating", PropertyRight.Write)]);

        var property = AccessEventJson.Deserialize<ClassificationRightsUpserted>(events.Single().Body)!.Properties!.Single();
        property.Right.ShouldBe(AccessRights.Write);
    }

    [Fact]
    public void Map_SameRightsInAnotherOrder_SameHash()
    {
        var first = ClassificationRightsMapper.Map(UseCase, Group,
            [Right("IfcWall", "A", PropertyRight.Read), Right("IfcWall", "B", PropertyRight.Write)]);
        var second = ClassificationRightsMapper.Map(UseCase, Group,
            [Right("IfcWall", "B", PropertyRight.Write), Right("IfcWall", "A", PropertyRight.Read)]);

        second.Single().Hash.ShouldBe(first.Single().Hash);
    }

    private static AccessRight Right(string classification, string property, PropertyRight right) =>
        new(Guid.NewGuid().ToString(), property, classification, Group, UseCase, property, right);
}
