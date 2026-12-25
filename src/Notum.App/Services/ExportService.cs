using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class NotumBackupDto
{
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public string AppVersion { get; set; } = "2.0";
    public List<Notebook> Notebooks { get; set; } = [];
    public List<Note> Notes { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];
    public List<Attachment> Attachments { get; set; } = [];
    public List<NoteTemplate> CustomTemplates { get; set; } = [];
    public List<AppTheme> CustomThemes { get; set; } = [];
    public Dictionary<string, string> Settings { get; set; } = [];
}

public class ExportService : IExportService
{
    public const string SpellCheckKey = "SpellCheckEnabled";
    public const long MaxImportJsonBytes = 50L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<string> RestorableSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "EditorFontSize",
        "EditorFontFamily",
        SpellCheckKey,
        ViewModels.UpdateViewModel.AutoCheckKey,
        "AutoSaveDelayMs",
        "MaxAttachmentSizeMb",
        "DefaultViewMode",
        "DefaultSortOption",
        "MinimizeToTray",
        "AutoBackupEnabled",
        RetentionService.TrashAutoDeleteKey,
        "AutoBackupIntervalHours",
        ShortcutMap.SettingKey
    };

    private static readonly HashSet<string> ExportableSettingKeys = new(RestorableSettingKeys, StringComparer.OrdinalIgnoreCase)
    {
        "ActiveThemeId"
    };

    private readonly INoteRepository _noteRepo;
    private readonly INotebookRepository _notebookRepo;
    private readonly ITagRepository _tagRepo;
    private readonly IReminderRepository _reminderRepo;
    private readonly ISettingsRepository _settingsRepo;
    private readonly IThemeRepository? _themeRepo;
    private readonly IAttachmentRepository? _attachmentRepo;
    private readonly ITemplateRepository? _templateRepo;
    private readonly SqliteConnectionFactory? _connectionFactory;

    public ExportService(
        INoteRepository noteRepo,
        INotebookRepository notebookRepo,
        ITagRepository tagRepo,
        IReminderRepository reminderRepo,
        ISettingsRepository settingsRepo,
        IThemeRepository? themeRepo = null,
        IAttachmentRepository? attachmentRepo = null,
        ITemplateRepository? templateRepo = null,
        SqliteConnectionFactory? connectionFactory = null)
    {
        _noteRepo = noteRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
        _reminderRepo = reminderRepo;
        _settingsRepo = settingsRepo;
        _themeRepo = themeRepo;
        _attachmentRepo = attachmentRepo;
        _templateRepo = templateRepo;
        _connectionFactory = connectionFactory;
    }

    private static string EscapeYaml(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n");

    public async Task ExportMarkdownAsync(string filePath, Note? singleNote = null)
    {
        var notes = singleNote is not null
            ? [singleNote]
            : await _noteRepo.GetAllForExportAsync();
        await ExportMarkdownNotesAsync(filePath, notes);
    }

    public async Task ExportMarkdownNotesAsync(string filePath, IEnumerable<Note> notesToExport)
    {
        var notes = notesToExport.ToList();
        var sb = new StringBuilder();
        for (int i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            if (i > 0)
            {
                sb.AppendLine();
                sb.AppendLine("---");
                sb.AppendLine();
            }

            sb.AppendLine("---");
            sb.AppendLine($"title: \"{EscapeYaml(note.Title)}\"");
            if (!string.IsNullOrWhiteSpace(note.NotebookName))
            {
                sb.AppendLine($"notebook: \"{EscapeYaml(note.NotebookName)}\"");
            }
            if (note.Tags.Count > 0)
            {
                sb.AppendLine($"tags: [{string.Join(", ", note.Tags.Select(t => $"\"{EscapeYaml(t.Name)}\""))}]");
            }
            sb.AppendLine($"created: {note.CreatedAt:O}");
            sb.AppendLine($"updated: {note.UpdatedAt:O}");
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine($"# {note.Title}");
            sb.AppendLine();
            sb.AppendLine(note.IsLocked ? L.T("[🔒 Şifreli not — içerik dışa aktarımda gizlendi]") : note.Content);
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public Task ExportJsonAsync(string filePath, Note? singleNote = null) =>
        ExportJsonInternalAsync(filePath, singleNote, _attachmentRepo, _templateRepo);

    internal Task ExportJsonForBackupAsync(
        string filePath,
        IAttachmentRepository? attachmentRepoOverride,
        ITemplateRepository? templateRepoOverride) =>
        ExportJsonInternalAsync(
            filePath,
            singleNote: null,
            attachmentRepoOverride ?? _attachmentRepo,
            templateRepoOverride ?? _templateRepo);

    private async Task ExportJsonInternalAsync(
        string filePath,
        Note? singleNote,
        IAttachmentRepository? effectiveAttRepo,
        ITemplateRepository? effectiveTemplateRepo)
    {
        NotumBackupDto backup;
        if (singleNote is not null)
        {
            var notebooks = singleNote.NotebookId.HasValue
                ? (await _notebookRepo.GetAllWithCountsAsync()).Where(n => n.Id == singleNote.NotebookId.Value).ToList()
                : [];
            var attachments = effectiveAttRepo is not null
                ? await effectiveAttRepo.GetByNoteIdAsync(singleNote.Id)
                : [];
            backup = new NotumBackupDto
            {
                ExportedAt = DateTime.Now,
                Notebooks = notebooks,
                Notes = [singleNote],
                Reminders = await _reminderRepo.GetByNoteIdAsync(singleNote.Id),
                Attachments = attachments,
                CustomTemplates = [],
                CustomThemes = [],
                Settings = []
            };
        }
        else
        {
            var customThemes = _themeRepo is not null
                ? (await _themeRepo.GetAllAsync()).Where(t => !t.IsBuiltIn).ToList()
                : [];
            var attachments = effectiveAttRepo is not null
                ? await effectiveAttRepo.GetAllForExportAsync()
                : [];
            var customTemplates = effectiveTemplateRepo is not null
                ? (await effectiveTemplateRepo.GetAllAsync()).Where(t => !t.IsBuiltIn).ToList()
                : [];
            var allSettings = await _settingsRepo.GetAllAsync();
            var safeExportSettings = allSettings
                .Where(kv => ExportableSettingKeys.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

            backup = new NotumBackupDto
            {
                ExportedAt = DateTime.Now,
                Notebooks = await _notebookRepo.GetAllWithCountsAsync(),
                Notes = await _noteRepo.GetAllForExportAsync(),
                Reminders = await _reminderRepo.GetAllForExportAsync(),
                Attachments = attachments,
                CustomTemplates = customTemplates,
                CustomThemes = customThemes,
                Settings = safeExportSettings
            };
        }

        var json = JsonSerializer.Serialize(backup, JsonOptions);
        await File.WriteAllTextAsync(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public Task<int> ImportJsonBackupAsync(string filePath) =>
        ImportJsonBackupAsync(
            filePath,
            extractedAttachmentsDir: null,
            targetFactory: null,
            targetAttachmentRepo: null,
            targetTemplateRepo: null);

    internal async Task<int> ImportJsonBackupAsync(
        string filePath,
        string? extractedAttachmentsDir,
        SqliteConnectionFactory? targetFactory,
        IAttachmentRepository? targetAttachmentRepo,
        ITemplateRepository? targetTemplateRepo,
        long maxJsonBytes = MaxImportJsonBytes)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException(L.T("Yedek dosyası bulunamadı."), filePath);
        }

        if (new FileInfo(filePath).Length > maxJsonBytes)
        {
            throw new InvalidDataException(L.F($"JSON yedek dosyası izin verilen maksimum boyutu ({maxJsonBytes / (1024 * 1024)} MB) aşıyor."));
        }

        NotumBackupDto? backup;
        await using (var fs = File.OpenRead(filePath))
        {
            backup = await JsonSerializer.DeserializeAsync<NotumBackupDto>(fs, JsonOptions);
        }
        if (backup is null)
        {
            return 0;
        }

        var existingNotebooks = await _notebookRepo.GetAllWithCountsAsync();
        var notebookIdMap = new Dictionary<long, long>();
        foreach (var nb in backup.Notebooks)
        {
            if (string.IsNullOrWhiteSpace(nb.Name)) continue;
            var match = existingNotebooks.FirstOrDefault(x => x.Name.Equals(nb.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                var color = ThemeService.TryNormalizeHexColor(nb.ColorHex, out var norm) ? norm : "#3B82F6";
                match = await _notebookRepo.CreateAsync(nb.Name, color, enforceLimit: false);
                existingNotebooks.Add(match);
            }
            notebookIdMap[nb.Id] = match.Id;
        }

        var existingNotes = await _noteRepo.GetAllForExportAsync();
        var noteIdMap = new Dictionary<long, long>();
        int importedCount = 0;

        foreach (var note in backup.Notes)
        {
            long? mappedNbId = null;
            if (note.NotebookId.HasValue && notebookIdMap.TryGetValue(note.NotebookId.Value, out var newId))
            {
                mappedNbId = newId;
            }

            var cleanTitle = string.IsNullOrWhiteSpace(note.Title) ? L.T("Adsız Not") : note.Title.Trim();
            var noteContent = note.Content ?? string.Empty;
            var duplicate = existingNotes.FirstOrDefault(x =>
                string.Equals(x.Title, cleanTitle, StringComparison.Ordinal)
                && string.Equals(x.Content, noteContent, StringComparison.Ordinal)
                && x.IsArchived == note.IsArchived
                && x.IsLocked == note.IsLocked
                && Math.Abs((x.CreatedAt - note.CreatedAt).TotalSeconds) <= 2.0);

            if (duplicate is not null)
            {
                noteIdMap[note.Id] = duplicate.Id;
                continue;
            }

            var created = await _noteRepo.ImportNoteAsync(note, mappedNbId);
            if (note.Tags.Count > 0)
            {
                await _tagRepo.SetNoteTagsAsync(created.Id, note.Tags.Select(t => t.Name), enforceLimit: false);
            }
            existingNotes.Add(created);
            noteIdMap[note.Id] = created.Id;
            importedCount++;
        }

        foreach (var reminder in backup.Reminders)
        {
            if (!noteIdMap.TryGetValue(reminder.NoteId, out var targetNoteId))
            {
                continue;
            }
            var existingReminders = await _reminderRepo.GetByNoteIdAsync(targetNoteId);
            bool exists = existingReminders.Any(r =>
                string.Equals(r.Title, reminder.Title?.Trim(), StringComparison.Ordinal)
                && Math.Abs((r.RemindAt - reminder.RemindAt).TotalSeconds) <= 2.0);
            if (!exists)
            {
                await _reminderRepo.ImportReminderAsync(targetNoteId, reminder);
            }
        }

        var effectiveTemplateRepo = targetTemplateRepo ?? _templateRepo;
        if (effectiveTemplateRepo is not null && backup.CustomTemplates.Count > 0)
        {
            var existingTemplates = await effectiveTemplateRepo.GetAllAsync();
            foreach (var template in backup.CustomTemplates)
            {
                if (template.IsBuiltIn || string.IsNullOrWhiteSpace(template.Name)) continue;
                var cleanName = template.Name.Trim();
                if (existingTemplates.Any(t => t.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var createdTemplate = await effectiveTemplateRepo.CreateAsync(cleanName, template.Category, template.Content, enforceLimit: false);
                existingTemplates.Add(createdTemplate);
            }
        }

        var effectiveAttRepo = targetAttachmentRepo ?? _attachmentRepo;
        var effectiveFactory = targetFactory ?? _connectionFactory;
        if (effectiveAttRepo is not null
            && effectiveFactory is not null
            && backup.Attachments.Count > 0
            && !string.IsNullOrWhiteSpace(extractedAttachmentsDir)
            && Directory.Exists(extractedAttachmentsDir))
        {
            var extractedRootFull = Path.GetFullPath(extractedAttachmentsDir);
            var extractedRootWithSep = Path.TrimEndingDirectorySeparator(extractedRootFull) + Path.DirectorySeparatorChar;
            var attRootFull = Path.GetFullPath(effectiveFactory.AttachmentsRoot);
            var attRootWithSep = Path.TrimEndingDirectorySeparator(attRootFull) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(attRootFull);

            var existingAttCache = new Dictionary<long, List<Attachment>>();
            foreach (var att in backup.Attachments)
            {
                if (!noteIdMap.TryGetValue(att.NoteId, out var targetNoteId))
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(att.StoredPath) || Path.IsPathRooted(att.StoredPath))
                {
                    continue;
                }

                string srcPath;
                try
                {
                    srcPath = Path.GetFullPath(Path.Combine(extractedRootFull, att.StoredPath.Replace('/', Path.DirectorySeparatorChar)));
                }
                catch
                {
                    continue;
                }

                if (!srcPath.StartsWith(extractedRootWithSep, StringComparison.OrdinalIgnoreCase) || !File.Exists(srcPath))
                {
                    continue;
                }

                if (!existingAttCache.TryGetValue(targetNoteId, out var existingAtts))
                {
                    existingAtts = await effectiveAttRepo.GetByNoteIdAsync(targetNoteId);
                    existingAttCache[targetNoteId] = existingAtts;
                }

                var safeFileName = Path.GetFileName(string.IsNullOrWhiteSpace(att.FileName) ? srcPath : att.FileName);
                if (string.IsNullOrWhiteSpace(safeFileName))
                {
                    continue;
                }

                long actualSize = new FileInfo(srcPath).Length;
                bool duplicateAtt = existingAtts.Any(e =>
                    string.Equals(e.FileName, safeFileName, StringComparison.OrdinalIgnoreCase)
                    && (e.FileSizeBytes == att.FileSizeBytes || e.FileSizeBytes == actualSize));
                if (duplicateAtt)
                {
                    continue;
                }

                var noteDir = Path.Combine(attRootFull, targetNoteId.ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(noteDir);
                // Encrypted files are copied as they are; the note's password opens them after the restore, too.
                var destPath = Path.GetFullPath(Path.Combine(noteDir, att.IsEncrypted ? AttachmentService.NewEncryptedName() : safeFileName));
                if (File.Exists(destPath))
                {
                    var stem = Path.GetFileNameWithoutExtension(safeFileName);
                    var ext = Path.GetExtension(safeFileName);
                    destPath = Path.GetFullPath(Path.Combine(noteDir, $"{stem}_{Guid.NewGuid().ToString("N")[..8]}{ext}"));
                }

                if (!destPath.StartsWith(attRootWithSep, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                File.Copy(srcPath, destPath, overwrite: false);
                var relPath = effectiveFactory.ToRelativeAttachmentPath(destPath);
                var addedAtt = await effectiveAttRepo.AddAsync(
                    targetNoteId, safeFileName, relPath, att.IsEncrypted ? Math.Max(0, att.FileSizeBytes) : actualSize, isEncrypted: att.IsEncrypted);
                existingAtts.Add(addedAtt);
            }
        }

        var themeIdMap = new Dictionary<long, long>();
        if (_themeRepo is not null && backup.CustomThemes.Count > 0)
        {
            var existingThemes = await _themeRepo.GetAllAsync();
            foreach (var theme in backup.CustomThemes)
            {
                if (theme.IsBuiltIn || string.IsNullOrWhiteSpace(theme.Name)) continue;
                var match = existingThemes.FirstOrDefault(t => t.Name.Equals(theme.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    themeIdMap[theme.Id] = match.Id;
                    continue;
                }

                var sanitized = new AppTheme
                {
                    Name = theme.Name.Trim(),
                    BgPrimaryHex = ThemeService.TryNormalizeHexColor(theme.BgPrimaryHex, out var c1) ? c1 : "#0B101D",
                    BgPanelHex = ThemeService.TryNormalizeHexColor(theme.BgPanelHex, out var c2) ? c2 : "#0E1525",
                    BgSurfaceHex = ThemeService.TryNormalizeHexColor(theme.BgSurfaceHex, out var c3) ? c3 : "#131A2A",
                    AccentPrimaryHex = ThemeService.TryNormalizeHexColor(theme.AccentPrimaryHex, out var c4) ? c4 : "#4F7BFF",
                    AccentSecondaryHex = ThemeService.TryNormalizeHexColor(theme.AccentSecondaryHex, out var c5) ? c5 : "#9353FF",
                    TextPrimaryHex = ThemeService.TryNormalizeHexColor(theme.TextPrimaryHex, out var c6) ? c6 : "#F8FAFC",
                    TextSecondaryHex = ThemeService.TryNormalizeHexColor(theme.TextSecondaryHex, out var c7) ? c7 : "#94A3B8",
                    IsLightTheme = theme.IsLightTheme
                };
                var createdTheme = await _themeRepo.CreateAsync(sanitized, enforceLimit: false);
                existingThemes.Add(createdTheme);
                themeIdMap[theme.Id] = createdTheme.Id;
            }
        }

        var settingsToSave = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in backup.Settings)
        {
            if (RestorableSettingKeys.Contains(kv.Key))
            {
                if (TrySanitizeRestorableSetting(kv.Key, kv.Value, out var sanitizedValue))
                {
                    settingsToSave[kv.Key] = sanitizedValue;
                }
            }
            else if (kv.Key.Equals("ActiveThemeId", StringComparison.OrdinalIgnoreCase)
                     && long.TryParse(kv.Value, out var oldThemeId))
            {
                if (themeIdMap.TryGetValue(oldThemeId, out var mappedThemeId))
                {
                    settingsToSave["ActiveThemeId"] = mappedThemeId.ToString(CultureInfo.InvariantCulture);
                }
                else if (_themeRepo is not null && await _themeRepo.GetByIdAsync(oldThemeId) is not null)
                {
                    settingsToSave["ActiveThemeId"] = kv.Value;
                }
            }
        }
        if (settingsToSave.Count > 0)
        {
            await _settingsRepo.SetManyAsync(settingsToSave);
        }

        return importedCount;
    }

    private static bool TrySanitizeRestorableSetting(string key, string? rawValue, out string sanitized)
    {
        sanitized = string.Empty;
        if (rawValue is null) return false;
        var val = rawValue.Trim();

        if (key.Equals(ShortcutMap.SettingKey, StringComparison.OrdinalIgnoreCase))
        {
            var shortcuts = new ShortcutMap();
            shortcuts.Load(val);
            sanitized = shortcuts.Serialize();
            return true;
        }

        switch (key.ToLowerInvariant())
        {
            case "editorfontsize":
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var fs) && double.IsFinite(fs))
                {
                    sanitized = Math.Clamp(fs, 10.0, 32.0).ToString("0.##", CultureInfo.InvariantCulture);
                    return true;
                }
                return false;

            case "autosavedelayms":
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var delayMs))
                {
                    sanitized = Math.Clamp(delayMs, 200, 10_000).ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                return false;

            case "maxattachmentsizemb":
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var maxMb) && double.IsFinite(maxMb))
                {
                    sanitized = Math.Clamp(maxMb, 0.5, CollectionLimits.MaxAttachmentMegabytesPerNote).ToString("0.##", CultureInfo.InvariantCulture);
                    return true;
                }
                return false;

            case "autobackupintervalhours":
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
                {
                    sanitized = Math.Clamp(hours, 1, 720).ToString(CultureInfo.InvariantCulture);
                    return true;
                }
                return false;

            case "spellcheckenabled":
            case "updatecheckenabled":
            case "minimizetotray":
            case "autobackupenabled":
            case "trashautodeleteenabled":
                if (bool.TryParse(val, out var boolVal))
                {
                    sanitized = boolVal ? "true" : "false";
                    return true;
                }
                return false;

            case "defaultviewmode":
            case "defaultsortoption":
            case "editorfontfamily":
                if (!string.IsNullOrWhiteSpace(val) && val.Length <= 80)
                {
                    sanitized = val;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    public async Task ExportPdfAsync(string filePath, Note? singleNote = null)
    {
        var notes = singleNote is not null
            ? [singleNote]
            : await _noteRepo.GetAllForExportAsync();

        var printable = new List<PrintableNote>(notes.Count);
        foreach (var note in notes)
        {
            if (note.IsLocked)
            {
                printable.Add(new PrintableNote(note.Title, NotePrintDocument.DescribeNote(note), string.Empty, IsLocked: true));
                continue;
            }
            List<Attachment> attachments = _attachmentRepo is not null ? await _attachmentRepo.GetByNoteIdAsync(note.Id) : [];
            printable.Add(new PrintableNote(note.Title, NotePrintDocument.DescribeNote(note), note.Content,
                OpenImage: url => ResolveAttachmentImage(url, attachments, _connectionFactory) is { } path ? NoteImages.OpenFile(path) : null));
        }

        var font = await _settingsRepo.GetAsync("EditorFontFamily");
        await NotePrinter.SavePdfAsync(filePath, printable, string.IsNullOrWhiteSpace(font) ? "Segoe UI" : font, notes.Count == 1 ? notes[0].Title : "Notum");
    }

    /// <summary>Not metnindeki <c>attachment:ad</c> adresini, ek klasörünün dışına çıkmayan bir dosya yoluna çevirir.</summary>
    public static string? ResolveAttachmentImage(string? url, IEnumerable<Attachment> attachments, SqliteConnectionFactory? connectionFactory)
    {
        const string scheme = "attachment:";
        if (connectionFactory is null || url is null || !url.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return null;

        var target = url[scheme.Length..].Trim();
        var decoded = Uri.UnescapeDataString(target);
        var match = attachments.FirstOrDefault(a => IsNamed(a, target)) ?? attachments.FirstOrDefault(a => IsNamed(a, decoded));
        return match is not null && connectionFactory.TryResolveSafeAttachmentPath(match.StoredPath, out var path) && File.Exists(path) ? path : null;

        static bool IsNamed(Attachment a, string name) =>
            string.Equals(a.FileName, name, StringComparison.OrdinalIgnoreCase) || string.Equals(a.StoredPath, name, StringComparison.OrdinalIgnoreCase);
    }
}
