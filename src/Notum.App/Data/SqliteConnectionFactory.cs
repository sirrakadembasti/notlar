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

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
        pragma.ExecuteNonQuery();

        return connection;
    }
}
