using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Services;

namespace Notum.App.Data;

public class DatabaseInitializer
{
    public const int CurrentSchemaVersion = 7;
    private const int MaxRetainedPreMigrationBackups = 2;
    internal const string LockedResiduePurgedKey = "Migration_LockedResiduePurgedV1";

    private readonly SqliteConnectionFactory _factory;

    public DatabaseInitializer(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public void Initialize(bool seedIfEmpty = true)
    {
        _factory.ConfigureWalMode();
        using var conn = _factory.CreateConnection();
        CreateSchema(conn);

        int version = GetUserVersion(conn);
        if (version > 0 && version < CurrentSchemaVersion)
        {
            TryCreatePreMigrationBackup(conn, version);
        }

        if (version < 1)
        {
            SeedThemesIfEmpty(conn);
            if (seedIfEmpty)
            {
                SeedIfEmpty(conn);
            }
            MigrateSettings(conn);
            SetUserVersion(conn, 1);
            version = 1;
        }
        else
        {
            SeedThemesIfEmpty(conn);
            if (seedIfEmpty)
            {
                SeedIfEmpty(conn);
            }
        }

        if (version < 2)
        {
            MigrateToV2UtcAndRelativeAttachments(conn);
            SetUserVersion(conn, 2);
            version = 2;
        }

        if (version < 3)
        {
            using var tx = conn.BeginTransaction();
            MigrateToV3Faz5Features(conn, tx);
            SetUserVersion(conn, 3, tx);
            tx.Commit();
            version = 3;
        }

        if (version < 4)
        {
            using var tx = conn.BeginTransaction();
            MigrateToV4DefaultsAndSecurity(conn, tx);
            SetUserVersion(conn, 4, tx);
            tx.Commit();
            version = 4;
        }

        if (version < 5)
        {
            using var tx = conn.BeginTransaction();
            MigrateToV5LockHints(conn, tx);
            SetUserVersion(conn, 5, tx);
            tx.Commit();
            version = 5;
        }

        if (version < 6)
        {
            using var tx = conn.BeginTransaction();
            MigrateToV6NoteLinksAndFtsTriggers(conn, tx);
            SetUserVersion(conn, 6, tx);
            tx.Commit();
            version = 6;
        }

        if (version < CurrentSchemaVersion)
        {
            using var tx = conn.BeginTransaction();
            MigrateToV7SyncFoundation(conn, tx);
            SetUserVersion(conn, CurrentSchemaVersion, tx);
            tx.Commit();
        }

        SeedTemplatesIfEmpty(conn);
    }

    /// <summary>
    /// Açılışta hızlı veritabanı bütünlük denetimi (<c>PRAGMA quick_check</c>) çalıştırır.
    /// </summary>
    public (bool IsHealthy, string Details) RunQuickCheck()
    {
        try
        {
            using var conn = _factory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";

            var messages = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!reader.IsDBNull(0))
                {
                    messages.Add(reader.GetString(0));
                }
            }

            bool isHealthy = messages.Count == 1 && string.Equals(messages[0], "ok", StringComparison.OrdinalIgnoreCase);
            var details = messages.Count > 0 ? string.Join("; ", messages) : "Bilinmeyen sonuç";
            return (isHealthy, details);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("DatabaseInitializer.RunQuickCheck", ex);
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Önceki sürümlerde kilitlenmiş notların diskte kalan düz metin kopyalarını bir kez temizler.
    /// Başarısız olursa sonraki açılışta yeniden denenir.
    /// </summary>
    public void PurgeLockedNoteResidueOnce()
    {
        try
        {
            using var conn = _factory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM AppSettings WHERE Key = '{LockedResiduePurgedKey}';";
            if (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0) return;

            cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM Notes WHERE IsLocked = 1);";
            bool hasLockedNotes = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
            if (hasLockedNotes && !_factory.PurgeDeletedContent()) return;

            cmd.CommandText = $"INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('{LockedResiduePurgedKey}', '1');";
            cmd.ExecuteNonQuery();
        }
        catch (SqliteException ex)
        {
            AppLogger.LogError("DatabaseInitializer.PurgeLockedNoteResidueOnce", ex);
        }
    }

    private void TryCreatePreMigrationBackup(SqliteConnection sourceConn, int fromVersion)
    {
        try
        {
            var dbPath = _factory.DatabasePath;
            var dir = Path.GetDirectoryName(dbPath);
            if (string.IsNullOrWhiteSpace(dir)) return;

            var baseName = Path.GetFileNameWithoutExtension(dbPath);
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            var backupPath = Path.Combine(dir, $"{baseName}.pre-v{fromVersion}-{stamp}.db");

            using (var destConn = new SqliteConnection($"Data Source={backupPath};Pooling=False;"))
            {
                destConn.Open();
                sourceConn.BackupDatabase(destConn);
            }

            PruneOldPreMigrationBackups(dir, baseName);
        }
        catch (Exception ex)
        {
            AppLogger.LogError($"DatabaseInitializer.TryCreatePreMigrationBackup(v{fromVersion})", ex);
        }
    }

    private static void PruneOldPreMigrationBackups(string dir, string baseName)
    {
        try
        {
            var oldFiles = Directory.GetFiles(dir, $"{baseName}.pre-v*.db")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .Skip(MaxRetainedPreMigrationBackups)
                .ToList();
            foreach (var file in oldFiles)
            {
                try { File.Delete(file); } catch { }
            }
        }
        catch
        {
            // Ignore pruning errors
        }
    }

    private static int GetUserVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void SetUserVersion(SqliteConnection conn, int version, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA user_version = {version};";
        cmd.ExecuteNonQuery();
    }

