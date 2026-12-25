using System.Globalization;
using Microsoft.Data.Sqlite;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.Data;

public class NoteRepository : INoteRepository
{
    private readonly SqliteConnectionFactory _factory;
    private readonly ITagRepository _tagRepo;

    private const string NoteSelectColumns = """
        SELECT n.Id, n.NotebookId, nb.Name, nb.ColorHex,
               n.Title, n.Content, n.Excerpt, n.NoteType,
               n.IsPinned, n.IsFavorite, n.IsArchived, n.IsDeleted, n.DeletedAt,
               n.WordCount, n.CharCount, n.ReadingMinutes,
               n.ChecklistTotal, n.ChecklistCompleted,
               n.LastOpenedAt, n.CreatedAt, n.UpdatedAt,
               (SELECT COUNT(*) FROM Attachments a WHERE a.NoteId = n.Id) AS AttachmentCount,
               (SELECT MIN(r.RemindAt) FROM Reminders r WHERE r.NoteId = n.Id AND r.IsCompleted = 0) AS NextReminderAt,
               n.IsLocked, n.LockSalt, n.LockHash, n.LockHint,
               n.SyncId, n.RowVersion, n.LastModifiedUtc
        """;

    public NoteRepository(SqliteConnectionFactory factory, ITagRepository? tagRepo = null)
    {
        _factory = factory;
        _tagRepo = tagRepo ?? new TagRepository(factory);
    }

    public async Task<List<Note>> QueryNotesAsync(
        NavigationFilter filter,
        long? notebookId = null,
        string? tagFilter = null,
        ArchiveSubFilter archiveSubFilter = ArchiveSubFilter.Archived,
        NoteSortOption sortOption = NoteSortOption.LastModifiedDesc)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();

        var whereClauses = new List<string>();
        switch (filter)
        {
            case NavigationFilter.AllNotes:
                whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 0");
                break;
            case NavigationFilter.Pinned:
                whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 0 AND n.IsPinned = 1");
                break;
            case NavigationFilter.Favorites:
                whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 0 AND n.IsFavorite = 1");
                break;
            case NavigationFilter.WithReminders:
                whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 0 AND EXISTS (SELECT 1 FROM Reminders r WHERE r.NoteId = n.Id AND r.IsCompleted = 0)");
                break;
            case NavigationFilter.ArchiveTrash:
                if (archiveSubFilter == ArchiveSubFilter.Archived)
                {
                    whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 1");
                }
                else
                {
                    whereClauses.Add("n.IsDeleted = 1");
                }
                break;
            case NavigationFilter.Notebook:
                whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 0");
                if (notebookId.HasValue)
                {
                    if (notebookId.Value == 0)
                    {
                        whereClauses.Add("n.NotebookId IS NULL");
                    }
                    else
                    {
                        whereClauses.Add("n.NotebookId = $nbId");
                        cmd.Parameters.AddWithValue("$nbId", notebookId.Value);
                    }
                }
                break;
            default:
                whereClauses.Add("n.IsDeleted = 0 AND n.IsArchived = 0");
                break;
        }

        if (!string.IsNullOrWhiteSpace(tagFilter))
        {
            var cleanTag = tagFilter.Trim().TrimStart('#');
            whereClauses.Add("""
                EXISTS (
                    SELECT 1 FROM NoteTags nt
                    INNER JOIN Tags t ON t.Id = nt.TagId
                    WHERE nt.NoteId = n.Id AND t.Name = $tagName COLLATE NOCASE
                )
                """);
            cmd.Parameters.AddWithValue("$tagName", cleanTag);
        }

        var orderClause = sortOption switch
        {
            NoteSortOption.TitleAsc => "n.IsPinned DESC, n.Title COLLATE NOCASE ASC",
            NoteSortOption.CreatedDesc => "n.IsPinned DESC, n.CreatedAt DESC",
            _ => "n.IsPinned DESC, n.UpdatedAt DESC"
        };

        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE {string.Join(" AND ", whereClauses)}
            ORDER BY {orderClause};
            """;

        var notes = await ReadNotesAsync(cmd);
        await HydrateTagsAsync(conn, notes);
        return notes;
    }

    internal static string BuildFtsQuery(string trimmed)
    {
        // Split on any non-word punctuation so inputs like "C# (parantez:test!)" match FTS5 tokens cleanly.
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (char c in trimmed)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                current.Append(c);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        var ftsTerms = tokens
            .Where(t => t.Any(char.IsLetterOrDigit))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(t => $"\"{t.Replace("\"", "\"\"")}\"*")
            .ToList();
        return ftsTerms.Count > 0 ? string.Join(" AND ", ftsTerms) : string.Empty;
    }

    public async Task<List<Note>> SearchAsync(string query, int limit = 25)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var trimmed = query.Trim();
        var ftsQuery = BuildFtsQuery(trimmed);
        var escapedLike = trimmed
            .Replace("\\", "\\\\")
            .Replace("%", "\\%")
            .Replace("_", "\\_");
        var likePattern = $"%{escapedLike}%";

        await using var conn = _factory.CreateConnection();
        List<Note> notes;

        if (!string.IsNullOrWhiteSpace(ftsQuery))
        {
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"""
                    WITH fts_hits AS (
                        SELECT rowid AS NoteId, bm25(NotesFts, 5.0, 1.0) AS RankScore
                        FROM NotesFts
                        WHERE NotesFts MATCH $fts
                    )
                    {NoteSelectColumns}
                    FROM Notes n
                    LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
                    LEFT JOIN fts_hits fh ON fh.NoteId = n.Id
                    WHERE n.IsDeleted = 0
                      AND (
                            TR_CONTAINS(n.Title, $rawQuery) = 1
                            OR TR_CONTAINS(COALESCE(nb.Name, ''), $rawQuery) = 1
                            OR EXISTS (
                                SELECT 1 FROM NoteTags nt
                                INNER JOIN Tags t ON t.Id = nt.TagId
                                WHERE nt.NoteId = n.Id AND TR_CONTAINS(t.Name, $rawQuery) = 1
                            )
                            OR (n.IsLocked = 0 AND ((fh.NoteId IS NOT NULL AND (INSTR(n.Content, '<') = 0 OR TR_HAS_WORDS(n.Title || ' ' || NOTE_TEXT(n.Content), $rawQuery) = 1)) OR TR_CONTAINS(NOTE_TEXT(n.Content), $rawQuery) = 1))
                          )
                    ORDER BY CASE WHEN TR_CONTAINS(n.Title, $rawQuery) = 1 THEN 0 ELSE 1 END,
                             COALESCE(fh.RankScore, 1000000.0) ASC,
                             n.IsPinned DESC,
                             n.UpdatedAt DESC
                    LIMIT $limit;
                    """;
                cmd.Parameters.AddWithValue("$fts", ftsQuery);
                cmd.Parameters.AddWithValue("$rawQuery", trimmed);
                cmd.Parameters.AddWithValue("$limit", limit);

                notes = await ReadNotesAsync(cmd);
                await HydrateTagsAsync(conn, notes);
                return notes;
            }
            catch (SqliteException)
            {
                // Fall back cleanly to Turkish case-insensitive search if FTS query syntax cannot match
            }
        }

        await using var likeCmd = conn.CreateCommand();
        likeCmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE n.IsDeleted = 0
              AND (
                    TR_CONTAINS(n.Title, $rawQuery) = 1
                    OR TR_CONTAINS(COALESCE(nb.Name, ''), $rawQuery) = 1
                    OR EXISTS (
                        SELECT 1 FROM NoteTags nt
                        INNER JOIN Tags t ON t.Id = nt.TagId
                        WHERE nt.NoteId = n.Id AND TR_CONTAINS(t.Name, $rawQuery) = 1
                    )
                    OR (n.IsLocked = 0 AND TR_CONTAINS(NOTE_TEXT(n.Content), $rawQuery) = 1)
                  )
            ORDER BY CASE WHEN TR_CONTAINS(n.Title, $rawQuery) = 1 THEN 0 ELSE 1 END, n.IsPinned DESC, n.UpdatedAt DESC
            LIMIT $limit;
            """;
        likeCmd.Parameters.AddWithValue("$rawQuery", trimmed);
        likeCmd.Parameters.AddWithValue("$limit", limit);

