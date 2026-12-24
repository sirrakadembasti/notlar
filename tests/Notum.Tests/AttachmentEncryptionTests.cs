using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

/// <summary>Şifreli ek dosyasının biçimi.</summary>
public sealed class AttachmentVaultTests
{
    private const string Password = "GucluParola123!";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(AttachmentVault.ChunkSize)]
    [InlineData(2 * AttachmentVault.ChunkSize + 5)]
    public void EncryptedFile_OpensOnlyWhole_AndOnlyWithItsPassword(int size)
    {
        var plain = RandomNumberGenerator.GetBytes(size);
        var path = Path.Combine(Path.GetTempPath(), $"NotumEk_{Guid.NewGuid():N}{AttachmentVault.EncryptedExtension}");
        using var vault = new AttachmentVault(Password);
        using (var file = File.Create(path)) vault.Encrypt(new MemoryStream(plain), file);

        using var reopened = new AttachmentVault(Password);
        Assert.True(reopened.TryAddKeyOf(path));
        using (var stream = reopened.OpenDecrypted(path))
        using (var copy = new MemoryStream())
        {
            stream.CopyTo(copy);
            Assert.True(plain.AsSpan().SequenceEqual(copy.ToArray()));
        }
        using var stranger = new AttachmentVault("BaskaParola123!");
        Assert.False(stranger.TryAddKeyOf(path));

        var bytes = File.ReadAllBytes(path);
        File.Delete(path);
        foreach (var damaged in new[] { bytes[..^1], bytes[..^(size % AttachmentVault.ChunkSize + 28)], [.. bytes, 0], Flip(bytes, 90), Flip(bytes, bytes.Length - 1) })
        {
            Assert.ThrowsAny<CryptographicException>(() => reopened.Decrypt(new MemoryStream(damaged), Stream.Null));
        }

        static byte[] Flip(byte[] source, int index)
        {
            var copy = source.ToArray();
            copy[index] ^= 1;
            return copy;
        }
    }

    [Fact]
    public void ClosedVault_RefusesToWork_ButItsCopyStaysUsable()
    {
        var vault = new AttachmentVault(Password);
        var file = new MemoryStream();
        vault.Encrypt(new MemoryStream([1, 2, 3]), file);
        using var copy = vault.Clone();
        vault.Dispose();

        Assert.Throws<ObjectDisposedException>(() => vault.Encrypt(new MemoryStream([1]), new MemoryStream()));
        file.Position = 0;
        Assert.Throws<ObjectDisposedException>(() => vault.Decrypt(file, Stream.Null));
        file.Position = 0;
        var plain = new MemoryStream();
        copy.Decrypt(file, plain);
        Assert.Equal([1, 2, 3], plain.ToArray());
    }
}

