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
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Guideline.Contracts;
using Gaeco.Guideline.Projection;
using static Gaeco.Access.Api.Services.ClassificationProperties;

namespace Gaeco.Access.Api.Services;

/// <summary>
/// Reads guidelines, classifications and properties from the guideline projection and maps them to
/// the API shapes.
/// </summary>
/// <remarks>
/// Access rights are granted per property identifier, so each property is listed once (its first
/// entry; IFC lists some in two property sets) and entries without a property identifier are left
/// out; property counts follow the same rule. Lookups by classification identifier take no
/// guideline; if an identifier repeats across guidelines, the one with the ordinal smallest id answers.
/// </remarks>
public class ClassificationsService : IClassificationsService
{
    private readonly IGuidelineCatalog _catalog;
    private readonly ILogger<ClassificationsService> _logger;

    public ClassificationsService(
        IGuidelineCatalog catalog,
        ILogger<ClassificationsService> logger)
    {
        _catalog = catalog;
        _logger = logger;
    }

    public async Task<ClassificationsListSet?> GetClassificationsAsync(CancellationToken cancellationToken = default)
    {
        var classifications = await _catalog.GetClassificationsAsync(null, cancellationToken);
        if (classifications.Count == 0)
            return null;

        // Once per identifier, from the guideline the property endpoints read.
        var classificationList = classifications
            .GroupBy(c => c.Identifier, StringComparer.Ordinal)
            .Select(g => g.MinBy(c => c.GuidelineId)!)
            .Select(MapListItem)
            .ToList();

        return new ClassificationsListSet { Classifications = classificationList };
    }

    public async Task<Classification?> GetClassificationAsync(string id, CancellationToken cancellationToken = default)
    {
        var classification = await _catalog.FindClassificationAsync(Uri.UnescapeDataString(id), cancellationToken);
        if (classification is null)
            return null;

        var propertySets = DistinctProperties(classification.Properties)
            .GroupBy(cp => PropertySetId(cp) ?? string.Empty, StringComparer.Ordinal)
            .Select(g => new PropertySet
            {
                Id = g.Key,
                Name = g.Key.Length == 0 ? string.Empty : g.First().PropertySet!.Name ?? string.Empty,
                Properties = g.Select(cp => MapProperty(cp.Property!)).ToList(),
                Right = PropertySetRight.Write
            })
            .ToList();

        return new Classification
        {
            Id = classification.Identifier ?? string.Empty,
            Name = classification.Name ?? string.Empty,
            Right = ClassificationRight.Write,
            PropertySets = propertySets
        };
    }

    public async Task<List<ClassificationPropertyDTO>> GetPropertiesByClassificationIdAsync(string classificationId, CancellationToken cancellationToken = default)
    {
        var properties = await _catalog.GetPropertiesAsync(Uri.UnescapeDataString(classificationId), cancellationToken);

        return DistinctProperties(properties)
            .Select(cp => new ClassificationPropertyDTO
            {
                Id = cp.Property!.Identifier!,
                Name = cp.Property.Name ?? string.Empty,
                StorageType = ParseStorageType(cp.Property),
                PropertySetName = PropertySetId(cp) is null ? string.Empty : cp.PropertySet!.Name ?? string.Empty,
                PropertySetId = PropertySetId(cp) ?? string.Empty
            })
            .ToList();
    }

    public async Task<List<GuidelineDTO>> GetGuidelinesAsync(CancellationToken cancellationToken = default)
    {
        var guidelines = await _catalog.GetGuidelinesAsync(cancellationToken);
        return guidelines
            .Select(g => new GuidelineDTO
            {
                // The GuidelineService id is unique; the identifier is not.
                Id = g.GuidelineId.ToString("D"),
                Name = DisplayName(g.Name, g.GuidelineId),
                Identifier = g.Identifier,
                Version = g.Version
            })
            .ToList();
    }

