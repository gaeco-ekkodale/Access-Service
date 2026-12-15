// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using Gaeco.Access.Domain.Repositories;
using Gaeco.UseCase.Projection.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Gaeco.Access.Infrastructure.Repositories;

/// <inheritdoc />
/// <remarks>
/// Deletes go by <c>ctid</c> in chunks of <see cref="Chunk"/> rows, so a statement stays far below the
/// command timeout even on slow storage.
/// </remarks>
public sealed class UseCaseCleanupRepository : IUseCaseCleanupRepository
{
    /// <summary>The key of the PostgreSQL advisory lock of the cleanup ("ACCLEANU").</summary>
    internal const long CleanupLockKey = 0x4143_434C_4541_4E55;

    /// <summary>The rows one delete statement removes at most.</summary>
    public const int Chunk = 5000;

    private readonly AccessRightDbContext _context;

    /// <summary>Initializes a new instance of the <see cref="UseCaseCleanupRepository"/> class.</summary>
    /// <param name="context">The database context.</param>
    public UseCaseCleanupRepository(AccessRightDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public async Task<int> MarkDeletedAsync(Guid useCaseId, CancellationToken cancellationToken = default)
    {
        var rules = await DeleteChunkedAsync("access_rule", "use_case_id", useCaseId, unlessProjected: false, cancellationToken);
        await _context.Database.ExecuteSqlRawAsync("""
            INSERT INTO use_case_cleanup (use_case_id, deleted, since) VALUES (@use_case, true, now())
            ON CONFLICT (use_case_id) DO UPDATE SET deleted = true, since = now()
            """, [new NpgsqlParameter("use_case", useCaseId)], cancellationToken);
        return rules;
    }

    /// <inheritdoc />
    public async Task<UseCaseRemoval?> ForgetAsync(Guid useCaseId, CancellationToken cancellationToken = default)
    {
        var deleted = await _context.UseCaseCleanups
            .Where(c => c.UseCaseId == useCaseId)
            .Select(c => (bool?)c.Deleted)
            .SingleOrDefaultAsync(cancellationToken);
        if (deleted is null)
            return null;

        UseCaseRemoval? removal = null;
        if (deleted == true)
        {
            // The projection holds the use case again in this transaction, so nothing may wait for its absence.
            var rules = await DeleteChunkedAsync("access_rule", "use_case_id", useCaseId, unlessProjected: false, cancellationToken);
            var rights = await DeleteChunkedAsync("accessright", "usecase_id", useCaseId, unlessProjected: false, cancellationToken);
            removal = new UseCaseRemoval(rules, rights);
        }
        await _context.UseCaseCleanups.Where(c => c.UseCaseId == useCaseId).ExecuteDeleteAsync(cancellationToken);
        return removal;
    }

    /// <inheritdoc />
    public async Task<UnknownUseCases> TrackUnknownAsync(TimeSpan grace, CancellationToken cancellationToken = default)
    {
        // The use cases of the rights by a skip scan of the index led by usecase_id: one index search
        // per use case instead of reading every right.
        var added = await _context.Database.ExecuteSqlRawAsync("""
            WITH RECURSIVE rights AS (
                (SELECT usecase_id AS u FROM accessright ORDER BY usecase_id LIMIT 1)
                UNION ALL
                SELECT (SELECT a.usecase_id FROM accessright a WHERE a.usecase_id > rights.u ORDER BY a.usecase_id LIMIT 1)
                FROM rights WHERE rights.u IS NOT NULL
            )
            INSERT INTO use_case_cleanup (use_case_id, deleted, since)
            SELECT x.u, false, now()
            FROM (SELECT u FROM rights WHERE u IS NOT NULL UNION SELECT use_case_id FROM access_rule) x
            WHERE NOT EXISTS (SELECT 1 FROM usecase_use_case p WHERE p.use_case_id = x.u)
            ON CONFLICT (use_case_id) DO NOTHING
            """, cancellationToken);

        var dropped = await _context.Database.ExecuteSqlRawAsync("""
            DELETE FROM use_case_cleanup c
            WHERE NOT c.deleted
              AND (EXISTS (SELECT 1 FROM usecase_use_case p WHERE p.use_case_id = c.use_case_id)
                   OR (NOT EXISTS (SELECT 1 FROM accessright a WHERE a.usecase_id = c.use_case_id)
                       AND NOT EXISTS (SELECT 1 FROM access_rule r WHERE r.use_case_id = c.use_case_id)))
            """, cancellationToken);

        var deleted = await _context.Database.ExecuteSqlRawAsync("""
            UPDATE use_case_cleanup c SET deleted = true
            WHERE NOT c.deleted AND c.since <= now() - @grace
              AND NOT EXISTS (SELECT 1 FROM usecase_use_case p WHERE p.use_case_id = c.use_case_id)
            """, [new NpgsqlParameter("grace", grace)], cancellationToken);

        // On the database's clock, like since.
        var nextDeadline = await _context.Database.SqlQueryRaw<TimeSpan?>("""
            SELECT min(c.since) + @grace - now() AS "Value" FROM use_case_cleanup c WHERE NOT c.deleted
            """, new NpgsqlParameter("grace", grace)).SingleAsync(cancellationToken);

        return new UnknownUseCases(added, dropped, deleted, nextDeadline);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        var useCases = _context.Set<ProjectedUseCase>();
        return await _context.UseCaseCleanups
            .Where(c => c.Deleted
                && !useCases.Any(u => u.UseCaseId == c.UseCaseId)
                && (_context.AccessRules.Any(r => r.UseCaseId == c.UseCaseId) || _context.AccessRights.Any(a => a.UseCaseId == c.UseCaseId)))
            .OrderBy(c => c.Since)
            .Select(c => c.UseCaseId)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<UseCaseRemoval> RemoveAsync(Guid useCaseId, CancellationToken cancellationToken = default)
    {
        // Rights of a use case the projection lacks are not published, so only what is still on the
        // topic needs a publication, which sends its deletes.
        await _context.Database.ExecuteSqlRawAsync("""
            INSERT INTO rights_publication_request (use_case_id, user_group_id)
            SELECT DISTINCT p.use_case_id, p.user_group_id FROM classification_rights_publication p
            WHERE p.use_case_id = @use_case
              AND NOT EXISTS (SELECT 1 FROM rights_publication_request q WHERE q.use_case_id = p.use_case_id AND q.user_group_id = p.user_group_id)
            """, [new NpgsqlParameter("use_case", useCaseId)], cancellationToken);

        var rules = await DeleteChunkedAsync("access_rule", "use_case_id", useCaseId, unlessProjected: true, cancellationToken);
        var rights = await DeleteChunkedAsync("accessright", "usecase_id", useCaseId, unlessProjected: true, cancellationToken);
        return new UseCaseRemoval(rules, rights);
    }

    /// <inheritdoc />
    public Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken = default) =>
        PublishingLock.TryTakeAsync(_context, CleanupLockKey, cancellationToken);

    /// <summary>
    /// Deletes the rows of a use case, <see cref="Chunk"/> per statement, until none is left; with
    /// <paramref name="unlessProjected"/> only while the projection lacks the use case.
    /// </summary>
    /// <returns>The rows deleted.</returns>
    private async Task<int> DeleteChunkedAsync(string table, string column, Guid useCaseId, bool unlessProjected, CancellationToken cancellationToken)
    {
        var sql = ChunkSql(table, column, unlessProjected);
        var total = 0;
        int deleted;
        do
        {
            deleted = await _context.Database.ExecuteSqlRawAsync(sql, [new NpgsqlParameter("use_case", useCaseId)], cancellationToken);
            total += deleted;
        }
        while (deleted > 0);
        return total;
    }

    private static string ChunkSql(string table, string column, bool unlessProjected) =>
        $"DELETE FROM {table} WHERE ctid = ANY(ARRAY(SELECT ctid FROM {table} WHERE {column} = @use_case LIMIT {Chunk}))"
        + (unlessProjected ? " AND NOT EXISTS (SELECT 1 FROM usecase_use_case p WHERE p.use_case_id = @use_case)" : string.Empty);
}
