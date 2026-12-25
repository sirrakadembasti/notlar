using System.Globalization;
using Microsoft.Data.Sqlite;
using Notum.App.Models;

namespace Notum.App.Data;

public class TagRepository : ITagRepository
{
    private static readonly CultureInfo TrCulture = new("tr-TR");
    private static readonly string[] Palette =
    [
        "#60A5FA", "#A78BFA", "#34D399", "#FBBF24", "#F472B6", "#38BDF8", "#FB923C"
    ];

    private readonly SqliteConnectionFactory _factory;

    public TagRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public static string NormalizeTagName(string rawName) =>
        rawName.Trim().TrimStart('#').ToLower(TrCulture);

    internal static string PickColorForTag(string cleanName)
    {
        unchecked
        {
            uint hash = 2166136261u;
            foreach (char c in cleanName)
            {
                hash ^= c;
                hash *= 16777619u;
            }
            return Palette[(int)(hash % (uint)Palette.Length)];
        }
    }

    public async Task<List<Tag>> GetAllWithCountsAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT t.Id, t.Name, t.ColorHex, t.CreatedAt, COUNT(n.Id) AS UsageCount
            FROM Tags t
            LEFT JOIN NoteTags nt ON nt.TagId = t.Id
            LEFT JOIN Notes n ON n.Id = nt.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            GROUP BY t.Id, t.Name, t.ColorHex, t.CreatedAt
            ORDER BY UsageCount DESC, t.Name COLLATE NOCASE ASC;
            """;

        var list = new List<Tag>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Tag
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                ColorHex = reader.GetString(2),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(3)),
                UsageCount = reader.GetInt32(4)
            });
        }
        return list;
    }

    public async Task<List<Tag>> GetByNoteIdAsync(long noteId)
    {
        await using var conn = _factory.CreateConnection();
        return await GetByNoteIdInternalAsync(conn, noteId);
    }

    internal static async Task<List<Tag>> GetByNoteIdInternalAsync(SqliteConnection conn, long noteId)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT t.Id, t.Name, t.ColorHex, t.CreatedAt
            FROM Tags t
            INNER JOIN NoteTags nt ON nt.TagId = t.Id
            WHERE nt.NoteId = $noteId
            ORDER BY t.Name COLLATE NOCASE ASC;
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);

        var list = new List<Tag>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Tag
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                ColorHex = reader.GetString(2),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(3))
            });
        }
        return list;
    }

    public async Task<List<Tag>> AddTagToNoteAsync(long noteId, string rawTagName)
    {
        var clean = NormalizeTagName(rawTagName);
        if (string.IsNullOrWhiteSpace(clean))
        {
            return await GetByNoteIdAsync(noteId);
        }

        await using var conn = _factory.CreateConnection();
        long tagId = await EnsureTagAsync(conn, clean);

        await using var linkCmd = conn.CreateCommand();
        linkCmd.CommandText = "INSERT OR IGNORE INTO NoteTags (NoteId, TagId) VALUES ($n, $t);";
        linkCmd.Parameters.AddWithValue("$n", noteId);
        linkCmd.Parameters.AddWithValue("$t", tagId);
        await linkCmd.ExecuteNonQueryAsync();

        return await GetByNoteIdInternalAsync(conn, noteId);
    }

    public async Task BulkAddTagToNotesAsync(IReadOnlyList<long> noteIds, string rawTagName)
    {
        var clean = NormalizeTagName(rawTagName);
        if (noteIds.Count == 0 || string.IsNullOrWhiteSpace(clean))
        {
            return;
        }

        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        long tagId = await EnsureTagAsync(conn, clean, tx);

        await using var linkCmd = conn.CreateCommand();
        linkCmd.Transaction = tx;
        linkCmd.CommandText = "INSERT OR IGNORE INTO NoteTags (NoteId, TagId) VALUES ($n, $t);";
        var noteParam = linkCmd.Parameters.Add("$n", SqliteType.Integer);
        linkCmd.Parameters.AddWithValue("$t", tagId);

        foreach (var noteId in noteIds)
        {
            noteParam.Value = noteId;
            await linkCmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task<List<Tag>> RemoveTagFromNoteAsync(long noteId, long tagId)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM NoteTags WHERE NoteId = $n AND TagId = $t;";
        cmd.Parameters.AddWithValue("$n", noteId);
        cmd.Parameters.AddWithValue("$t", tagId);
        await cmd.ExecuteNonQueryAsync();

        return await GetByNoteIdInternalAsync(conn, noteId);
    }

    public async Task<IReadOnlyList<string>> SetNoteTagsAsync(long noteId, IEnumerable<string> tagNames, bool enforceLimit = true)
    {
        var skipped = new List<string>();
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM NoteTags WHERE NoteId = $n;";
            del.Parameters.AddWithValue("$n", noteId);
            await del.ExecuteNonQueryAsync();
        }

        foreach (var raw in tagNames.Select(NormalizeTagName).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            long tagId;
            try
            {
                tagId = await EnsureTagAsync(conn, raw, tx, enforceLimit);
            }
            catch (LimitReachedException)
            {
                skipped.Add(raw);
                continue;
            }

            await using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT OR IGNORE INTO NoteTags (NoteId, TagId) VALUES ($n, $t);";
            ins.Parameters.AddWithValue("$n", noteId);
            ins.Parameters.AddWithValue("$t", tagId);
            await ins.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return skipped;
    }

    public async Task<Tag> CreateAsync(string rawName, string colorHex)
    {
        var clean = NormalizeTagName(rawName);
        if (string.IsNullOrWhiteSpace(clean))
        {
            throw new ArgumentException(L.T("Etiket adı boş olamaz."), nameof(rawName));
        }

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        var now = DateTime.Now;
        cmd.CommandText = """
            INSERT INTO Tags (Name, ColorHex, CreatedAt)
            SELECT $name, $color, $created
            WHERE $max < 0 OR (SELECT COUNT(*) FROM Tags) < $max;
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        cmd.Parameters.AddWithValue("$name", clean);
        cmd.Parameters.AddWithValue("$color", colorHex);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$max", CollectionLimits.MaxTags);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        if (id == 0) throw LimitReachedException.ForTags();
        return new Tag
        {
            Id = id,
            Name = clean,
            ColorHex = colorHex,
            UsageCount = 0,
            CreatedAt = now
        };
    }

    public async Task UpdateAsync(long id, string rawName, string colorHex)
    {
        var clean = NormalizeTagName(rawName);
        if (string.IsNullOrWhiteSpace(clean))
        {
            throw new ArgumentException(L.T("Etiket adı boş olamaz."), nameof(rawName));
        }

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Tags SET Name = $name, ColorHex = $color WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", clean);
        cmd.Parameters.AddWithValue("$color", colorHex);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Tags WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> EnsureTagAsync(SqliteConnection conn, string cleanName, SqliteTransaction? tx = null, bool enforceLimit = true)
    {
        await using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT Id FROM Tags WHERE Name = $name COLLATE NOCASE;";
            find.Parameters.AddWithValue("$name", cleanName);
            var existing = await find.ExecuteScalarAsync();
            if (existing is not null && existing != DBNull.Value)
            {
                return Convert.ToInt64(existing);
            }
        }

        var color = PickColorForTag(cleanName);
        await using var create = conn.CreateCommand();
        create.Transaction = tx;
        create.CommandText = """
            INSERT INTO Tags (Name, ColorHex, CreatedAt)
            SELECT $name, $color, $created
            WHERE $max < 0 OR (SELECT COUNT(*) FROM Tags) < $max;
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        create.Parameters.AddWithValue("$name", cleanName);
        create.Parameters.AddWithValue("$color", color);
        create.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(DateTime.UtcNow));
        create.Parameters.AddWithValue("$max", enforceLimit ? CollectionLimits.MaxTags : -1);
        var id = Convert.ToInt64(await create.ExecuteScalarAsync());
        return id != 0 ? id : throw LimitReachedException.ForTags();
    }
}
