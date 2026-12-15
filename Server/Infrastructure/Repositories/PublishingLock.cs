// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Microsoft.EntityFrameworkCore;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <summary>
/// A session-level PostgreSQL advisory lock on a connection kept open until the lock is disposed. It is
/// held across several transactions; if the connection breaks, PostgreSQL releases it, and the next
/// command of the holder fails.
/// </summary>
internal sealed class PublishingLock : IAsyncDisposable
{
    private readonly AccessRightDbContext _context;
    private readonly long _key;

    private PublishingLock(AccessRightDbContext context, long key)
    {
        _context = context;
        _key = key;
    }

    /// <summary>Takes the lock <paramref name="key"/> on the connection of <paramref name="context"/>; null if another session holds it.</summary>
    public static async Task<IAsyncDisposable?> TryTakeAsync(AccessRightDbContext context, long key, CancellationToken ct)
    {
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            if (await context.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({key}) AS \"Value\"").SingleAsync(ct))
                return new PublishingLock(context, key);
        }
        catch
        {
            await context.Database.CloseConnectionAsync();
            throw;
        }
        await context.Database.CloseConnectionAsync();
        return null;
    }

    /// <summary>Releases the lock and closes the connection that holds it.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _context.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({_key})");
        }
        finally
        {
            // If the unlock failed, a broken connection has lost the lock already; a pooled one loses it
            // with Npgsql's reset (DISCARD ALL) when it is used next.
            await _context.Database.CloseConnectionAsync();
        }
    }
}
