using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

public sealed class CollectionLimitTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "notum_limits_" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;
    private readonly TagRepository _tags;
    private readonly NoteRepository _notes;
    private readonly NotebookRepository _notebooks;

    public CollectionLimitTests()
    {
        Directory.CreateDirectory(_dir);
        (_factory, _notes, _notebooks, _tags) = CreateStore("notum.db");
    }

    private (SqliteConnectionFactory, NoteRepository, NotebookRepository, TagRepository) CreateStore(string file)
    {
        var folder = Path.Combine(_dir, Path.GetFileNameWithoutExtension(file));
        Directory.CreateDirectory(folder);
        var factory = new SqliteConnectionFactory(Path.Combine(folder, file));
        new DatabaseInitializer(factory).Initialize(seedIfEmpty: false);
        var tags = new TagRepository(factory);
        return (factory, new NoteRepository(factory, tags), new NotebookRepository(factory), tags);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private async Task FillAsync()
    {
        for (int i = 0; i < 10; i++)
        {
            await _notebooks.CreateAsync($"Klasör {i}", "#3B82F6");
            await _tags.CreateAsync($"etiket{i}", "#3B82F6");
        }
    }

    [Fact]
    public async Task EleventhFolder_IsRefused_UntilOneIsDeleted()
    {
        await FillAsync();

        var error = await Assert.ThrowsAsync<LimitReachedException>(() => _notebooks.CreateAsync("Fazla", "#3B82F6"));
        Assert.Contains("10 klasör", error.Message);
        var all = await _notebooks.GetAllWithCountsAsync();
        Assert.Equal(10, all.Count);

        await _notebooks.UpdateAsync(all[0].Id, "Yeni ad", "#3B82F6");
        await _notebooks.DeleteAsync(all[0].Id);
        Assert.True((await _notebooks.CreateAsync("Fazla", "#3B82F6")).Id > 0);
    }

    [Fact]
    public async Task EleventhTag_IsRefusedEverywhere_ButExistingTagsStillWork()
    {
        await FillAsync();
        var note = await _notes.CreateAsync("Not", "");

        await Assert.ThrowsAsync<LimitReachedException>(() => _tags.CreateAsync("fazla", "#3B82F6"));
        await Assert.ThrowsAsync<LimitReachedException>(() => _tags.AddTagToNoteAsync(note.Id, "fazla"));
        await Assert.ThrowsAsync<LimitReachedException>(() => _tags.BulkAddTagToNotesAsync([note.Id], "fazla"));

        Assert.Equal("etiket3", Assert.Single(await _tags.AddTagToNoteAsync(note.Id, "#Etiket3")).Name);
        Assert.Equal(["fazla"], await _tags.SetNoteTagsAsync(note.Id, ["fazla", "etiket4"]));
        Assert.Equal("etiket4", Assert.Single(await _tags.GetByNoteIdAsync(note.Id)).Name);
        Assert.Equal(10, (await _tags.GetAllWithCountsAsync()).Count);
    }

    [Fact]
    public async Task MarkdownImport_KeepsTheNotes_AndReportsWhatDidNotFit()
    {
        await FillAsync();
        var file = Path.Combine(_dir, "a.md");
        await File.WriteAllTextAsync(file, "---\ntitle: İçe aktarılan\nnotebook: Fazla\ntags: [etiket1, fazla]\n---\ngövde");

        var result = await new MarkdownImportService(_notes, _notebooks, _tags).ImportMarkdownFilesAsync([file]);

        Assert.Equal((1, 0), (result.ImportedCount, result.FailedCount));
        Assert.Equal(["Fazla"], result.SkippedNotebooks);
        Assert.Equal(["fazla"], result.SkippedTags);
        var note = (await _notes.FindByTitleAsync("İçe aktarılan"))!;
        Assert.Null(note.NotebookId);
        Assert.Equal("etiket1", Assert.Single(await _tags.GetByNoteIdAsync(note.Id)).Name);
    }

    [Fact]
    public async Task RestoringABackup_NeverDropsFoldersOrTags()
    {
        await FillAsync();
        var folder = (await _notebooks.GetAllWithCountsAsync())[0];
        var note = await _notes.CreateAsync("Yedekteki not", "içerik", folder.Id);
        await _tags.AddTagToNoteAsync(note.Id, "etiket7");
        var path = Path.Combine(_dir, "yedek.json");
        await new ExportService(_notes, _notebooks, _tags, new ReminderRepository(_factory), new SettingsRepository(_factory)).ExportJsonAsync(path);

        // The target already has ten folders and ten tags of its own.
        var (factory, notes, notebooks, tags) = CreateStore("hedef.db");
        for (int i = 0; i < 10; i++)
        {
            await notebooks.CreateAsync($"Başka {i}", "#3B82F6");
            await tags.CreateAsync($"baska{i}", "#3B82F6");
        }
        await new ExportService(notes, notebooks, tags, new ReminderRepository(factory), new SettingsRepository(factory)).ImportJsonBackupAsync(path);

        var restored = (await notes.FindByTitleAsync("Yedekteki not"))!;
        Assert.Equal(folder.Name, (await notebooks.GetAllWithCountsAsync()).Single(n => n.Id == restored.NotebookId).Name);
        Assert.Equal("etiket7", Assert.Single(await tags.GetByNoteIdAsync(restored.Id)).Name);
        await Assert.ThrowsAsync<LimitReachedException>(() => notebooks.CreateAsync("Fazla", "#3B82F6"));
    }

    [Fact]
    public async Task TheUser_IsToldWhyNothingWasAdded()
    {
        await FillAsync();
        var note = await _notes.CreateAsync("Not", "");
        var reminders = new ReminderRepository(_factory);
        var settings = new SettingsRepository(_factory);
        var attachments = new AttachmentRepository(_factory);
        using var autoSave = new AutoSaveService(10_000);
        using var vm = new MainViewModel(_notes, _notebooks, _tags, reminders, attachments, settings, new ThemeRepository(_factory), autoSave,
            new AttachmentService(_factory, attachments), new ExportService(_notes, _notebooks, _tags, reminders, settings));
        var warnings = new List<string>();
        bool dialogOpened = false;
        vm.ShowWarningMessage = warnings.Add;
        vm.ShowNotebookDialog = (_, _) =>
        {
            dialogOpened = true;
            return Task.FromResult((false, string.Empty, string.Empty));
        };
        await vm.InitializeAsync();
        await vm.OpenNoteByIdAsync(note.Id);

        vm.Workspace.Editor.NewTagText = "fazla";
        await vm.Workspace.Editor.AddTagCommand.ExecuteAsync(null);
        await vm.BulkTagNotesAsync([note.Id], "fazla");
        vm.Sidebar.AddNotebookCommand.Execute(null);
        await Task.Delay(100);

        Assert.Equal(3, warnings.Count);
        Assert.Contains("10 farklı etiket", warnings[0]);
        Assert.Contains("10 farklı etiket", warnings[1]);
        Assert.Contains("10 klasör", warnings[2]);
        Assert.False(dialogOpened);
        Assert.Equal("fazla", vm.Workspace.Editor.NewTagText);
    }
}