    public async Task<ClassificationsListSet?> GetClassificationsByGuidelineAsync(string guidelineId, CancellationToken cancellationToken = default)
    {
        var guideline = await FindGuidelineAsync(guidelineId, cancellationToken);
        if (guideline is null)
            return null;

        var classifications = await _catalog.GetClassificationsAsync(guideline.GuidelineId, cancellationToken);

        return new ClassificationsListSet
        {
            Classifications = classifications.Select(MapListItem).ToList()
        };
    }

    public async Task<ClassificationDetailDTO?> GetClassificationDetailByGuidelineAsync(string guidelineId, string classificationId, CancellationToken cancellationToken = default)
    {
        var guideline = await FindGuidelineAsync(guidelineId, cancellationToken);
        if (guideline is null)
            return null;

        var identifier = Uri.UnescapeDataString(classificationId);
        var classification = await _catalog.FindClassificationAsync(guideline.GuidelineId, identifier, cancellationToken);
        if (classification is null)
            return null;

        var properties = DistinctProperties(classification.Properties).ToList();

        var propertySets = properties
            .Where(cp => PropertySetId(cp) is not null)
            .GroupBy(cp => PropertySetId(cp)!, StringComparer.Ordinal)
            .Select(g => new PropertySetDetailDTO
            {
                Id = g.Key,
                Name = g.First().PropertySet!.Name ?? string.Empty,
                Properties = g.Select(cp => MapPropertyDetail(cp.Property!)).ToList()
            })
            .ToList();

        var standaloneProperties = properties
            .Where(cp => PropertySetId(cp) is null)
            .Select(cp => MapPropertyDetail(cp.Property!))
            .ToList();

        return new ClassificationDetailDTO
        {
            Id = classification.Identifier ?? identifier,
            Name = classification.Name ?? string.Empty,
            PropertySets = propertySets,
            StandaloneProperties = standaloneProperties
        };
    }

    /// <summary>
    /// Finds a guideline by its GuidelineService id (a GUID) or else by its identifier; if several share
    /// the identifier, the most recently updated one (ties by id).
    /// </summary>
    private async Task<GuidelineInfo?> FindGuidelineAsync(string guidelineId, CancellationToken cancellationToken)
    {
        if (Guid.TryParse(guidelineId, out var id) && await _catalog.FindGuidelineAsync(id, cancellationToken) is { } byId)
            return byId;

        var guidelines = await _catalog.GetGuidelinesAsync(cancellationToken);
        return guidelines
            .Where(g => g.Identifier == guidelineId)
            .OrderByDescending(g => g.UpdatedAt)
            .ThenBy(g => g.GuidelineId)
            .FirstOrDefault();
    }

    /// <summary>The guideline name, or its GuidelineService id if it has none.</summary>
    private static string DisplayName(string? name, Guid guidelineId) =>
        string.IsNullOrEmpty(name) ? guidelineId.ToString("D") : name;

    // PropertyCount is stored by the projection; counting per request is too slow for IFC.
    private static ClassificationList MapListItem(ClassificationSummary c)
    {
        return new ClassificationList
        {
            Id = c.Identifier,
            Name = c.Name ?? string.Empty,
            Code = c.Code,
            GuidelineName = DisplayName(c.GuidelineName, c.GuidelineId),
            PropertyCount = c.PropertyCount
        };
    }

    private PropertyDetailDTO MapPropertyDetail(PropertyContent prop)
    {
        return new PropertyDetailDTO
        {
            Id = prop.Identifier!,
            Name = prop.Name ?? string.Empty,
            StorageType = ParseStorageType(prop)
        };
    }

    private Property MapProperty(PropertyContent prop)
    {
        return new Property
        {
            Id = prop.Identifier!,
            Name = prop.Name ?? string.Empty,
            Value = "",
            StorageType = ParseStorageType(prop),
            Right = PropertyRight.Write
        };
    }

    private StorageType ParseStorageType(PropertyContent prop)
    {
        if (!Enum.TryParse<StorageType>(prop.StorageType, out var storageType))
        {
            _logger.LogWarning("Unknown StorageType '{StorageType}' for property {PropertyId}. Defaulting to {Default}.",
                prop.StorageType, prop.Identifier, default(StorageType));
            storageType = default;
        }
        return storageType;
    }
}
