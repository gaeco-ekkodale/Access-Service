// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Runtime;
using System.Runtime.InteropServices;

namespace Gaeco.Access.Api.Services;

/// <summary>
/// Gives memory back to the system once the service is quiet after a large piece of work, e.g. a
/// guideline applied by the projection or the rights of a pair published.
/// </summary>
/// <remarks>
/// The GC keeps the memory it committed for such work, and gives it back only while it collects;
/// an idle service does not collect. Every <see cref="Interval"/> the trimmer looks at how much was
/// allocated: when at least <see cref="WorkBytes"/> since the last trim, but less than
/// <see cref="QuietBytes"/> since the last look, it runs an aggressive, compacting collection, which
/// decommits what the heap does not use, and on Linux <c>malloc_trim</c>, which returns what the
/// native libraries such as librdkafka freed. With a few dozen MB alive that takes milliseconds.
/// </remarks>
public sealed class IdleMemoryTrimmer(ILogger<IdleMemoryTrimmer> logger) : BackgroundService
{
    /// <summary>How often the allocations are looked at.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>Allocated since the last trim for a trim to be worth it.</summary>
    public const long WorkBytes = 64L * 1024 * 1024;

    /// <summary>Allocated since the last look below which the service counts as quiet.</summary>
    public const long QuietBytes = 8L * 1024 * 1024;

    /// <summary>
    /// Whether to trim now, given the bytes allocated so far, at the last look and after the last trim.
    /// </summary>
    public static bool ShouldTrim(long allocated, long atLastLook, long afterLastTrim) =>
        allocated - afterLastTrim >= WorkBytes && allocated - atLastLook < QuietBytes;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var afterLastTrim = GC.GetTotalAllocatedBytes();
        var atLastLook = afterLastTrim;
        using var timer = new PeriodicTimer(Interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var allocated = GC.GetTotalAllocatedBytes();
            if (ShouldTrim(allocated, atLastLook, afterLastTrim))
            {
                Trim();
                afterLastTrim = GC.GetTotalAllocatedBytes();
            }

            atLastLook = allocated;
        }
    }

    private void Trim()
    {
        var before = GC.GetGCMemoryInfo().TotalCommittedBytes;

        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

        if (OperatingSystem.IsLinux())
        {
            try
            {
                MallocTrim(0);
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                // Not glibc, e.g. musl: nothing to trim.
            }
        }

        logger.LogDebug("Trimmed memory after work: GC committed {Before} MB -> {After} MB",
            before / (1024 * 1024), GC.GetGCMemoryInfo().TotalCommittedBytes / (1024 * 1024));
    }

#pragma warning disable SYSLIB1054 // LibraryImport would need unsafe code in the project.
    [DllImport("libc", EntryPoint = "malloc_trim")]
    private static extern int MallocTrim(nuint pad);
#pragma warning restore SYSLIB1054
}
