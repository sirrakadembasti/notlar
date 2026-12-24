using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Controls;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

public sealed class ContentLimitAndRetentionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "notum_retention_" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;
    private readonly TagRepository _tags;
    private readonly NoteRepository _notes;
    private readonly ReminderRepository _reminders;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly AttachmentService _attachments;
    private readonly SettingsRepository _settings;
    private readonly TemplateRepository _templates;
    private readonly ThemeRepository _themes;
    private readonly AutoSaveService _autoSave = new(10_000);

    public ContentLimitAndRetentionTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "notum.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);
        _tags = new TagRepository(_factory);
        _notes = new NoteRepository(_factory, _tags);
        _reminders = new ReminderRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _attachments = new AttachmentService(_factory, _attachmentRepo);
        _settings = new SettingsRepository(_factory);
        _templates = new TemplateRepository(_factory);
        _themes = new ThemeRepository(_factory);
    }

    public void Dispose()
    {
        _autoSave.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private MainViewModel CreateMainViewModel()
    {
        var notebooks = new NotebookRepository(_factory);
        return new MainViewModel(_notes, notebooks, _tags, _reminders, _attachmentRepo, _settings, _themes, _autoSave,
            _attachments, new ExportService(_notes, notebooks, _tags, _reminders, _settings), templateRepo: _templates);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string table)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private async Task<Note> CreateTrashedNoteAsync(string title, TimeSpan age)
    {
        var note = await _notes.CreateAsync(title, "içerik");
        await _notes.SoftDeleteAsync(note.Id);
        await ExecuteAsync($"UPDATE Notes SET DeletedAt = '{SqliteTime.ToUtcIso(DateTime.UtcNow - age)}' WHERE Id = {note.Id};");
        return note;
    }

    // --- Reminders, attachments, templates, themes

    [Fact]
    public async Task ThirdActiveReminder_IsRefused_ButCompletedOnesDoNotCount()
    {
        var note = await _notes.CreateAsync("Not", "");
        var due = DateTime.Now.AddDays(1);
        var daily = await _reminders.CreateAsync(note.Id, "Günlük", due, "Daily");
        var second = await _reminders.CreateAsync(note.Id, "İkinci", due);
        await Assert.ThrowsAsync<LimitReachedException>(() => _reminders.CreateAsync(note.Id, "Üçüncü", due));

        // A recurring reminder is replaced by its next occurrence, which must not be blocked by the limit.
        await _reminders.ToggleCompleteAsync(daily.Id);
        Assert.Equal(2, (await _reminders.GetByNoteIdAsync(note.Id)).Count(r => !r.IsCompleted));

        // Reopening a completed reminder would make it three.
        await Assert.ThrowsAsync<LimitReachedException>(() => _reminders.ToggleCompleteAsync(daily.Id));
        Assert.True((await _reminders.GetByNoteIdAsync(note.Id)).Single(r => r.Id == daily.Id).IsCompleted);

        await _reminders.DeleteAsync(second.Id);
        await _reminders.CreateAsync(note.Id, "Üçüncü", due);
        var other = await _notes.CreateAsync("Başka not", "");
        await _reminders.CreateAsync(other.Id, "Serbest", due);
    }

    [Fact]
    public async Task EleventhAttachment_IsRefused_AndLeavesNoFileBehind()
    {
        var note = await _notes.CreateAsync("Not", "");
        for (int i = 0; i < 10; i++) await _attachments.AttachBytesAsync(note.Id, $"{i}.txt", [1, 2, 3]);

        var source = Path.Combine(_dir, "onbirinci.txt");
        await File.WriteAllTextAsync(source, "x");
        var error = await Assert.ThrowsAsync<LimitReachedException>(() => _attachments.AttachFileAsync(note.Id, source));
        await Assert.ThrowsAsync<LimitReachedException>(() => _attachments.AttachBytesAsync(note.Id, "11.png", [1]));

        Assert.Contains("en fazla 10 dosya", error.Message);
        Assert.Equal(10, Directory.GetFiles(Path.Combine(_factory.AttachmentsRoot, note.Id.ToString())).Length);
    }

    [Fact]
    public async Task AttachmentsOfANote_CannotExceedFiftyMegabytesTogether()
    {
        const long mb = 1024 * 1024;
        var note = await _notes.CreateAsync("Not", "");
        await _attachmentRepo.AddAsync(note.Id, "a.bin", "a.bin", 49 * mb);

        await Assert.ThrowsAsync<LimitReachedException>(() => _attachments.AttachBytesAsync(note.Id, "b.bin", new byte[mb + 1]));
        await Assert.ThrowsAsync<LimitReachedException>(() => _attachmentRepo.AddAsync(note.Id, "b.bin", "b.bin", mb + 1, enforceLimit: true));
        await _attachments.AttachBytesAsync(note.Id, "b.bin", new byte[mb]);

        // Restoring a backup goes around the limit so that nothing is lost.
        await _attachmentRepo.AddAsync(note.Id, "c.bin", "c.bin", 90 * mb);
        Assert.Equal(3, (await _attachmentRepo.GetByNoteIdAsync(note.Id)).Count);

        _attachments.UpdateMaxFileSizeMb(100);
        Assert.Equal(50, _attachments.MaxFileSizeMb);
    }

    [Fact]
    public async Task CustomTemplatesAndThemes_StopAtTwenty_ExceptWhenRestored()
    {
        int builtInTemplates = (await _templates.GetAllAsync()).Count;
        int builtInThemes = (await _themes.GetAllAsync()).Count;
        AppTheme Theme(int i) => new()
        {
            Name = $"Tema {i}", BgPrimaryHex = "#101010", BgPanelHex = "#111111", BgSurfaceHex = "#121212",
            AccentPrimaryHex = "#3B82F6", AccentSecondaryHex = "#3B82F6", TextPrimaryHex = "#FFFFFF", TextSecondaryHex = "#DDDDDD"
        };
        for (int i = 0; i < 20; i++)
        {
            await _templates.CreateAsync($"Şablon {i}", "Özel", "");
            await _themes.CreateAsync(Theme(i));
        }

        await Assert.ThrowsAsync<LimitReachedException>(() => _templates.CreateAsync("Fazla", "Özel", ""));
        await Assert.ThrowsAsync<LimitReachedException>(() => _themes.CreateAsync(Theme(20)));
        await _templates.CreateAsync("Yedekten", "Özel", "", enforceLimit: false);
        await _themes.CreateAsync(Theme(21), enforceLimit: false);

        Assert.Equal(builtInTemplates + 21, (await _templates.GetAllAsync()).Count);
        Assert.Equal(builtInThemes + 21, (await _themes.GetAllAsync()).Count);
    }

    // --- Text lengths

    [Fact]
    public void Shorten_CutsLongNames_WithoutSplittingAnEmoji()
    {
        Assert.Equal("kısa", CollectionLimits.Shorten("  kısa ", 60));
        Assert.Equal(new string('a', 60), CollectionLimits.Shorten(new string('a', 61), 60));
        Assert.Equal(new string('a', 59), CollectionLimits.Shorten(new string('a', 59) + "😀", 60));
    }

    [Fact]
    public async Task GeneratedNames_StayWithinTheirLimit()
    {
        var note = await _notes.CreateAsync(new string('b', 200), "gövde");
        var copy = await _notes.DuplicateAsync(note.Id);
        Assert.Equal(200, copy.Title.Length);
        Assert.EndsWith(" (Kopya)", copy.Title);

        using var vm = CreateMainViewModel();
        var warnings = new List<string>();
        vm.ShowWarningMessage = warnings.Add;
        await vm.InitializeAsync();
        await vm.OpenOrCreateWikiLinkAsync(new string('c', 201));
        Assert.Contains("200 karakter", Assert.Single(warnings));
        Assert.Null(await _notes.FindByTitleAsync(new string('c', 201)));
    }

    [Fact]
    public async Task MarkdownImport_RefusesTooLongNotes_AndShortensNames()
    {
        var fits = Path.Combine(_dir, "sigar.md");
        var tooLong = Path.Combine(_dir, "uzun.md");
        await File.WriteAllTextAsync(fits, $"---\ntitle: {new string('t', 250)}\nnotebook: {new string('k', 80)}\ntags: [{new string('e', 40)}]\n---\n" + new string('a', 20_000));
        await File.WriteAllTextAsync(tooLong, new string('a', 20_001));

        var notebooks = new NotebookRepository(_factory);
        var result = await new MarkdownImportService(_notes, notebooks, _tags).ImportMarkdownFilesAsync([fits, tooLong]);

        Assert.Equal((1, 1, 1), (result.ImportedCount, result.FailedCount, result.TooLongCount));
        var note = Assert.Single(await _notes.GetAllForExportAsync());
        Assert.Equal((200, 20_000), (note.Title.Length, note.Content.Length));
        Assert.Equal(60, Assert.Single(await notebooks.GetAllWithCountsAsync()).Name.Length);
        Assert.Equal(32, Assert.Single(await _tags.GetAllWithCountsAsync()).Name.Length);
    }

    [Fact]
    public Task Editor_RefusesTextThatDoesNotFit_AndTellsTheUser() => WpfTestHost.RunAsync(async () =>
    {
        using var errors = new WpfUiVerificationTests.BindingErrorCapture();
        using var vm = CreateMainViewModel();
        var warnings = new List<string>();
        vm.ShowWarningMessage = warnings.Add;
        await vm.InitializeAsync();
        var note = await _notes.CreateAsync("Uzun not", new string('a', 19_998));
        var window = new MainWindow(vm, _settings, _factory.DatabasePath)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        try
        {
            vm.ShowWarningMessage = warnings.Add;
            vm.Workspace.Editor.ShowWarningMessage = warnings.Add;
            await vm.OpenNoteByIdAsync(note.Id);
            window.UpdateLayout();
            var editor = Descendants<NoteEditorView>(window).Single();
            var box = (NoteTextEditor)editor.FindName("EditorTextBox");
            Assert.Equal(20_000, box.MaxLength);
            Assert.Equal(200, ((TextBox)editor.FindName("TitleTextBox")).MaxLength);
            Assert.Equal(32, ((TextBox)editor.FindName("NewTagTextBox")).MaxLength);
            Assert.Contains("19998 / 20000", vm.Workspace.Editor.LiveStatsText);

            box.CaretPosition = box.Document.ContentEnd;
            box.RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, "üç!"), false, DataFormats.UnicodeText));
            box.SelectAll();
            vm.Workspace.Editor.InsertSnippetCommand.Execute("Bold");
            Assert.Equal(new string('a', 19_998), vm.Workspace.Editor.Content);
            Assert.Equal(2, warnings.Count);
            Assert.All(warnings, w => Assert.Contains("20000 karakter", w));

            box.CaretPosition = box.Document.ContentEnd;
            box.RaiseEvent(new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, "ok"), false, DataFormats.UnicodeText));
            Assert.EndsWith("aok", vm.Workspace.Editor.Content);
            Assert.Equal(2, warnings.Count);
            Assert.Empty(errors.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    // --- Retention

    [Fact]
    public async Task Trash_IsEmptiedAfterThirtyDays_AndYoungerNotesStay()
    {
        var old = await CreateTrashedNoteAsync("Eski", TimeSpan.FromDays(31));
        await _attachments.AttachBytesAsync(old.Id, "a.txt", [1]);
        var young = await CreateTrashedNoteAsync("Yeni", TimeSpan.FromDays(29));
        var undated = await CreateTrashedNoteAsync("Tarihsiz", TimeSpan.Zero);
        await ExecuteAsync($"UPDATE Notes SET DeletedAt = NULL WHERE Id = {undated.Id};");
        var active = await _notes.CreateAsync("Etkin", "içerik");
        // Restored notes and stray dates on active notes must never be touched.
        await ExecuteAsync($"UPDATE Notes SET DeletedAt = '2020-01-01T00:00:00.0000000Z' WHERE Id = {active.Id};");

        using var retention = new RetentionService(_notes, _settings, _factory);
        IReadOnlyList<long>? announced = null;
        retention.TrashPurged += (_, ids) => announced = ids;
        await retention.RunAsync();

        Assert.Equal([old.Id], announced);
        Assert.Null(await _notes.GetByIdAsync(old.Id));
        Assert.False(Directory.Exists(Path.Combine(_factory.AttachmentsRoot, old.Id.ToString())));
        Assert.NotNull(await _notes.GetByIdAsync(young.Id));
        Assert.NotNull(await _notes.GetByIdAsync(undated.Id));
        Assert.NotNull(await _notes.GetByIdAsync(active.Id));
        Assert.Empty(await retention.RunAsync());
    }

    [Fact]
    public async Task Trash_IsKept_WhenTheUserTurnsAutoDeleteOff()
    {
        var old = await CreateTrashedNoteAsync("Eski", TimeSpan.FromDays(400));
        await _settings.SetAsync(RetentionService.TrashAutoDeleteKey, "false");
        using var retention = new RetentionService(_notes, _settings, _factory);

        Assert.Empty(await retention.RunAsync());
        Assert.NotNull(await _notes.GetByIdAsync(old.Id));
    }

    [Fact]
    public async Task OldSyncRecords_AreRemovedAfterNinetyDays()
    {
        var first = await _notes.CreateAsync("Bir", "");
        await _notes.PermanentDeleteAsync(first.Id);
        await ExecuteAsync("UPDATE SyncTombstones SET DeletedAtUtc = '2020-01-01T00:00:00.0000000Z'; UPDATE SyncOutbox SET CreatedAtUtc = '2020-01-01T00:00:00.0000000Z';");
        var second = await _notes.CreateAsync("İki", "");
        await _notes.PermanentDeleteAsync(second.Id);
        Assert.Equal(2, await CountAsync("SyncTombstones"));

        using var retention = new RetentionService(_notes, _settings, _factory);
        await retention.RunAsync();

        Assert.Equal(1, await CountAsync("SyncTombstones"));
        Assert.Equal(1, await CountAsync("SyncOutbox"));
    }

    [Theory]
    [InlineData(1000, 10)]
    [InlineData(55, 5)]
    [InlineData(5, 3)]
    public void AutoBackups_AreLimitedByCountAndTotalSize_ButTheNewestThreeStay(long maxBytes, int expected)
    {
        var folder = Path.Combine(_dir, "yedek");
        Directory.CreateDirectory(folder);
        for (int i = 0; i < 12; i++)
        {
            var file = Path.Combine(folder, $"Notum_AutoBackup_{i:00}.zip");
            File.WriteAllBytes(file, new byte[10]);
            File.SetCreationTimeUtc(file, new DateTime(2026, 1, 1).AddDays(i));
        }
        File.WriteAllBytes(Path.Combine(folder, "elle_alinan.zip"), new byte[10]);

        BackupService.PruneOldBackups(folder, maxBytes);

        var left = Directory.GetFiles(folder, "Notum_AutoBackup_*").Select(Path.GetFileName).Order().ToList();
        Assert.Equal(expected, left.Count);
        Assert.Equal("Notum_AutoBackup_11.zip", left[^1]);
        Assert.True(File.Exists(Path.Combine(folder, "elle_alinan.zip")));
    }

    [Fact]
    public Task Settings_ShowTheVersion_AndTurnTrashAutoDeleteOff() => WpfTestHost.RunAsync(async () =>
    {
        using var errors = new WpfUiVerificationTests.BindingErrorCapture();
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var settings = new SettingsViewModel(_settings, vm.ThemeRepository, vm.NotebookRepository, vm.TagRepository, _factory.DatabasePath, vm.LoadSettingsAsync);
        await settings.InitializeAsync();
        vm.Workspace.ArchiveSubFilter = ArchiveSubFilter.Trash;
        Assert.True(settings.TrashAutoDeleteEnabled);
        Assert.True(vm.Workspace.ShowTrashRetentionHint);
        Assert.Equal("30 gün sonra kalıcı silinir", vm.Workspace.TrashRetentionHint);

        var dialog = new SettingsDialog(settings)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        dialog.Show();
        try
        {
            dialog.UpdateLayout();
            Assert.Matches(@"^Sürüm \d+\.\d+\.\d+$", ((TextBlock)dialog.FindName("VersionText")).Text);
            var check = Descendants<CheckBox>(dialog).Single(c => (c.Content as string)?.Contains("30 gün") == true);
            check.IsChecked = false;
            await settings.SaveGeneralSettingsAsync();
        }
        finally
        {
            dialog.Close();
        }

        Assert.Equal("false", await _settings.GetAsync(RetentionService.TrashAutoDeleteKey));
        Assert.False(vm.Workspace.ShowTrashRetentionHint);
        Assert.Empty(errors.Errors);
    });

    [Fact]
    public async Task OpenNote_ClosesWhenItIsPurgedFromTheTrash()
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var old = await CreateTrashedNoteAsync("Eski", TimeSpan.FromDays(31));
        await vm.OpenNoteByIdAsync(old.Id);
        Assert.Equal(old.Id, vm.Workspace.Editor.CurrentNote?.Id);

        using var retention = new RetentionService(_notes, _settings, _factory);
        await vm.OnTrashPurgedAsync(await retention.RunAsync());

        Assert.NotEqual(old.Id, vm.Workspace.Editor.CurrentNote?.Id);
        Assert.DoesNotContain(vm.Workspace.Notes, n => n.Id == old.Id);
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(1400)]
    public Task TrashHint_IsFullyVisible_InANarrowList(double width) => WpfTestHost.RunAsync(async () =>
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        await CreateTrashedNoteAsync("Silinen", TimeSpan.FromDays(2));
        var window = new MainWindow(vm, _settings, _factory.DatabasePath)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, Width = width,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        try
        {
            vm.Sidebar.SelectFilterCommand.Execute(nameof(NavigationFilter.ArchiveTrash));
            vm.Workspace.ArchiveSubFilter = ArchiveSubFilter.Trash;
            await Task.Delay(300);
            window.UpdateLayout();
            var list = Descendants<NoteListView>(window).Single(l => l.IsVisible);
            var hint = (TextBlock)list.FindName("TrashRetentionText");
            Assert.True(hint.IsVisible);
            var box = hint.TransformToAncestor(list).TransformBounds(new Rect(hint.RenderSize));
            Assert.True(box.Right <= list.ActualWidth, $"Yazı {box.Right:F0} px'e uzanıyor, liste {list.ActualWidth:F0} px.");
            Assert.Equal(hint.DesiredSize.Width - hint.Margin.Left - hint.Margin.Right, hint.ActualWidth, 1.0);
        }
        finally
        {
            window.Close();
        }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}
