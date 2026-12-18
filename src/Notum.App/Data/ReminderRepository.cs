using Microsoft.Data.Sqlite;
using Notum.App.Models;

namespace Notum.App.Data;

public class ReminderRepository : IReminderRepository
{
    private readonly SqliteConnectionFactory _factory;

    public ReminderRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<List<Reminder>> GetUpcomingAsync(int limit = 10)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.Id, r.NoteId, n.Title, r.Title, r.RemindAt, r.IsCompleted, r.NotifiedAt, r.CreatedAt
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.IsCompleted = 0
            ORDER BY r.RemindAt ASC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetAllForExportAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.Id, r.NoteId, n.Title, r.Title, r.RemindAt, r.IsCompleted, r.NotifiedAt, r.CreatedAt
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0
            ORDER BY r.RemindAt ASC;
            """;
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetByNoteIdAsync(long noteId)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.Id, r.NoteId, n.Title, r.Title, r.RemindAt, r.IsCompleted, r.NotifiedAt, r.CreatedAt
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId
            WHERE r.NoteId = $noteId
            ORDER BY r.IsCompleted ASC, r.RemindAt ASC;
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetByDateAsync(DateTime date)
    {
        var (startUtc, endUtc) = SqliteTime.GetLocalDayUtcRange(date);
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.Id, r.NoteId, n.Title, r.Title, r.RemindAt, r.IsCompleted, r.NotifiedAt, r.CreatedAt
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.RemindAt >= $start AND r.RemindAt < $end
            ORDER BY r.IsCompleted ASC, r.RemindAt ASC;
            """;
        cmd.Parameters.AddWithValue("$start", startUtc);
        cmd.Parameters.AddWithValue("$end", endUtc);
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetDueUnnotifiedAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.Id, r.NoteId, n.Title, r.Title, r.RemindAt, r.IsCompleted, r.NotifiedAt, r.CreatedAt
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.IsCompleted = 0 AND r.NotifiedAt IS NULL AND r.RemindAt <= $now
            ORDER BY r.RemindAt ASC;
            """;
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        return await ReadListAsync(cmd);
    }

    public async Task<int> GetDueActiveCountAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*)
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.IsCompleted = 0 AND r.RemindAt <= $now;
            """;
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<Reminder> CreateAsync(long noteId, string title, DateTime remindAt)
    {
        var now = DateTime.Now;
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Reminders (NoteId, Title, RemindAt, IsCompleted, CreatedAt)
            VALUES ($noteId, $title, $remindAt, 0, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        cmd.Parameters.AddWithValue("$title", title.Trim());
        cmd.Parameters.AddWithValue("$remindAt", SqliteTime.ToUtcIso(remindAt));
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        return new Reminder
        {
            Id = id,
            NoteId = noteId,
            Title = title.Trim(),
            RemindAt = remindAt,
            IsCompleted = false,
            CreatedAt = now
        };
    }

    public async Task<Reminder> ImportReminderAsync(long noteId, Reminder source)
    {
        var createdAt = source.CreatedAt == default ? DateTime.Now : source.CreatedAt;
        var cleanTitle = string.IsNullOrWhiteSpace(source.Title) ? "Hatırlatıcı" : source.Title.Trim();

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Reminders (NoteId, Title, RemindAt, IsCompleted, NotifiedAt, CreatedAt)
            VALUES ($noteId, $title, $remindAt, $completed, $notifiedAt, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        cmd.Parameters.AddWithValue("$title", cleanTitle);
        cmd.Parameters.AddWithValue("$remindAt", SqliteTime.ToUtcIso(source.RemindAt));
        cmd.Parameters.AddWithValue("$completed", source.IsCompleted ? 1 : 0);
        cmd.Parameters.AddWithValue("$notifiedAt", source.NotifiedAt.HasValue ? SqliteTime.ToUtcIso(source.NotifiedAt.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(createdAt));

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        return new Reminder
        {
            Id = id,
            NoteId = noteId,
            Title = cleanTitle,
            RemindAt = source.RemindAt,
            IsCompleted = source.IsCompleted,
            NotifiedAt = source.NotifiedAt,
            CreatedAt = createdAt
        };
    }

    public async Task ToggleCompleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Reminders
            SET IsCompleted = CASE WHEN IsCompleted = 0 THEN 1 ELSE 0 END
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task MarkNotifiedAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Reminders SET NotifiedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Reminders WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<Reminder>> ReadListAsync(SqliteCommand cmd)
    {
        var list = new List<Reminder>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Reminder
            {
                Id = reader.GetInt64(0),
                NoteId = reader.GetInt64(1),
                NoteTitle = reader.GetString(2),
                Title = reader.GetString(3),
                RemindAt = SqliteTime.ParseToLocal(reader.GetString(4)),
                IsCompleted = reader.GetInt32(5) == 1,
                NotifiedAt = reader.IsDBNull(6) ? null : SqliteTime.ParseToLocal(reader.GetString(6)),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(7))
            });
        }
        return list;
    }
}
