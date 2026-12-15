// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Diagnostics;
using System.Text.Json;
using Gaeco.Access.Api.DTOs;
using Gaeco.Access.Api.Services;
using Gaeco.Access.Domain.Models;
using Gaeco.Access.Domain.Models.Enums;
using Gaeco.Access.Infrastructure.Repositories;
using Gaeco.Access.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Gaeco.Access.Infrastructure.Tests.EndToEnd;

public sealed class ScaleFixture : IAsyncLifetime
{
    /// <summary>The environment variable that runs the scale tests.</summary>
    public const string Switch = "ACCESS_SCALE_TESTS";

    public KafkaPostgresFixture Containers { get; } = new();

    public static bool Enabled => Environment.GetEnvironmentVariable(Switch) == "1";

    public async ValueTask InitializeAsync()
    {
        if (Enabled)
            await Containers.InitializeAsync();
    }

    public ValueTask DisposeAsync() => Enabled ? Containers.DisposeAsync() : ValueTask.CompletedTask;
}

/// <summary>
/// Rules on a guideline the size of IFC 4.3: 1,418 classes in a tree six levels deep, 170 properties
/// each. Writes the timings to the test output.
/// </summary>
public sealed class RulesAtScaleTests : IClassFixture<ScaleFixture>
{
    private static readonly Guid Guideline = Guid.Parse("5ca1e000-0000-0000-0000-000000000001");
    private const int Classes = 1418;
    private const int PropertiesPerClass = 170;
    private const int Properties = 3000;
    private const string ClassPrefix = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/class/IfcSynthetic";
    private const string PropertyPrefix = "https://identifier.buildingsmart.org/uri/buildingsmart/ifc/4.3/prop/SyntheticProperty";

    private static readonly Guid UseCase = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Group = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid OtherGroup = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    private readonly ScaleFixture _fixture;

    public RulesAtScaleTests(ScaleFixture fixture)
    {
        _fixture = fixture;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WholeGuideline_TopClassAndExceptions_ExpandAndPublishOnlyWhatChanged()
    {
        Assert.SkipUnless(ScaleFixture.Enabled, $"Set {ScaleFixture.Switch}=1 to run the scale tests.");
        if (_fixture.Containers.SkipReason is not null)
            Assert.Skip(_fixture.Containers.SkipReason);

        await using var world = await AccessTopicWorld.CreateAsync(_fixture.Containers);
        await Measure("fill the projections", () => world.ProducerExecuteAsync(ProjectionSql()));
        var pairs = Classes * PropertiesPerClass;

        var classes = await Measure("read the class list (endpoint service)", () =>
            world.WithServiceAsync<IServiceProvider, List<GuidelineClassDTO>?>(s => ActivatorUtilities.CreateInstance<GuidelineClassesService>(s).GetClassesAsync(Guideline, Ct)));
        classes!.Count.ShouldBe(Classes);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"class list: {JsonSerializer.SerializeToUtf8Bytes(classes, new JsonSerializerOptions(JsonSerializerDefaults.Web)).Length / 1024} KB as JSON");

        // A rule on the top class: every property gets a row.
        await Measure("save Can view on the top class", () => world.WithRulesAsync(r => r.ApplyAsync(UseCase, Group, [Default(PropertyRight.Read)], removeOthers: false, Ct)));
        (await Measure("expand it (inserts)", () => world.WithRulesAsync(r => r.ExpandAsync(UseCase, Group, Ct))))!.Created.ShouldBe(pairs);
        await Measure("publish 1,418 classes", async () => (await world.PublishRightsAsync()).ShouldBeTrue());
        // Each publication is one transaction: its messages and a commit marker.
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(Classes + 1);

        // Changing it: resolve, expand and publish together, as the publication does.
        await Measure("save Can edit on the top class", () => world.WithRulesAsync(r => r.ApplyAsync(UseCase, Group, [Default(PropertyRight.Write)], removeOthers: false, Ct)));
        await Measure("resolve + expand (updates) + publish 1,418 classes", async () => (await world.PublishRightsAsync()).ShouldBeTrue());
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(2 * Classes + 2);

        // An exception on one class reaches its subtree only, and only those classes are sent.
        var subtree = SubtreeSize(1);
        await Measure("save an exception on a class with its subtree", () =>
            world.WithRulesAsync(r => r.ApplyAsync(UseCase, Group, [new AccessRuleChange(AccessRuleTarget.Of(Guideline, ClassPrefix + 1), PropertyRight.None)], removeOthers: false, Ct)));
        await Measure($"resolve + expand + publish the {subtree} classes that changed", async () => (await world.PublishRightsAsync()).ShouldBeTrue());
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(2 * Classes + subtree + 3);

        // The same rules again: nothing is sent.
        await world.WithRulesAsync(r => r.ApplyAsync(UseCase, Group,
            [new AccessRuleChange(AccessRuleTarget.Of(Guideline, ClassPrefix + 0), PropertyRight.Write), new AccessRuleChange(AccessRuleTarget.Of(Guideline, ClassPrefix + 1), PropertyRight.None)], removeOthers: true, Ct));
        await Measure("resolve + expand + publish without changes", async () => (await world.PublishRightsAsync()).ShouldBeTrue());
        (await world.PositionAsync(AccessTopics.ClassificationRights)).NextOffset.ShouldBe(2 * Classes + subtree + 3);

        // Copying the rules to another group, as the client stages them, gives the same rows.
        var rules = await world.WithRulesAsync(r => r.GetRulesAsync(UseCase, Group, Ct));
        await Measure("save the copied rules for another group", () =>
            world.WithRulesAsync(r => r.ApplyAsync(UseCase, OtherGroup, rules.Select(x => new AccessRuleChange(x.Target, x.Right)).ToList(), removeOthers: false, Ct)));
        await Measure("expand the copy", () => world.WithRulesAsync(r => r.ExpandAsync(UseCase, OtherGroup, Ct)));
        (await RowsAsync(world, OtherGroup)).ShouldBe(await RowsAsync(world, Group));

        // Deriving rules from rows at this size: rows to rules and back gives the same rows.
        var before = await RowsAsync(world, Group);
        await Measure("derive the rules of two groups from their rows", async () =>
        {
            await using var db = world.ProducerDb();
            db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM access_rule", Ct);
            await db.Database.ExecuteSqlRawAsync(RightsRows.DeriveRulesFromAllRows, Ct);
            await transaction.CommitAsync(Ct);
        });
        var derived = await world.WithRulesAsync(r => r.GetRulesAsync(UseCase, Group, Ct));
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"derived rules: {derived.Count} ({derived.Count(r => r.Target.Kind == AccessRuleKind.Class)} class, {derived.Count(r => r.Target.Kind == AccessRuleKind.Property)} property)");
        (await world.WithRulesAsync(r => r.ExpandAsync(UseCase, Group, Ct))).ShouldBe(new AccessRuleExpansion(0, 0, 0));
        (await RowsAsync(world, Group)).ShouldBe(before);

