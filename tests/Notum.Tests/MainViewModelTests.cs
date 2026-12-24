using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

public class MainViewModelTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly AutoSaveService _autoSave;
    private readonly MainViewModel _vm;

    public MainViewModelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "vm_test.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        var nbRepo = new NotebookRepository(_factory);
        var tagRepo = new TagRepository(_factory);
        var remRepo = new ReminderRepository(_factory);
        var attRepo = new AttachmentRepository(_factory);
        var setRepo = new SettingsRepository(_factory);
        var themeRepo = new ThemeRepository(_factory);
        _autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, attRepo);
        var expService = new ExportService(_noteRepo, nbRepo, tagRepo, remRepo, setRepo);

        _vm = new MainViewModel(_noteRepo, nbRepo, tagRepo, remRepo, attRepo, setRepo, themeRepo, _autoSave, attService, expService);
    }

    [Fact]
    public async Task Initialize_LoadsNotesNotebooksAndTagsInSidebar_AndDefaultsToSplitView()
    {
        await _vm.InitializeAsync();

        Assert.Equal(6, _vm.Workspace.Notes.Count);
        Assert.Equal(4, _vm.Sidebar.Notebooks.Count);
        Assert.True(_vm.Sidebar.TagCloud.Count >= 4);
        Assert.Equal(10, _autoSave.DelaySeconds);
        Assert.Equal(WorkspaceViewMode.SplitEditor, _vm.Workspace.ViewMode);
        Assert.True(_vm.Workspace.ShowSplitView);
        Assert.NotNull(_vm.Workspace.Editor.CurrentNote);
    }

    [Fact]
    public async Task SpellCheck_IsOnByDefault_AndRemembersBeingTurnedOff()
    {
        await _vm.InitializeAsync();
        Assert.True(_vm.Workspace.Editor.IsSpellCheckEnabled);

        _vm.Workspace.Editor.ToggleSpellCheckCommand.Execute(null);
        var settings = new SettingsRepository(_factory);
        for (int i = 0; i < 100 && await settings.GetAsync(ExportService.SpellCheckKey) != "false"; i++) await Task.Delay(20);
        Assert.Equal("false", await settings.GetAsync(ExportService.SpellCheckKey));

        await _vm.InitializeAsync();
        Assert.False(_vm.Workspace.Editor.IsSpellCheckEnabled);
    }

    [Fact]
    public async Task CreateEditSaveAndReopenNote_PreservesTitleContentAndNotebook()
    {
        await _vm.InitializeAsync();

        await _vm.CreateNewNoteAsync();
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.NotNull(_vm.Workspace.Editor.CurrentNote);
        var noteId = _vm.Workspace.Editor.CurrentNote!.Id;

        var targetNotebook = _vm.Workspace.Editor.AvailableNotebooks.First(n => n.Name == "İş");
        _vm.Workspace.Editor.Title = "Kalıcı Başlık";
        _vm.Workspace.Editor.Content = "Kalıcı içerik metni şğüöçı.";
        _vm.Workspace.Editor.SelectedNotebook = targetNotebook;

        // Pending 10s auto-save should not lose edits when saving or refreshing notebooks
        Assert.Equal(AutoSaveState.Pending, _autoSave.State);
        await _vm.SaveActiveNoteAsync();
        Assert.Equal(AutoSaveState.Saved, _autoSave.State);

        // Regression check: UpdateNotebooks must NOT wipe SelectedNotebook
        Assert.NotNull(_vm.Workspace.Editor.SelectedNotebook);
        Assert.Equal(targetNotebook.Id, _vm.Workspace.Editor.SelectedNotebook!.Id);

        // Close editor and reopen note from list
        await _vm.Workspace.Editor.CloseEditorCommand.ExecuteAsync(null);
        Assert.False(_vm.Workspace.IsEditorOpen);

        await _vm.OpenNoteByIdAsync(noteId);
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.Equal("Kalıcı Başlık", _vm.Workspace.Editor.Title);
        Assert.Equal("Kalıcı içerik metni şğüöçı.", _vm.Workspace.Editor.Content);
        Assert.Equal(targetNotebook.Id, _vm.Workspace.Editor.SelectedNotebook?.Id);

        var dbNote = await _noteRepo.GetByIdAsync(noteId);
        Assert.NotNull(dbNote);
        Assert.Equal("Kalıcı Başlık", dbNote!.Title);
        Assert.Equal(targetNotebook.Id, dbNote.NotebookId);
    }

    [Fact]
    public async Task NavigationAndViewSwitch_FlushesPendingEditsAndReturnsToList()
    {
        await _vm.InitializeAsync();

        // Startup is SplitEditor -> switch to Card list mode, open a note in full editor, then filter
        await _vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
        Assert.True(_vm.Workspace.ShowListOnly);

        var firstNote = _vm.Workspace.Notes[0];
        _vm.Workspace.OpenNoteCommand.Execute(firstNote);
        await Task.Delay(80);
        Assert.True(_vm.Workspace.IsEditorOpen);

        // Edit without manual save, then click Sidebar filter -> must flush and exit full editor
        _vm.Workspace.Editor.Title = "Otomatik Kaydedilen Başlık";
        _vm.Sidebar.SelectFilterCommand.Execute("Pinned");
        await Task.Delay(120);

        Assert.False(_vm.Workspace.IsEditorOpen);
        Assert.Equal("Sabitlenenler", _vm.StatsHeader.ViewTitle);

        var persisted = await _noteRepo.GetByIdAsync(firstNote.Id);
        Assert.Equal("Otomatik Kaydedilen Başlık", persisted?.Title);

        // Switch back to SplitEditor -> opens right editor automatically
        await _vm.Workspace.SwitchViewModeCommand.ExecuteAsync("SplitEditor");
        Assert.True(_vm.Workspace.ShowSplitView);
    }

    [Fact]
    public async Task SidebarTagFilter_FiltersNotesListAndClearsCleanly()
    {
        await _vm.InitializeAsync();

        var kodTag = _vm.Sidebar.TagCloud.First(t => t.Name == "kod");
        _vm.Sidebar.FilterByTagCommand.Execute(kodTag);
        await Task.Delay(100);

        Assert.Equal("kod", _vm.Sidebar.ActiveTagFilter);
        Assert.True(_vm.Workspace.HasActiveTagFilter);
        Assert.True(_vm.Workspace.Notes.Count < 6);
        Assert.All(_vm.Workspace.Notes, n => Assert.Contains(n.Tags, t => t.Name == "kod"));

        _vm.Workspace.ClearTagFilterCommand.Execute(null);
        await Task.Delay(100);

        Assert.False(_vm.Workspace.HasActiveTagFilter);
        Assert.Equal(6, _vm.Workspace.Notes.Count);
    }

    [Fact]
    public async Task QuickAddAndCommandPalette_CreateSearchAndOpenNotes()
    {
        await _vm.InitializeAsync();

        _vm.Workspace.QuickAddText = "Hızlı Eklenen Not";
        _vm.Workspace.SubmitQuickAddCommand.Execute(null);
        await Task.Delay(120);

        Assert.Contains(_vm.Workspace.Notes, n => n.Title == "Hızlı Eklenen Not");

        await _vm.ToggleCommandPaletteAsync();
        Assert.True(_vm.IsCommandPaletteOpen);

        await _vm.CommandPalette.RunSearchAsync("FTS5");
        Assert.Single(_vm.CommandPalette.Results);
        Assert.Contains("SQLite FTS5", _vm.CommandPalette.Results[0].Title);

        _vm.CommandPalette.ConfirmSelectionCommand.Execute(null);
        await Task.Delay(120);
        Assert.False(_vm.IsCommandPaletteOpen);
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.Contains("SQLite FTS5", _vm.Workspace.Editor.Title);
    }

    [Fact]
    public async Task Editor_TagsAttachmentsChecklistAndRapidLoad_WorkWithoutStaleState()
    {
        await _vm.InitializeAsync();

        var checklistNote = _vm.Workspace.Notes.First(n => n.HasChecklist);
        var otherNote = _vm.Workspace.Notes.First(n => n.Id != checklistNote.Id);

        // Rapid note switching: fire LoadNoteAsync(other) then immediately LoadNoteAsync(checklistNote)
        var t1 = _vm.Workspace.Editor.LoadNoteAsync(otherNote);
        var t2 = _vm.Workspace.Editor.LoadNoteAsync(checklistNote);
        await Task.WhenAll(t1, t2);
        Assert.Equal(checklistNote.Id, _vm.Workspace.Editor.CurrentNote?.Id);

        // Add & remove tag
        _vm.Workspace.Editor.NewTagText = "qa-test";
        await _vm.Workspace.Editor.AddTagCommand.ExecuteAsync(null);
        Assert.Contains(_vm.Workspace.Editor.Tags, t => t.Name == "qa-test");
        var addedTag = _vm.Workspace.Editor.Tags.First(t => t.Name == "qa-test");
        await _vm.Workspace.Editor.RemoveTagCommand.ExecuteAsync(addedTag);
        Assert.DoesNotContain(_vm.Workspace.Editor.Tags, t => t.Name == "qa-test");

        // Toggle checklist item
        int beforeDone = _vm.Workspace.Editor.ChecklistCompleted;
        int firstOpen = _vm.Workspace.Editor.Content.IndexOf("[ ]", StringComparison.Ordinal);
        _vm.Workspace.Editor.Content = _vm.Workspace.Editor.Content.Remove(firstOpen, 3).Insert(firstOpen, "[x]");
        _vm.Workspace.Editor.FlushContentAnalysisNow();
        Assert.Equal(beforeDone + 1, _vm.Workspace.Editor.ChecklistCompleted);

        // Attach & remove real temp file
        var sampleFile = Path.Combine(_tempDir, "sample.txt");
        await File.WriteAllTextAsync(sampleFile, "Merhaba Notum");
        await _vm.Workspace.Editor.AttachFileFromPathAsync(sampleFile);
        Assert.Single(_vm.Workspace.Editor.Attachments, a => a.FileName == "sample.txt");
        var att = _vm.Workspace.Editor.Attachments.First(a => a.FileName == "sample.txt");
        await _vm.Workspace.Editor.RemoveAttachmentCommand.ExecuteAsync(att);
        Assert.DoesNotContain(_vm.Workspace.Editor.Attachments, a => a.FileName == "sample.txt");
    }

    [Fact]
    public async Task SplitEditor_MoveToTrash_AdvancesToNextNoteInsteadOfKeepingDeletedNote()
    {
        await _vm.InitializeAsync();

        await _vm.Workspace.SwitchViewModeCommand.ExecuteAsync("SplitEditor");
        Assert.True(_vm.Workspace.ShowSplitView);
        var deletedId = _vm.Workspace.Editor.CurrentNote!.Id;

        await _vm.Workspace.Editor.MoveToTrashCommand.ExecuteAsync(null);
        await Task.Delay(120);

        Assert.True(_vm.Workspace.ShowSplitView);
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.NotNull(_vm.Workspace.Editor.CurrentNote);
        Assert.NotEqual(deletedId, _vm.Workspace.Editor.CurrentNote!.Id);
        Assert.Equal(_vm.Workspace.Editor.CurrentNote!.Id, _vm.Workspace.SelectedNote?.Id);
        Assert.DoesNotContain(_vm.Workspace.Notes, n => n.Id == deletedId);
    }

    [Fact]
    public async Task SplitEditor_ArchiveAndRestore_KeepsSplitViewAndUpdatesSelection()
    {
        await _vm.InitializeAsync();
        await _vm.Workspace.SwitchViewModeCommand.ExecuteAsync("SplitEditor");
        var archivedId = _vm.Workspace.Editor.CurrentNote!.Id;

        await _vm.Workspace.Editor.ToggleArchiveCommand.ExecuteAsync(null);
        await Task.Delay(120);

        Assert.True(_vm.Workspace.ShowSplitView);
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.NotNull(_vm.Workspace.SelectedNote);
        Assert.NotNull(_vm.Workspace.Editor.CurrentNote);
        Assert.NotEqual(archivedId, _vm.Workspace.Editor.CurrentNote!.Id);
        Assert.DoesNotContain(_vm.Workspace.Notes, n => n.Id == archivedId);

        // Switch to Archive view -> restore -> returns cleanly to next archived note or empty state while staying in SplitEditor
        _vm.Sidebar.SelectFilterCommand.Execute("ArchiveTrash");
        await Task.Delay(100);
        Assert.Contains(_vm.Workspace.Notes, n => n.Id == archivedId);
        Assert.Equal(archivedId, _vm.Workspace.Editor.CurrentNote?.Id);

        await _vm.Workspace.Editor.RestoreNoteCommand.ExecuteAsync(null);
        await Task.Delay(120);

        Assert.True(_vm.Workspace.ShowSplitView);
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.DoesNotContain(_vm.Workspace.Notes, n => n.Id == archivedId);
    }

    [Fact]
    public async Task TrashedNote_IsStrictlyReadOnly_AcrossAllEditorCommands()
    {
        await _vm.InitializeAsync();
        var target = _vm.Workspace.Notes[0];
        await _vm.OpenNoteByIdAsync(target.Id);
        await _vm.Workspace.Editor.MoveToTrashCommand.ExecuteAsync(null);
        await Task.Delay(100);

        // Open trashed note in Trash tab
        _vm.Sidebar.SelectFilterCommand.Execute("ArchiveTrash");
        await Task.Delay(80);
        _vm.Workspace.SwitchArchiveTabCommand.Execute("Trash");
        await Task.Delay(80);
        _vm.Workspace.OpenNoteCommand.Execute(_vm.Workspace.Notes.First(n => n.Id == target.Id));
        await Task.Delay(100);

        var editor = _vm.Workspace.Editor;
        Assert.True(editor.IsDeleted);
        Assert.False(editor.IsEditable);
        Assert.False(editor.ShowFormattingToolbar);

        bool wasPinned = editor.IsPinned;
        bool wasFav = editor.IsFavorite;
        int tagCountBefore = editor.Tags.Count;
        int attCountBefore = editor.Attachments.Count;
        bool reminderPrompted = false;
        bool toolbarInserted = false;
        bool duplicated = false;
        bool passwordPrompted = false;
        editor.AddReminderRequested += (_, _) => reminderPrompted = true;
        editor.ToolbarInsertRequested += (_, _) => toolbarInserted = true;
        editor.NoteDuplicated += (_, _) => duplicated = true;
        editor.RequestPasswordInput = (_, _) => { passwordPrompted = true; return "ShouldNotTrigger"; };

        var dummyFile = Path.Combine(_tempDir, "trashed_att.txt");
        await File.WriteAllTextAsync(dummyFile, "ignored");

        await editor.TogglePinCommand.ExecuteAsync(null);
        await editor.ToggleFavoriteCommand.ExecuteAsync(null);
        editor.NewTagText = "blocked-tag";
        await editor.AddTagCommand.ExecuteAsync(null);
        if (editor.Tags.Count > 0)
        {
            await editor.RemoveTagCommand.ExecuteAsync(editor.Tags[0]);
        }
        editor.InsertSnippetCommand.Execute("Bold");
        await editor.AttachFileFromPathAsync(dummyFile);
        await editor.AttachBytesAndInsertImageAsync("blocked.png", [1, 2, 3, 4]);
        await editor.DuplicateNoteCommand.ExecuteAsync(null);
        await editor.ToggleLockCommand.ExecuteAsync(null);
        editor.RequestAddReminderCommand.Execute(null);
        await editor.ToggleArchiveCommand.ExecuteAsync(null);

        Assert.Equal(wasPinned, editor.IsPinned);
        Assert.Equal(wasFav, editor.IsFavorite);
        Assert.Equal(tagCountBefore, editor.Tags.Count);
        Assert.Equal(attCountBefore, editor.Attachments.Count);
        Assert.False(reminderPrompted);
        Assert.False(toolbarInserted);
        Assert.False(duplicated);
        Assert.False(passwordPrompted);
        Assert.True(editor.IsDeleted);
    }

    [Fact]
    public async Task DestructiveActions_RespectConfirmActionHook()
    {
        await _vm.InitializeAsync();
        var note = _vm.Workspace.Notes[0];
        await _vm.OpenNoteByIdAsync(note.Id);
        await _vm.Workspace.Editor.MoveToTrashCommand.ExecuteAsync(null);
        await Task.Delay(100);

        // Open Trash and verify rejected confirmation prevents permanent delete & empty trash
        _vm.Sidebar.SelectFilterCommand.Execute("ArchiveTrash");
        await Task.Delay(80);
        _vm.Workspace.SwitchArchiveTabCommand.Execute("Trash");
        await Task.Delay(80);
        _vm.Workspace.OpenNoteCommand.Execute(_vm.Workspace.Notes.First(n => n.Id == note.Id));
        await Task.Delay(80);

        int confirmCount = 0;
        _vm.ConfirmAction = (_, _) => { confirmCount++; return false; };

        await _vm.Workspace.Editor.PermanentDeleteCommand.ExecuteAsync(null);
        Assert.NotNull(await _noteRepo.GetByIdAsync(note.Id));

        _vm.Workspace.EmptyTrashCommand.Execute(null);
        await Task.Delay(80);
        Assert.NotNull(await _noteRepo.GetByIdAsync(note.Id));
        Assert.Equal(2, confirmCount);

        // Accepting confirmation permanently deletes
        _vm.ConfirmAction = (_, _) => true;
        await _vm.Workspace.Editor.PermanentDeleteCommand.ExecuteAsync(null);
        Assert.Null(await _noteRepo.GetByIdAsync(note.Id));
    }

    [Fact]
    public async Task DeletingActiveFolderOrTagFromSettings_ClearsGhostFilterAndResetsHeader()
    {
        await _vm.InitializeAsync();

        var folder = _vm.Sidebar.Notebooks.First(n => n.Name == "İş");
        _vm.Sidebar.SelectNotebookCommand.Execute(folder);
        await Task.Delay(100);
        Assert.Equal(NavigationFilter.Notebook, _vm.Sidebar.ActiveFilter);
        Assert.Equal("İş", _vm.StatsHeader.ViewTitle);

        // Simulate deleting active folder via SettingsViewModel
        await _vm.NotebookRepository.DeleteAsync(folder.Id);
        await _vm.RefreshAllAsync(reloadEditor: false);

        Assert.Equal(NavigationFilter.AllNotes, _vm.Sidebar.ActiveFilter);
        Assert.Null(_vm.Sidebar.SelectedNotebook);
        Assert.Equal("Tüm Notlar", _vm.StatsHeader.ViewTitle);

        // Now select an active tag filter, then delete that tag
        var kodTag = _vm.Sidebar.TagCloud.First(t => t.Name == "kod");
        _vm.Sidebar.FilterByTagCommand.Execute(kodTag);
        await Task.Delay(100);
        Assert.Equal("kod", _vm.Workspace.ActiveTagFilter);

        await _vm.TagRepository.DeleteAsync(kodTag.Id);
        await _vm.RefreshAllAsync(reloadEditor: false);

        Assert.Null(_vm.Workspace.ActiveTagFilter);
        Assert.Equal(string.Empty, _vm.Sidebar.ActiveTagFilter);
        Assert.Equal(6, _vm.Workspace.Notes.Count);
    }

    private sealed class ThrowingAttachmentRepository : IAttachmentRepository
    {
        public Task<List<Attachment>> GetByNoteIdAsync(long noteId) => Task.FromResult(new List<Attachment>());
        public Task<List<Attachment>> GetAllForExportAsync() => Task.FromResult(new List<Attachment>());
        public Task<Attachment> AddAsync(long noteId, string fileName, string storedPath, long fileSizeBytes, bool enforceLimit = false, bool isEncrypted = false) =>
            throw new InvalidOperationException("Simulated DB insert failure");
        public Task DeleteAsync(long id) => Task.CompletedTask;
    }

    [Fact]
    public async Task AttachmentService_StoresRelativePath_CleansUpOnDbFailure_AndGuardsDangerousFiles()
    {
        var attRepo = new AttachmentRepository(_factory);
        var service = new AttachmentService(_factory, attRepo);
        var note = await _noteRepo.CreateAsync("Ek Testi", "İçerik");

        var sourceFile = Path.Combine(_tempDir, "notlar.txt");
        await File.WriteAllTextAsync(sourceFile, "Test verisi");

        var attached = await service.AttachFileAsync(note.Id, sourceFile);
        Assert.False(Path.IsPathRooted(attached.StoredPath));
        Assert.True(File.Exists(_factory.ResolveAttachmentPath(attached.StoredPath)));

        // When DB insert fails, copied attachment file must be rolled back from disk
        var failingService = new AttachmentService(_factory, new ThrowingAttachmentRepository());
        var temp2 = Path.Combine(_tempDir, "orphan.txt");
        await File.WriteAllTextAsync(temp2, "Rollback test");
        await Assert.ThrowsAsync<InvalidOperationException>(() => failingService.AttachFileAsync(note.Id, temp2));
        var noteFolder = Path.Combine(_factory.AttachmentsRoot, note.Id.ToString());
        Assert.False(File.Exists(Path.Combine(noteFolder, "orphan.txt")));

        // Missing file throws FileNotFoundException clearly
        Assert.Throws<FileNotFoundException>(() => service.OpenAttachment(new Attachment
        {
            FileName = "missing.txt",
            StoredPath = Path.Combine("999", "missing.txt")
        }));

        // Dangerous executable extension asks ConfirmOpenDangerousFile and aborts if rejected
        var exeFile = Path.Combine(_tempDir, "tool.exe");
        await File.WriteAllTextAsync(exeFile, "MZ");
        var exeAtt = await service.AttachFileAsync(note.Id, exeFile);
        bool promptCalled = false;
        service.ConfirmOpenDangerousFile = (_, _) => { promptCalled = true; return false; };
        service.OpenAttachment(exeAtt);
        Assert.True(promptCalled);
    }

    [Fact]
    public async Task CommandPaletteViewModel_Dispose_AndImmediateDispatcher_WorkCleanly()
    {
        var palette = new CommandPaletteViewModel(_noteRepo, new ImmediateDispatcherService());
        await palette.InitializeAsync();
        Assert.NotEmpty(palette.Results);

        palette.SearchQuery = "FTS5";
        for (int i = 0; i < 30 && palette.Results.Count != 1; i++)
        {
            await Task.Delay(50);
        }
        Assert.Single(palette.Results);

        palette.Dispose();
        palette.SearchQuery = "dispose sonrası";
        await Task.Delay(120);
    }

    [Fact]
    public async Task AppCompositionRoot_CreatesMainViewModelAndDisposesCleanly()
    {
        var rootDb = Path.Combine(_tempDir, "composition.db");
        using var root = AppCompositionRoot.Create(rootDb, new ImmediateDispatcherService());
        await root.MainViewModel.InitializeAsync();

        // A new installation carries no sample content.
        Assert.Empty(root.MainViewModel.Workspace.Notes);
        Assert.Empty(await root.MainViewModel.NotebookRepository.GetAllWithCountsAsync());
        Assert.Empty(await root.MainViewModel.TagRepository.GetAllWithCountsAsync());

        await root.MainViewModel.CreateNewNoteAsync();
        Assert.Single(root.MainViewModel.Workspace.Notes);
        Assert.NotNull(root.MainViewModel.Workspace.Editor.CurrentNote);
    }

    [Fact]
    public async Task NewNote_UsesNoneNotebookPlaceholder_AndEscapeClosesFullEditor()
    {
        await _vm.InitializeAsync();
        await _vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");

        await _vm.TriggerNewNoteShortcutCommand.ExecuteAsync(null);
        Assert.True(_vm.Workspace.ShowEditorOnly);
        Assert.Equal(NoteEditorViewModel.NoneNotebook.Id, _vm.Workspace.Editor.SelectedNotebook?.Id);
        Assert.Equal("Klasör Yok", _vm.Workspace.Editor.SelectedNotebook?.Name);

        await _vm.HandleEscapeCommand.ExecuteAsync(null);
        Assert.False(_vm.Workspace.IsEditorOpen);
        Assert.Null(_vm.Workspace.SelectedNote);
    }

    [Fact]
    public async Task FutureCalendarDate_CreateNewNote_AutoCreatesReminder_AndSwitchesToWithReminders()
    {
        await _vm.InitializeAsync();
        await _vm.OpenCalendarDateAsync(DateTime.Today.AddDays(10));
        Assert.True(_vm.IsCalendarViewOpen);

        int remindersBefore = _vm.Sidebar.RemindersCount;
        var futureDate = DateTime.Today.AddDays(10);
        await _vm.CalendarAgenda.SelectDateAndRefreshAsync(futureDate);
        await _vm.CreateNewNoteForDateAsync(futureDate);

        Assert.False(_vm.IsCalendarViewOpen);
        Assert.Equal(NavigationFilter.WithReminders, _vm.Sidebar.ActiveFilter);
        Assert.Equal("Hatırlatıcılı Notlar", _vm.StatsHeader.ViewTitle);
        Assert.True(_vm.Workspace.IsEditorOpen);
        Assert.Single(_vm.Workspace.Editor.Reminders, r => r.RemindAt.Date == futureDate);
        Assert.True(_vm.Sidebar.RemindersCount >= remindersBefore + 1);

        // Today / non-future date stays in normal AllNotes without creating an unsolicited reminder
        await _vm.OpenCalendarDateAsync(DateTime.Today);
        await _vm.CreateNewNoteForDateAsync(DateTime.Today);
        Assert.Equal(NavigationFilter.AllNotes, _vm.Sidebar.ActiveFilter);
        Assert.Empty(_vm.Workspace.Editor.Reminders);
    }

    [Fact]
    public async Task NewNote_UsesGhostPlaceholderTitle_AndSavesFallbackIfEmpty()
    {
        await _vm.InitializeAsync();
        await _vm.CreateNewNoteAsync();

        var noteId = _vm.Workspace.Editor.CurrentNote!.Id;
        // Ghost placeholder active in Editor.Title -> empty textbox so typing starts cleanly without prefix
        Assert.Equal(string.Empty, _vm.Workspace.Editor.Title);

        // Saving while empty preserves default placeholder title in DB
        await _vm.SaveActiveNoteAsync();
        var dbFallback = await _noteRepo.GetByIdAsync(noteId);
        Assert.Equal(NoteEditorViewModel.DefaultNewNoteTitle, dbFallback?.Title);

        // Typing first title saves exact user title
        _vm.Workspace.Editor.Title = "Toplantı Özeti";
        await _vm.SaveActiveNoteAsync();
        var dbCustom = await _noteRepo.GetByIdAsync(noteId);
        Assert.Equal("Toplantı Özeti", dbCustom?.Title);
    }

    [Fact]
    public async Task AttachmentSizeLimit_DefaultsTo3Mb_AndRespectsSettingsUpdate()
    {
        await _vm.InitializeAsync();
        await _vm.CreateNewNoteAsync();

        var largeFile = Path.Combine(_tempDir, "large_doc.bin");
        await File.WriteAllBytesAsync(largeFile, new byte[(int)(3.2 * 1024 * 1024)]);

        // Under default 3 MB limit, attaching a 3.2 MB file must fail clearly
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _vm.Workspace.Editor.AttachFileFromPathAsync(largeFile));

        // Increase limit via Settings (e.g., 5 MB) and reload settings -> attachment now succeeds
        await _vm.SettingsRepository.SetAsync("MaxAttachmentSizeMb", "5");
        await _vm.LoadSettingsAsync();

        await _vm.Workspace.Editor.AttachFileFromPathAsync(largeFile);
        Assert.Single(_vm.Workspace.Editor.Attachments, a => a.FileName == "large_doc.bin");
    }

    [Fact]
    public async Task SetNotes_UpdatesInPlace_WithoutCollectionReset()
    {
        await _vm.InitializeAsync();
        Assert.True(_vm.Workspace.Notes.Count >= 4);

        const string newTitle = "Yerinde Güncellenen Başlık";
        var targetNote = _vm.Workspace.Notes[1];

        // The list refresh after a save runs in the background, so wait for its change event instead of enumerating the live list.
        var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int resetEvents = 0;
        _vm.Workspace.Notes.CollectionChanged += (_, args) =>
        {
            if (args.NewItems?.OfType<Note>().Any(n => n.Id == targetNote.Id && n.Title == newTitle) == true)
            {
                updated.TrySetResult();
            }
            if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                resetEvents++;
            }
        };

        await _vm.OpenNoteByIdAsync(targetNote.Id);
        _vm.Workspace.Editor.Title = newTitle;
        await _vm.SaveActiveNoteAsync();

        await updated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, resetEvents);
    }

    [Fact]
    public async Task RefreshAllAsync_SkipsCalendarRefreshWhenClosed_AndRefreshesOnOpen()
    {
        await _vm.InitializeAsync();
        Assert.False(_vm.IsCalendarViewOpen);
        Assert.Empty(_vm.CalendarAgenda.Days);

        await _vm.CreateNewNoteAsync();
        _vm.Workspace.Editor.Title = "Takvimde Görünecek Not";
        await _vm.SaveActiveNoteAsync();
        Assert.Empty(_vm.CalendarAgenda.Days);

        await _vm.OpenCalendarDateAsync(DateTime.Today);
        Assert.True(_vm.IsCalendarViewOpen);
        Assert.Equal(42, _vm.CalendarAgenda.Days.Count);
        Assert.Contains(_vm.CalendarAgenda.SelectedDayNotes, n => n.Title == "Takvimde Görünecek Not");
    }

    public void Dispose()
    {
        _autoSave.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
