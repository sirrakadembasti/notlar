using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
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
    public List<AppTheme> CustomThemes { get; set; } = [];
    public Dictionary<string, string> Settings { get; set; } = [];
}

public class ExportService : IExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<string> RestorableSettingKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "EditorFontSize",
        "EditorFontFamily",
        "AutoSaveDelayMs",
        "MaxAttachmentSizeMb",
        "DefaultViewMode",
        "DefaultSortOption"
    };

    private readonly INoteRepository _noteRepo;
    private readonly INotebookRepository _notebookRepo;
    private readonly ITagRepository _tagRepo;
    private readonly IReminderRepository _reminderRepo;
    private readonly ISettingsRepository _settingsRepo;
    private readonly IThemeRepository? _themeRepo;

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
        IThemeRepository? themeRepo = null)
    {
        _noteRepo = noteRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
        _reminderRepo = reminderRepo;
        _settingsRepo = settingsRepo;
        _themeRepo = themeRepo;
    }

    private static string EscapeYaml(string value) =>
        value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public async Task ExportMarkdownAsync(string filePath, Note? singleNote = null)
    {
        var notes = singleNote is not null
            ? [singleNote]
            : await _noteRepo.GetAllForExportAsync();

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
                sb.AppendLine($"tags: [{string.Join(", ", note.Tags.Select(t => t.Name))}]");
            }
            sb.AppendLine($"created: {note.CreatedAt:O}");
            sb.AppendLine($"updated: {note.UpdatedAt:O}");
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine($"# {note.Title}");
            sb.AppendLine();
            sb.AppendLine(note.Content);
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public async Task ExportJsonAsync(string filePath, Note? singleNote = null)
    {
        NotumBackupDto backup;
        if (singleNote is not null)
        {
            var notebooks = singleNote.NotebookId.HasValue
                ? (await _notebookRepo.GetAllWithCountsAsync()).Where(n => n.Id == singleNote.NotebookId.Value).ToList()
                : [];
            backup = new NotumBackupDto
            {
                ExportedAt = DateTime.Now,
                Notebooks = notebooks,
                Notes = [singleNote],
                Reminders = await _reminderRepo.GetByNoteIdAsync(singleNote.Id),
                CustomThemes = [],
                Settings = []
            };
        }
        else
        {
            var customThemes = _themeRepo is not null
                ? (await _themeRepo.GetAllAsync()).Where(t => !t.IsBuiltIn).ToList()
                : [];
            backup = new NotumBackupDto
            {
                ExportedAt = DateTime.Now,
                Notebooks = await _notebookRepo.GetAllWithCountsAsync(),
                Notes = await _noteRepo.GetAllForExportAsync(),
                Reminders = await _reminderRepo.GetAllForExportAsync(),
                CustomThemes = customThemes,
                Settings = await _settingsRepo.GetAllAsync()
            };
        }

        var json = JsonSerializer.Serialize(backup, JsonOptions);
        await File.WriteAllTextAsync(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public async Task<int> ImportJsonBackupAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Yedek dosyası bulunamadı.", filePath);
        }

        var json = await File.ReadAllTextAsync(filePath, Encoding.UTF8);
        var backup = JsonSerializer.Deserialize<NotumBackupDto>(json, JsonOptions);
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
                match = await _notebookRepo.CreateAsync(nb.Name, color);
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
                && Math.Abs((x.CreatedAt - note.CreatedAt).TotalSeconds) <= 2.0);

            if (duplicate is not null)
            {
                noteIdMap[note.Id] = duplicate.Id;
                continue;
            }

            var created = await _noteRepo.ImportNoteAsync(note, mappedNbId);
            if (note.Tags.Count > 0)
            {
                await _tagRepo.SetNoteTagsAsync(created.Id, note.Tags.Select(t => t.Name));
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
                var createdTheme = await _themeRepo.CreateAsync(sanitized);
                existingThemes.Add(createdTheme);
                themeIdMap[theme.Id] = createdTheme.Id;
            }
        }

        foreach (var kv in backup.Settings)
        {
            if (RestorableSettingKeys.Contains(kv.Key))
            {
                await _settingsRepo.SetAsync(kv.Key, kv.Value);
            }
            else if (kv.Key.Equals("ActiveThemeId", StringComparison.OrdinalIgnoreCase)
                     && long.TryParse(kv.Value, out var oldThemeId))
            {
                if (themeIdMap.TryGetValue(oldThemeId, out var mappedThemeId))
                {
                    await _settingsRepo.SetAsync("ActiveThemeId", mappedThemeId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                else if (_themeRepo is not null && await _themeRepo.GetByIdAsync(oldThemeId) is not null)
                {
                    await _settingsRepo.SetAsync("ActiveThemeId", kv.Value);
                }
            }
        }

        return importedCount;
    }

    public async Task ExportPdfAsync(string filePath, Note? singleNote = null)
    {
        var notes = singleNote is not null
            ? [singleNote]
            : await _noteRepo.GetAllForExportAsync();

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

                                var formattedBody = FormatBodyForPdf(note.Content);
                                card.Item().PaddingTop(4).Text(formattedBody).LineHeight(1.4f);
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

    private static string FormatBodyForPdf(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return "(Boş not)";
        }

        var lines = content.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder();
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("* [x] ", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"☑ {line[6..]}");
            }
            else if (line.StartsWith("- [ ] ", StringComparison.Ordinal) || line.StartsWith("* [ ] ", StringComparison.Ordinal))
            {
                sb.AppendLine($"☐ {line[6..]}");
            }
            else if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                sb.AppendLine(line[4..].ToUpperInvariant());
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                sb.AppendLine(line[3..]);
            }
            else if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                sb.AppendLine(line[2..]);
            }
            else
            {
                sb.AppendLine(line);
            }
        }
        return sb.ToString().TrimEnd();
    }
}
