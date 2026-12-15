// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Runtime.CompilerServices;
using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Riok.Mapperly.Abstractions;

namespace Gaeco.Access.Api.Mapping;

/// <summary>
/// Source-generated mappings between <see cref="AccessRight"/> and <see cref="AccessRightDTO"/>.
/// Both types carry the same members, so every member maps one to one by name; the entity is
/// created through its constructor. <see cref="AccessRightDTO.OrphanReason"/> is not stored: the
/// overloads taking the orphan reasons set it, and a DTO's is ignored.
/// </summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Both)]
public static partial class AccessRightMapper
{
    /// <summary>Maps an access right to its DTO, as active.</summary>
    [MapperIgnoreTarget(nameof(AccessRightDTO.OrphanReason))]
    public static partial AccessRightDTO ToDto(this AccessRight accessRight);

    /// <summary>Maps access rights to DTOs, preserving their order, as active.</summary>
    public static partial List<AccessRightDTO> ToDtos(this IEnumerable<AccessRight> accessRights);

    /// <summary>Maps a DTO to an access right.</summary>
    [MapperIgnoreSource(nameof(AccessRightDTO.OrphanReason))]
    public static partial AccessRight ToEntity(this AccessRightDTO accessRight);

    /// <summary>Maps an access right to its DTO with its orphan reason, if <paramref name="orphanReasons"/> has one.</summary>
    public static AccessRightDTO ToDto(this AccessRight accessRight, IReadOnlyDictionary<string, AccessRightOrphanReason> orphanReasons)
    {
        var dto = accessRight.ToDto();
        dto.OrphanReason = orphanReasons.TryGetValue(accessRight.Id, out var reason) ? reason : null;
        return dto;
    }

    /// <summary>Maps listed access rights to DTOs with their orphan reasons, one by one as they are read.</summary>
    public static async IAsyncEnumerable<AccessRightDTO> ToDtos(this IAsyncEnumerable<ListedAccessRight> accessRights, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var listed in accessRights.WithCancellation(cancellationToken))
        {
            var dto = listed.AccessRight.ToDto();
            dto.OrphanReason = listed.OrphanReason;
            yield return dto;
        }
    }

    /// <summary>Maps access rights to DTOs with their orphan reasons, preserving their order.</summary>
    public static List<AccessRightDTO> ToDtos(this IEnumerable<AccessRight> accessRights, IReadOnlyDictionary<string, AccessRightOrphanReason> orphanReasons) =>
        accessRights.Select(accessRight => accessRight.ToDto(orphanReasons)).ToList();
}
