using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdTables = Markdig.Extensions.Tables;
using MdTasks = Markdig.Extensions.TaskLists;
using Notum.App.Data;
using Notum.App.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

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
    public const long MaxImportJsonBytes = 50L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly MarkdownPipeline PdfMarkdownPipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    private static readonly HashSet<string> RestorableSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "EditorFontSize",
        "EditorFontFamily",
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

    static ExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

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
            sb.AppendLine(note.IsLocked ? "[🔒 Şifreli not — içerik dışa aktarımda gizlendi]" : note.Content);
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
            throw new FileNotFoundException("Yedek dosyası bulunamadı.", filePath);
        }

        if (new FileInfo(filePath).Length > maxJsonBytes)
        {
            throw new InvalidDataException($"JSON yedek dosyası izin verilen maksimum boyutu ({maxJsonBytes / (1024 * 1024)} MB) aşıyor.");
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

            var cleanTitle = string.IsNullOrWhiteSpace(note.Title) ? "Adsız Not" : note.Title.Trim();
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
                var destPath = Path.GetFullPath(Path.Combine(noteDir, safeFileName));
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
                var addedAtt = await effectiveAttRepo.AddAsync(targetNoteId, safeFileName, relPath, actualSize);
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

        var attachmentsByNote = new Dictionary<long, List<Attachment>>();
        if (_attachmentRepo is not null && _connectionFactory is not null)
        {
            foreach (var note in notes)
            {
                if (!note.IsLocked)
                {
                    attachmentsByNote[note.Id] = await _attachmentRepo.GetByNoteIdAsync(note.Id);
                }
            }
        }

        await Task.Run(() =>
        {
            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(36);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontFamily("Segoe UI").FontSize(10.5f).FontColor("#1E293B"));

                    page.Header().PaddingBottom(10).BorderBottom(1).BorderColor("#CBD5E1").Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text("Notum").Bold().FontSize(15).FontColor("#1D4ED8");
                            col.Item().Text("Yaz. Düzenle. Hatırla.").FontSize(8.5f).FontColor("#64748B");
                        });
                        row.ConstantItem(180).AlignRight().Text($"Dışa Aktarım: {DateTime.Now:dd.MM.yyyy HH:mm}")
                            .FontSize(8.5f).FontColor("#64748B");
                    });

                    page.Content().PaddingVertical(14).Column(col =>
                    {
                        col.Spacing(14);
                        for (int i = 0; i < notes.Count; i++)
                        {
                            var note = notes[i];
                            col.Item().Border(1).BorderColor("#E2E8F0").Background("#F8FAFC").Padding(14).Column(card =>
                            {
                                card.Spacing(6);
                                card.Item().Text(note.Title).Bold().FontSize(14).FontColor("#0F172A");

                                var metaParts = new List<string>();
                                if (!string.IsNullOrWhiteSpace(note.NotebookName))
                                {
                                    metaParts.Add($"Klasör: {note.NotebookName}");
                                }
                                metaParts.Add($"Güncelleme: {note.UpdatedAt:dd.MM.yyyy HH:mm}");
                                metaParts.Add($"{note.WordCount} kelime • {note.ReadingTimeLabel}");
                                if (note.Tags.Count > 0)
                                {
                                    metaParts.Add(string.Join(" ", note.Tags.Select(t => t.DisplayName)));
                                }
                                card.Item().Text(string.Join("  |  ", metaParts)).FontSize(8.5f).FontColor("#64748B");

                                card.Item().PaddingTop(4).LineHorizontal(0.5f).LineColor("#E2E8F0");

                                if (note.IsLocked)
                                {
                                    card.Item().PaddingTop(4).Text("[🔒 Şifreli not — içerik dışa aktarımda gizlendi]")
                                        .Italic().FontColor("#64748B");
                                }
                                else
                                {
                                    card.Item().PaddingTop(4).Column(bodyCol =>
                                    {
                                        bodyCol.Spacing(4);
                                        attachmentsByNote.TryGetValue(note.Id, out var noteAttachments);
                                        RenderMarkdownToPdf(bodyCol, note.Content, noteAttachments, _connectionFactory);
                                    });
                                }
                            });
                        }
                    });

                    page.Footer().AlignCenter().Text(x =>
                    {
                        x.Span("Sayfa ").FontSize(8.5f).FontColor("#64748B");
                        x.CurrentPageNumber().FontSize(8.5f).FontColor("#64748B");
                        x.Span(" / ").FontSize(8.5f).FontColor("#64748B");
                        x.TotalPages().FontSize(8.5f).FontColor("#64748B");
                    });
                });
            }).GeneratePdf(filePath);
        });
    }

    private static void RenderMarkdownToPdf(
        ColumnDescriptor bodyCol,
        string content,
        IReadOnlyList<Attachment>? noteAttachments = null,
        SqliteConnectionFactory? connectionFactory = null)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            bodyCol.Item().Text("(Boş not)").Italic().FontColor("#64748B");
            return;
        }

        var doc = Markdown.Parse(content, PdfMarkdownPipeline);
        foreach (var block in doc)
        {
            RenderPdfBlock(bodyCol, block, listDepth: 0, noteAttachments, connectionFactory);
        }
    }

    private static string? TryResolveAttachmentImagePath(
        string? url,
        IReadOnlyList<Attachment>? noteAttachments,
        SqliteConnectionFactory? connectionFactory)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !url.StartsWith("attachment:", StringComparison.OrdinalIgnoreCase)
            || noteAttachments is null
            || connectionFactory is null)
        {
            return null;
        }

        var target = url["attachment:".Length..].Trim();
        var match = noteAttachments.FirstOrDefault(a =>
            string.Equals(a.FileName, target, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.StoredPath, target, StringComparison.OrdinalIgnoreCase));
        if (match is null) return null;

        if (!connectionFactory.TryResolveSafeAttachmentPath(match.StoredPath, out var fullPath)
            || !File.Exists(fullPath))
        {
            return null;
        }

        var ext = Path.GetExtension(fullPath);
        return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : null;
    }

    private static void RenderPdfBlock(
        ColumnDescriptor col,
        Block block,
        int listDepth = 0,
        IReadOnlyList<Attachment>? noteAttachments = null,
        SqliteConnectionFactory? connectionFactory = null)
    {
        switch (block)
        {
            case ThematicBreakBlock:
                col.Item().PaddingVertical(4).LineHorizontal(0.75f).LineColor("#CBD5E1");
                break;

            case HeadingBlock h:
                col.Item().PaddingTop(4).Text(t =>
                {
                    float size = h.Level switch { 1 => 14f, 2 => 12.5f, _ => 11.2f };
                    RenderPdfInlines(t, h.Inline, bold: true, size: size);
                });
                break;

            case ParagraphBlock p:
                {
                    var embeddedImages = new List<(string Label, string? Path)>();
                    if (p.Inline is not null)
                    {
                        foreach (var inline in p.Inline)
                        {
                            if (inline is LinkInline { IsImage: true } img)
                            {
                                var resolved = TryResolveAttachmentImagePath(img.Url, noteAttachments, connectionFactory);
                                var alt = string.Join(string.Empty, img.Descendants<LiteralInline>().Select(l => l.Content.ToString()));
                                embeddedImages.Add((string.IsNullOrWhiteSpace(alt) ? (img.Url ?? "Görsel") : alt, resolved));
                            }
                        }
                    }

                    bool hasNonImageContent = p.Inline?.Any(i => i is not LinkInline { IsImage: true } and not LineBreakInline) == true;
                    if (hasNonImageContent || embeddedImages.Count == 0)
                    {
                        col.Item().Text(t => RenderPdfInlines(t, p.Inline));
                    }

                    foreach (var (label, imgPath) in embeddedImages)
                    {
                        if (!string.IsNullOrEmpty(imgPath))
                        {
                            try
                            {
                                var bytes = File.ReadAllBytes(imgPath);
                                col.Item().PaddingVertical(4).MaxHeight(260).Image(bytes).FitArea();
                                continue;
                            }
                            catch
                            {
                                // Fall back to placeholder text if image cannot be decoded by QuestPDF.
                            }
                        }
                        col.Item().Text($"[Görsel: {label}]").Italic().FontSize(9.5f).FontColor("#64748B");
                    }
                    break;
                }

            case QuoteBlock q:
                col.Item().BorderLeft(2.5f).BorderColor("#3B82F6").Background("#EFF6FF").Padding(8).Column(qc =>
                {
                    qc.Spacing(2);
                    foreach (var child in q) RenderPdfBlock(qc, child, listDepth, noteAttachments, connectionFactory);
                });
                break;

            case CodeBlock c:
                var codeLines = c.Lines.Lines?.Take(c.Lines.Count).Select(l => l.Slice.ToString()) ?? [];
                col.Item().Border(0.5f).BorderColor("#CBD5E1").Background("#F1F5F9").Padding(8)
                    .Text(string.Join("\n", codeLines)).FontFamily("Consolas").FontSize(9.2f).FontColor("#0F172A");
                break;

            case ListBlock list:
                int index = 1;
                float indent = 10f + (listDepth * 14f);
                foreach (var itemObj in list)
                {
                    if (itemObj is not ListItemBlock li) continue;
                    string prefix = list.IsOrdered ? $"{index++}. " : "• ";
                    foreach (var sub in li)
                    {
                        if (sub is ParagraphBlock lp)
                        {
                            bool hasTask = lp.Inline?.Any(i => i is MdTasks.TaskList) == true;
                            col.Item().PaddingLeft(indent).Text(t =>
                            {
                                if (!hasTask) t.Span(prefix).SemiBold().FontColor("#3B82F6");
                                RenderPdfInlines(t, lp.Inline);
                            });
                        }
                        else
                        {
                            RenderPdfBlock(col, sub, listDepth + 1, noteAttachments, connectionFactory);
                        }
                    }
                }
                break;

            case MdTables.Table table:
                col.Item().Border(0.5f).BorderColor("#CBD5E1").Column(tc =>
                {
                    foreach (var rowObj in table)
                    {
                        if (rowObj is not MdTables.TableRow mdRow) continue;
                        tc.Item().Background(mdRow.IsHeader ? "#E2E8F0" : "#FFFFFF")
                            .BorderBottom(0.5f).BorderColor("#CBD5E1").Padding(4)
                            .Row(r =>
                            {
                                foreach (var cellObj in mdRow)
                                {
                                    if (cellObj is not MdTables.TableCell mdCell) continue;
                                    r.RelativeItem().Text(t =>
                                    {
                                        foreach (var sub in mdCell)
                                        {
                                            if (sub is ParagraphBlock cp)
                                                RenderPdfInlines(t, cp.Inline, bold: mdRow.IsHeader);
                                        }
                                    });
                                }
                            });
                    }
                });
                break;
        }
    }

    private static void RenderPdfInlines(
        TextDescriptor text,
        ContainerInline? container,
        bool bold = false,
        bool italic = false,
        bool strikethrough = false,
        float size = 10.5f)
    {
        if (container is null) return;
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline lit:
                    {
                        var span = text.Span(lit.Content.ToString()).FontSize(size);
                        if (bold) span.Bold();
                        if (italic) span.Italic();
                        if (strikethrough) span.Strikethrough();
                        break;
                    }
                case MdTasks.TaskList task:
                    text.Span(task.Checked ? "☑ " : "☐ ").Bold().FontColor(task.Checked ? "#059669" : "#2563EB");
                    break;
                case EmphasisInline emph:
                    bool isStrike = emph.DelimiterChar == '~';
                    bool nextBold = bold || (!isStrike && emph.DelimiterCount >= 2);
                    bool nextItalic = italic || (!isStrike && emph.DelimiterCount == 1);
                    bool nextStrike = strikethrough || isStrike;
                    RenderPdfInlines(text, emph, nextBold, nextItalic, nextStrike, size);
                    break;
                case CodeInline code:
                    text.Span($" {code.Content} ").FontFamily("Consolas").FontSize(size - 0.5f).BackgroundColor("#E2E8F0");
                    break;
                case LinkInline link:
                    if (link.IsImage)
                    {
                        break;
                    }
                    RenderPdfInlines(text, link, bold, italic, strikethrough, size);
                    if (!string.IsNullOrWhiteSpace(link.Url)
                        && !link.Url.StartsWith("attachment:", StringComparison.OrdinalIgnoreCase))
                    {
                        text.Span($" ({link.Url})").FontSize(Math.Max(7.5f, size - 1.5f)).FontColor("#2563EB");
                    }
                    break;
                case AutolinkInline auto:
                    text.Span(auto.Url).FontSize(size).FontColor("#2563EB");
                    break;
                case LineBreakInline:
                    text.Span("\n");
                    break;
                case ContainerInline nested:
                    RenderPdfInlines(text, nested, bold, italic, strikethrough, size);
                    break;
            }
        }
    }
}
