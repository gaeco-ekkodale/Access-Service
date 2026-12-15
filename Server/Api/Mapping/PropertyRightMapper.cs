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
using Gaeco.Access.Domain.Models.Enums;
using Riok.Mapperly.Abstractions;

namespace Gaeco.Access.Api.Mapping;

/// <summary>
/// Temporary mapping for <see cref="PropertyRightDto"/> until PortfolioBIM.Model is dissolved.
/// Maps by numeric value, like the former AutoMapper enum mapping did.
/// </summary>
[Mapper(EnumMappingStrategy = EnumMappingStrategy.ByValue)]
public static partial class PropertyRightMapper
{
    /// <summary>Maps the domain right to the DTO enum.</summary>
    public static partial PropertyRightDto ToDto(this PropertyRight right);

    /// <summary>Maps the DTO enum to the domain right.</summary>
    public static partial PropertyRight ToDomain(this PropertyRightDto right);
}