/// <summary>Kilitli notların eklerinin şifrelenmesi, dönüştürülmesi, yedeklenmesi ve geri getirilmesi.</summary>
public sealed class AttachmentEncryptionTests : IDisposable
{
    private const string Password = "GucluParola123!";
    private const string Marker = "gizliekmarkerqzx";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"NotumEk_{Guid.NewGuid():N}");
    private readonly List<IDisposable> _owned = [];
    private readonly Store _store;

    /// <summary>Kendi klasöründe bağımsız bir Notum veritabanı.</summary>
    private sealed class Store
    {
        public required SqliteConnectionFactory Factory { get; init; }
        public required NoteRepository Notes { get; init; }
        public required AttachmentRepository Attachments { get; init; }
        public required SettingsRepository Settings { get; init; }
        public required AttachmentService Service { get; init; }
        public required BackupService Backup { get; init; }
        public required ExportService Export { get; init; }
        public required NoteEditorViewModel Editor { get; init; }
        public required MainViewModel Main { get; init; }
        public List<string> Warnings { get; } = [];
        public string[] Files => Directory.GetFiles(Factory.AttachmentsRoot, "*", SearchOption.AllDirectories);
        public string OpenedRoot => Path.Combine(Path.GetDirectoryName(Factory.DatabasePath)!, "acilan-ekler");
    }

    private sealed class InlineDispatcher : IDispatcherService
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task InvokeAsync(Func<Task> asyncAction) => asyncAction();
    }

    public AttachmentEncryptionTests() => _store = CreateStore("asil");

    public void Dispose()
    {
        foreach (var item in _owned) item.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private Store CreateStore(string name)
    {
        var factory = new SqliteConnectionFactory(Path.Combine(_dir, name, "notum.db"));
        new DatabaseInitializer(factory).Initialize(seedIfEmpty: false);
        var tags = new TagRepository(factory);
        var notes = new NoteRepository(factory, tags);
        var notebooks = new NotebookRepository(factory);
        var reminders = new ReminderRepository(factory);
        var settings = new SettingsRepository(factory);
        var themes = new ThemeRepository(factory);
        var attachments = new AttachmentRepository(factory);
        var service = new AttachmentService(factory, attachments) { Launch = _ => throw new InvalidOperationException("Test program açmamalı.") };
        var export = new ExportService(notes, notebooks, tags, reminders, settings, themes, attachments, new TemplateRepository(factory), factory);
        var backup = new BackupService(factory, export, settings);
        var autoSave = new AutoSaveService(60_000);
        var main = new MainViewModel(notes, notebooks, tags, reminders, attachments, settings, themes, autoSave, service, export, new InlineDispatcher());
        var store = new Store
        {
            Factory = factory, Notes = notes, Attachments = attachments, Settings = settings, Service = service, Backup = backup, Export = export,
            Main = main, Editor = main.Workspace.Editor
        };
        main.ShowWarningMessage = store.Warnings.Add;
        _owned.AddRange([main, service, backup, autoSave]);
        return store;
    }

    private string Source(string name, string text)
    {
        var path = Path.Combine(_dir, "kaynak", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>İki ekli, açık bir not.</summary>
    private async Task<Note> CreateNoteAsync(Store store)
    {
        var note = await store.Notes.CreateAsync("Plan", "Not metni");
        await store.Service.AttachFileAsync(note.Id, Source("rapor.txt", Marker + " rapor"));
        await store.Service.AttachFileAsync(note.Id, Source("liste.txt", Marker + " liste"));
        await store.Editor.LoadNoteAsync(note);
        return note;
    }

    /// <summary>1.6.0'ın bıraktığı durum: metin şifreli, ekler düz.</summary>
    private async Task<Note> CreateNoteLockedByOlderVersionAsync(Store store)
    {
        var note = await CreateNoteAsync(store);
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("Not metni", Password);
        await store.Notes.LockNoteAsync(note.Id, payload, salt, hash);
        await store.Editor.LoadNoteAsync(note);
        return note;
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static bool HasMarker(byte[] data) => data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Marker)) >= 0;

    private static void AssertNothingReadable(Store store)
    {
        Assert.NotEmpty(store.Files);
        Assert.All(store.Files, f =>
        {
            Assert.False(HasMarker(ReadShared(f)), f);
            Assert.DoesNotContain("rapor", Path.GetFileName(f));
        });
    }

    private static async Task AssertPlainAsync(Store store, long noteId)
    {
        var attachments = await store.Attachments.GetByNoteIdAsync(noteId);
        Assert.Equal(["liste.txt", "rapor.txt"], attachments.Select(a => a.FileName).Order());
        Assert.All(attachments, a =>
        {
            Assert.False(a.IsEncrypted);
            Assert.Equal($"{Marker} {Path.GetFileNameWithoutExtension(a.FileName)}", File.ReadAllText(store.Factory.ResolveAttachmentPath(a.StoredPath)));
        });
        Assert.Equal(attachments.Count, store.Files.Length);
    }

    private static string? ReadThroughEditor(Store store, string name)
    {
        using var stream = store.Editor.OpenImage("attachment:" + name);
        return stream is null ? null : new StreamReader(stream).ReadToEnd();
    }

    private static long Scalar(Store store, string sql)
    {
        using var conn = store.Factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static long LeftoverCount(Store store) => Scalar(store, "SELECT COUNT(*) FROM AttachmentLeftovers;");

    // --- Locking and unlocking

    [Fact]
    public async Task Locking_EncryptsFiles_UnlockingShowsThem_RemovingTheLockBringsThemBack()
    {
        var note = await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);

        AssertNothingReadable(_store);
        Assert.Equal(2, _store.Files.Length);
        Assert.Equal(0, LeftoverCount(_store));
        Assert.Null(ReadThroughEditor(_store, "rapor.txt"));

        Assert.False(await _store.Editor.UnlockWithPasswordAsync("YanlisParola123!"));
        _store.Warnings.Clear();
        Assert.True(await _store.Editor.UnlockWithPasswordAsync(Password));
        Assert.Equal(Marker + " rapor", ReadThroughEditor(_store, "rapor.txt"));
        await _store.Editor.AttachBytesAndInsertImageAsync("yeni.png", Encoding.UTF8.GetBytes(Marker + " yeni"));
        Assert.Equal(Marker + " yeni", ReadThroughEditor(_store, "yeni.png"));
        AssertNothingReadable(_store);
        Assert.All(await _store.Attachments.GetByNoteIdAsync(note.Id), a => Assert.Equal(a.FileName == "yeni.png" ? Marker.Length + 5 : Marker.Length + 6, a.FileSizeBytes));

        // Saving gives the text a new salt every time; the files must not depend on it.
        _store.Editor.Content = "Değişen metin";
        await _store.Editor.SaveNowAsync();
        _store.Editor.SealSessionImmediately();
        Assert.Null(ReadThroughEditor(_store, "rapor.txt"));
        Assert.True(await _store.Editor.UnlockWithPasswordAsync(Password));
        Assert.Equal(Marker + " liste", ReadThroughEditor(_store, "liste.txt"));

        await _store.Editor.RemoveAttachmentCommand.ExecuteAsync(_store.Editor.Attachments.Single(a => a.FileName == "yeni.png"));
        Assert.True(await _store.Editor.RemoveLockWithPasswordAsync(Password));
        await AssertPlainAsync(_store, note.Id);
        Assert.Equal("Değişen metin", (await _store.Notes.GetByIdAsync(note.Id))!.Content);
        Assert.Equal(Marker + " rapor", ReadThroughEditor(_store, "rapor.txt"));
        Assert.Equal(0, LeftoverCount(_store));
        Assert.Empty(_store.Warnings);
    }

    [Fact]
    public async Task RemovingTheLock_WorksWithoutOpeningTheNoteFirst()
    {
        var note = await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        Assert.True(await _store.Editor.RemoveLockWithPasswordAsync(Password));
        await AssertPlainAsync(_store, note.Id);
    }

    [Fact]
    public async Task TextTypedWhileFilesAreConverted_IsKept()
    {
        await CreateNoteAsync(_store);
        await _store.Factory.AttachmentGate.WaitAsync();
        var locking = _store.Editor.LockWithPasswordAsync(Password);
        _store.Editor.Content = "Son anda yazılan";
        _store.Factory.AttachmentGate.Release();
        await locking;
        Assert.True(await _store.Editor.UnlockWithPasswordAsync(Password));
        Assert.Equal("Son anda yazılan", _store.Editor.Content);

        await _store.Factory.AttachmentGate.WaitAsync();
        var removing = _store.Editor.RemoveLockWithPasswordAsync(Password);
        _store.Editor.Content = "Kilit kalkarken yazılan";
        _store.Factory.AttachmentGate.Release();
        Assert.True(await removing);
        Assert.Equal("Kilit kalkarken yazılan", (await _store.Notes.GetByIdAsync(_store.Editor.CurrentNote!.Id))!.Content);
    }

    [Fact]
    public async Task FileBeingWrittenByAnotherProgram_StopsTheLock_AndNothingChanges()
    {
        var note = await CreateNoteAsync(_store);
        using (new FileStream(_store.Files.Single(f => f.EndsWith("rapor.txt")), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            await _store.Editor.LockWithPasswordAsync(Password);
        }
        Assert.Contains("rapor.txt", Assert.Single(_store.Warnings));
        Assert.False(_store.Editor.IsNoteLocked);
        Assert.False((await _store.Notes.GetByIdAsync(note.Id))!.IsLocked);
        await AssertPlainAsync(_store, note.Id);
    }

    [Fact]
    public async Task DamagedFile_KeepsTheLock_UntilItIsRemoved()
    {
        var note = await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        var damaged = _store.Editor.Attachments.Single(a => a.FileName == "rapor.txt");
        var path = _store.Factory.ResolveAttachmentPath(damaged.StoredPath);
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 1;
        File.WriteAllBytes(path, bytes);

        Assert.True(await _store.Editor.UnlockWithPasswordAsync(Password));
        Assert.Null(ReadThroughEditor(_store, "rapor.txt"));
        Assert.Equal(Marker + " liste", ReadThroughEditor(_store, "liste.txt"));
        Assert.False(await _store.Editor.RemoveLockWithPasswordAsync(Password));
        Assert.Contains("rapor.txt", Assert.Single(_store.Warnings));
        Assert.True((await _store.Notes.GetByIdAsync(note.Id))!.IsLocked);
        AssertNothingReadable(_store);
        Assert.Equal(2, _store.Files.Length);

        await _store.Editor.RemoveAttachmentCommand.ExecuteAsync(damaged);
        Assert.True(await _store.Editor.RemoveLockWithPasswordAsync(Password));
        Assert.Equal("liste.txt", Path.GetFileName(Assert.Single(_store.Files)));
    }

    // --- Interruption

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailureBeforeTheCommit_LeavesTheOldFiles(bool encrypt)
    {
        var note = await CreateNoteAsync(_store);
        using var vault = new AttachmentVault(Password);
        if (!encrypt) await _store.Editor.LockWithPasswordAsync(Password);
        var before = _store.Files.ToDictionary(f => f, File.ReadAllBytes);
        int written = 0;

        Task Fail(IReadOnlyList<AttachmentFileChange> changes)
        {
            written = _store.Files.Length;
            throw new InvalidOperationException("kesinti");
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => encrypt
            ? _store.Service.EncryptAttachmentsAsync(note.Id, vault, Fail)
            : _store.Service.DecryptAttachmentsAsync(note.Id, vault, Fail));

        Assert.Equal(4, written);
        Assert.Equal(before.Keys.Order(), _store.Files.Order());
        Assert.All(before, f => Assert.Equal(f.Value, File.ReadAllBytes(f.Key)));
        Assert.Equal(0, LeftoverCount(_store));
    }

    [Fact]
    public async Task NextStart_RemovesOnlyListedFilesThatNoAttachmentUses()
    {
        var note = await CreateNoteAsync(_store);
        var used = (await _store.Attachments.GetByNoteIdAsync(note.Id))[0].StoredPath;
        var half = Path.Combine(note.Id.ToString(), "yarim" + AttachmentVault.EncryptedExtension);
        var unknown = Path.Combine(note.Id.ToString(), "bilinmeyen.txt");
        File.WriteAllText(Path.Combine(_store.Factory.AttachmentsRoot, half), "yarım");
        File.WriteAllText(Path.Combine(_store.Factory.AttachmentsRoot, unknown), "dokunma");
        var outside = Source("disarida.txt", "dokunma");
        foreach (var path in new[] { used, half, @"..\..\kaynak\disarida.txt" }) await AttachmentFileJournal.AddAsync(_store.Factory, path);

        await _store.Service.CleanUpLeftoversAsync();

        Assert.False(File.Exists(Path.Combine(_store.Factory.AttachmentsRoot, half)));
        Assert.True(File.Exists(Path.Combine(_store.Factory.AttachmentsRoot, unknown)));
        Assert.True(File.Exists(_store.Factory.ResolveAttachmentPath(used)));
        Assert.True(File.Exists(outside));
        Assert.Equal(0, LeftoverCount(_store));
    }

    [Fact]
    public async Task OldFileThatIsStillOpen_StaysListed_IsKeptOutOfBackups_AndIsDeletedLater()
    {
        await CreateNoteAsync(_store);
        var zip = Path.Combine(_dir, "yedek.zip");
        using (new FileStream(_store.Files.Single(f => f.EndsWith("rapor.txt")), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await _store.Editor.LockWithPasswordAsync(Password);
            Assert.True(_store.Editor.IsNoteLocked);
            Assert.Equal(1, LeftoverCount(_store));
            await _store.Backup.CreateFullZipBackupAsync(zip);
        }
        using (var archive = ZipFile.OpenRead(zip)) Assert.DoesNotContain(archive.Entries, e => e.Name == "rapor.txt");

        await _store.Service.CleanUpLeftoversAsync();
        Assert.Equal(2, _store.Files.Length);
        AssertNothingReadable(_store);
    }

    // --- Notes locked by older versions

    [Fact]
    public async Task NoteLockedByAnOlderVersion_IsConvertedOnTheFirstUnlock_AndTheUserIsRemindedOnce()
    {
        await CreateNoteLockedByOlderVersionAsync(_store);
        Assert.True(_store.Editor.HasUnprotectedAttachments);
        await _store.Main.RemindUnprotectedAttachmentsOnceAsync();
        await _store.Main.RemindUnprotectedAttachmentsOnceAsync();
        Assert.Contains("1 notun", Assert.Single(_store.Warnings));

        Assert.False(await _store.Editor.UnlockWithPasswordAsync("YanlisParola123!"));
        Assert.Contains(_store.Files, f => HasMarker(ReadShared(f)));

        Assert.True(await _store.Editor.UnlockWithPasswordAsync(Password));
        AssertNothingReadable(_store);
        Assert.Equal(Marker + " rapor", ReadThroughEditor(_store, "rapor.txt"));
        _store.Editor.SealSessionImmediately();
        Assert.False(_store.Editor.HasUnprotectedAttachments);
        Assert.Equal(0, await _store.Service.CountNotesAwaitingEncryptionAsync());
    }

    [Fact]
    public async Task EncryptedFileRestoredByAnOlderVersion_IsNotEncryptedTwice()
    {
        await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        var before = _store.Files.Order().ToList();
        Scalar(_store, "UPDATE Attachments SET IsEncrypted = 0; SELECT 1;");
        await _store.Editor.LoadNoteAsync(_store.Editor.CurrentNote);

        Assert.True(await _store.Editor.UnlockWithPasswordAsync(Password));
        Assert.Equal(before, _store.Files.Order());
        Assert.Equal(Marker + " rapor", ReadThroughEditor(_store, "rapor.txt"));
    }

    [Fact]
    public void OlderDatabase_GetsTheNewColumn()
    {
        Scalar(_store, "ALTER TABLE Attachments DROP COLUMN IsEncrypted; DROP TABLE AttachmentLeftovers; PRAGMA user_version = 7; SELECT 1;");
        new DatabaseInitializer(_store.Factory).Initialize(seedIfEmpty: false);
        Assert.Equal(0, Scalar(_store, "SELECT COUNT(*) FROM Attachments WHERE IsEncrypted = 1;"));
        Assert.Equal(0, LeftoverCount(_store));
        Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, Scalar(_store, "PRAGMA user_version;"));
    }

    [Fact]
    public async Task LockedNote_RefusesFilesWithoutItsKey()
    {
        var note = await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _store.Service.AttachFileAsync(note.Id, Source("gec.txt", Marker)));
        AssertNothingReadable(_store);
        Assert.Equal(2, _store.Files.Length);
    }

    // --- Other programs and printing

    [Fact]
    public async Task OpeningAFile_UsesAReadOnlyCopy_ThatDisappearsWithTheSession()
    {
        await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        await _store.Editor.UnlockWithPasswordAsync(Password);
        var opened = new List<string>();
        _store.Service.Launch = opened.Add;
        var attachment = _store.Editor.Attachments.Single(a => a.FileName == "rapor.txt");

        _store.Editor.OpenAttachmentCommand.Execute(attachment);
        Assert.Equal("rapor.txt", Path.GetFileName(opened[0]));
        Assert.Equal(Marker + " rapor", File.ReadAllText(opened[0]));
        Assert.True(File.GetAttributes(opened[0]).HasFlag(FileAttributes.ReadOnly));
        Assert.StartsWith(_store.OpenedRoot, opened[0]);

        using (new FileStream(opened[0], FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            _store.Editor.SealSessionImmediately();
            Assert.True(File.Exists(opened[0]));
        }
        _store.Service.CloseOpenedCopies();
        Assert.Empty(Directory.GetDirectories(_store.OpenedRoot));

        _store.Editor.OpenAttachmentCommand.Execute(attachment);
        Assert.Single(opened);
        Assert.Throws<UnauthorizedAccessException>(() => _store.Service.OpenAttachment(attachment));

        await _store.Editor.UnlockWithPasswordAsync(Password);
        _store.Editor.OpenAttachmentCommand.Execute(attachment);
        await _store.Editor.LoadNoteAsync(await _store.Notes.CreateAsync("Başka", ""));
        Assert.False(File.Exists(opened[1]));
        Assert.Empty(_store.Warnings);
    }

    [Fact]
    public async Task Printing_FinishesWithItsPictures_EvenIfTheNoteIsLockedMeanwhile()
    {
        await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        await _store.Editor.UnlockWithPasswordAsync(Password);
        _store.Editor.Content = "![resim](attachment:rapor.txt)";
        var printable = _store.Editor.CreatePrintableNote()!;
        _store.Editor.SealSessionImmediately();

        using var stream = printable.OpenImage!("attachment:rapor.txt");
        Assert.Equal(Marker + " rapor", new StreamReader(stream!).ReadToEnd());
        Assert.Null(_store.Editor.CreatePrintableNote());
    }

    // --- Backups

    [Fact]
    public async Task Backup_ContainsOnlyEncryptedFiles_AndTheyOpenAfterARestore()
    {
        await CreateNoteAsync(_store);
        await _store.Editor.LockWithPasswordAsync(Password);
        var zip = Path.Combine(_dir, "yeni.zip");
        await _store.Backup.CreateFullZipBackupAsync(zip);
        using (var archive = ZipFile.OpenRead(zip))
        {
            foreach (var entry in archive.Entries)
            {
                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                Assert.False(HasMarker(memory.ToArray()), entry.FullName);
            }
        }

        await _store.Backup.RestoreFromZipBackupAsync(zip);
        Assert.Equal(2, _store.Files.Length);

        var target = CreateStore("hedef");
        await target.Backup.RestoreFromZipBackupAsync(zip);
        await target.Editor.LoadNoteAsync((await target.Notes.GetAllForExportAsync()).Single());
        AssertNothingReadable(target);
        Assert.False(target.Editor.HasUnprotectedAttachments);
        Assert.True(await target.Editor.UnlockWithPasswordAsync(Password));
        Assert.Equal(Marker + " rapor", ReadThroughEditor(target, "rapor.txt"));
        Assert.True(await target.Editor.RemoveLockWithPasswordAsync(Password));
        await AssertPlainAsync(target, target.Editor.CurrentNote!.Id);
    }

    [Fact]
    public async Task BackupOfAnOlderVersion_IsRestored_AndItsFilesAreEncryptedOnTheFirstUnlock()
    {
        await CreateNoteLockedByOlderVersionAsync(_store);
        var zip = Path.Combine(_dir, "eski.zip");
        await _store.Backup.CreateFullZipBackupAsync(zip);
        RemoveNewFieldFromBackup(zip);

        var target = CreateStore("hedef");
        await target.Backup.RestoreFromZipBackupAsync(zip);
        await target.Editor.LoadNoteAsync((await target.Notes.GetAllForExportAsync()).Single());
        Assert.True(target.Editor.HasUnprotectedAttachments);
        Assert.True(await target.Editor.UnlockWithPasswordAsync(Password));
        AssertNothingReadable(target);
        Assert.Equal(Marker + " liste", ReadThroughEditor(target, "liste.txt"));

        // The same old backup over the converted note must not bring the readable files back.
        await target.Backup.RestoreFromZipBackupAsync(zip);
        Assert.Single(await target.Notes.GetAllForExportAsync());
        Assert.Equal(2, target.Files.Length);
        AssertNothingReadable(target);
    }

    private static void RemoveNewFieldFromBackup(string zip)
    {
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Update);
        var entry = archive.GetEntry("backup.json")!;
        JsonNode json;
        using (var stream = entry.Open()) json = JsonNode.Parse(stream)!;
        foreach (var attachment in json["Attachments"]!.AsArray()) Assert.True(attachment!.AsObject().Remove("IsEncrypted"));
        entry.Delete();
        using var writer = new StreamWriter(archive.CreateEntry("backup.json").Open());
        writer.Write(json.ToJsonString());
    }
}
