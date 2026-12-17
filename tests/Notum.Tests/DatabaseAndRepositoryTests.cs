using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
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

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
