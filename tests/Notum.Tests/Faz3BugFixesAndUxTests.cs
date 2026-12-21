using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Notum.App.Converters;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Xunit;

namespace Notum.Tests;

public class Faz3BugFixesAndUxTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly TagRepository _tagRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly TemplateRepository _templateRepo;

    public Faz3BugFixesAndUxTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz3Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz3.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        _notebookRepo = new NotebookRepository(_factory);
        _tagRepo = new TagRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _templateRepo = new TemplateRepository(_factory);
    }

    [Fact] // BUG-08
    public async Task CommandPalette_SupportsQuotedFolder_MultipleTags_AndTurkishQuickCommandFilter()
    {
        var nb = await _notebookRepo.CreateAsync("İş Notları", "#3B82F6");
        var nBoth = await _noteRepo.CreateAsync("İstanbul Lansmanı", "Detaylı plan", nb.Id);
        await _tagRepo.SetNoteTagsAsync(nBoth.Id, ["acil", "proje"]);

        var nOnlyOne = await _noteRepo.CreateAsync("İstanbul Tek Etiket", "Detaylı plan", nb.Id);
        await _tagRepo.SetNoteTagsAsync(nOnlyOne.Id, ["acil"]);

        var parsed = CommandPaletteViewModel.ParseSearchOperators("klasör:\"İş Notları\" tag:acil tag:proje istanbul");
        Assert.Equal("İş Notları", parsed.FolderFilter);
        Assert.Equal(["acil", "proje"], parsed.TagFilters);
        Assert.Equal("istanbul", parsed.FreeText);

        using var palette = new CommandPaletteViewModel(_noteRepo);
        await palette.InitializeAsync();
        await palette.RunSearchAsync("klasör:\"İş Notları\" tag:acil tag:proje istanbul");
        Assert.Single(palette.Results);
        Assert.Equal(nBoth.Id, palette.Results[0].Id);

        // Turkish I/i filtering in quick commands
        await palette.RunSearchAsync(">İSTATİSTİK");
        Assert.True(palette.IsCommandMode);

        await palette.RunSearchAsync(">dişa");
        Assert.True(palette.IsCommandMode);
        await palette.RunSearchAsync(">dışa");
        Assert.Contains(palette.QuickCommands, c => c.Id == "open-export");
    }

    [Fact] // BUG-09
    public void NoteWorkspace_RefreshesListItemWhenLockOrReminderChanges()
    {
        using var autoSave = new AutoSaveService(10_000);
        var ws = new NoteWorkspaceViewModel(new NoteEditorViewModel(_noteRepo, _tagRepo, _attachmentRepo, _reminderRepo, new AttachmentService(_factory, _attachmentRepo), autoSave));
        var note = new Note
        {
            Id = 10,
            Title = "Test",
            IsLocked = false,
            LockHint = null,
            NextReminderAt = null
        };
        ws.Notes.Add(note);

        var updatedLocked = new Note
        {
            Id = 10,
            Title = "Test",
            IsLocked = true,
            LockHint = "Doğum yılı",
            NextReminderAt = DateTime.Now.AddHours(2)
        };

        var method = typeof(NoteWorkspaceViewModel).GetMethod(
            "AreNoteListFieldsEqual",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);
        var equal = (bool)method!.Invoke(null, [note, updatedLocked])!;
        Assert.False(equal);
    }

    [Fact] // BUG-10
    public async Task Reminder_OverdueRecurringAdvancesToFuture_AndPreventsDuplicates()
    {
        var note = await _noteRepo.CreateAsync("Tekrarlı Not", "İçerik");
        var pastRemindAt = DateTime.Now.AddDays(-5);
        var rem = await _reminderRepo.CreateAsync(note.Id, "Günlük Kontrol", pastRemindAt, "Daily");

        await _reminderRepo.ToggleCompleteAsync(rem.Id);
        var afterFirst = await _reminderRepo.GetByNoteIdAsync(note.Id);
        var next = Assert.Single(afterFirst, r => !r.IsCompleted);
        Assert.True(next.RemindAt > DateTime.Now);

        // Toggle back to uncompleted and complete again: must not create a second duplicate future reminder
        await _reminderRepo.ToggleCompleteAsync(rem.Id);
        await _reminderRepo.ToggleCompleteAsync(rem.Id);

        var afterSecond = await _reminderRepo.GetByNoteIdAsync(note.Id);
        var activeFuture = afterSecond.Where(r => !r.IsCompleted).ToList();
        Assert.Single(activeFuture);
    }

    [Fact] // BUG-11 & BUG-12
    public async Task DatabaseInitializer_DoesNotReseedAfterDelete_AndUsesRealAttachmentSize()
    {
        var dbDir = Path.Combine(_tempDir, "seed_check");
        Directory.CreateDirectory(dbDir);
        var seedFactory = new SqliteConnectionFactory(Path.Combine(dbDir, "seed.db"));
        new DatabaseInitializer(seedFactory).Initialize(seedIfEmpty: true);

        var attRepo = new AttachmentRepository(seedFactory);
        var allAtts = await attRepo.GetAllForExportAsync();
        Assert.NotEmpty(allAtts);
        foreach (var att in allAtts)
        {
            var resolved = seedFactory.ResolveAttachmentPath(att.StoredPath);
            Assert.True(File.Exists(resolved));
            Assert.Equal(new FileInfo(resolved).Length, att.FileSizeBytes);
        }

        // Delete all notes and notebooks, re-run Initialize -> must NOT re-seed
        using (var conn = seedFactory.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM Notes; DELETE FROM Notebooks;";
            cmd.ExecuteNonQuery();
        }
        new DatabaseInitializer(seedFactory).Initialize(seedIfEmpty: true);

        var noteRepo = new NoteRepository(seedFactory);
        var remaining = await noteRepo.GetAllForExportAsync();
        Assert.Empty(remaining);
        Assert.Equal("1", await new SettingsRepository(seedFactory).GetAsync("InitialSeedCompleted"));
    }

    [Fact] // BUG-13
    public async Task TurkishSearch_MatchesDottedAndDotlessI_AndEditorFindReplaceWorks()
    {
        var n1 = await _noteRepo.CreateAsync("İstanbul Gezi Notları", "Boğaz turu ve ışık gösterisi");
        var n2 = await _noteRepo.CreateAsync("Şifre Politikası", "Kuvvetli şifre kuralları");

        var res1 = await _noteRepo.SearchAsync("istanbul");
        Assert.Contains(res1, n => n.Id == n1.Id);

        var res2 = await _noteRepo.SearchAsync("IŞIK");
        Assert.Contains(res2, n => n.Id == n1.Id);

        var res3 = await _noteRepo.SearchAsync("şifre");
        Assert.Contains(res3, n => n.Id == n2.Id);

        var resAdv = await _noteRepo.SearchAdvancedAsync(freeText: "ışık", pinnedOnly: false);
        Assert.Contains(resAdv, n => n.Id == n1.Id);

        // Editor Turkish helpers
        Assert.Equal(2, NoteEditorView.CountTurkishMatches("İstanbul ve istanbul", "İSTANBUL"));
        Assert.Equal("Ankara ve Ankara", NoteEditorView.ReplaceAllTurkish("İstanbul ve istanbul", "istanbul", "Ankara"));
        Assert.Equal(0, NoteEditorView.FindTurkishIndex("Işık ve ışık", "ışık", 0, forward: true));
    }

    [Fact] // BUG-14
    public async Task Bug14_LockedDuplicateCopiesTags_MoveToTrashFlushes_YamlAndMdAndPdfAndCalendarAndWindowWidth()
    {
        // 1. Locked note duplicate copies tags
        var locked = await _noteRepo.CreateAsync("Kasa", "Gizli");
        await _tagRepo.SetNoteTagsAsync(locked.Id, ["gizli", "finans"]);
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("Gizli", "Sifre!123");
        await _noteRepo.LockNoteAsync(locked.Id, payload, salt, hash, "İpucu");

        var copy = await _noteRepo.DuplicateAsync(locked.Id);
        Assert.True(copy.IsLocked);
        Assert.Equal(2, copy.Tags.Count);
        Assert.Contains(copy.Tags, t => t.Name == "gizli");
        Assert.Contains(copy.Tags, t => t.Name == "finans");

        // 2. MoveToTrashAsync flushes pending AutoSave content before soft delete
        using var autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, _attachmentRepo);
        var editorVm = new NoteEditorViewModel(_noteRepo, _tagRepo, _attachmentRepo, _reminderRepo, attService, autoSave);
        var draft = await _noteRepo.CreateAsync("Çöpe Gidecek", "İlk içerik");
        await editorVm.LoadNoteAsync(draft);
        editorVm.Content = "Son anda yazılan içerik";
        await editorVm.MoveToTrashCommand.ExecuteAsync(null);
        var trashed = await _noteRepo.GetByIdAsync(draft.Id);
        Assert.NotNull(trashed);
        Assert.True(trashed!.IsDeleted);
        Assert.Equal("Son anda yazılan içerik", trashed.Content);

        // 3. ExportMarkdownNotesAsync escapes newlines & quotes and quotes tags
        var exportService = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, _templateRepo, _factory);
        var mdOut = Path.Combine(_tempDir, "escaped.md");
        var yamlNote = new Note
        {
            Title = "Satır1\nSatır2 \"Alıntı\"",
            NotebookName = "A\r\nB",
            Content = "Gövde",
            Tags = [new Tag { Name = "tag: özel" }]
        };
        await exportService.ExportMarkdownNotesAsync(mdOut, [yamlNote]);
        var mdText = await File.ReadAllTextAsync(mdOut);
        Assert.Contains("title: \"Satır1\\nSatır2 \\\"Alıntı\\\"\"", mdText);
        Assert.Contains("tags: [\"tag: özel\"]", mdText);

        // 4. MarkdownImportService supports multi-line YAML tags and skips hex/digits/URL fragments
        var mdIn = Path.Combine(_tempDir, "import_multiline.md");
        await File.WriteAllTextAsync(mdIn, """
            ---
            title: Çok Satırlı Etiket
            tags:
              - mimari
              - sqlite
            ---
            Renk #FF00AA ve sayı #1234 ve link https://example.com/page#anchor ile #gerçeketiket
            """);
        var importer = new MarkdownImportService(_noteRepo, _notebookRepo, _tagRepo);
        var importResult = await importer.ImportMarkdownFilesAsync([mdIn]);
        Assert.Equal(1, importResult.ImportedCount);
        var imported = (await _noteRepo.GetAllForExportAsync()).Single(n => n.Title == "Çok Satırlı Etiket");
        var importedTagNames = imported.Tags.Select(t => t.Name).ToList();
        Assert.Contains("mimari", importedTagNames);
        Assert.Contains("sqlite", importedTagNames);
        Assert.Contains("gerçeketiket", importedTagNames);
        Assert.DoesNotContain("FF00AA", importedTagNames);
        Assert.DoesNotContain("1234", importedTagNames);
        Assert.DoesNotContain("anchor", importedTagNames);

        // 5. ExportPdfAsync renders thematic break, strikethrough, nested lists, links cleanly
        var pdfNote = await _noteRepo.CreateAsync(
            "PDF Test",
            "Metin ~~üstü çizili~~ ve [Notum](https://example.com)\n\n---\n\n- Üst madde\n  - Alt madde\n\n![Eksik](attachment:missing.png)");
        var pdfPath = Path.Combine(_tempDir, "out.pdf");
        await exportService.ExportPdfAsync(pdfPath, pdfNote);
        Assert.True(File.Exists(pdfPath));
        Assert.True(new FileInfo(pdfPath).Length > 1000);

        // 6. CalendarAgendaViewModel populates spillover days in 42-day grid
        var displayMonth = new DateTime(2026, 5, 1); // May 1, 2026 is Friday -> grid starts April 27, 2026
        var spilloverDate = new DateTime(2026, 4, 28);
        var spillNote = await _noteRepo.CreateAsync("Taşma Günü Notu", "İçerik");
        using (var conn = _factory.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE Notes SET CreatedAt = $dt, UpdatedAt = $dt WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$dt", SqliteTime.ToUtcIso(spilloverDate.AddHours(10)));
            cmd.Parameters.AddWithValue("$id", spillNote.Id);
            cmd.ExecuteNonQuery();
        }
        var calVm = new CalendarAgendaViewModel(_noteRepo, _reminderRepo) { DisplayMonth = displayMonth };
        await calVm.RefreshMonthAsync();
        var spillCell = Assert.Single(calVm.Days, d => d.Date == spilloverDate);
        Assert.False(spillCell.IsCurrentMonth);
        Assert.True(spillCell.NoteCount >= 1);

        // 7. MainWindow.CalculateNormalMaxWidth removes rigid 1280px cap
        await WpfTestHost.RunAsync(() =>
        {
            var autoSaveLocal = new AutoSaveService(10_000);
            var attSvcLocal = new AttachmentService(_factory, _attachmentRepo);
            var expSvcLocal = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, _templateRepo, _factory);
            var mainVm = new MainViewModel(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _attachmentRepo, _settingsRepo, _themeRepo, autoSaveLocal, attSvcLocal, expSvcLocal);
            var win = new Notum.App.MainWindow(mainVm, _settingsRepo, _factory.DatabasePath);
            Assert.True(win.CalculateNormalMaxWidth(2560) > 1280);
            Assert.Equal(Math.Floor(2560 * 0.90), win.CalculateNormalMaxWidth(2560));
            win.Close();
            autoSaveLocal.Dispose();
            return Task.CompletedTask;
        });
    }

    [Fact] // DEF-06
    public async Task Def06_LockedNoteCannotBeOverwritten_SessionPreservedOnReload_AsyncAttachmentAndReminderLock()
    {
        // 1. UpdateContentAsync refuses to overwrite locked note
        var note = await _noteRepo.CreateAsync("Korumalı", "Gizli metin");
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("Gizli metin", "Pass!123");
        await _noteRepo.LockNoteAsync(note.Id, payload, salt, hash);

        var overwritten = await _noteRepo.UpdateContentAsync(note.Id, "Hack", "Düz metin", null);
        Assert.Null(overwritten);
        var check = await _noteRepo.GetByIdAsync(note.Id);
        Assert.True(check!.IsLocked);
        Assert.Equal(payload, check.Content);

        // 2. Same unlocked vault note reload preserves session
        using var autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, _attachmentRepo);
        var editorVm = new NoteEditorViewModel(_noteRepo, _tagRepo, _attachmentRepo, _reminderRepo, attService, autoSave);
        await editorVm.LoadNoteAsync(check);
        Assert.True(await editorVm.UnlockWithPasswordAsync("Pass!123"));
        Assert.True(editorVm.IsNoteUnlockedInSession);
        Assert.Equal("Gizli metin", editorVm.Content);

        await editorVm.LoadNoteAsync(check);
        Assert.True(editorVm.IsNoteUnlockedInSession);
        Assert.Equal("Gizli metin", editorVm.Content);

        // 3. Concurrent AttachmentService attach creates unique files safely
        var src = Path.Combine(_tempDir, "dup.txt");
        await File.WriteAllTextAsync(src, "Merhaba ek");
        var targetNote = await _noteRepo.CreateAsync("Ek Hedef", "");
        var results = await Task.WhenAll(
            attService.AttachFileAsync(targetNote.Id, src),
            attService.AttachFileAsync(targetNote.Id, src),
            attService.AttachFileAsync(targetNote.Id, src));
        Assert.Equal(3, results.Select(a => a.StoredPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        // 4. ReminderNotificationService non-overlapping refresh
        var rem = await _reminderRepo.CreateAsync(targetNote.Id, "Vakti Geldi", DateTime.Now.AddMinutes(-1));
        using var remSvc = new ReminderNotificationService(_reminderRepo);
        int notifyEvents = 0;
        remSvc.NewDueRemindersArrived += (_, list) => notifyEvents += list.Count;
        await Task.WhenAll(remSvc.RefreshAsync(), remSvc.RefreshAsync(), remSvc.RefreshAsync());
        Assert.Equal(1, notifyEvents);
    }

    [Fact] // DEF-07 & DEF-08 & SEC-08
    public async Task Def07_Def08_Sec08_BackupFolderValidation_FriendlyErrors_FrozenBrush_SafeSettingsJson()
    {
        // DEF-07: User-friendly error hides internal details
        var sqlErr = AppLogger.FormatUserFriendlyError(new SqliteException("SQLITE_CORRUPT at C:\\secret\\db.sqlite", 11));
        Assert.DoesNotContain("C:\\secret", sqlErr);
        Assert.DoesNotContain("SQLITE_CORRUPT", sqlErr);

        var settingsVm = new SettingsViewModel(
            _settingsRepo, _themeRepo, _notebookRepo, _tagRepo, _factory.DatabasePath, () => Task.CompletedTask);
        Assert.False(settingsVm.ValidateBackupFolder("relative/path", out _, out _));
        Assert.False(settingsVm.ValidateBackupFolder(Path.GetDirectoryName(_factory.DatabasePath), out _, out _));
        var validBackupDir = Path.Combine(_tempDir, "safe_backups");
        Assert.True(settingsVm.ValidateBackupFolder(validBackupDir, out var norm, out _));
        Assert.Equal(Path.GetFullPath(validBackupDir), norm);

        // DEF-08: HexToTintedBrushConverter returns frozen brush even on invalid hex
        var converter = new HexToTintedBrushConverter();
        var fallbackBrush = Assert.IsType<SolidColorBrush>(converter.Convert("NOT_A_HEX", typeof(Brush), "40", System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(fallbackBrush.IsFrozen);

        // SEC-08: ExportJson omits DashboardLock* keys; ImportJson rejects AutoBackupFolder and clamps bounds
        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockEnabled"] = "true",
            ["DashboardLockSalt"] = "SECRET_SALT",
            ["DashboardLockHash"] = "SECRET_HASH",
            ["DashboardLockHint"] = "SECRET_HINT",
            ["EditorFontSize"] = "16",
            ["AutoBackupFolder"] = validBackupDir
        });
        var exportSvc = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, _templateRepo, _factory);
        var jsonPath = Path.Combine(_tempDir, "safe_export.json");
        await exportSvc.ExportJsonAsync(jsonPath);
        var jsonText = await File.ReadAllTextAsync(jsonPath);
        Assert.DoesNotContain("DashboardLockHash", jsonText);
        Assert.DoesNotContain("DashboardLockSalt", jsonText);
        Assert.DoesNotContain("DashboardLockHint", jsonText);
        Assert.DoesNotContain("DashboardLockEnabled", jsonText);
        Assert.DoesNotContain("AutoBackupFolder", jsonText);

        var untrustedDto = new NotumBackupDto
        {
            Settings = new Dictionary<string, string>
            {
                ["AutoBackupFolder"] = @"\\evil-server\share",
                ["EditorFontSize"] = "999",
                ["AutoSaveDelayMs"] = "5"
            }
        };
        var untrustedPath = Path.Combine(_tempDir, "untrusted.json");
        await File.WriteAllTextAsync(untrustedPath, JsonSerializer.Serialize(untrustedDto));
        await exportSvc.ImportJsonBackupAsync(untrustedPath);

        Assert.Equal(validBackupDir, await _settingsRepo.GetAsync("AutoBackupFolder"));
        Assert.Equal("32", await _settingsRepo.GetAsync("EditorFontSize"));
        Assert.Equal("200", await _settingsRepo.GetAsync("AutoSaveDelayMs"));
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