    private void MigrateToV2UtcAndRelativeAttachments(SqliteConnection conn)
    {
        using var tx = conn.BeginTransaction();

        NormalizeDateColumns(conn, tx, "Notebooks", ["CreatedAt", "UpdatedAt"]);
        NormalizeDateColumns(conn, tx, "Notes", ["DeletedAt", "LastOpenedAt", "CreatedAt", "UpdatedAt"]);
        NormalizeDateColumns(conn, tx, "Tags", ["CreatedAt"]);
        NormalizeDateColumns(conn, tx, "Reminders", ["RemindAt", "NotifiedAt", "CreatedAt"]);
        NormalizeDateColumns(conn, tx, "Attachments", ["CreatedAt"]);
        NormalizeDateColumns(conn, tx, "AppThemes", ["CreatedAt", "UpdatedAt"]);

        var attUpdates = new List<(long Id, string RelPath)>();
        using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = "SELECT Id, StoredPath FROM Attachments;";
            using var reader = selectCmd.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                var stored = reader.GetString(1);
                if (Path.IsPathRooted(stored))
                {
                    var rel = _factory.ToRelativeAttachmentPath(stored);
                    if (!string.Equals(rel, stored, StringComparison.Ordinal))
                    {
                        attUpdates.Add((id, rel));
                    }
                }
            }
        }

        foreach (var (id, relPath) in attUpdates)
        {
            using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE Attachments SET StoredPath = $p WHERE Id = $id;";
            upd.Parameters.AddWithValue("$p", relPath);
            upd.Parameters.AddWithValue("$id", id);
            upd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static void MigrateToV3Faz5Features(SqliteConnection conn, SqliteTransaction tx)
    {
        EnsureColumnExists(conn, "Notes", "IsLocked", "INTEGER NOT NULL DEFAULT 0", tx);
        EnsureColumnExists(conn, "Notes", "LockSalt", "TEXT NULL", tx);
        EnsureColumnExists(conn, "Notes", "LockHash", "TEXT NULL", tx);
        EnsureColumnExists(conn, "Reminders", "Recurrence", "TEXT NOT NULL DEFAULT 'None'", tx);

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS NoteTemplates (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT NOT NULL UNIQUE,
                Category    TEXT NOT NULL DEFAULT 'Genel',
                Content     TEXT NOT NULL DEFAULT '',
                IsBuiltIn   INTEGER NOT NULL DEFAULT 0,
                CreatedAt   TEXT NOT NULL
            );

            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('MinimizeToTray', 'true');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('AutoBackupEnabled', 'false');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('AutoBackupIntervalHours', '24');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('AutoBackupFolder', '');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('LastAutoBackupUtc', '');
            """;
        cmd.ExecuteNonQuery();
    }

    private static void MigrateToV4DefaultsAndSecurity(SqliteConnection conn, SqliteTransaction tx)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('MinimizeToTray', 'true');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DashboardLockEnabled', 'false');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DashboardLockSalt', '');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DashboardLockHash', '');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DashboardLockOnStartup', 'true');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DashboardLockOnTrayRestore', 'true');
            """;
        cmd.ExecuteNonQuery();
    }

    private static void MigrateToV5LockHints(SqliteConnection conn, SqliteTransaction tx)
    {
        EnsureColumnExists(conn, "Notes", "LockHint", "TEXT NULL", tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DashboardLockHint', '');";
        cmd.ExecuteNonQuery();
    }

    internal static void MigrateToV6NoteLinksAndFtsTriggers(SqliteConnection conn, SqliteTransaction tx)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DROP TRIGGER IF EXISTS Notes_AI;
                DROP TRIGGER IF EXISTS Notes_AD;
                DROP TRIGGER IF EXISTS Notes_AU;
                DROP TABLE IF EXISTS NotesFts;

                CREATE TABLE IF NOT EXISTS NoteLinks (
                    SourceNoteId INTEGER NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
                    TargetTitle  TEXT NOT NULL,
                    PRIMARY KEY (SourceNoteId, TargetTitle)
                );
                CREATE INDEX IF NOT EXISTS IX_NoteLinks_TargetTitle ON NoteLinks(TargetTitle);

                CREATE VIRTUAL TABLE NotesFts USING fts5(
                    Title,
                    Content
                );

                CREATE TRIGGER Notes_AI AFTER INSERT ON Notes BEGIN
                    INSERT INTO NotesFts(rowid, Title, Content)
                    VALUES (new.Id, new.Title, CASE WHEN new.IsLocked = 0 THEN new.Content ELSE '' END);
                END;

                CREATE TRIGGER Notes_AD AFTER DELETE ON Notes BEGIN
                    DELETE FROM NotesFts WHERE rowid = old.Id;
                END;

                CREATE TRIGGER Notes_AU AFTER UPDATE OF Title, Content, IsLocked ON Notes BEGIN
                    DELETE FROM NotesFts WHERE rowid = old.Id;
                    INSERT INTO NotesFts(rowid, Title, Content)
                    VALUES (new.Id, new.Title, CASE WHEN new.IsLocked = 0 THEN new.Content ELSE '' END);
                END;

                INSERT INTO NotesFts(rowid, Title, Content)
                SELECT Id, Title, CASE WHEN IsLocked = 0 THEN Content ELSE '' END FROM Notes;

                DELETE FROM NoteLinks;
                """;
            cmd.ExecuteNonQuery();
        }

        // Populate NoteLinks for all existing unlocked notes
        var unlocked = new List<(long Id, string Content)>();
        using (var readCmd = conn.CreateCommand())
        {
            readCmd.Transaction = tx;
            readCmd.CommandText = "SELECT Id, Content FROM Notes WHERE IsLocked = 0;";
            using var reader = readCmd.ExecuteReader();
            while (reader.Read())
            {
                unlocked.Add((reader.GetInt64(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
            }
        }

        using var insCmd = conn.CreateCommand();
        insCmd.Transaction = tx;
        insCmd.CommandText = "INSERT OR IGNORE INTO NoteLinks (SourceNoteId, TargetTitle) VALUES ($src, $target);";
        var srcParam = insCmd.Parameters.Add("$src", SqliteType.Integer);
        var targetParam = insCmd.Parameters.Add("$target", SqliteType.Text);
        foreach (var (id, content) in unlocked)
        {
            var links = WikiLinkService.ExtractWikiLinks(content);
            if (links.Count == 0) continue;
            srcParam.Value = id;
            foreach (var target in links)
            {
                targetParam.Value = target;
                insCmd.ExecuteNonQuery();
            }
        }
    }

    internal static void MigrateToV7SyncFoundation(SqliteConnection conn, SqliteTransaction tx)
    {
        string[] syncTables = ["Notes", "Notebooks", "Tags", "Reminders"];
        foreach (var table in syncTables)
        {
            EnsureColumnExists(conn, table, "SyncId", "TEXT NOT NULL DEFAULT ''", tx);
            EnsureColumnExists(conn, table, "RowVersion", "INTEGER NOT NULL DEFAULT 1", tx);
            EnsureColumnExists(conn, table, "LastModifiedUtc", "TEXT NOT NULL DEFAULT ''", tx);

            var idsToBackfill = new List<long>();
            using (var selectCmd = conn.CreateCommand())
            {
                selectCmd.Transaction = tx;
                selectCmd.CommandText = $"SELECT Id FROM {table} WHERE SyncId = '' OR LastModifiedUtc = '';";
                using var reader = selectCmd.ExecuteReader();
                while (reader.Read())
                {
                    idsToBackfill.Add(reader.GetInt64(0));
                }
            }

            if (idsToBackfill.Count > 0)
            {
                var nowUtc = SqliteTime.ToUtcIso(DateTime.UtcNow);
                using var updCmd = conn.CreateCommand();
                updCmd.Transaction = tx;
                updCmd.CommandText = $"""
                    UPDATE {table}
                    SET SyncId = CASE WHEN SyncId = '' THEN $syncId ELSE SyncId END,
                        LastModifiedUtc = CASE WHEN LastModifiedUtc = '' THEN $modUtc ELSE LastModifiedUtc END
                    WHERE Id = $id;
                    """;
                var syncParam = updCmd.Parameters.Add("$syncId", SqliteType.Text);
                updCmd.Parameters.AddWithValue("$modUtc", nowUtc);
                var idParam = updCmd.Parameters.Add("$id", SqliteType.Integer);

                foreach (var id in idsToBackfill)
                {
                    syncParam.Value = Guid.CreateVersion7().ToString("D");
                    idParam.Value = id;
                    updCmd.ExecuteNonQuery();
                }
            }
        }

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE UNIQUE INDEX IF NOT EXISTS UX_Notes_SyncId ON Notes(SyncId) WHERE SyncId != '';

            CREATE TABLE IF NOT EXISTS SyncTombstones (
                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                EntityType   TEXT NOT NULL,
                EntitySyncId TEXT NOT NULL,
                DeletedAtUtc TEXT NOT NULL,
                IsSynced     INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_SyncTombstones_Pending ON SyncTombstones(IsSynced, DeletedAtUtc);

            CREATE TABLE IF NOT EXISTS SyncOutbox (
                Id             INTEGER PRIMARY KEY AUTOINCREMENT,
                EntityType     TEXT NOT NULL,
                EntitySyncId   TEXT NOT NULL,
                Operation      TEXT NOT NULL,
                PayloadJson    TEXT NOT NULL DEFAULT '{}',
                RowVersion     INTEGER NOT NULL DEFAULT 1,
                CreatedAtUtc   TEXT NOT NULL,
                AttemptCount   INTEGER NOT NULL DEFAULT 0,
                LastError      TEXT NULL,
                ProcessedAtUtc TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SyncOutbox_Pending ON SyncOutbox(ProcessedAtUtc, Id);
            """;
        cmd.ExecuteNonQuery();
    }

    private static void EnsureColumnExists(SqliteConnection conn, string tableName, string columnName, string columnDef, SqliteTransaction? tx = null)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var infoCmd = conn.CreateCommand())
        {
            infoCmd.Transaction = tx;
            infoCmd.CommandText = $"PRAGMA table_info({tableName});";
            using var reader = infoCmd.ExecuteReader();
            while (reader.Read())
            {
                existing.Add(reader.GetString(1));
            }
        }

        if (!existing.Contains(columnName))
        {
            using var alterCmd = conn.CreateCommand();
            alterCmd.Transaction = tx;
            alterCmd.CommandText = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnDef};";
            alterCmd.ExecuteNonQuery();
        }
    }

    private static void SeedTemplatesIfEmpty(SqliteConnection conn)
    {
        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM NoteTemplates;";
        if (Convert.ToInt64(countCmd.ExecuteScalar()) > 0)
        {
            return;
        }

        var now = SqliteTime.ToUtcIso(DateTime.UtcNow);
        (string Name, string Category, string Content)[] builtIn =
        [
            (
                "Toplantı Notu",
                "İş",
                """
                # Toplantı Başlığı

                - **Tarih:** {{DATE}}
                - **Katılımcılar:** 

                ## Gündem
                1. 

                ## Alınan Kararlar
                - 

                ## Aksiyon Maddeleri
                - [ ] 
                """
            ),
            (
                "Günlük Plan",
                "Kişisel",
                """
                # Günlük Plan — {{DATE}}

                ## Günün Öncelikleri
                - [ ] En önemli görev #1
                - [ ] En önemli görev #2

                ## Notlar & Düşünceler


                ## Akşam Değerlendirmesi
                - Bugün neler iyi gitti?
                """
            ),
            (
                "Proje Kontrol Listesi",
                "Mühendislik",
                """
                # Proje Kontrol Listesi

                ## Kapsam & Gereksinimler
                - [ ] Gereksinimler netleştirildi
                - [ ] Mimari tasarım gözden geçirildi

                ## Geliştirme & Test
                - [ ] Birim testleri eklendi
                - [ ] Entegrasyon testleri geçti

                ## Yayın Öncesi
                - [ ] Sürüm notları güncellendi
                """
            ),
            (
                "Kitap / Makale Özeti",
                "Öğrenme",
                """
                # Kitap / Makale Özeti

                - **Yazar / Kaynak:** 
                - **Tarih:** {{DATE}}

                ## Ana Fikir
                > "Buraya en çarpıcı alıntıyı ekleyin."

                ## Önemli Çıkarımlar
                - 

                ## İlgili Notlar
                - [[]]
                """
            )
        ];

        using var tx = conn.BeginTransaction();
        foreach (var t in builtIn)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT OR IGNORE INTO NoteTemplates (Name, Category, Content, IsBuiltIn, CreatedAt)
                VALUES ($name, $cat, $content, 1, $created);
                """;
            insert.Parameters.AddWithValue("$name", t.Name);
            insert.Parameters.AddWithValue("$cat", t.Category);
            insert.Parameters.AddWithValue("$content", t.Content);
            insert.Parameters.AddWithValue("$created", now);
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static void NormalizeDateColumns(SqliteConnection conn, SqliteTransaction tx, string tableName, string[] columns)
    {
        var selectCols = string.Join(", ", columns);
        var updates = new List<(long Id, Dictionary<string, string> Values)>();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT Id, {selectCols} FROM {tableName};";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                long id = reader.GetInt64(0);
                Dictionary<string, string>? rowUpdates = null;
                for (int i = 0; i < columns.Length; i++)
                {
                    if (reader.IsDBNull(i + 1)) continue;
                    var raw = reader.GetString(i + 1);
                    if (string.IsNullOrWhiteSpace(raw) || raw.EndsWith('Z')) continue;
                    try
                    {
                        var utc = SqliteTime.ToUtcIso(SqliteTime.ParseToLocal(raw));
                        rowUpdates ??= new Dictionary<string, string>();
                        rowUpdates[columns[i]] = utc;
                    }
                    catch
                    {
                        // Leave unparseable legacy value intact.
                    }
                }

                if (rowUpdates is not null)
                {
                    updates.Add((id, rowUpdates));
                }
            }
        }

        foreach (var (id, rowUpdates) in updates)
        {
            using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            var setClauses = new List<string>();
            int idx = 0;
            foreach (var kv in rowUpdates)
            {
                var pName = $"$p{idx++}";
                setClauses.Add($"{kv.Key} = {pName}");
                upd.Parameters.AddWithValue(pName, kv.Value);
            }
            upd.CommandText = $"UPDATE {tableName} SET {string.Join(", ", setClauses)} WHERE Id = $id;";
            upd.Parameters.AddWithValue("$id", id);
            upd.ExecuteNonQuery();
        }
    }

    private static void MigrateSettings(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM AppSettings
            WHERE Key IN ('UserName', 'UserSubtitle', 'DailyGoalMode', 'DailyWordGoal', 'DailyNoteGoal');

            INSERT INTO AppSettings (Key, Value) VALUES ('AutoSaveDelayMs', '10000')
            ON CONFLICT(Key) DO UPDATE SET Value = '10000'
            WHERE Value = '400';

            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('EditorFontFamily', 'Segoe UI Variable');
            UPDATE AppSettings SET Value = 'SplitEditor' WHERE Key = 'DefaultViewMode' AND Value = 'List';
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DefaultViewMode', 'SplitEditor');
            UPDATE AppSettings SET Value = 'SplitEditor'
            WHERE Key = 'DefaultViewMode'
              AND NOT EXISTS (SELECT 1 FROM AppSettings WHERE Key = 'Migration_DefaultViewSplitV1');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('Migration_DefaultViewSplitV1', '1');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('DefaultSortOption', 'LastModifiedDesc');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('ActiveThemeId', '1');
            INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('MaxAttachmentSizeMb', '3');
            """;
        cmd.ExecuteNonQuery();
    }

    private static void SeedThemesIfEmpty(SqliteConnection conn)
    {
        var now = SqliteTime.ToUtcIso(DateTime.UtcNow);
        (string Name, string LegacyName, string Bg1, string BgPanel, string BgSurface, string Acc1, string Acc2, string Txt1, string Txt2, int IsLight)[] themes =
        [
            ("Gece Modu", "Gece Aurora", "#0B101D", "#0E1525", "#131A2A", "#3662E8", "#7C3AED", "#F8FAFC", "#A8B7CC", 0),
            ("Gündüz Modu", "Açık Cam", "#F4F7FB", "#E9EFF7", "#FFFFFF", "#2563EB", "#4F46E5", "#0F172A", "#475569", 1),
            ("Sıcak Kağıt", "Sıcak Kağıt", "#FBF8F3", "#F1EAE0", "#FFFDF9", "#B85332", "#9A3412", "#2C2A29", "#5E554D", 1),
            ("Zümrüt Orman", "Zümrüt Orman", "#0B1914", "#0F231C", "#153027", "#10B981", "#0D9488", "#ECFDF5", "#A7D3C0", 0),
            ("Nord", "Nordik Mavi", "#242933", "#292F3B", "#2E3440", "#88C0D0", "#81A1C1", "#ECEFF4", "#BAC5D6", 0),
            ("Catppuccin Mocha", "Catppuccin Mocha", "#181825", "#1E1E2E", "#26263A", "#CBA6F7", "#B4BEFE", "#E2E8FA", "#B0B7D0", 0),
            ("Kızıl Gece", "Kızıl Gece", "#170D14", "#21121C", "#2C1825", "#E11D48", "#BE123C", "#FFF1F2", "#E2B4C2", 0),
            ("Saf Minimal", "Saf Minimal", "#F8FAFC", "#EFEFEF", "#FFFFFF", "#334155", "#1E293B", "#0F172A", "#475569", 1)
        ];

        using var checkMig = conn.CreateCommand();
        checkMig.CommandText = "SELECT COUNT(*) FROM AppSettings WHERE Key = 'Migration_ThemesV2';";
        bool alreadyMigrated = Convert.ToInt64(checkMig.ExecuteScalar()) > 0;

        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM AppThemes;";
        bool isEmpty = Convert.ToInt64(countCmd.ExecuteScalar()) == 0;

        if (!isEmpty && alreadyMigrated)
        {
            return;
        }

        using var tx = conn.BeginTransaction();
        foreach (var t in themes)
        {
            using var updateCmd = conn.CreateCommand();
            updateCmd.Transaction = tx;
            updateCmd.CommandText = """
                UPDATE AppThemes
                SET Name = $name,
                    BgPrimaryHex = $bg1,
                    BgPanelHex = $bp,
                    BgSurfaceHex = $bs,
                    AccentPrimaryHex = $a1,
                    AccentSecondaryHex = $a2,
                    TextPrimaryHex = $t1,
                    TextSecondaryHex = $t2,
                    IsLightTheme = $light,
                    UpdatedAt = $now
                WHERE IsBuiltIn = 1 AND (Name = $name OR Name = $legacy);
                """;
            updateCmd.Parameters.AddWithValue("$name", t.Name);
            updateCmd.Parameters.AddWithValue("$legacy", t.LegacyName);
            updateCmd.Parameters.AddWithValue("$bg1", t.Bg1);
            updateCmd.Parameters.AddWithValue("$bp", t.BgPanel);
            updateCmd.Parameters.AddWithValue("$bs", t.BgSurface);
            updateCmd.Parameters.AddWithValue("$a1", t.Acc1);
            updateCmd.Parameters.AddWithValue("$a2", t.Acc2);
            updateCmd.Parameters.AddWithValue("$t1", t.Txt1);
            updateCmd.Parameters.AddWithValue("$t2", t.Txt2);
            updateCmd.Parameters.AddWithValue("$light", t.IsLight);
            updateCmd.Parameters.AddWithValue("$now", now);
            int affected = updateCmd.ExecuteNonQuery();

            if (affected == 0)
            {
                using var insertCmd = conn.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT OR IGNORE INTO AppThemes (
                        Name, IsBuiltIn, BgPrimaryHex, BgPanelHex, BgSurfaceHex,
                        AccentPrimaryHex, AccentSecondaryHex, TextPrimaryHex, TextSecondaryHex,
                        IsLightTheme, CreatedAt, UpdatedAt
                    ) VALUES (
                        $name, 1, $bg1, $bp, $bs, $a1, $a2, $t1, $t2, $light, $now, $now
                    );
                    """;
                insertCmd.Parameters.AddWithValue("$name", t.Name);
                insertCmd.Parameters.AddWithValue("$bg1", t.Bg1);
                insertCmd.Parameters.AddWithValue("$bp", t.BgPanel);
                insertCmd.Parameters.AddWithValue("$bs", t.BgSurface);
                insertCmd.Parameters.AddWithValue("$a1", t.Acc1);
                insertCmd.Parameters.AddWithValue("$a2", t.Acc2);
                insertCmd.Parameters.AddWithValue("$t1", t.Txt1);
                insertCmd.Parameters.AddWithValue("$t2", t.Txt2);
                insertCmd.Parameters.AddWithValue("$light", t.IsLight);
                insertCmd.Parameters.AddWithValue("$now", now);
                insertCmd.ExecuteNonQuery();
            }
        }

        using var markCmd = conn.CreateCommand();
        markCmd.Transaction = tx;
        markCmd.CommandText = "INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ('Migration_ThemesV2', '1');";
        markCmd.ExecuteNonQuery();

        tx.Commit();
    }

    private static void CreateSchema(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Notebooks (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT NOT NULL UNIQUE,
                ColorHex    TEXT NOT NULL DEFAULT '#3B82F6',
                SortOrder   INTEGER NOT NULL DEFAULT 0,
                CreatedAt   TEXT NOT NULL,
                UpdatedAt   TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Notes (
                Id                  INTEGER PRIMARY KEY AUTOINCREMENT,
                NotebookId          INTEGER NULL REFERENCES Notebooks(Id) ON DELETE SET NULL,
                Title               TEXT NOT NULL,
                Content             TEXT NOT NULL DEFAULT '',
                Excerpt             TEXT NOT NULL DEFAULT '',
                NoteType            TEXT NOT NULL DEFAULT 'note',
                IsPinned            INTEGER NOT NULL DEFAULT 0,
                IsFavorite          INTEGER NOT NULL DEFAULT 0,
                IsArchived          INTEGER NOT NULL DEFAULT 0,
                IsDeleted           INTEGER NOT NULL DEFAULT 0,
                IsLocked            INTEGER NOT NULL DEFAULT 0,
                LockSalt            TEXT NULL,
                LockHash            TEXT NULL,
                LockHint            TEXT NULL,
                DeletedAt           TEXT NULL,
                WordCount           INTEGER NOT NULL DEFAULT 0,
                CharCount           INTEGER NOT NULL DEFAULT 0,
                ReadingMinutes      INTEGER NOT NULL DEFAULT 1,
                ChecklistTotal      INTEGER NOT NULL DEFAULT 0,
                ChecklistCompleted  INTEGER NOT NULL DEFAULT 0,
                LastOpenedAt        TEXT NULL,
                CreatedAt           TEXT NOT NULL,
                UpdatedAt           TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Tags (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT NOT NULL UNIQUE,
                ColorHex    TEXT NOT NULL DEFAULT '#60A5FA',
                CreatedAt   TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS NoteTags (
                NoteId      INTEGER NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
                TagId       INTEGER NOT NULL REFERENCES Tags(Id) ON DELETE CASCADE,
                PRIMARY KEY (NoteId, TagId)
            );

            CREATE TABLE IF NOT EXISTS Reminders (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                NoteId      INTEGER NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
                Title       TEXT NOT NULL,
                RemindAt    TEXT NOT NULL,
                IsCompleted INTEGER NOT NULL DEFAULT 0,
                Recurrence  TEXT NOT NULL DEFAULT 'None',
                NotifiedAt  TEXT NULL,
                CreatedAt   TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS NoteTemplates (
                Id          INTEGER PRIMARY KEY AUTOINCREMENT,
                Name        TEXT NOT NULL UNIQUE,
                Category    TEXT NOT NULL DEFAULT 'Genel',
                Content     TEXT NOT NULL DEFAULT '',
                IsBuiltIn   INTEGER NOT NULL DEFAULT 0,
                CreatedAt   TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Attachments (
                Id            INTEGER PRIMARY KEY AUTOINCREMENT,
                NoteId        INTEGER NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
                FileName      TEXT NOT NULL,
                StoredPath    TEXT NOT NULL,
                FileSizeBytes INTEGER NOT NULL DEFAULT 0,
                CreatedAt     TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS WritingActivity (
                ActivityDate  TEXT PRIMARY KEY,
                WordsWritten  INTEGER NOT NULL DEFAULT 0,
                NotesTouched  INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS AppSettings (
                Key   TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS AppThemes (
                Id                INTEGER PRIMARY KEY AUTOINCREMENT,
                Name              TEXT NOT NULL UNIQUE,
                IsBuiltIn         INTEGER NOT NULL DEFAULT 0,
                BgPrimaryHex      TEXT NOT NULL,
                BgPanelHex        TEXT NOT NULL,
                BgSurfaceHex      TEXT NOT NULL,
                AccentPrimaryHex  TEXT NOT NULL,
                AccentSecondaryHex TEXT NOT NULL,
                TextPrimaryHex    TEXT NOT NULL,
                TextSecondaryHex  TEXT NOT NULL,
                IsLightTheme      INTEGER NOT NULL DEFAULT 0,
                CreatedAt         TEXT NOT NULL,
                UpdatedAt         TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_Notes_UpdatedAt ON Notes(UpdatedAt DESC);
            CREATE INDEX IF NOT EXISTS IX_Notes_NotebookId ON Notes(NotebookId);
            CREATE INDEX IF NOT EXISTS IX_Notes_Flags ON Notes(IsDeleted, IsArchived, IsPinned, IsFavorite);
            CREATE INDEX IF NOT EXISTS IX_Reminders_RemindAt ON Reminders(IsCompleted, RemindAt);

            CREATE TABLE IF NOT EXISTS NoteLinks (
                SourceNoteId INTEGER NOT NULL REFERENCES Notes(Id) ON DELETE CASCADE,
                TargetTitle  TEXT NOT NULL,
                PRIMARY KEY (SourceNoteId, TargetTitle)
            );
            CREATE INDEX IF NOT EXISTS IX_NoteLinks_TargetTitle ON NoteLinks(TargetTitle);

            CREATE VIRTUAL TABLE IF NOT EXISTS NotesFts USING fts5(
                Title,
                Content
            );

            CREATE TRIGGER IF NOT EXISTS Notes_AI AFTER INSERT ON Notes BEGIN
                INSERT INTO NotesFts(rowid, Title, Content)
                VALUES (new.Id, new.Title, CASE WHEN new.IsLocked = 0 THEN new.Content ELSE '' END);
            END;

            CREATE TRIGGER IF NOT EXISTS Notes_AD AFTER DELETE ON Notes BEGIN
                DELETE FROM NotesFts WHERE rowid = old.Id;
            END;

            CREATE TRIGGER IF NOT EXISTS Notes_AU AFTER UPDATE OF Title, Content, IsLocked ON Notes BEGIN
                DELETE FROM NotesFts WHERE rowid = old.Id;
                INSERT INTO NotesFts(rowid, Title, Content)
                VALUES (new.Id, new.Title, CASE WHEN new.IsLocked = 0 THEN new.Content ELSE '' END);
            END;

            CREATE TABLE IF NOT EXISTS SyncTombstones (
                Id           INTEGER PRIMARY KEY AUTOINCREMENT,
                EntityType   TEXT NOT NULL,
                EntitySyncId TEXT NOT NULL,
                DeletedAtUtc TEXT NOT NULL,
                IsSynced     INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_SyncTombstones_Pending ON SyncTombstones(IsSynced, DeletedAtUtc);

            CREATE TABLE IF NOT EXISTS SyncOutbox (
                Id             INTEGER PRIMARY KEY AUTOINCREMENT,
                EntityType     TEXT NOT NULL,
                EntitySyncId   TEXT NOT NULL,
                Operation      TEXT NOT NULL,
                PayloadJson    TEXT NOT NULL DEFAULT '{}',
                RowVersion     INTEGER NOT NULL DEFAULT 1,
                CreatedAtUtc   TEXT NOT NULL,
                AttemptCount   INTEGER NOT NULL DEFAULT 0,
                LastError      TEXT NULL,
                ProcessedAtUtc TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SyncOutbox_Pending ON SyncOutbox(ProcessedAtUtc, Id);
            """;
        cmd.ExecuteNonQuery();
    }

    private void SeedIfEmpty(SqliteConnection conn)
    {
        using (var seededCmd = conn.CreateCommand())
        {
            seededCmd.CommandText = "SELECT Value FROM AppSettings WHERE Key = 'InitialSeedCompleted' LIMIT 1;";
            var flag = seededCmd.ExecuteScalar() as string;
            if (flag == "1")
            {
                return;
            }
        }

        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Notes;";
        var noteCount = Convert.ToInt64(checkCmd.ExecuteScalar());

        using var nbCheckCmd = conn.CreateCommand();
        nbCheckCmd.CommandText = "SELECT COUNT(*) FROM Notebooks;";
        var nbCount = Convert.ToInt64(nbCheckCmd.ExecuteScalar());

        if (noteCount > 0 || nbCount > 0)
        {
            using var markCmd = conn.CreateCommand();
            markCmd.CommandText = "INSERT OR REPLACE INTO AppSettings (Key, Value) VALUES ('InitialSeedCompleted', '1');";
            markCmd.ExecuteNonQuery();
            return;
        }

        using var tx = conn.BeginTransaction();
        var now = DateTime.Now;

        // 1. Seed Settings
        var settings = new Dictionary<string, string>
        {
            ["AutoSaveDelayMs"] = "10000",
            ["EditorFontSize"] = "14",
            ["EditorFontFamily"] = "Segoe UI Variable",
            ["DefaultViewMode"] = "SplitEditor",
            ["DefaultSortOption"] = "LastModifiedDesc",
            ["ActiveThemeId"] = "1",
            ["MaxAttachmentSizeMb"] = "3"
        };

        foreach (var kv in settings)
        {
            using var sCmd = conn.CreateCommand();
            sCmd.Transaction = tx;
            sCmd.CommandText = "INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ($k, $v);";
            sCmd.Parameters.AddWithValue("$k", kv.Key);
            sCmd.Parameters.AddWithValue("$v", kv.Value);
            sCmd.ExecuteNonQuery();
        }

        // 2. Seed Notebooks
        long nbIs = InsertNotebook(conn, tx, "İş", "#3B82F6", 1, now);
        long nbKisisel = InsertNotebook(conn, tx, "Kişisel", "#8B5CF6", 2, now);
        long nbOgrenme = InsertNotebook(conn, tx, "Öğrenme", "#10B981", 3, now);
        long nbFikirler = InsertNotebook(conn, tx, "Fikirler", "#F59E0B", 4, now);

        // 3. Seed Tags
        long tagToplanti = InsertTag(conn, tx, "toplantı", "#60A5FA", now);
        long tagKod = InsertTag(conn, tx, "kod", "#34D399", now);
        long tagFikir = InsertTag(conn, tx, "fikir", "#FBBF24", now);
        long tagTaslak = InsertTag(conn, tx, "taslak", "#A78BFA", now);
        long tagMimari = InsertTag(conn, tx, "mimari", "#38BDF8", now);
        long tagOkuma = InsertTag(conn, tx, "okuma", "#F472B6", now);

        // 4. Seed Notes
        long note1 = InsertNote(
            conn, tx, nbIs,
            title: "Q2 Ürün Sunumu Taslağı",
            content: """
                # Q2 Yol Haritası ve Müşteri Sunumu

                Yönetim kurulu ve ürün ekibiyle paylaşılacak **Q2 strateji sunumu** için ana başlıklar:

                - Kullanıcı onboarding süresini %35 kısaltma
                - Masaüstü senkronizasyon ve çevrimdışı SQLite önbellek mimarisi
                - Kurumsal müşteriler için tek tıkla PDF & Markdown dışa aktarım

                > "Karmaşıklığı azaltan her özellik, kullanıcı odak süresini artırır."

                Sunum öncesi demo akışını son bir kez test etmeyi unutma.
                """,
            isPinned: true, isFavorite: true,
            createdAt: now.AddDays(-2), updatedAt: now.AddMinutes(-35), lastOpenedAt: now.AddMinutes(-20));

        long note2 = InsertNote(
            conn, tx, nbIs,
            title: "API Entegrasyonu Kontrol Listesi",
            content: """
                # Ödeme & Bildirim API Entegrasyonu

                Canlı ortama geçiş öncesinde tamamlanması gereken teknik adımlar:

                - [x] OAuth 2.0 token yenileme akışını doğrula
                - [x] Webhook imza doğrulamasını HMAC-SHA256 ile ekle
                - [x] Hız sınırlama (rate-limit) yeniden deneme politikası yaz
                - [x] SQLite yerel kuyruk mekanizmasını test et
                - [ ] Üretim ortamı yük testlerini tamamla

                Tüm uç noktalar `v2` sözleşmesine göre güncellendi.
                """,
            isPinned: true, isFavorite: false,
            createdAt: now.AddDays(-1), updatedAt: now.AddMinutes(-12), lastOpenedAt: now.AddMinutes(-5));

        long note3 = InsertNote(
            conn, tx, nbOgrenme,
            title: "Clean Architecture Okuma Notları",
            content: """
                # Clean Architecture — Robert C. Martin

                ## Temel Bağımlılık Kuralı
                Kaynak kod bağımlılıkları yalnızca **iç katmanlara** doğru yönelmelidir. İç katmanlar dış çerçeveler, veritabanı motorları veya kullanıcı arayüzü hakkında hiçbir şey bilmemelidir.

                ### Öne Çıkan İlkeler
                1. **Tek Sorumluluk İlkesi (SRP):** Bir modül yalnızca tek bir aktörden sorumlu olmalıdır.
                2. **Bağımlılığın Tersine Çevrilmesi (DIP):** Yüksek seviyeli iş kuralları, düşük seviyeli altyapı detaylarına değil soyutlamalara bağlıdır.
                3. **Varlıklar ve Kullanım Senaryoları:** İş kuralları uygulamanın kalbidir; SQLite veya WPF gibi detaylar değiştirilebilir eklentilerdir.

                > "Mimari, sistemin amacını ilk bakışta haykırmalıdır; kullanılan veritabanını veya çatıyı değil."

                ## Uygulama Çıkarımları
                - Repository arayüzleri veri erişimini soyutlayarak birim testlerini hızlandırır.
                - Domain modelleri arayüz bağımlılıklarından arındırıldığında bakım maliyeti düşer.
                - Küçük ve odaklanmış servisler, ileride yeni dışa aktarım formatları eklemeyi kolaylaştırır.
                """,
            isPinned: false, isFavorite: true,
            createdAt: now.AddDays(-3), updatedAt: now.AddHours(-3), lastOpenedAt: now.AddHours(-2));

        long note4 = InsertNote(
            conn, tx, nbFikirler,
            title: "Hafta Sonu Mobil Uygulama Fikirleri",
            content: """
                # Yeni Mikro Ürün Konseptleri

                - **Sesli Günlük:** Yürüyüş sırasında kısa sesli notları yerel olarak yazıya döken minimalist uygulama.
                - **Odak Zamanlayıcı:** Pomodoro + ortam sesleri + günlük kelime hedefi birleşimi.
                - **Kitap Alıntı Kartları:** Fotoğraftan OCR ile alıntı yakalayıp etiketleyen arşiv aracı.
                """,
            isPinned: false, isFavorite: false,
            createdAt: now.AddDays(-4), updatedAt: now.AddDays(-1), lastOpenedAt: now.AddDays(-1));

        long note5 = InsertNote(
            conn, tx, nbOgrenme,
            title: "SQLite FTS5 & WPF Performans İpuçları",
            content: """
                # SQLite FTS5 Tam Metin Arama

                Büyük not arşivlerinde anlık arama (`Ctrl + K`) için FTS5 sanal tablosu ve `WAL` modu en yüksek performansı sağlar:

                ```sql
                PRAGMA journal_mode = WAL;
                SELECT rowid, bm25(NotesFts) AS score
                FROM NotesFts
                WHERE NotesFts MATCH 'mimari*'
                ORDER BY score;
                ```

                ## Otomatik Kayıt
                Yazım sırasında her tuş vuruşunda diske yazmak yerine `10 saniye` gecikmeli bir zamanlayıcı kullanmak akıcılığı korur.
                """,
            isPinned: false, isFavorite: true,
            createdAt: now.AddDays(-2), updatedAt: now.AddHours(-5), lastOpenedAt: now.AddHours(-4));

        long note6 = InsertNote(
            conn, tx, nbKisisel,
            title: "Haftalık Okuma & Rutin Planı",
            content: """
                # Kişisel Gelişim ve Akşam Rutini

                - [x] Her gün en az 30 dakika teknik kitap okuma
                - [x] Akşam saatlerinde günlük özet ve fikir notu alma
                - [ ] Haftalık not arşivini gözden geçirip etiketleme
                """,
            isPinned: false, isFavorite: false,
            createdAt: now.AddHours(-6), updatedAt: now.AddHours(-1), lastOpenedAt: now.AddHours(-1));

        // 5. Link NoteTags
        LinkTag(conn, tx, note1, tagToplanti);
        LinkTag(conn, tx, note1, tagTaslak);
        LinkTag(conn, tx, note2, tagKod);
        LinkTag(conn, tx, note2, tagMimari);
        LinkTag(conn, tx, note3, tagOkuma);
        LinkTag(conn, tx, note3, tagMimari);
        LinkTag(conn, tx, note4, tagFikir);
        LinkTag(conn, tx, note4, tagTaslak);
        LinkTag(conn, tx, note5, tagKod);
        LinkTag(conn, tx, note5, tagMimari);
        LinkTag(conn, tx, note6, tagOkuma);

        // 6. Seed 2 realistic attachments on Note 2 (matching "2 dosya" in reference)
        InsertAttachment(conn, tx, note2, "api-sozlesmesi-v2.json", now);
        InsertAttachment(conn, tx, note2, "entegrasyon-semasi.md", now);

        // 7. Seed Upcoming Reminders
        InsertReminder(conn, tx, note1, "Sunum Provası", now.AddHours(1), now);
        InsertReminder(conn, tx, note2, "API Entegrasyonu Kontrol", now.AddHours(3), now);
        InsertReminder(conn, tx, note6, "Akşam Okuma & Özet", now.Date.AddHours(20), now);

        // 8. Seed Weekly Writing Activity (last 5 days active + today)
        var today = DateTime.Today;
        var mondayOffset = ((int)today.DayOfWeek + 6) % 7;
        var monday = today.AddDays(-mondayOffset);
        for (int i = 0; i <= mondayOffset; i++)
        {
            var day = monday.AddDays(i);
            var isToday = day == today;
            var words = isToday ? 750 : (320 + i * 110);
            var notesTouched = isToday ? 3 : 2;
            InsertActivity(conn, tx, day, words, notesTouched);
        }

        using (var markCmd = conn.CreateCommand())
        {
            markCmd.Transaction = tx;
            markCmd.CommandText = "INSERT OR REPLACE INTO AppSettings (Key, Value) VALUES ('InitialSeedCompleted', '1');";
            markCmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static long InsertNotebook(SqliteConnection conn, SqliteTransaction tx, string name, string colorHex, int sortOrder, DateTime now)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Notebooks (Name, ColorHex, SortOrder, CreatedAt, UpdatedAt)
            VALUES ($name, $color, $sort, $created, $updated);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$color", colorHex);
        cmd.Parameters.AddWithValue("$sort", sortOrder);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(now));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static long InsertTag(SqliteConnection conn, SqliteTransaction tx, string name, string colorHex, DateTime now)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Tags (Name, ColorHex, CreatedAt)
            VALUES ($name, $color, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$color", colorHex);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static long InsertNote(
        SqliteConnection conn,
        SqliteTransaction tx,
        long notebookId,
        string title,
        string content,
        bool isPinned,
        bool isFavorite,
        DateTime createdAt,
        DateTime updatedAt,
        DateTime lastOpenedAt)
    {
        var metrics = MarkdownMetricsService.Analyze(content);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Notes (
                NotebookId, Title, Content, Excerpt, NoteType,
                IsPinned, IsFavorite, IsArchived, IsDeleted,
                WordCount, CharCount, ReadingMinutes,
                ChecklistTotal, ChecklistCompleted,
                LastOpenedAt, CreatedAt, UpdatedAt
            ) VALUES (
                $nbId, $title, $content, $excerpt, $type,
                $pinned, $fav, 0, 0,
                $words, $chars, $readMin,
                $chkTotal, $chkDone,
                $opened, $created, $updated
            );
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$nbId", notebookId);
        cmd.Parameters.AddWithValue("$title", title);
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
        cmd.Parameters.AddWithValue("$opened", SqliteTime.ToUtcIso(lastOpenedAt));
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(createdAt));
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(updatedAt));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static void LinkTag(SqliteConnection conn, SqliteTransaction tx, long noteId, long tagId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO NoteTags (NoteId, TagId) VALUES ($n, $t);";
        cmd.Parameters.AddWithValue("$n", noteId);
        cmd.Parameters.AddWithValue("$t", tagId);
        cmd.ExecuteNonQuery();
    }

    private void InsertAttachment(SqliteConnection conn, SqliteTransaction tx, long noteId, string fileName, DateTime now)
    {
        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);
        var path = Path.Combine(noteDir, fileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, $"Notum örnek ek dosyası: {fileName}\nOluşturulma: {now:O}");
        }

        var storedRel = _factory.ToRelativeAttachmentPath(path);
        var actualSize = new FileInfo(path).Length;

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Attachments (NoteId, FileName, StoredPath, FileSizeBytes, CreatedAt)
            VALUES ($n, $name, $path, $size, $created);
            """;
        cmd.Parameters.AddWithValue("$n", noteId);
        cmd.Parameters.AddWithValue("$name", fileName);
        cmd.Parameters.AddWithValue("$path", storedRel);
        cmd.Parameters.AddWithValue("$size", actualSize);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.ExecuteNonQuery();
    }

    private static void InsertReminder(SqliteConnection conn, SqliteTransaction tx, long noteId, string title, DateTime remindAt, DateTime now)
    {
        if (remindAt <= now)
        {
            remindAt = now.AddHours(2);
        }

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Reminders (NoteId, Title, RemindAt, IsCompleted, CreatedAt)
            VALUES ($n, $title, $remindAt, 0, $created);
            """;
        cmd.Parameters.AddWithValue("$n", noteId);
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$remindAt", SqliteTime.ToUtcIso(remindAt));
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.ExecuteNonQuery();
    }

    private static void InsertActivity(SqliteConnection conn, SqliteTransaction tx, DateTime date, int words, int notesTouched)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR REPLACE INTO WritingActivity (ActivityDate, WordsWritten, NotesTouched)
            VALUES ($d, $w, $n);
            """;
        cmd.Parameters.AddWithValue("$d", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$w", words);
        cmd.Parameters.AddWithValue("$n", notesTouched);
        cmd.ExecuteNonQuery();
    }
}
