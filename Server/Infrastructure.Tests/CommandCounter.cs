// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Gaeco.Access.Infrastructure.Tests;

/// <summary>Counts the commands the DbContexts it is added to send, e.g. to show that an idle service sends none.</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;

    /// <summary>The commands sent so far.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <inheritdoc />
    public override DbCommand CommandCreated(CommandEndEventData eventData, DbCommand result)
    {
        Interlocked.Increment(ref _count);
        return result;
    }

    /// <summary>Waits until no command was sent for half a second, e.g. until a round in progress is done.</summary>
    public async Task WaitUntilQuietAsync(CancellationToken ct)
    {
        int before;
        do
        {
            before = Count;
            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }
        while (Count != before);
    }
}
