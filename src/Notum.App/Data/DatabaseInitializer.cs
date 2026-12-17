using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Services;

namespace Notum.App.Data;

public class DatabaseInitializer
{
    private readonly SqliteConnectionFactory _factory;

    public DatabaseInitializer(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public void Initialize(bool seedIfEmpty = true)
    {
        using var conn = _factory.CreateConnection();
        CreateSchema(conn);
        SeedThemesIfEmpty(conn);
        if (seedIfEmpty)
        {
            SeedIfEmpty(conn);
        }
        MigrateSettings(conn);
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
            """;
        cmd.ExecuteNonQuery();
    }

    private static void SeedThemesIfEmpty(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM AppThemes;";
        if (Convert.ToInt64(check.ExecuteScalar()) > 0)
        {
            return;
        }

        var now = DateTime.Now.ToString("O");
        (string Name, string Bg1, string BgPanel, string BgSurface, string Acc1, string Acc2, string Txt1, string Txt2, int IsLight)[] themes =
        [
            ("Gece Aurora", "#0B101D", "#0E1525", "#131A2A", "#4F7BFF", "#9353FF", "#F8FAFC", "#94A3B8", 0),
            ("Zümrüt Orman", "#071412", "#0B1D1A", "#102824", "#10B981", "#06B6D4", "#ECFDF5", "#94A3B8", 0),
            ("Kızıl Gece", "#140B10", "#1D1018", "#261621", "#F43F5E", "#F59E0B", "#FFF1F2", "#CBD5E1", 0),
            ("Nordik Mavi", "#0F172A", "#152036", "#1E293B", "#38BDF8", "#818CF8", "#F1F5F9", "#94A3B8", 0),
            ("Açık Cam", "#EEF2F7", "#FFFFFF", "#F8FAFC", "#2563EB", "#7C3AED", "#0F172A", "#475569", 1)
        ];

        using var tx = conn.BeginTransaction();
        foreach (var t in themes)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO AppThemes (
                    Name, IsBuiltIn, BgPrimaryHex, BgPanelHex, BgSurfaceHex,
                    AccentPrimaryHex, AccentSecondaryHex, TextPrimaryHex, TextSecondaryHex,
                    IsLightTheme, CreatedAt, UpdatedAt
                ) VALUES (
                    $name, 1, $bg1, $bp, $bs, $a1, $a2, $t1, $t2, $light, $now, $now
                );
                """;
            cmd.Parameters.AddWithValue("$name", t.Name);
            cmd.Parameters.AddWithValue("$bg1", t.Bg1);
            cmd.Parameters.AddWithValue("$bp", t.BgPanel);
            cmd.Parameters.AddWithValue("$bs", t.BgSurface);
            cmd.Parameters.AddWithValue("$a1", t.Acc1);
            cmd.Parameters.AddWithValue("$a2", t.Acc2);
            cmd.Parameters.AddWithValue("$t1", t.Txt1);
            cmd.Parameters.AddWithValue("$t2", t.Txt2);
            cmd.Parameters.AddWithValue("$light", t.IsLight);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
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
                NotifiedAt  TEXT NULL,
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

            CREATE VIRTUAL TABLE IF NOT EXISTS NotesFts USING fts5(
                Title,
                Content,
                content='Notes',
                content_rowid='Id'
            );

            CREATE TRIGGER IF NOT EXISTS Notes_AI AFTER INSERT ON Notes BEGIN
                INSERT INTO NotesFts(rowid, Title, Content) VALUES (new.Id, new.Title, new.Content);
            END;

            CREATE TRIGGER IF NOT EXISTS Notes_AD AFTER DELETE ON Notes BEGIN
                INSERT INTO NotesFts(NotesFts, rowid, Title, Content) VALUES ('delete', old.Id, old.Title, old.Content);
            END;

            CREATE TRIGGER IF NOT EXISTS Notes_AU AFTER UPDATE OF Title, Content ON Notes BEGIN
                INSERT INTO NotesFts(NotesFts, rowid, Title, Content) VALUES ('delete', old.Id, old.Title, old.Content);
                INSERT INTO NotesFts(rowid, Title, Content) VALUES (new.Id, new.Title, new.Content);
            END;
            """;
        cmd.ExecuteNonQuery();
    }

    private void SeedIfEmpty(SqliteConnection conn)
    {
        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Notes;";
        var noteCount = Convert.ToInt64(checkCmd.ExecuteScalar());

        using var nbCheckCmd = conn.CreateCommand();
        nbCheckCmd.CommandText = "SELECT COUNT(*) FROM Notebooks;";
        var nbCount = Convert.ToInt64(nbCheckCmd.ExecuteScalar());

        if (noteCount > 0 || nbCount > 0)
        {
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
            ["ActiveThemeId"] = "1"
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
        InsertAttachment(conn, tx, note2, "api-sozlesmesi-v2.json", 18_420, now);
        InsertAttachment(conn, tx, note2, "entegrasyon-semasi.md", 6_140, now);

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
        cmd.Parameters.AddWithValue("$created", now.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", now.ToString("O"));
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
        cmd.Parameters.AddWithValue("$created", now.ToString("O"));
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
        cmd.Parameters.AddWithValue("$opened", lastOpenedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$created", createdAt.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", updatedAt.ToString("O"));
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

    private void InsertAttachment(SqliteConnection conn, SqliteTransaction tx, long noteId, string fileName, long size, DateTime now)
    {
        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);
        var path = Path.Combine(noteDir, fileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, $"Notum örnek ek dosyası: {fileName}\nOluşturulma: {now:O}");
        }

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO Attachments (NoteId, FileName, StoredPath, FileSizeBytes, CreatedAt)
            VALUES ($n, $name, $path, $size, $created);
            """;
        cmd.Parameters.AddWithValue("$n", noteId);
        cmd.Parameters.AddWithValue("$name", fileName);
        cmd.Parameters.AddWithValue("$path", path);
        cmd.Parameters.AddWithValue("$size", size);
        cmd.Parameters.AddWithValue("$created", now.ToString("O"));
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
        cmd.Parameters.AddWithValue("$remindAt", remindAt.ToString("O"));
        cmd.Parameters.AddWithValue("$created", now.ToString("O"));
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