        notes = await ReadNotesAsync(likeCmd);
        await HydrateTagsAsync(conn, notes);
        return notes;
    }

    public async Task<List<Note>> SearchAdvancedAsync(
        string? freeText = null,
        string? tagFilter = null,
        string? folderFilter = null,
        bool? pinnedOnly = null,
        bool? favoriteOnly = null,
        bool? lockedOnly = null,
        int limit = 25,
        IReadOnlyList<string>? tagFilters = null)
    {
        var trimmed = freeText?.Trim() ?? string.Empty;
        var hasText = !string.IsNullOrWhiteSpace(trimmed);

        var effectiveTags = new List<string>();
        var trCompare = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
        void AddTagIfValid(string? raw)
        {
            var cleaned = raw?.Trim().TrimStart('#');
            if (!string.IsNullOrWhiteSpace(cleaned)
                && !effectiveTags.Any(t => trCompare.Compare(t, cleaned, CompareOptions.IgnoreCase) == 0))
            {
                effectiveTags.Add(cleaned);
            }
        }
        AddTagIfValid(tagFilter);
        if (tagFilters is not null)
        {
            foreach (var t in tagFilters) AddTagIfValid(t);
        }

        var hasOperator = effectiveTags.Count > 0
                          || !string.IsNullOrWhiteSpace(folderFilter)
                          || pinnedOnly.HasValue
                          || favoriteOnly.HasValue
                          || lockedOnly.HasValue;

        if (!hasText && !hasOperator)
        {
            return [];
        }

        if (hasText && !hasOperator)
        {
            return await SearchAsync(trimmed, limit);
        }

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        var where = new List<string> { "n.IsDeleted = 0" };

        for (int i = 0; i < effectiveTags.Count; i++)
        {
            var paramName = $"$opTag{i}";
            where.Add($"""
                EXISTS (
                    SELECT 1 FROM NoteTags nt
                    INNER JOIN Tags t ON t.Id = nt.TagId
                    WHERE nt.NoteId = n.Id AND (t.Name = {paramName} COLLATE TR_NOCASE OR TR_CONTAINS(t.Name, {paramName}) = 1)
                )
                """);
            cmd.Parameters.AddWithValue(paramName, effectiveTags[i]);
        }

        if (!string.IsNullOrWhiteSpace(folderFilter))
        {
            where.Add("TR_CONTAINS(COALESCE(nb.Name, ''), $opFolder) = 1");
            cmd.Parameters.AddWithValue("$opFolder", folderFilter.Trim());
        }

        if (pinnedOnly == true) where.Add("n.IsPinned = 1");
        if (favoriteOnly == true) where.Add("n.IsFavorite = 1");
        if (lockedOnly == true) where.Add("n.IsLocked = 1");

        if (hasText)
        {
            var ftsQuery = BuildFtsQuery(trimmed);
            if (!string.IsNullOrWhiteSpace(ftsQuery))
            {
                try
                {
                    await using var ftsCmd = conn.CreateCommand();
                    foreach (SqliteParameter p in cmd.Parameters)
                    {
                        ftsCmd.Parameters.AddWithValue(p.ParameterName, p.Value);
                    }
                    var ftsWhere = new List<string>(where)
                    {
                        """
                        (
                            TR_CONTAINS(n.Title, $rawQuery) = 1
                            OR TR_CONTAINS(COALESCE(nb.Name, ''), $rawQuery) = 1
                            OR (n.IsLocked = 0 AND ((fh.NoteId IS NOT NULL AND (INSTR(n.Content, '<') = 0 OR TR_HAS_WORDS(n.Title || ' ' || NOTE_TEXT(n.Content), $rawQuery) = 1)) OR TR_CONTAINS(NOTE_TEXT(n.Content), $rawQuery) = 1))
                        )
                        """
                    };
                    ftsCmd.CommandText = $"""
                        WITH fts_hits AS (
                            SELECT rowid AS NoteId, bm25(NotesFts, 5.0, 1.0) AS RankScore
                            FROM NotesFts
                            WHERE NotesFts MATCH $fts
                        )
                        {NoteSelectColumns}
                        FROM Notes n
                        LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
                        LEFT JOIN fts_hits fh ON fh.NoteId = n.Id
                        WHERE {string.Join(" AND ", ftsWhere)}
                        ORDER BY CASE WHEN TR_CONTAINS(n.Title, $rawQuery) = 1 THEN 0 ELSE 1 END,
                                 COALESCE(fh.RankScore, 1000000.0) ASC,
                                 n.IsPinned DESC,
                                 n.UpdatedAt DESC
                        LIMIT $limit;
                        """;
                    ftsCmd.Parameters.AddWithValue("$fts", ftsQuery);
                    ftsCmd.Parameters.AddWithValue("$rawQuery", trimmed);
                    ftsCmd.Parameters.AddWithValue("$limit", limit);

                    var ftsNotes = await ReadNotesAsync(ftsCmd);
                    await HydrateTagsAsync(conn, ftsNotes);
                    return ftsNotes;
                }
                catch (SqliteException)
                {
                    // Fall back cleanly to TR_CONTAINS search if FTS query syntax cannot match
                }
            }

            where.Add("""
                (
                    TR_CONTAINS(n.Title, $rawQuery) = 1
                    OR TR_CONTAINS(COALESCE(nb.Name, ''), $rawQuery) = 1
                    OR (n.IsLocked = 0 AND TR_CONTAINS(NOTE_TEXT(n.Content), $rawQuery) = 1)
                )
                """);
            cmd.Parameters.AddWithValue("$rawQuery", trimmed);
        }

        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE {string.Join(" AND ", where)}
            ORDER BY n.IsPinned DESC, n.UpdatedAt DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        var notes = await ReadNotesAsync(cmd);
        await HydrateTagsAsync(conn, notes);
        return notes;
    }

    public async Task<Note?> GetByIdAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE n.Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        var notes = await ReadNotesAsync(cmd);
        if (notes.Count == 0)
        {
            return null;
        }

        var note = notes[0];
        note.Tags = await TagRepository.GetByNoteIdInternalAsync(conn, id);
        return note;
    }

    public async Task<Note> CreateAsync(string title, string content = "", long? notebookId = null, bool isPinned = false, bool isFavorite = false)
    {
        var now = DateTime.Now;
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? L.T("Adsız Not") : title.Trim();
        var metrics = MarkdownMetricsService.Analyze(content);

        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Notes (
                NotebookId, Title, Content, Excerpt, NoteType,
                IsPinned, IsFavorite, IsArchived, IsDeleted,
                WordCount, CharCount, ReadingMinutes,
                ChecklistTotal, ChecklistCompleted,
                LastOpenedAt, CreatedAt, UpdatedAt,
                SyncId, RowVersion, LastModifiedUtc
            ) VALUES (
                $nbId, $title, $content, $excerpt, $type,
                $pinned, $fav, 0, 0,
                $words, $chars, $readMin,
                $chkTotal, $chkDone,
                $opened, $created, $updated,
                $syncId, 1, $modUtc
            );
            SELECT last_insert_rowid();
            """;
        var syncId = Guid.CreateVersion7().ToString("D");
        var nowUtc = SqliteTime.ToUtcIso(DateTime.UtcNow);
        cmd.Parameters.AddWithValue("$nbId", (object?)notebookId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$title", cleanTitle);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$excerpt", metrics.Excerpt);
        cmd.Parameters.AddWithValue("$type", metrics.NoteType);
        cmd.Parameters.AddWithValue("$pinned", isPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$fav", isFavorite ? 1 : 0);
        cmd.Parameters.AddWithValue("$words", metrics.WordCount);
        cmd.Parameters.AddWithValue("$chars", metrics.CharCount);
        cmd.Parameters.AddWithValue("$readMin", metrics.ReadingMinutes);
        cmd.Parameters.AddWithValue("$chkTotal", metrics.ChecklistTotal);
        cmd.Parameters.AddWithValue("$chkDone", metrics.ChecklistCompleted);
        cmd.Parameters.AddWithValue("$opened", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$syncId", syncId);
        cmd.Parameters.AddWithValue("$modUtc", nowUtc);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        await SyncNoteLinksAsync(conn, tx, id, content, isLocked: false);
        await UpsertTodayActivityAsync(conn, tx, Math.Max(0, metrics.WordCount), 1);
        await tx.CommitAsync();

        return (await GetByIdAsync(id))!;
    }

    public async Task<Note> ImportNoteAsync(Note source, long? mappedNotebookId)
    {
        var createdAt = source.CreatedAt == default ? DateTime.Now : source.CreatedAt;
        var updatedAt = source.UpdatedAt == default ? createdAt : source.UpdatedAt;
        var lastOpenedAt = source.LastOpenedAt;
        var cleanTitle = string.IsNullOrWhiteSpace(source.Title) ? L.T("Adsız Not") : source.Title.Trim();
        var content = source.Content ?? string.Empty;
        bool isLocked = source.IsLocked
                        && !string.IsNullOrWhiteSpace(source.LockSalt)
                        && !string.IsNullOrWhiteSpace(source.LockHash);
        var metrics = isLocked ? null : MarkdownMetricsService.Analyze(content);
        var lockHint = isLocked && !string.IsNullOrWhiteSpace(source.LockHint)
            ? source.LockHint.Trim()
            : null;

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Notes (
                NotebookId, Title, Content, Excerpt, NoteType,
                IsPinned, IsFavorite, IsArchived, IsDeleted,
                IsLocked, LockSalt, LockHash, LockHint,
                WordCount, CharCount, ReadingMinutes,
                ChecklistTotal, ChecklistCompleted,
                LastOpenedAt, CreatedAt, UpdatedAt,
                SyncId, RowVersion, LastModifiedUtc
            ) VALUES (
                $nbId, $title, $content, $excerpt, $type,
                $pinned, $fav, $archived, 0,
                $locked, $salt, $hash, $hint,
                $words, $chars, $readMin,
                $chkTotal, $chkDone,
                $opened, $created, $updated,
                $syncId, 1, $modUtc
            );
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$nbId", (object?)mappedNotebookId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$title", cleanTitle);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$excerpt", isLocked ? "🔒 Şifreli not — kilidi açın" : metrics!.Excerpt);
        cmd.Parameters.AddWithValue("$type", isLocked ? "note" : metrics!.NoteType);
        cmd.Parameters.AddWithValue("$pinned", source.IsPinned && !source.IsArchived ? 1 : 0);
        cmd.Parameters.AddWithValue("$fav", source.IsFavorite ? 1 : 0);
        cmd.Parameters.AddWithValue("$archived", source.IsArchived ? 1 : 0);
        cmd.Parameters.AddWithValue("$locked", isLocked ? 1 : 0);
        cmd.Parameters.AddWithValue("$salt", isLocked ? source.LockSalt! : DBNull.Value);
        cmd.Parameters.AddWithValue("$hash", isLocked ? source.LockHash! : DBNull.Value);
        cmd.Parameters.AddWithValue("$hint", (object?)lockHint ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$words", isLocked ? 0 : metrics!.WordCount);
        cmd.Parameters.AddWithValue("$chars", isLocked ? 0 : metrics!.CharCount);
        cmd.Parameters.AddWithValue("$readMin", isLocked ? 1 : metrics!.ReadingMinutes);
        cmd.Parameters.AddWithValue("$chkTotal", isLocked ? 0 : metrics!.ChecklistTotal);
        cmd.Parameters.AddWithValue("$chkDone", isLocked ? 0 : metrics!.ChecklistCompleted);
        cmd.Parameters.AddWithValue("$opened", lastOpenedAt.HasValue ? SqliteTime.ToUtcIso(lastOpenedAt.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(createdAt));
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(updatedAt));
        cmd.Parameters.AddWithValue("$syncId", Guid.CreateVersion7().ToString("D"));
        cmd.Parameters.AddWithValue("$modUtc", SqliteTime.ToUtcIso(DateTime.UtcNow));

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        await SyncNoteLinksAsync(conn, null, id, content, isLocked);
        return (await GetByIdAsync(id))!;
    }

    public async Task<Note?> UpdateContentAsync(long id, string title, string content, long? notebookId)
    {
        var now = DateTime.Now;
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? L.T("Adsız Not") : title.Trim();
        var metrics = MarkdownMetricsService.Analyze(content);

        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        int prevWordCount = 0;
        await using (var prevCmd = conn.CreateCommand())
        {
            prevCmd.Transaction = tx;
            prevCmd.CommandText = "SELECT WordCount, IsLocked FROM Notes WHERE Id = $id;";
            prevCmd.Parameters.AddWithValue("$id", id);
            await using var reader = await prevCmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                await tx.RollbackAsync();
                return null;
            }
            if (reader.GetInt32(1) != 0)
            {
                // Never overwrite an encrypted note with plaintext content.
                await tx.RollbackAsync();
                return null;
            }
            prevWordCount = reader.GetInt32(0);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE Notes
            SET NotebookId = $nbId,
                Title = $title,
                Content = $content,
                Excerpt = $excerpt,
                NoteType = $type,
                WordCount = $words,
                CharCount = $chars,
                ReadingMinutes = $readMin,
                ChecklistTotal = $chkTotal,
                ChecklistCompleted = $chkDone,
                UpdatedAt = $updated,
                RowVersion = RowVersion + 1,
                LastModifiedUtc = $updated
            WHERE Id = $id AND IsLocked = 0;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$nbId", (object?)notebookId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$title", cleanTitle);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$excerpt", metrics.Excerpt);
        cmd.Parameters.AddWithValue("$type", metrics.NoteType);
        cmd.Parameters.AddWithValue("$words", metrics.WordCount);
        cmd.Parameters.AddWithValue("$chars", metrics.CharCount);
        cmd.Parameters.AddWithValue("$readMin", metrics.ReadingMinutes);
        cmd.Parameters.AddWithValue("$chkTotal", metrics.ChecklistTotal);
        cmd.Parameters.AddWithValue("$chkDone", metrics.ChecklistCompleted);
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(now));
        var rowsAffected = await cmd.ExecuteNonQueryAsync();
        if (rowsAffected == 0)
        {
            await tx.RollbackAsync();
            return null;
        }

        await SyncNoteLinksAsync(conn, tx, id, content, isLocked: false);
        var wordDelta = Math.Max(0, metrics.WordCount - prevWordCount);
        await UpsertTodayActivityAsync(conn, tx, wordDelta, 0);
        await tx.CommitAsync();

        return await GetByIdAsync(id);
    }

    public async Task MoveToNotebookAsync(long noteId, long? notebookId)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Notes SET NotebookId = $nbId, UpdatedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$nbId", (object?)notebookId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", noteId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task BulkMoveToNotebookAsync(IReadOnlyList<long> noteIds, long? notebookId)
    {
        if (noteIds.Count == 0) return;
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Notes SET NotebookId = $nbId, UpdatedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$nbId", (object?)notebookId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in noteIds)
        {
            idParam.Value = id;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task<Note> DuplicateAsync(long noteId)
    {
        var source = await GetByIdAsync(noteId)
            ?? throw new InvalidOperationException(L.T("Çoğaltılacak not bulunamadı."));

        var copySuffix = L.T(" (Kopya)");
        var copyTitle = CollectionLimits.Shorten(source.Title, CollectionLimits.MaxNoteTitleLength - copySuffix.Length) + copySuffix;
        if (source.IsLocked)
        {
            var now = DateTime.UtcNow;
            await using var conn = _factory.CreateConnection();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Notes (
                    NotebookId, Title, Content, Excerpt, NoteType,
                    IsPinned, IsFavorite, IsArchived, IsDeleted,
                    IsLocked, LockSalt, LockHash, LockHint,
                    WordCount, CharCount, ReadingMinutes,
                    ChecklistTotal, ChecklistCompleted,
                    LastOpenedAt, CreatedAt, UpdatedAt,
                    SyncId, RowVersion, LastModifiedUtc
                ) VALUES (
                    $nbId, $title, $content, '🔒 Şifreli not — kilidi açın', 'note',
                    0, $fav, 0, 0,
                    1, $salt, $hash, $hint,
                    0, 0, 1,
                    0, 0,
                    $now, $now, $now,
                    $syncId, 1, $now
                );
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$nbId", (object?)source.NotebookId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$title", copyTitle);
            cmd.Parameters.AddWithValue("$content", source.Content);
            cmd.Parameters.AddWithValue("$fav", source.IsFavorite ? 1 : 0);
            cmd.Parameters.AddWithValue("$salt", (object?)source.LockSalt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hash", (object?)source.LockHash ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hint", string.IsNullOrWhiteSpace(source.LockHint) ? DBNull.Value : source.LockHint.Trim());
            cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(now));
            cmd.Parameters.AddWithValue("$syncId", Guid.CreateVersion7().ToString("D"));
            var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            if (source.Tags.Count > 0)
            {
                await _tagRepo.SetNoteTagsAsync(id, source.Tags.Select(t => t.Name));
            }
            return (await GetByIdAsync(id))!;
        }

        var duplicated = await CreateAsync(copyTitle, source.Content, source.NotebookId, isPinned: false, isFavorite: source.IsFavorite);
        if (source.Tags.Count > 0)
        {
            await _tagRepo.SetNoteTagsAsync(duplicated.Id, source.Tags.Select(t => t.Name));
            duplicated = (await GetByIdAsync(duplicated.Id))!;
        }
        return duplicated;
    }

    public async Task LockNoteAsync(long id, string encryptedPayload, string salt, string hash, string? lockHint = null, IReadOnlyList<AttachmentFileChange>? attachments = null)
    {
        var cleanHint = string.IsNullOrWhiteSpace(lockHint) ? null : lockHint.Trim();
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE Notes
            SET Content = $content,
                Excerpt = '🔒 Şifreli not — kilidi açın',
                NoteType = 'note',
                IsLocked = 1,
                LockSalt = $salt,
                LockHash = $hash,
                LockHint = $hint,
                WordCount = 0,
                CharCount = 0,
                ReadingMinutes = 1,
                ChecklistTotal = 0,
                ChecklistCompleted = 0,
                UpdatedAt = $updated,
                RowVersion = RowVersion + 1,
                LastModifiedUtc = $updated
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$content", encryptedPayload);
        cmd.Parameters.AddWithValue("$salt", salt);
        cmd.Parameters.AddWithValue("$hash", hash);
        cmd.Parameters.AddWithValue("$hint", (object?)cleanHint ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(DateTime.UtcNow));
        await cmd.ExecuteNonQueryAsync();
        await SyncNoteLinksAsync(conn, tx, id, null, isLocked: true);
        if (attachments is not null) await AttachmentFileJournal.ApplyAsync(conn, tx, attachments);
        await tx.CommitAsync();
        await Task.Run(PurgePlaintextResidue).ConfigureAwait(false);
    }

    private void PurgePlaintextResidue()
    {
        try
        {
            if (!_factory.PurgeDeletedContent())
            {
                AppLogger.LogError(
                    "NoteRepository.PurgePlaintextResidue",
                    new InvalidOperationException(L.T("WAL dosyası başka bir bağlantı nedeniyle kısaltılamadı.")));
            }
        }
        catch (SqliteException ex)
        {
            // The note is already encrypted; a failed cleanup must not report the lock itself as failed.
            AppLogger.LogError("NoteRepository.PurgePlaintextResidue", ex);
        }
    }

    public async Task UnlockNotePersistentlyAsync(long id, string plaintext, IReadOnlyList<AttachmentFileChange>? attachments = null)
    {
        var metrics = MarkdownMetricsService.Analyze(plaintext);
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE Notes
            SET Content = $content,
                Excerpt = $excerpt,
                NoteType = $type,
                IsLocked = 0,
                LockSalt = NULL,
                LockHash = NULL,
                LockHint = NULL,
                WordCount = $words,
                CharCount = $chars,
                ReadingMinutes = $readMin,
                ChecklistTotal = $chkTotal,
                ChecklistCompleted = $chkDone,
                UpdatedAt = $updated,
                RowVersion = RowVersion + 1,
                LastModifiedUtc = $updated
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$content", plaintext);
        cmd.Parameters.AddWithValue("$excerpt", metrics.Excerpt);
        cmd.Parameters.AddWithValue("$type", metrics.NoteType);
        cmd.Parameters.AddWithValue("$words", metrics.WordCount);
        cmd.Parameters.AddWithValue("$chars", metrics.CharCount);
        cmd.Parameters.AddWithValue("$readMin", metrics.ReadingMinutes);
        cmd.Parameters.AddWithValue("$chkTotal", metrics.ChecklistTotal);
        cmd.Parameters.AddWithValue("$chkDone", metrics.ChecklistCompleted);
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(DateTime.UtcNow));
        await cmd.ExecuteNonQueryAsync();
        await SyncNoteLinksAsync(conn, tx, id, plaintext, isLocked: false);
        if (attachments is not null) await AttachmentFileJournal.ApplyAsync(conn, tx, attachments);
        await tx.CommitAsync();
    }

    public async Task<Note?> UpdateLockedContentAsync(long id, string title, string encryptedPayload, string salt, string hash, long? notebookId)
    {
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? L.T("Adsız Not") : title.Trim();
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Notes
            SET NotebookId = $nbId,
                Title = $title,
                Content = $content,
                LockSalt = $salt,
                LockHash = $hash,
                Excerpt = '🔒 Şifreli not — kilidi açın',
                UpdatedAt = $updated,
                RowVersion = RowVersion + 1,
                LastModifiedUtc = $updated
            WHERE Id = $id AND IsLocked = 1;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$nbId", (object?)notebookId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$title", cleanTitle);
        cmd.Parameters.AddWithValue("$content", encryptedPayload);
        cmd.Parameters.AddWithValue("$salt", salt);
        cmd.Parameters.AddWithValue("$hash", hash);
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(DateTime.UtcNow));
        int affected = await cmd.ExecuteNonQueryAsync();
        return affected > 0 ? await GetByIdAsync(id) : null;
    }

    public async Task TogglePinAsync(long id)
    {
        await ExecuteFlagSqlAsync("UPDATE Notes SET IsPinned = CASE WHEN IsPinned = 0 THEN 1 ELSE 0 END WHERE Id = $id;", id);
    }

    public async Task ToggleFavoriteAsync(long id)
    {
        await ExecuteFlagSqlAsync("UPDATE Notes SET IsFavorite = CASE WHEN IsFavorite = 0 THEN 1 ELSE 0 END WHERE Id = $id;", id);
    }

    public async Task SetArchivedAsync(long id, bool isArchived)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Notes SET IsArchived = $val, IsPinned = CASE WHEN $val = 1 THEN 0 ELSE IsPinned END, UpdatedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$val", isArchived ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task BulkSetArchivedAsync(IReadOnlyList<long> noteIds, bool isArchived)
    {
        if (noteIds.Count == 0) return;
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Notes SET IsArchived = $val, IsPinned = CASE WHEN $val = 1 THEN 0 ELSE IsPinned END, UpdatedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$val", isArchived ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in noteIds)
        {
            idParam.Value = id;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task SoftDeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Notes SET IsDeleted = 1, IsPinned = 0, DeletedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task BulkSoftDeleteAsync(IReadOnlyList<long> noteIds)
    {
        if (noteIds.Count == 0) return;
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Notes SET IsDeleted = 1, IsPinned = 0, DeletedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in noteIds)
        {
            idParam.Value = id;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task RestoreAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Notes SET IsDeleted = 0, IsArchived = 0, DeletedAt = NULL, UpdatedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task PermanentDeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        string? syncId = null;
        await using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = "SELECT SyncId FROM Notes WHERE Id = $id;";
            selectCmd.Parameters.AddWithValue("$id", id);
            syncId = (await selectCmd.ExecuteScalarAsync()) as string;
        }

        if (!string.IsNullOrWhiteSpace(syncId))
        {
            await RecordNoteTombstoneAndOutboxAsync(conn, tx, syncId);
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM Notes WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        DeleteAttachmentFolder(id);
    }

    public Task EmptyTrashAsync() => DeleteTrashAsync(cutoffUtc: null);

    public Task<IReadOnlyList<long>> PurgeExpiredTrashAsync(DateTime cutoffUtc) => DeleteTrashAsync(cutoffUtc);

    private async Task<IReadOnlyList<long>> DeleteTrashAsync(DateTime? cutoffUtc)
    {
        // A note without a deletion date has an unknown age, so only emptying the whole trash removes it.
        const string condition = "IsDeleted = 1 AND ($cutoff IS NULL OR DeletedAt < $cutoff)";
        object cutoff = cutoffUtc.HasValue ? SqliteTime.ToUtcIso(cutoffUtc.Value) : DBNull.Value;
        var deletedEntries = new List<(long Id, string SyncId)>();
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = $"SELECT Id, SyncId FROM Notes WHERE {condition};";
            selectCmd.Parameters.AddWithValue("$cutoff", cutoff);
            await using var reader = await selectCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var syncId = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                deletedEntries.Add((reader.GetInt64(0), syncId));
            }
        }

        foreach (var (_, syncId) in deletedEntries)
        {
            if (!string.IsNullOrWhiteSpace(syncId))
            {
                await RecordNoteTombstoneAndOutboxAsync(conn, tx, syncId);
            }
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"DELETE FROM Notes WHERE {condition};";
            cmd.Parameters.AddWithValue("$cutoff", cutoff);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        foreach (var (id, _) in deletedEntries)
        {
            DeleteAttachmentFolder(id);
        }
        return deletedEntries.Select(e => e.Id).ToList();
    }

    private static async Task RecordNoteTombstoneAndOutboxAsync(SqliteConnection conn, SqliteTransaction tx, string syncId)
    {
        var nowUtc = SqliteTime.ToUtcIso(DateTime.UtcNow);
        await using var tombCmd = conn.CreateCommand();
        tombCmd.Transaction = tx;
        tombCmd.CommandText = """
            INSERT INTO SyncTombstones (EntityType, EntitySyncId, DeletedAtUtc, IsSynced)
            VALUES ('Note', $syncId, $now, 0);
            INSERT INTO SyncOutbox (EntityType, EntitySyncId, Operation, PayloadJson, RowVersion, CreatedAtUtc, AttemptCount)
            VALUES ('Note', $syncId, 'Delete', '{}', 1, $now, 0);
            """;
        tombCmd.Parameters.AddWithValue("$syncId", syncId);
        tombCmd.Parameters.AddWithValue("$now", nowUtc);
        await tombCmd.ExecuteNonQueryAsync();
    }

    private void DeleteAttachmentFolder(long noteId)
    {
        try
        {
            var dir = System.IO.Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
            if (System.IO.Directory.Exists(dir))
            {
                System.IO.Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Ignore file locks during cleanup
        }
    }

    public async Task TouchLastOpenedAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Notes SET LastOpenedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<Note>> GetRecentOpenedAsync(int limit = 5)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT n.Id, n.NotebookId, nb.Name, nb.ColorHex,
                   n.Title, n.Content, n.Excerpt, n.NoteType,
                   n.IsPinned, n.IsFavorite, n.IsArchived, n.IsDeleted, n.DeletedAt,
                   n.WordCount, n.CharCount, n.ReadingMinutes,
                   n.ChecklistTotal, n.ChecklistCompleted,
                   n.LastOpenedAt, n.CreatedAt, n.UpdatedAt,
                   0 AS AttachmentCount,
                   NULL AS NextReminderAt,
                   n.IsLocked, n.LockSalt, n.LockHash, n.LockHint,
               n.SyncId, n.RowVersion, n.LastModifiedUtc
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE n.IsDeleted = 0 AND n.IsArchived = 0
            ORDER BY COALESCE(n.LastOpenedAt, n.UpdatedAt) DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        return await ReadNotesAsync(cmd);
    }

    public async Task<DashboardStats> GetSidebarCountsAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0) AS TotalActive,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0 AND IsPinned = 1) AS PinnedCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0 AND IsFavorite = 1) AS FavCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0 AND EXISTS (SELECT 1 FROM Reminders r WHERE r.NoteId = Notes.Id AND r.IsCompleted = 0)) AS ReminderNotesCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 1 OR IsArchived = 1) AS ArchiveTrashCount;
            """;

        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        int active = reader.GetInt32(0);
        return new DashboardStats
        {
            TotalNotes = active,
            AllNotesCount = active,
            PinnedCount = reader.GetInt32(1),
            FavoritesCount = reader.GetInt32(2),
            RemindersNotesCount = reader.GetInt32(3),
            ArchiveTrashCount = reader.GetInt32(4)
        };
    }

    public async Task<DashboardStats> GetDashboardStatsAsync()
    {
        var today = DateTime.Today;
        var (todayStartUtc, todayEndUtc) = SqliteTime.GetLocalDayUtcRange(today);
        var weekStartDate = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var weekStartUtc = SqliteTime.ToUtcIso(weekStartDate);
        var todayStr = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var weekStartStr = weekStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0) AS TotalActive,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND CreatedAt >= $todayStart AND CreatedAt < $todayEnd) AS AddedToday,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0 AND IsPinned = 1) AS PinnedCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0 AND IsFavorite = 1) AS FavCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND IsArchived = 0 AND EXISTS (SELECT 1 FROM Reminders r WHERE r.NoteId = Notes.Id AND r.IsCompleted = 0)) AS ReminderNotesCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 1 OR IsArchived = 1) AS ArchiveTrashCount,
                (SELECT COUNT(*) FROM Notes WHERE IsDeleted = 0 AND UpdatedAt >= $weekStartUtc) AS UpdatedWeek,
                (SELECT COALESCE(SUM(WordsWritten), 0) FROM WritingActivity WHERE ActivityDate >= $weekStart) AS WordsWeek,
                (SELECT COUNT(*) FROM Reminders r INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0 WHERE r.IsCompleted = 0) AS UpcomingReminders,
                (SELECT COUNT(*) FROM Reminders r INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0 WHERE r.IsCompleted = 0 AND r.RemindAt >= $todayStart AND r.RemindAt < $todayEnd) AS TodayReminders,
                (SELECT COALESCE(WordsWritten, 0) FROM WritingActivity WHERE ActivityDate = $today) AS TodayWords,
                (SELECT COALESCE(NotesTouched, 0) FROM WritingActivity WHERE ActivityDate = $today) AS TodayNotes;
            """;
        cmd.Parameters.AddWithValue("$todayStart", todayStartUtc);
        cmd.Parameters.AddWithValue("$todayEnd", todayEndUtc);
        cmd.Parameters.AddWithValue("$weekStartUtc", weekStartUtc);
        cmd.Parameters.AddWithValue("$today", todayStr);
        cmd.Parameters.AddWithValue("$weekStart", weekStartStr);

        await using var reader = await cmd.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new DashboardStats
        {
            TotalNotes = reader.GetInt32(0),
            AllNotesCount = reader.GetInt32(0),
            AddedTodayCount = reader.GetInt32(1),
            PinnedCount = reader.GetInt32(2),
            FavoritesCount = reader.GetInt32(3),
            RemindersNotesCount = reader.GetInt32(4),
            ArchiveTrashCount = reader.GetInt32(5),
            UpdatedThisWeekCount = reader.GetInt32(6),
            WordsThisWeek = reader.GetInt32(7),
            UpcomingRemindersCount = reader.GetInt32(8),
            TodayActiveRemindersCount = reader.GetInt32(9),
            TodayWordsWritten = reader.IsDBNull(10) ? 0 : reader.GetInt32(10),
            TodayNotesTouched = reader.IsDBNull(11) ? 0 : reader.GetInt32(11)
        };
    }

    public async Task<List<WritingActivity>> GetWeeklyActivityAsync()
    {
        var today = DateTime.Today;
        var mondayOffset = ((int)today.DayOfWeek + 6) % 7;
        var monday = today.AddDays(-mondayOffset);
        var sunday = monday.AddDays(6);

        var dbMap = new Dictionary<string, (int Words, int Notes)>();
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ActivityDate, WordsWritten, NotesTouched
            FROM WritingActivity
            WHERE ActivityDate >= $start AND ActivityDate <= $end;
            """;
        cmd.Parameters.AddWithValue("$start", monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$end", sunday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            dbMap[reader.GetString(0)] = (reader.GetInt32(1), reader.GetInt32(2));
        }

        string[] trDays = [L.T("Pzt"), L.T("Sal"), L.T("Çar"), L.T("Per"), L.T("Cum"), L.T("Cmt"), L.T("Paz")];
        var result = new List<WritingActivity>(7);
        for (int i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            var key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            dbMap.TryGetValue(key, out var val);
            result.Add(new WritingActivity
            {
                ActivityDate = key,
                DayShortLabel = trDays[i],
                WordsWritten = val.Words,
                NotesTouched = val.Notes,
                IsToday = date == today
            });
        }
        return result;
    }

    public async Task<List<Note>> GetAllForExportAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE n.IsDeleted = 0
            ORDER BY n.UpdatedAt DESC;
            """;
        var notes = await ReadNotesAsync(cmd);
        await HydrateTagsAsync(conn, notes);
        return notes;
    }

    public async Task<List<Note>> GetBacklinksAsync(long targetNoteId, string targetTitle)
    {
        var cleanTitle = targetTitle?.Trim();
        if (string.IsNullOrWhiteSpace(cleanTitle))
        {
            return [];
        }

        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            INNER JOIN NoteLinks nl ON nl.SourceNoteId = n.Id
            WHERE n.IsDeleted = 0
              AND n.IsLocked = 0
              AND n.Id != $id
              AND nl.TargetTitle = $title COLLATE TR_NOCASE
            ORDER BY n.UpdatedAt DESC;
            """;
        cmd.Parameters.AddWithValue("$id", targetNoteId);
        cmd.Parameters.AddWithValue("$title", cleanTitle);

        var notes = await ReadNotesAsync(cmd);
        await HydrateTagsAsync(conn, notes);
        return notes;
    }

    public async Task<Note?> FindByTitleAsync(string title)
    {
        var cleanTitle = title?.Trim();
        if (string.IsNullOrWhiteSpace(cleanTitle))
        {
            return null;
        }

        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE n.IsDeleted = 0
              AND n.Title = $title COLLATE TR_NOCASE
            ORDER BY n.UpdatedAt DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$title", cleanTitle);

        var notes = await ReadNotesAsync(cmd);
        if (notes.Count == 0)
        {
            return null;
        }
        await HydrateTagsAsync(conn, notes);
        return notes[0];
    }

    private static async Task SyncNoteLinksAsync(SqliteConnection conn, SqliteTransaction? tx, long noteId, string? content, bool isLocked)
    {
        await using (var delCmd = conn.CreateCommand())
        {
            delCmd.Transaction = tx;
            delCmd.CommandText = "DELETE FROM NoteLinks WHERE SourceNoteId = $id;";
            delCmd.Parameters.AddWithValue("$id", noteId);
            await delCmd.ExecuteNonQueryAsync();
        }

        if (isLocked || string.IsNullOrWhiteSpace(content))
        {
            return;
        }

        var links = WikiLinkService.ExtractWikiLinks(content);
        if (links.Count == 0)
        {
            return;
        }

        await using var insCmd = conn.CreateCommand();
        insCmd.Transaction = tx;
        insCmd.CommandText = "INSERT OR IGNORE INTO NoteLinks (SourceNoteId, TargetTitle) VALUES ($src, $target);";
        insCmd.Parameters.AddWithValue("$src", noteId);
        var targetParam = insCmd.Parameters.Add("$target", SqliteType.Text);
        foreach (var target in links)
        {
            targetParam.Value = target;
            await insCmd.ExecuteNonQueryAsync();
        }
    }

    public async Task<List<string>> SuggestTitlesForWikiLinkAsync(string query, long? excludeNoteId = null, int limit = 8)
    {
        int safeLimit = Math.Clamp(limit, 1, 25);
        var cleanQuery = query?.Trim() ?? string.Empty;

        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT DISTINCT n.Title
            FROM Notes n
            WHERE n.IsDeleted = 0
              AND n.IsLocked = 0
              AND TRIM(n.Title) != ''
              AND ($excludeId IS NULL OR n.Id != $excludeId)
              AND ($query = '' OR TR_CONTAINS(n.Title, $query) = 1)
            ORDER BY
              CASE WHEN $query != '' AND n.Title = $query COLLATE TR_NOCASE THEN 0 ELSE 1 END,
              n.UpdatedAt DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$excludeId", excludeNoteId.HasValue ? excludeNoteId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$query", cleanQuery);
        cmd.Parameters.AddWithValue("$limit", safeLimit);

        var results = new List<string>(safeLimit);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var title = reader.GetString(0).Trim();
            if (!string.IsNullOrWhiteSpace(title) && seen.Add(title))
            {
                results.Add(title);
            }
        }
        return results;
    }

    public async Task<Dictionary<string, (int NoteCount, int ReminderCount)>> GetCalendarMonthCountsAsync(int year, int month)
    {
        var startDate = new DateTime(year, month, 1);
        var endDate = startDate.AddMonths(1).AddDays(-1);
        var rangeCounts = await GetCalendarDateRangeCountsAsync(startDate, endDate);
        var map = new Dictionary<string, (int NoteCount, int ReminderCount)>(rangeCounts.Count);
        foreach (var kv in rangeCounts)
        {
            if (kv.Key.Year == year && kv.Key.Month == month)
            {
                map[kv.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)] = kv.Value;
            }
        }
        return map;
    }

    public async Task<Dictionary<DateTime, (int NoteCount, int ReminderCount)>> GetCalendarDateRangeCountsAsync(DateTime startDate, DateTime endDate)
    {
        var startLocal = startDate.Date;
        var endLocalExclusive = endDate.Date.AddDays(1);
        var startUtc = SqliteTime.ToUtcIso(startLocal);
        var endUtc = SqliteTime.ToUtcIso(endLocalExclusive);
        var map = new Dictionary<DateTime, (int NoteCount, int ReminderCount)>();
        var dayNoteIds = new Dictionary<DateTime, HashSet<long>>();

        await using var conn = _factory.CreateConnection();

        // Count distinct notes created or updated on each local day in the range
        await using (var nCmd = conn.CreateCommand())
        {
            nCmd.CommandText = """
                SELECT Id, CreatedAt, UpdatedAt
                FROM Notes
                WHERE IsDeleted = 0
                  AND (
                        (CreatedAt >= $start AND CreatedAt < $end)
                        OR (UpdatedAt >= $start AND UpdatedAt < $end)
                      );
                """;
            nCmd.Parameters.AddWithValue("$start", startUtc);
            nCmd.Parameters.AddWithValue("$end", endUtc);
            await using var reader = await nCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                long id = reader.GetInt64(0);
                var createdDay = SqliteTime.ParseToLocal(reader.GetString(1)).Date;
                var updatedDay = SqliteTime.ParseToLocal(reader.GetString(2)).Date;

                if (createdDay >= startLocal && createdDay < endLocalExclusive)
                {
                    if (!dayNoteIds.TryGetValue(createdDay, out var set)) dayNoteIds[createdDay] = set = [];
                    set.Add(id);
                }
                if (updatedDay >= startLocal && updatedDay < endLocalExclusive)
                {
                    if (!dayNoteIds.TryGetValue(updatedDay, out var set)) dayNoteIds[updatedDay] = set = [];
                    set.Add(id);
                }
            }
        }

        foreach (var kv in dayNoteIds)
        {
            map[kv.Key] = (kv.Value.Count, 0);
        }

        // Count active reminders per local day in the range
        await using (var rCmd = conn.CreateCommand())
        {
            rCmd.CommandText = """
                SELECT r.RemindAt
                FROM Reminders r
                INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
                WHERE r.IsCompleted = 0 AND r.RemindAt >= $start AND r.RemindAt < $end;
                """;
            rCmd.Parameters.AddWithValue("$start", startUtc);
            rCmd.Parameters.AddWithValue("$end", endUtc);
            await using var reader = await rCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var day = SqliteTime.ParseToLocal(reader.GetString(0)).Date;
                if (day >= startLocal && day < endLocalExclusive)
                {
                    map.TryGetValue(day, out var cur);
                    map[day] = (cur.NoteCount, cur.ReminderCount + 1);
                }
            }
        }

        return map;
    }

    public async Task<List<Note>> GetNotesForDateAsync(DateTime date)
    {
        var (startUtc, endUtc) = SqliteTime.GetLocalDayUtcRange(date);
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {NoteSelectColumns}
            FROM Notes n
            LEFT JOIN Notebooks nb ON nb.Id = n.NotebookId
            WHERE n.IsDeleted = 0
              AND (
                    (n.CreatedAt >= $start AND n.CreatedAt < $end)
                    OR (n.UpdatedAt >= $start AND n.UpdatedAt < $end)
                    OR EXISTS (
                        SELECT 1 FROM Reminders r
                        WHERE r.NoteId = n.Id AND r.IsCompleted = 0 AND r.RemindAt >= $start AND r.RemindAt < $end
                    )
                  )
            ORDER BY n.IsPinned DESC, n.UpdatedAt DESC;
            """;
        cmd.Parameters.AddWithValue("$start", startUtc);
        cmd.Parameters.AddWithValue("$end", endUtc);

        var notes = await ReadNotesAsync(cmd);
        await HydrateTagsAsync(conn, notes);
        return notes;
    }

    private async Task ExecuteFlagSqlAsync(string sql, long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task UpsertTodayActivityAsync(SqliteConnection conn, SqliteTransaction tx, int wordsDelta, int notesDelta)
    {
        if (wordsDelta <= 0 && notesDelta <= 0)
        {
            return;
        }

        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO WritingActivity (ActivityDate, WordsWritten, NotesTouched)
            VALUES ($date, $words, $notes)
            ON CONFLICT(ActivityDate) DO UPDATE SET
                WordsWritten = WordsWritten + excluded.WordsWritten,
                NotesTouched = NotesTouched + excluded.NotesTouched;
            """;
        cmd.Parameters.AddWithValue("$date", today);
        cmd.Parameters.AddWithValue("$words", Math.Max(0, wordsDelta));
        cmd.Parameters.AddWithValue("$notes", Math.Max(0, notesDelta));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<Note>> ReadNotesAsync(SqliteCommand cmd)
    {
        var list = new List<Note>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Note
            {
                Id = reader.GetInt64(0),
                NotebookId = reader.IsDBNull(1) ? null : reader.GetInt64(1),
                NotebookName = reader.IsDBNull(2) ? null : reader.GetString(2),
                NotebookColorHex = reader.IsDBNull(3) ? null : reader.GetString(3),
                Title = reader.GetString(4),
                Content = reader.GetString(5),
                Excerpt = L.T(reader.GetString(6)),
                NoteType = reader.GetString(7),
                IsPinned = reader.GetInt32(8) == 1,
                IsFavorite = reader.GetInt32(9) == 1,
                IsArchived = reader.GetInt32(10) == 1,
                IsDeleted = reader.GetInt32(11) == 1,
                DeletedAt = reader.IsDBNull(12) ? null : SqliteTime.ParseToLocal(reader.GetString(12)),
                WordCount = reader.GetInt32(13),
                CharCount = reader.GetInt32(14),
                ReadingMinutes = reader.GetInt32(15),
                ChecklistTotal = reader.GetInt32(16),
                ChecklistCompleted = reader.GetInt32(17),
                LastOpenedAt = reader.IsDBNull(18) ? null : SqliteTime.ParseToLocal(reader.GetString(18)),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(19)),
                UpdatedAt = SqliteTime.ParseToLocal(reader.GetString(20)),
                AttachmentCount = reader.GetInt32(21),
                NextReminderAt = reader.IsDBNull(22) ? null : SqliteTime.ParseToLocal(reader.GetString(22)),
                IsLocked = reader.FieldCount > 23 && !reader.IsDBNull(23) && reader.GetInt32(23) == 1,
                LockSalt = reader.FieldCount > 24 && !reader.IsDBNull(24) ? reader.GetString(24) : null,
                LockHash = reader.FieldCount > 25 && !reader.IsDBNull(25) ? reader.GetString(25) : null,
                LockHint = reader.FieldCount > 26 && !reader.IsDBNull(26) ? reader.GetString(26) : null,
                SyncId = reader.FieldCount > 27 && !reader.IsDBNull(27) ? reader.GetString(27) : string.Empty,
                RowVersion = reader.FieldCount > 28 && !reader.IsDBNull(28) ? reader.GetInt64(28) : 1,
                LastModifiedUtc = reader.FieldCount > 29 && !reader.IsDBNull(29) && !string.IsNullOrWhiteSpace(reader.GetString(29))
                    ? SqliteTime.ParseToLocal(reader.GetString(29)).ToUniversalTime()
                    : DateTime.UtcNow
            });
        }
        return list;
    }

    private static async Task HydrateTagsAsync(SqliteConnection conn, List<Note> notes)
    {
        if (notes.Count == 0)
        {
            return;
        }

        var map = notes.ToDictionary(n => n.Id);
        var ids = string.Join(",", map.Keys);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT nt.NoteId, t.Id, t.Name, t.ColorHex, t.CreatedAt
            FROM NoteTags nt
            INNER JOIN Tags t ON t.Id = nt.TagId
            WHERE nt.NoteId IN ({ids})
            ORDER BY t.Name COLLATE NOCASE ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var noteId = reader.GetInt64(0);
            if (map.TryGetValue(noteId, out var note))
            {
                note.Tags.Add(new Tag
                {
                    Id = reader.GetInt64(1),
                    Name = reader.GetString(2),
                    ColorHex = reader.GetString(3),
                    CreatedAt = SqliteTime.ParseToLocal(reader.GetString(4))
                });
            }
        }
    }
}