        await Measure("read the rules of the use case", () => world.WithRulesAsync(r => r.GetRulesAsync(UseCase, null, Ct)));
    }

    /// <summary>A rule on the top class, which reaches every class.</summary>
    private static AccessRuleChange Default(PropertyRight right) => new(AccessRuleTarget.Of(Guideline, ClassPrefix + 0), right);

    /// <summary>The class and the classes below it in the tree of <see cref="ProjectionSql"/>: class c has the parent (c - 1) / 4.</summary>
    private static int SubtreeSize(int root)
    {
        var count = 0;
        var level = new List<int> { root };
        while (level.Count > 0)
        {
            count += level.Count;
            level = level.SelectMany(c => Enumerable.Range(4 * c + 1, 4)).Where(c => c < Classes).ToList();
        }
        return count;
    }

    private static async Task<List<string>> RowsAsync(AccessTopicWorld world, Guid group)
    {
        await using var db = world.ProducerDb();
        return (await db.AccessRights.AsNoTracking()
                .Where(a => a.UseCaseId == UseCase && a.UserGroupId == group)
                .Select(a => a.GuidelineClassificationId + " " + a.GuidlineClassificationPropertyId + " " + (int)a.Right)
                .ToListAsync(Ct))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static async Task<T> Measure<T>(string what, Func<Task<T>> action)
    {
        var watch = Stopwatch.StartNew();
        var result = await action();
        TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {watch.Elapsed.TotalSeconds:0.00} s");
        return result;
    }

    private static Task Measure(string what, Func<Task> action) =>
        Measure(what, async () =>
        {
            await action();
            return true;
        });

    /// <summary>
    /// A guideline the size of IFC 4.3 and the use case, written straight into the producer's projection
    /// tables; class c has the parent (c - 1) / 4, so the tree is six levels deep.
    /// </summary>
    private static string ProjectionSql() => $"""
        INSERT INTO usecase_use_case (use_case_id, name, updated_at, generation)
        VALUES ('{UseCase}', 'Scale', now(), 1);
        INSERT INTO guideline_guideline (guideline_id, name, updated_at, publication_version, generation)
        VALUES ('{Guideline}', 'IFC 4.3', now(), 1, 1);
        INSERT INTO guideline_property (guideline_id, identifier, name, kind, min_is_inclusive, max_is_inclusive, level, referenced_only)
        SELECT '{Guideline}', '{PropertyPrefix}' || p, 'Synthetic property ' || p, 'Property', false, false, 0, false
        FROM generate_series(0, {Properties - 1}) p;
        INSERT INTO guideline_classification (guideline_id, identifier, name, code, parent, property_count, updated_at, generation)
        SELECT '{Guideline}', '{ClassPrefix}' || c, 'IfcSynthetic' || c, 'IfcSynthetic' || c,
            CASE WHEN c = 0 THEN NULL ELSE '{ClassPrefix}' || ((c - 1) / 4) END, {PropertiesPerClass}, now(), 1
        FROM generate_series(0, {Classes - 1}) c;
        INSERT INTO guideline_classification_property (guideline_id, classification_identifier, position, property_identifier,
            is_required, is_readonly, sort_number, has_assignment, assignment_min_is_inclusive, assignment_max_is_inclusive,
            assignment_free_text_enabled, has_assignment_parent)
        SELECT '{Guideline}', '{ClassPrefix}' || c, k, '{PropertyPrefix}' || ((c * 7 + k) % {Properties}),
            false, false, k, false, false, false, false, false
        FROM generate_series(0, {Classes - 1}) c, generate_series(0, {PropertiesPerClass - 1}) k;
        INSERT INTO guideline_property_references (guideline_id, identifier, count)
        SELECT guideline_id, property_identifier, count(*) FROM guideline_classification_property
        WHERE property_identifier IS NOT NULL GROUP BY 1, 2;
        INSERT INTO guideline_property_set_references (guideline_id, identifier, count)
        SELECT guideline_id, property_set_identifier, count(*) FROM guideline_classification_property
        WHERE property_set_identifier IS NOT NULL GROUP BY 1, 2;
        ANALYZE;
        """;
}
