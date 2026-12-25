using System.IO;
using Microsoft.Data.Sqlite;

namespace Notum.App.Data;

/// <summary>Bir ekin diskteki dosyasının yenisiyle değiştirilmesi.</summary>
public sealed record AttachmentFileChange(long AttachmentId, string OldPath, string NewPath, bool IsEncrypted);

/// <summary>
/// Ek dosyaları şifrelenirken ya da çözülürken iş yarıda kesilirse hangi dosyanın artık olduğunu bilir.
/// Yeni dosya yazılmadan önce listeye girer; kayıt değişince listeden çıkar ve yerine eskisi girer.
/// Bir ekin kullandığı dosya ile listede olmayan dosya hiçbir zaman silinmez.
/// Yöntemler <see cref="SqliteConnectionFactory.AttachmentGate"/> alınmışken çağrılır.
/// </summary>
internal static class AttachmentFileJournal
{
    public static async Task AddAsync(SqliteConnectionFactory factory, string storedPath)
    {
        await using var conn = factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO AttachmentLeftovers (StoredPath) VALUES ($path);";
        cmd.Parameters.AddWithValue("$path", storedPath);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task ApplyAsync(SqliteConnection conn, SqliteTransaction tx, IReadOnlyList<AttachmentFileChange> changes)
    {
        foreach (var change in changes)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE Attachments SET StoredPath = $new, IsEncrypted = $encrypted WHERE Id = $id AND StoredPath = $old;";
            cmd.Parameters.AddWithValue("$id", change.AttachmentId);
            cmd.Parameters.AddWithValue("$old", change.OldPath);
            cmd.Parameters.AddWithValue("$new", change.NewPath);
            cmd.Parameters.AddWithValue("$encrypted", change.IsEncrypted ? 1 : 0);
            if (await cmd.ExecuteNonQueryAsync() != 1) throw new InvalidOperationException(L.T("Notun ekleri bu sırada değişti; lütfen yeniden deneyin."));
            if (change.OldPath == change.NewPath) continue;
            cmd.CommandText = """
                DELETE FROM AttachmentLeftovers WHERE StoredPath = $new;
                INSERT OR IGNORE INTO AttachmentLeftovers (StoredPath) VALUES ($old);
                """;
            await cmd.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Artık dosyaları siler ve silinemeyenleri (ör. başka programda açık) döndürür.</summary>
    public static async Task<IReadOnlyList<string>> CleanAsync(SqliteConnectionFactory factory)
    {
        await using var conn = factory.CreateConnection();
        var entries = new List<(string Path, bool InUse)>();
        await using (var read = conn.CreateCommand())
        {
            read.CommandText = "SELECT StoredPath, EXISTS (SELECT 1 FROM Attachments a WHERE a.StoredPath = l.StoredPath) FROM AttachmentLeftovers l;";
            await using var reader = await read.ExecuteReaderAsync();
            while (await reader.ReadAsync()) entries.Add((reader.GetString(0), reader.GetInt32(1) == 1));
        }

        var remaining = new List<string>();
        foreach (var (path, inUse) in entries)
        {
            if (!inUse && factory.TryResolveSafeAttachmentPath(path, out var fullPath) && File.Exists(fullPath))
            {
                try
                {
                    File.SetAttributes(fullPath, FileAttributes.Normal);
                    File.Delete(fullPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    remaining.Add(path);
                    continue;
                }
            }
            await using var forget = conn.CreateCommand();
            forget.CommandText = "DELETE FROM AttachmentLeftovers WHERE StoredPath = $path;";
            forget.Parameters.AddWithValue("$path", path);
            await forget.ExecuteNonQueryAsync();
        }
        return remaining;
    }
}
