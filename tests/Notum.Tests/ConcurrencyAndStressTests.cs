using System.Diagnostics;
using System.IO;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

public class ConcurrencyAndStressTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly DatabaseMaintenanceService _maintenance;

    public ConcurrencyAndStressTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumStressTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "stress.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);

        _noteRepo = new NoteRepository(_factory, new TagRepository(_factory));
        _reminderRepo = new ReminderRepository(_factory);
        _maintenance = new DatabaseMaintenanceService(_factory);
    }

    [Fact]
    public async Task FiveThousandNotes_StressTest_QuerySearchBacklinksAndIntegrityStayFast()
    {
        const int noteCount = 5000;
        var nowUtc = SqliteTime.ToUtcIso(DateTime.UtcNow);

        await using (var conn = await _factory.CreateConnectionAsync())
        await using (var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Notes (
                    Title, Content, Excerpt, NoteType,
                    IsPinned, IsFavorite, IsArchived, IsDeleted, IsLocked,
                    WordCount, CharCount, ReadingMinutes, ChecklistTotal, ChecklistCompleted,
                    CreatedAt, UpdatedAt, SyncId, RowVersion, LastModifiedUtc
                ) VALUES (
                    $title, $content, $excerpt, 'note',
                    0, 0, 0, 0, 0,
                    8, 45, 1, 0, 0,
                    $now, $now, $syncId, 1, $now
                );
                """;
            var pTitle = cmd.Parameters.Add("$title", Microsoft.Data.Sqlite.SqliteType.Text);
            var pContent = cmd.Parameters.Add("$content", Microsoft.Data.Sqlite.SqliteType.Text);
            var pExcerpt = cmd.Parameters.Add("$excerpt", Microsoft.Data.Sqlite.SqliteType.Text);
            cmd.Parameters.AddWithValue("$now", nowUtc);
            var pSyncId = cmd.Parameters.Add("$syncId", Microsoft.Data.Sqlite.SqliteType.Text);

            for (int i = 1; i <= noteCount; i++)
            {
                bool isSpecial = i == 2500;
                pTitle.Value = isSpecial ? "İstanbul Mimari Özeti" : $"Stres Notu #{i}";
                pContent.Value = isSpecial
                    ? "Bu özel not ışık ve şifre mimarisi içerir [[Hedef Not]]"
                    : $"Günlük kayıt numarası {i} performans testi verisi.";
                pExcerpt.Value = "Özet";
                pSyncId.Value = Guid.CreateVersion7().ToString("D");
                await cmd.ExecuteNonQueryAsync();
            }

            await using var linkCmd = conn.CreateCommand();
            linkCmd.Transaction = tx;
            linkCmd.CommandText = "INSERT INTO NoteLinks (SourceNoteId, TargetTitle) VALUES ((SELECT Id FROM Notes WHERE Title = 'İstanbul Mimari Özeti' LIMIT 1), 'Hedef Not');";
            await linkCmd.ExecuteNonQueryAsync();

            await tx.CommitAsync();
        }

        var sw = Stopwatch.StartNew();
        var queried = await _noteRepo.QueryNotesAsync(NavigationFilter.AllNotes);
        Assert.Equal(noteCount, queried.Count);

        var searched = await _noteRepo.SearchAsync("istanbul");
        Assert.Contains(searched, n => n.Title == "İstanbul Mimari Özeti");

        var backlinks = await _noteRepo.GetBacklinksAsync(-1, "hedEf not");
        Assert.Single(backlinks);

        var (isHealthy, details) = await _maintenance.CheckIntegrityAsync();
        Assert.True(isHealthy, details);
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"5000 not stres sorguları beklenenden yavaş sürdü: {sw.Elapsed}");
    }

    [Fact]
    public async Task AutoSaveService_HighConcurrencyScheduleFlushAndDispose_NeverThrowsOrDeadlocks()
    {
        int executed = 0;
        var autoSave = new AutoSaveService(delayMs: 50);

        var workers = Enumerable.Range(0, 8).Select(i => Task.Run(async () =>
        {
            for (int j = 0; j < 20; j++)
            {
                autoSave.ScheduleSave(async () =>
                {
                    await Task.Delay(1);
                    Interlocked.Increment(ref executed);
                });
                if (j % 5 == 0)
                {
                    await autoSave.FlushAsync();
                }
            }
        })).ToArray();

        await Task.WhenAll(workers);
        await autoSave.FlushAsync();
        autoSave.Dispose();

        // Post-dispose calls must be safe no-ops
        await autoSave.FlushAsync();
        autoSave.ScheduleSave(() => Task.CompletedTask);
        Assert.True(executed > 0);
    }

    [Fact]
    public async Task SqliteWal_ConcurrentReadersAndWriters_SucceedWithoutBusyErrors()
    {
        var seedNote = await _noteRepo.CreateAsync("Eşzamanlılık Kökü", "Başlangıç");

        var tasks = new List<Task>();
        for (int i = 0; i < 6; i++)
        {
            int idx = i;
            tasks.Add(Task.Run(async () =>
            {
                var n = await _noteRepo.CreateAsync($"Paralel Not {idx}", $"İçerik {idx}");
                await _noteRepo.UpdateContentAsync(n.Id, $"Paralel Not {idx} Güncel", $"Yeni içerik {idx}", null);
                await _reminderRepo.CreateAsync(n.Id, $"Alarm {idx}", DateTime.Now.AddHours(idx + 1));
            }));
            tasks.Add(Task.Run(async () =>
            {
                for (int r = 0; r < 5; r++)
                {
                    _ = await _noteRepo.QueryNotesAsync(NavigationFilter.AllNotes);
                    _ = await _noteRepo.SearchAsync("Paralel");
                    _ = await _noteRepo.GetByIdAsync(seedNote.Id);
                }
            }));
        }

        await Task.WhenAll(tasks);
        var all = await _noteRepo.GetAllForExportAsync();
        Assert.True(all.Count >= 7);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup locks in temp folder.
        }
    }
}
