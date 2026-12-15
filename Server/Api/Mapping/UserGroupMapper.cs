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
using Gaeco.Access.Domain.Models;
using Riok.Mapperly.Abstractions;

namespace Gaeco.Access.Api.Mapping;

/// <summary>
/// Source-generated mappings between <see cref="UserGroup"/> and <see cref="UserGroupDTO"/>.
/// </summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Both)]
public static partial class UserGroupMapper
{
    /// <summary>Maps a user group to its DTO.</summary>
    // Missing groups are not listed.
    [MapperIgnoreSource(nameof(UserGroup.MissingSince))]
    [MapperIgnoreSource(nameof(UserGroup.Path))]
    public static partial UserGroupDTO ToDto(this UserGroup userGroup);

    /// <summary>Maps user groups to DTOs, preserving their order.</summary>
    public static partial List<UserGroupDTO> ToDtos(this IEnumerable<UserGroup> userGroups);

    /// <summary>Maps a DTO to a user group.</summary>
    [MapperIgnoreTarget(nameof(UserGroup.Path))]
    [MapperIgnoreTarget(nameof(UserGroup.MissingSince))]
    public static partial UserGroup ToEntity(this UserGroupDTO userGroup);
}
