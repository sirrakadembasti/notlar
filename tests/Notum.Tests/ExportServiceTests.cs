using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

public class ExportServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly ExportService _exportService;
    private readonly NoteRepository _noteRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;

    public ExportServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumExportTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "export_src.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        var nbRepo = new NotebookRepository(_factory);
        var tagRepo = new TagRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);

        _exportService = new ExportService(_noteRepo, nbRepo, tagRepo, _reminderRepo, _settingsRepo, _themeRepo);
    }

    [Fact]
    public async Task ExportMarkdown_WritesUtf8WithFrontmatter()
    {
        var mdPath = Path.Combine(_tempDir, "notes.md");
        await _exportService.ExportMarkdownAsync(mdPath);

        Assert.True(File.Exists(mdPath));
        var content = await File.ReadAllTextAsync(mdPath, Encoding.UTF8);
        Assert.Contains("Q2 Ürün Sunumu Taslağı", content);
        Assert.Contains("notebook:", content);
    }

    [Fact]
    public async Task ExportPdf_ProducesValidPdfHeaderWithTurkishContent()
    {
        var pdfPath = Path.Combine(_tempDir, "notes.pdf");
        await _exportService.ExportPdfAsync(pdfPath);

        Assert.True(File.Exists(pdfPath));
        var bytes = await File.ReadAllBytesAsync(pdfPath);
        Assert.True(bytes.Length > 1000);
        var header = Encoding.ASCII.GetString(bytes, 0, 5);
        Assert.Equal("%PDF-", header);
    }

    [Fact]
    public async Task ExportAndImportJson_RoundtripsIntoFreshDatabase()
    {
        var jsonPath = Path.Combine(_tempDir, "backup.json");
        await _exportService.ExportJsonAsync(jsonPath);
        Assert.True(File.Exists(jsonPath));

        // Fresh unseeded target database
        var targetFactory = new SqliteConnectionFactory(Path.Combine(_tempDir, "import_target.db"));
        new DatabaseInitializer(targetFactory).Initialize(seedIfEmpty: false);

        var targetExport = new ExportService(
            new NoteRepository(targetFactory),
            new NotebookRepository(targetFactory),
            new TagRepository(targetFactory),
            new ReminderRepository(targetFactory),
            new SettingsRepository(targetFactory));

        int imported = await targetExport.ImportJsonBackupAsync(jsonPath);
        Assert.Equal(6, imported);

        var importedNotes = await new NoteRepository(targetFactory).QueryNotesAsync(NavigationFilter.AllNotes);
        Assert.Equal(6, importedNotes.Count);
    }

    [Fact]
    public async Task ExportAndImportJson_PreservesRemindersArchivedTimestampsSettingsAndCustomThemes_AndAvoidsDuplicates()
    {
        var archivedNote = await _noteRepo.CreateAsync("Arşivli Yedek Notu", "Arşiv içeriği");
        await _noteRepo.SetArchivedAsync(archivedNote.Id, true);
        await _reminderRepo.CreateAsync(archivedNote.Id, "Arşiv Hatırlatıcısı", new DateTime(2026, 12, 25, 10, 30, 0));

        var customTheme = await _themeRepo.CreateAsync(new AppTheme
        {
            Name = "Yedek Özel Tema",
            BgPrimaryHex = "#10121A",
            BgPanelHex = "#161924",
            BgSurfaceHex = "#1D2230",
            AccentPrimaryHex = "#3B82F6",
            AccentSecondaryHex = "#8B5CF6",
            TextPrimaryHex = "#F8FAFC",
            TextSecondaryHex = "#94A3B8",
            IsLightTheme = false
        });
        await _settingsRepo.SetAsync("EditorFontSize", "18");
        await _settingsRepo.SetAsync("ActiveThemeId", customTheme.Id.ToString());

        var jsonPath = Path.Combine(_tempDir, "full_backup.json");
        await _exportService.ExportJsonAsync(jsonPath);

        var targetFactory = new SqliteConnectionFactory(Path.Combine(_tempDir, "full_target.db"));
        new DatabaseInitializer(targetFactory).Initialize(seedIfEmpty: false);

        var targetNoteRepo = new NoteRepository(targetFactory);
        var targetRemRepo = new ReminderRepository(targetFactory);
        var targetSettingsRepo = new SettingsRepository(targetFactory);
        var targetThemeRepo = new ThemeRepository(targetFactory);

        var targetExport = new ExportService(
            targetNoteRepo,
            new NotebookRepository(targetFactory),
            new TagRepository(targetFactory),
            targetRemRepo,
            targetSettingsRepo,
            targetThemeRepo);

        int firstImport = await targetExport.ImportJsonBackupAsync(jsonPath);
        Assert.Equal(7, firstImport);

        // Second import of the same backup must NOT duplicate existing notes
        int secondImport = await targetExport.ImportJsonBackupAsync(jsonPath);
        Assert.Equal(0, secondImport);

        var importedArchived = await targetNoteRepo.QueryNotesAsync(NavigationFilter.ArchiveTrash, archiveSubFilter: ArchiveSubFilter.Archived);
        var restoredArchived = Assert.Single(importedArchived, n => n.Title == "Arşivli Yedek Notu");
        Assert.True(Math.Abs((restoredArchived.CreatedAt - archivedNote.CreatedAt).TotalSeconds) <= 2);

        var restoredReminders = await targetRemRepo.GetByNoteIdAsync(restoredArchived.Id);
        Assert.Single(restoredReminders, r => r.Title == "Arşiv Hatırlatıcısı");

        Assert.Equal("18", await targetSettingsRepo.GetAsync("EditorFontSize"));
        var restoredTheme = (await targetThemeRepo.GetAllAsync()).FirstOrDefault(t => t.Name == "Yedek Özel Tema");
        Assert.NotNull(restoredTheme);
        Assert.Equal(restoredTheme!.Id.ToString(), await targetSettingsRepo.GetAsync("ActiveThemeId"));
    }

    [Fact]
    public async Task ExportJson_SingleNote_ScopesNotebooksRemindersAndSettings()
    {
        var single = (await _noteRepo.QueryNotesAsync(NavigationFilter.AllNotes)).First(n => n.HasReminder);
        var jsonPath = Path.Combine(_tempDir, "single.json");
        await _exportService.ExportJsonAsync(jsonPath, single);

        var raw = await File.ReadAllTextAsync(jsonPath, Encoding.UTF8);
        var dto = System.Text.Json.JsonSerializer.Deserialize<NotumBackupDto>(raw);
        Assert.NotNull(dto);
        Assert.Single(dto!.Notes);
        Assert.True(dto.Notebooks.Count <= 1);
        Assert.All(dto.Reminders, r => Assert.Equal(single.Id, r.NoteId));
        Assert.Empty(dto.Settings);
        Assert.Empty(dto.CustomThemes);
    }

    [Fact]
    public async Task ExportMarkdown_EscapesQuotesInNotebookAndTitle()
    {
        var nbRepo = new NotebookRepository(_factory);
        var quotedNb = await nbRepo.CreateAsync("Proje \"Alpha\" \\ v1", "#3B82F6");
        var note = await _noteRepo.CreateAsync("Başlık \"Test\"", "İçerik", quotedNb.Id);

        var mdPath = Path.Combine(_tempDir, "escaped.md");
        await _exportService.ExportMarkdownAsync(mdPath, note);
        var content = await File.ReadAllTextAsync(mdPath, Encoding.UTF8);

        Assert.Contains("title: \"Başlık \\\"Test\\\"\"", content);
        Assert.Contains("notebook: \"Proje \\\"Alpha\\\" \\\\ v1\"", content);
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
