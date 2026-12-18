using System.IO;
using Microsoft.Data.Sqlite;

namespace Notum.App.Data;

public class SqliteConnectionFactory
{
    public string DatabasePath { get; }
    public string AttachmentsRoot { get; }

    public SqliteConnectionFactory(string? databasePath = null)
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Notum");

        DatabasePath = string.IsNullOrWhiteSpace(databasePath)
            ? Path.Combine(baseDir, "notum.db")
            : databasePath;

        var dbDir = Path.GetDirectoryName(DatabasePath) ?? baseDir;
        Directory.CreateDirectory(dbDir);

        AttachmentsRoot = Path.Combine(dbDir, "attachments");
        Directory.CreateDirectory(AttachmentsRoot);
    }

    public void ConfigureWalMode()
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
    }

    public string ResolveAttachmentPath(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return string.Empty;
        }
        return Path.IsPathRooted(storedPath)
            ? storedPath
            : Path.GetFullPath(Path.Combine(AttachmentsRoot, storedPath));
    }

    public string ToRelativeAttachmentPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return string.Empty;
        }
        var relative = Path.GetRelativePath(AttachmentsRoot, fullPath);
        return relative.StartsWith("..", StringComparison.Ordinal) ? fullPath : relative;
    }

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();

        return connection;
    }
}
