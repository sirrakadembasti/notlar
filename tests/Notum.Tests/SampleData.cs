using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Services;

namespace Notum.Tests;

/// <summary>Sample notes for the tests. The application itself starts with an empty notebook.</summary>
internal static class SampleData
{
    private const string AddedKey = "TestSampleDataAdded";

    /// <summary>Prepares the database and, when asked, fills it once with the sample notes.</summary>
    public static void Initialize(this DatabaseInitializer initializer, bool seedIfEmpty)
    {
        initializer.Initialize();
        if (!seedIfEmpty) return;

        var factory = initializer.Factory;
        using var conn = factory.CreateConnection();
        using (var check = conn.CreateCommand())
        {
            check.CommandText = $"SELECT COUNT(*) FROM AppSettings WHERE Key = '{AddedKey}';";
            if (Convert.ToInt64(check.ExecuteScalar(), CultureInfo.InvariantCulture) > 0) return;
        }

        using var tx = conn.BeginTransaction();
        var now = DateTime.Now;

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
        InsertAttachment(factory, conn, tx, note2, "api-sozlesmesi-v2.json", now);
        InsertAttachment(factory, conn, tx, note2, "entegrasyon-semasi.md", now);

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

        using (var mark = conn.CreateCommand())
        {
            mark.Transaction = tx;
            mark.CommandText = $"INSERT INTO AppSettings (Key, Value) VALUES ('{AddedKey}', '1');";
            mark.ExecuteNonQuery();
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

    private static void InsertAttachment(SqliteConnectionFactory factory, SqliteConnection conn, SqliteTransaction tx, long noteId, string fileName, DateTime now)
    {
        var noteDir = Path.Combine(factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);
        var path = Path.Combine(noteDir, fileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, $"Notum örnek ek dosyası: {fileName}\nOluşturulma: {now:O}");
        }

        var storedRel = factory.ToRelativeAttachmentPath(path);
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
