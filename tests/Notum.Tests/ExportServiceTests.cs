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

    public ExportServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumExportTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "export_src.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        var nbRepo = new NotebookRepository(_factory);
        var tagRepo = new TagRepository(_factory);
        var remRepo = new ReminderRepository(_factory);
        var setRepo = new SettingsRepository(_factory);

        _exportService = new ExportService(_noteRepo, nbRepo, tagRepo, remRepo, setRepo);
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

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
