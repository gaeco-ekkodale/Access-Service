// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Text.RegularExpressions;
using Gaeco.Access.Api.DTOs;
using Gaeco.Guideline.Projection;
using Microsoft.EntityFrameworkCore;
using static Gaeco.Access.Api.Services.ClassificationProperties;

namespace Gaeco.Access.Api.Services;

/// <summary>The classes and properties of the guideline projection as the rights explorer reads them.</summary>
public interface IGuidelineClassesService
{
    /// <summary>The classes of a guideline with their parent, ordered by identifier; null if the projection has none.</summary>
    /// <param name="guidelineId">The guideline.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<List<GuidelineClassDTO>?> GetClassesAsync(Guid guidelineId, CancellationToken cancellationToken = default);

    /// <summary>The properties of a class in guideline order, each once, with their property set; null if the guideline has no such class.</summary>
    /// <param name="guidelineId">The guideline.</param>
    /// <param name="classificationId">The class.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<List<ClassPropertyDTO>?> GetPropertiesAsync(Guid guidelineId, string classificationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The class properties whose name or code contains <paramref name="text"/>, ignoring case, once per
    /// class; at most <paramref name="max"/>.
    /// </summary>
    /// <param name="text">The text to look for.</param>
    /// <param name="max">The most properties returned.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GuidelineSearchDTO> SearchAsync(string text, int max, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed partial class GuidelineClassesService : IGuidelineClassesService
{
    private readonly IGuidelineQueries _queries;
    private readonly IGuidelineCatalog _catalog;

    /// <summary>Initializes a new instance of the <see cref="GuidelineClassesService"/> class.</summary>
    /// <param name="queries">The guideline projection, for the queries over all classes.</param>
    /// <param name="catalog">The guideline projection, for one class with its properties.</param>
    public GuidelineClassesService(IGuidelineQueries queries, IGuidelineCatalog catalog)
    {
        _queries = queries;
        _catalog = catalog;
    }

    /// <inheritdoc />
    public async Task<List<GuidelineClassDTO>?> GetClassesAsync(Guid guidelineId, CancellationToken cancellationToken = default)
    {
        var classes = await _queries.Classifications
            .Where(c => c.GuidelineId == guidelineId)
            .Select(c => new { c.Identifier, c.Name, c.Code, c.Parent })
            .ToListAsync(cancellationToken);
        if (classes.Count == 0)
            return null;

        return classes
            .OrderBy(c => c.Identifier, StringComparer.Ordinal)
            .Select(c => new GuidelineClassDTO { Id = c.Identifier, Name = ReadableName(c.Name, c.Code, c.Identifier), Code = c.Code, Parent = c.Parent })
            .ToList();
    }

    /// <inheritdoc />
    public async Task<List<ClassPropertyDTO>?> GetPropertiesAsync(Guid guidelineId, string classificationId, CancellationToken cancellationToken = default)
    {
        var classification = await _catalog.FindClassificationAsync(guidelineId, classificationId, cancellationToken);
        if (classification is null)
            return null;

        return DistinctProperties(classification.Properties)
            .Select(cp => new ClassPropertyDTO
            {
                Id = cp.Property!.Identifier!,
                Name = PropertyName(cp.Property.Name, cp.Property.Code, cp.Property.Identifier!),
                Code = cp.Property.Code,
                PropertySetId = PropertySetId(cp),
                PropertySetName = PropertySetId(cp) is { } setId ? cp.PropertySet!.Name ?? setId : null,
            })
            .ToList();
    }

    /// <inheritdoc />
    public async Task<GuidelineSearchDTO> SearchAsync(string text, int max, CancellationToken cancellationToken = default)
    {
        var wanted = text.Trim().ToLowerInvariant();
        if (wanted.Length == 0)
            return new GuidelineSearchDTO();

        // A property listed in several property sets of a class is found once per set; one hit per class and property remains.
        var propertyHits = await _queries.ClassificationProperties
            .Where(cp => cp.PropertyIdentifier != null)
            .Join(
                _queries.Properties.Where(p => (p.Name != null && p.Name.ToLower().Contains(wanted)) || (p.Code != null && p.Code.ToLower().Contains(wanted))),
                cp => new { cp.GuidelineId, Identifier = cp.PropertyIdentifier! },
                p => new { p.GuidelineId, p.Identifier },
                (cp, p) => new
                {
                    cp.GuidelineId,
                    cp.ClassificationIdentifier,
                    cp.Position,
                    PropertyId = p.Identifier,
                    p.Name,
                    p.Code,
                    PropertySetName = _queries.PropertySets
                        .Where(s => s.GuidelineId == cp.GuidelineId && s.Identifier == cp.PropertySetIdentifier)
                        .Select(s => s.Name)
                        .FirstOrDefault(),
                })
            .OrderBy(h => h.GuidelineId).ThenBy(h => h.ClassificationIdentifier).ThenBy(h => h.Position)
            .Take(max * 2 + 1)
            .ToListAsync(cancellationToken);

        var properties = propertyHits
            .DistinctBy(h => (h.GuidelineId, h.ClassificationIdentifier, h.PropertyId))
            .ToList();

        return new GuidelineSearchDTO
        {
            Properties = properties.Take(max)
                .Select(h => new PropertySearchHitDTO
                {
                    GuidelineId = h.GuidelineId.ToString("D"),
                    ClassificationId = h.ClassificationIdentifier,
                    PropertyId = h.PropertyId,
                    Name = PropertyName(h.Name, h.Code, h.PropertyId),
                    PropertySetName = h.PropertySetName,
                })
                .ToList(),
            Truncated = properties.Count > max || propertyHits.Count > max * 2,
        };
    }

    /// <summary>
    /// The guideline's label if it has one other than the code; else the code made readable:
    /// IfcCurtainWall becomes Curtain wall.
    /// </summary>
    /// <param name="name">The label.</param>
    /// <param name="code">The code.</param>
    /// <param name="identifier">The identifier, used if neither is given.</param>
    public static string ReadableName(string? name, string? code, string identifier)
    {
        if (!string.IsNullOrWhiteSpace(name) && name != code)
            return name;

        var source = !string.IsNullOrWhiteSpace(code) ? code : !string.IsNullOrWhiteSpace(name) ? name : identifier.Split('/', '#').Last();
        if (source.Length > 3 && source.StartsWith("Ifc", StringComparison.Ordinal) && char.IsUpper(source[3]))
            source = source[3..];

        var words = WordBoundary().Split(source.Replace('_', ' '))
            .SelectMany(w => w.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToList();
        if (words.Count == 0)
            return source;

        return string.Join(' ', words.Select((word, i) =>
            i == 0 ? char.ToUpperInvariant(word[0]) + word[1..]
            : word.Length > 1 && word.All(char.IsUpper) ? word
            : word.ToLowerInvariant()));
    }

    /// <summary>The property's name; else its code, else its identifier.</summary>
    /// <param name="name">The name.</param>
    /// <param name="code">The code.</param>
    /// <param name="identifier">The identifier.</param>
    public static string PropertyName(string? name, string? code, string identifier) =>
        string.IsNullOrWhiteSpace(name) ? code ?? identifier : name;

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordBoundary();
}
