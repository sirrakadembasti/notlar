using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

/// <summary>Biçimli editörün veritabanı tarafı: arama, tek seferlik yedek ve ayarlar.</summary>
public sealed class RichEditorDataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"NotumRich_{Guid.NewGuid():N}");
    private readonly SqliteConnectionFactory _factory;
    private readonly SettingsRepository _settings;

    public RichEditorDataTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "notum.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);
        _settings = new SettingsRepository(_factory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Search_FindsColouredText_ButNotTheFormattingTags()
    {
        var notes = new NoteRepository(_factory);
        var coloured = await notes.CreateAsync("Renkli", "Önemli <span style=\"color:#dc2626;font-size:18px\">top</span>lantı notu");
        var literal = await notes.CreateAsync("Ders", "CSS içinde color ve span anlatımı");

        Assert.Equal([coloured.Id], (await notes.SearchAdvancedAsync(freeText: "toplantı")).Select(n => n.Id));
        Assert.Equal([literal.Id], (await notes.SearchAdvancedAsync(freeText: "color")).Select(n => n.Id));
        Assert.Equal([literal.Id], (await notes.SearchAdvancedAsync(freeText: "span")).Select(n => n.Id));
        Assert.Empty(await notes.SearchAdvancedAsync(freeText: "18px"));
        Assert.Equal([coloured.Id], (await notes.SearchAdvancedAsync(freeText: "renkli")).Select(n => n.Id));
        Assert.Equal([coloured.Id], (await notes.SearchAdvancedAsync(freeText: "önemli notu")).Select(n => n.Id));
    }

    [Fact]
    public async Task FirstStartOfTheNewEditor_BacksUpExistingNotesOnce_AndResetsTheWindowSize()
    {
        Assert.Empty(Backups()); // A new database has nothing to protect.

        // An installation that was last used with an older version:
        var note = await new NoteRepository(_factory).CreateAsync("Eski not", "eski *metin*");
        await _settings.SetAsync("WindowWidth", "1600");
        await _settings.SetAsync("SplitListWidth", "300");
        using (var conn = _factory.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM AppSettings WHERE Key = 'RichEditorBackupDone';";
            cmd.ExecuteNonQuery();
        }

        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);
        var backup = Assert.Single(Backups());
        var copy = await new NoteRepository(new SqliteConnectionFactory(backup)).GetByIdAsync(note.Id);
        Assert.Equal("eski *metin*", copy!.Content);
        var settings = await _settings.GetAllAsync();
        Assert.False(settings.ContainsKey("WindowWidth"));
        Assert.Equal("300", settings["SplitListWidth"]);

        await _settings.SetAsync("WindowWidth", "1300");
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);
        Assert.Single(Backups());
        Assert.Equal("1300", await _settings.GetAsync("WindowWidth"));
    }

    [Fact]
    public void PictureAddress_OnlyResolvesToAnAttachmentOfTheNote()
    {
        var stored = Path.Combine("7", "gizli ad.png");
        Assert.True(_factory.TryResolveSafeAttachmentPath(stored, out var full));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, [1]);
        File.WriteAllBytes(Path.Combine(_dir, "disarida.png"), [1]);
        Attachment[] attachments =
        [
            new() { FileName = "ekran görüntüsü.png", StoredPath = stored },
            new() { FileName = "kacak.png", StoredPath = Path.Combine("..", "disarida.png") }
        ];

        string? Resolve(string? url) => ExportService.ResolveAttachmentImage(url, attachments, _factory);
        Assert.Equal(full, Resolve("attachment:ekran görüntüsü.png"));
        Assert.Equal(full, Resolve("attachment:ekran%20g%C3%B6r%C3%BCnt%C3%BCs%C3%BC.png"));
        Assert.Null(Resolve("attachment:kacak.png"));
        Assert.Null(Resolve("attachment:../disarida.png"));
        Assert.Null(Resolve("https://example.com/a.png"));
        Assert.Null(Resolve(null));
    }

    private string[] Backups() => Directory.GetFiles(_dir, "*.pre-editor-*.db", SearchOption.AllDirectories);
}
