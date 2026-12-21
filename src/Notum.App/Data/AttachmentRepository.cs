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
            SELECT Id, NoteId, FileName, StoredPath, FileSizeBytes, CreatedAt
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
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(5))
            });
        }
        return list;
    }

    public async Task<List<Attachment>> GetAllForExportAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT a.Id, a.NoteId, a.FileName, a.StoredPath, a.FileSizeBytes, a.CreatedAt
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
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(5))
            });
        }
        return list;
    }

    public async Task<Attachment> AddAsync(long noteId, string fileName, string storedPath, long fileSizeBytes)
    {
        var now = DateTime.Now;
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Attachments (NoteId, FileName, StoredPath, FileSizeBytes, CreatedAt)
            VALUES ($noteId, $name, $path, $size, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        cmd.Parameters.AddWithValue("$name", fileName);
        cmd.Parameters.AddWithValue("$path", storedPath);
        cmd.Parameters.AddWithValue("$size", fileSizeBytes);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        return new Attachment
        {
            Id = id,
            NoteId = noteId,
            FileName = fileName,
            StoredPath = storedPath,
            FileSizeBytes = fileSizeBytes,
            CreatedAt = now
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
