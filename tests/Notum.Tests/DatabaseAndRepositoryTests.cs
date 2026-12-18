using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

public class DatabaseAndRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly DatabaseInitializer _initializer;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly TagRepository _tagRepo;
    private readonly ReminderRepository _reminderRepo;

    public DatabaseAndRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        var dbPath = Path.Combine(_tempDir, "test_notum.db");

        _factory = new SqliteConnectionFactory(dbPath);
        _initializer = new DatabaseInitializer(_factory);
        _initializer.Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        _notebookRepo = new NotebookRepository(_factory);
        _tagRepo = new TagRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
    }

    [Fact]
    public async Task SeedData_PopulatesNotebooksNotesTagsAndReminders()
    {
        var notebooks = await _notebookRepo.GetAllWithCountsAsync();
        Assert.Equal(4, notebooks.Count);

        var notes = await _noteRepo.QueryNotesAsync(NavigationFilter.AllNotes);
        Assert.Equal(6, notes.Count);

        var pinned = await _noteRepo.QueryNotesAsync(NavigationFilter.Pinned);
        Assert.Equal(2, pinned.Count);

        var reminders = await _reminderRepo.GetUpcomingAsync();
        Assert.Equal(3, reminders.Count);

        var stats = await _noteRepo.GetDashboardStatsAsync();
        Assert.Equal(6, stats.TotalNotes);
        Assert.Equal(2, stats.PinnedCount);
        Assert.True(stats.WordsThisWeek >= 750);

        var settings = await new SettingsRepository(_factory).GetAllAsync();
        Assert.Equal("10000", settings["AutoSaveDelayMs"]);
        Assert.False(settings.ContainsKey("UserName"));
        Assert.False(settings.ContainsKey("UserSubtitle"));
        Assert.False(settings.ContainsKey("DailyGoalMode"));
        Assert.False(settings.ContainsKey("DailyWordGoal"));
        Assert.False(settings.ContainsKey("DailyNoteGoal"));
    }

    [Fact]
    public async Task NoteLifecycle_CreateUpdateTagSearchArchiveTrashRestoreDelete()
    {
        var nb = await _notebookRepo.CreateAsync("Araştırma", "#06B6D4");
        var created = await _noteRepo.CreateAsync("Kuantum Notları", "İlk içerik satırı.\n- [ ] Görev 1\n- [x] Görev 2", nb.Id);

        Assert.Equal("checklist", created.NoteType);
        Assert.Equal(2, created.ChecklistTotal);
        Assert.Equal(1, created.ChecklistCompleted);

        await _tagRepo.AddTagToNoteAsync(created.Id, "kuantum");

        // FTS5 + Turkish substring search
        var searchResults = await _noteRepo.SearchAsync("Kuantum");
        Assert.Contains(searchResults, n => n.Id == created.Id);

        // Update content
        var updated = await _noteRepo.UpdateContentAsync(created.Id, "Kuantum Güncel", "Yeni paragraf şğüöçı.", nb.Id);
        Assert.NotNull(updated);
        Assert.Equal("Kuantum Güncel", updated!.Title);

        // Archive
        await _noteRepo.SetArchivedAsync(created.Id, true);
        var archived = await _noteRepo.QueryNotesAsync(NavigationFilter.ArchiveTrash, archiveSubFilter: ArchiveSubFilter.Archived);
        Assert.Contains(archived, n => n.Id == created.Id);

        // Soft delete -> Trash
        await _noteRepo.SoftDeleteAsync(created.Id);
        var trash = await _noteRepo.QueryNotesAsync(NavigationFilter.ArchiveTrash, archiveSubFilter: ArchiveSubFilter.Trash);
        Assert.Contains(trash, n => n.Id == created.Id);

        // Restore
        await _noteRepo.RestoreAsync(created.Id);
        var restored = await _noteRepo.GetByIdAsync(created.Id);
        Assert.NotNull(restored);
        Assert.False(restored!.IsDeleted);
        Assert.False(restored.IsArchived);

        // Permanent delete
        await _noteRepo.PermanentDeleteAsync(created.Id);
        Assert.Null(await _noteRepo.GetByIdAsync(created.Id));
    }

    [Fact]
    public async Task WeeklyActivity_ReturnsSevenOrderedDays()
    {
        var weekly = await _noteRepo.GetWeeklyActivityAsync();
        Assert.Equal(7, weekly.Count);
        Assert.Equal("Pzt", weekly[0].DayShortLabel);
        Assert.Equal("Paz", weekly[6].DayShortLabel);
        Assert.Contains(weekly, d => d.IsToday);
    }

    [Fact]
    public async Task TagUsageCount_ExcludesDeletedAndArchivedNotes()
    {
        var active = await _noteRepo.CreateAsync("Aktif Etiketli Not", "İçerik");
        var archived = await _noteRepo.CreateAsync("Arşivli Etiketli Not", "İçerik");
        var trashed = await _noteRepo.CreateAsync("Çöp Etiketli Not", "İçerik");

        await _tagRepo.AddTagToNoteAsync(active.Id, "filtre-test");
        await _tagRepo.AddTagToNoteAsync(archived.Id, "filtre-test");
        await _tagRepo.AddTagToNoteAsync(trashed.Id, "filtre-test");

        await _noteRepo.SetArchivedAsync(archived.Id, true);
        await _noteRepo.SoftDeleteAsync(trashed.Id);

        var tags = await _tagRepo.GetAllWithCountsAsync();
        var tag = Assert.Single(tags, t => t.Name == "filtre-test");
        Assert.Equal(1, tag.UsageCount);
    }

    [Fact]
    public async Task ReminderCountsAndQueries_ExcludeArchivedNotesConsistently()
    {
        var archivedNote = await _noteRepo.CreateAsync("Arşivli Alarmlı Not", "İçerik");
        await _reminderRepo.CreateAsync(archivedNote.Id, "Arşiv Alarmı", DateTime.Now.AddMinutes(-10));
        await _noteRepo.SetArchivedAsync(archivedNote.Id, true);

        var stats = await _noteRepo.GetDashboardStatsAsync();
        var withReminders = await _noteRepo.QueryNotesAsync(NavigationFilter.WithReminders);
        var upcoming = await _reminderRepo.GetUpcomingAsync(20);
        var due = await _reminderRepo.GetDueUnnotifiedAsync();

        Assert.Equal(withReminders.Count, stats.RemindersNotesCount);
        Assert.DoesNotContain(upcoming, r => r.NoteId == archivedNote.Id);
        Assert.DoesNotContain(due, r => r.NoteId == archivedNote.Id);
    }

    [Fact]
    public async Task SearchAsync_HandlesPunctuationAndSpecialChars_AndRanksMatches()
    {
        var titleMatch = await _noteRepo.CreateAsync("C# Özel Arama Testi", "Genel not içeriği");
        var bodyMatch = await _noteRepo.CreateAsync("Diğer Başlık", "Metin içinde C# ve (parantez:test!) geçiyor");

        var specialResults = await _noteRepo.SearchAsync("C# (parantez:test!)");
        Assert.Contains(specialResults, n => n.Id == bodyMatch.Id);

        var punctOnly = await _noteRepo.SearchAsync("!!!");
        Assert.Empty(punctOnly);

        var ranked = await _noteRepo.SearchAsync("C#");
        Assert.Equal(titleMatch.Id, ranked[0].Id);
    }

    [Fact]
    public async Task QueryNotesAsync_CalendarFilter_DoesNotThrowSqlError()
    {
        var notes = await _noteRepo.QueryNotesAsync(NavigationFilter.Calendar);
        Assert.Equal(6, notes.Count);
    }

    [Fact]
    public void TagRepository_NormalizesTurkishCharacters_AndPicksDeterministicColor()
    {
        Assert.Equal("istanbul_ısparta", TagRepository.NormalizeTagName("  #İSTANBUL_ISPARTA "));
        var c1 = TagRepository.PickColorForTag("istanbul_ısparta");
        var c2 = TagRepository.PickColorForTag("istanbul_ısparta");
        Assert.Equal(c1, c2);
        Assert.StartsWith("#", c1);
    }

    [Fact]
    public async Task DatabaseInitializer_SetsWalModeAndUserVersion_AndMigratesLegacyTimestampsAndAttachmentPaths()
    {
        await using (var conn = _factory.CreateConnection())
        {
            await using var verCmd = conn.CreateCommand();
            verCmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, Convert.ToInt32(await verCmd.ExecuteScalarAsync()));

            await using var walCmd = conn.CreateCommand();
            walCmd.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("wal", Convert.ToString(await walCmd.ExecuteScalarAsync())?.ToLowerInvariant());
        }

        // Simulate legacy v0 DB with local-kind timestamp (no 'Z') and rooted attachment path
        var legacyDir = Path.Combine(_tempDir, "legacy");
        Directory.CreateDirectory(legacyDir);
        var legacyFactory = new SqliteConnectionFactory(Path.Combine(legacyDir, "legacy.db"));
        var legacyInit = new DatabaseInitializer(legacyFactory);
        legacyInit.Initialize(seedIfEmpty: true);

        await using (var conn = legacyFactory.CreateConnection())
        {
            await using var resetCmd = conn.CreateCommand();
            resetCmd.CommandText = "PRAGMA user_version = 1;";
            await resetCmd.ExecuteNonQueryAsync();

            var localTime = new DateTime(2026, 6, 15, 14, 30, 0, DateTimeKind.Local).ToString("yyyy-MM-ddTHH:mm:ss.fffffff");
            var absPath = Path.Combine(legacyFactory.AttachmentsRoot, "2", "api-sozlesmesi-v2.json");
            await using var updCmd = conn.CreateCommand();
            updCmd.CommandText = """
                UPDATE Notes SET CreatedAt = $t WHERE Id = 1;
                UPDATE Attachments SET StoredPath = $p WHERE NoteId = 2;
                """;
            updCmd.Parameters.AddWithValue("$t", localTime);
            updCmd.Parameters.AddWithValue("$p", absPath);
            await updCmd.ExecuteNonQueryAsync();
        }

        // Re-running Initialize migrates v1 -> v2
        legacyInit.Initialize(seedIfEmpty: true);

        await using (var conn = legacyFactory.CreateConnection())
        {
            await using var verCmd = conn.CreateCommand();
            verCmd.CommandText = "PRAGMA user_version;";
            Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, Convert.ToInt32(await verCmd.ExecuteScalarAsync()));

            await using var noteCmd = conn.CreateCommand();
            noteCmd.CommandText = "SELECT CreatedAt FROM Notes WHERE Id = 1;";
            var rawCreated = Convert.ToString(await noteCmd.ExecuteScalarAsync())!;
            Assert.EndsWith("Z", rawCreated);

            await using var attCmd = conn.CreateCommand();
            attCmd.CommandText = "SELECT StoredPath FROM Attachments WHERE NoteId = 2 LIMIT 1;";
            var stored = Convert.ToString(await attCmd.ExecuteScalarAsync())!;
            Assert.False(Path.IsPathRooted(stored));
        }
    }

    [Fact]
    public async Task SqliteConnectionFactory_ConfiguresBusyTimeout_AndResolvesPaths()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout;";
        var timeoutMs = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        Assert.True(timeoutMs >= 5000);

        var full = Path.Combine(_factory.AttachmentsRoot, "42", "rapor.pdf");
        var rel = _factory.ToRelativeAttachmentPath(full);
        Assert.False(Path.IsPathRooted(rel));
        Assert.Equal(Path.GetFullPath(full), _factory.ResolveAttachmentPath(rel));
    }

    [Fact]
    public async Task NoteRepository_GetSidebarCountsAsync_MatchesFullDashboardStats()
    {
        var full = await _noteRepo.GetDashboardStatsAsync();
        var fast = await _noteRepo.GetSidebarCountsAsync();

        Assert.Equal(full.AllNotesCount, fast.AllNotesCount);
        Assert.Equal(full.PinnedCount, fast.PinnedCount);
        Assert.Equal(full.FavoritesCount, fast.FavoritesCount);
        Assert.Equal(full.RemindersNotesCount, fast.RemindersNotesCount);
        Assert.Equal(full.ArchiveTrashCount, fast.ArchiveTrashCount);
    }

    [Fact]
    public async Task ReminderNotificationService_MarksDueRemindersNotified_AndDoesNotReemitSameReminder()
    {
        var note = await _noteRepo.CreateAsync("Alarm Yaşam Döngüsü", "İçerik");
        await _reminderRepo.CreateAsync(note.Id, "Vadesi Gelen Alarm", DateTime.Now.AddMinutes(-5));

        using var service = new ReminderNotificationService(_reminderRepo);
        int arrivedCount = 0;
        service.NewDueRemindersArrived += (_, list) => arrivedCount += list.Count;

        // First poll finds the due reminder and marks NotifiedAt
        await service.RefreshAsync();
        Assert.Equal(1, arrivedCount);
        Assert.Single(service.DueReminders);

        // Second poll does not re-emit the already notified reminder, while active due badge count stays 1
        await service.RefreshAsync();
        Assert.Equal(1, arrivedCount);
        Assert.Empty(service.DueReminders);
        Assert.Equal(1, await _reminderRepo.GetDueActiveCountAsync());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
