using Microsoft.Data.Sqlite;
using Notum.App.Models;

namespace Notum.App.Data;

public class AttachmentRepository : IAttachmentRepository
{
    private readonly SqliteConnectionFactory _factory;

    public AttachmentRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<List<Attachment>> GetByNoteIdAsync(long noteId)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, NoteId, FileName, StoredPath, FileSizeBytes, CreatedAt, IsEncrypted
            FROM Attachments
            WHERE NoteId = $noteId
            ORDER BY CreatedAt DESC;
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);

        var list = new List<Attachment>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Attachment
            {
                Id = reader.GetInt64(0),
                NoteId = reader.GetInt64(1),
                FileName = reader.GetString(2),
                StoredPath = reader.GetString(3),
                FileSizeBytes = reader.GetInt64(4),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(5)),
                IsEncrypted = reader.GetInt32(6) == 1
            });
        }
        return list;
    }

    public async Task<List<Attachment>> GetAllForExportAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT a.Id, a.NoteId, a.FileName, a.StoredPath, a.FileSizeBytes, a.CreatedAt, a.IsEncrypted
            FROM Attachments a
            INNER JOIN Notes n ON n.Id = a.NoteId AND n.IsDeleted = 0
            ORDER BY a.CreatedAt ASC;
            """;

        var list = new List<Attachment>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Attachment
            {
                Id = reader.GetInt64(0),
                NoteId = reader.GetInt64(1),
                FileName = reader.GetString(2),
                StoredPath = reader.GetString(3),
                FileSizeBytes = reader.GetInt64(4),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(5)),
                IsEncrypted = reader.GetInt32(6) == 1
            });
        }
        return list;
    }

    public async Task<Attachment> AddAsync(long noteId, string fileName, string storedPath, long fileSizeBytes, bool enforceLimit = false, bool isEncrypted = false)
    {
        var now = DateTime.Now;
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Attachments (NoteId, FileName, StoredPath, FileSizeBytes, CreatedAt, IsEncrypted)
            SELECT $noteId, $name, $path, $size, $created, $encrypted
            WHERE $enforce = 0 OR (
                SELECT COUNT(*) < $maxCount AND COALESCE(SUM(FileSizeBytes), 0) + $size <= $maxBytes
                FROM Attachments WHERE NoteId = $noteId);
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        cmd.Parameters.AddWithValue("$name", fileName);
        cmd.Parameters.AddWithValue("$path", storedPath);
        cmd.Parameters.AddWithValue("$size", fileSizeBytes);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$encrypted", isEncrypted ? 1 : 0);
        cmd.Parameters.AddWithValue("$enforce", enforceLimit ? 1 : 0);
        cmd.Parameters.AddWithValue("$maxCount", CollectionLimits.MaxAttachmentsPerNote);
        cmd.Parameters.AddWithValue("$maxBytes", CollectionLimits.MaxAttachmentBytesPerNote);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        if (id == 0) throw LimitReachedException.ForAttachments();
        return new Attachment
        {
            Id = id,
            NoteId = noteId,
            FileName = fileName,
            StoredPath = storedPath,
            FileSizeBytes = fileSizeBytes,
            CreatedAt = now,
            IsEncrypted = isEncrypted
        };
    }

    public async Task DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Attachments WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }
}
