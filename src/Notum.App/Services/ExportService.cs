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
    public string AppVersion { get; set; } = "1.0";
    public List<Notebook> Notebooks { get; set; } = [];
    public List<Note> Notes { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];
    public Dictionary<string, string> Settings { get; set; } = [];
}

public class ExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly TagRepository _tagRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly SettingsRepository _settingsRepo;

    static ExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public ExportService(
        NoteRepository noteRepo,
        NotebookRepository notebookRepo,
        TagRepository tagRepo,
        ReminderRepository reminderRepo,
        SettingsRepository settingsRepo)
    {
        _noteRepo = noteRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
        _reminderRepo = reminderRepo;
        _settingsRepo = settingsRepo;
    }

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
            sb.AppendLine($"title: \"{note.Title.Replace("\"", "\\\"")}\"");
            if (!string.IsNullOrWhiteSpace(note.NotebookName))
            {
                sb.AppendLine($"notebook: \"{note.NotebookName}\"");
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
        var backup = new NotumBackupDto
        {
            ExportedAt = DateTime.Now,
            Notebooks = await _notebookRepo.GetAllWithCountsAsync(),
            Notes = singleNote is not null ? [singleNote] : await _noteRepo.GetAllForExportAsync(),
            Reminders = await _reminderRepo.GetUpcomingAsync(500),
            Settings = await _settingsRepo.GetAllAsync()
        };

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
            var match = existingNotebooks.FirstOrDefault(x => x.Name.Equals(nb.Name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                match = await _notebookRepo.CreateAsync(nb.Name, nb.ColorHex);
                existingNotebooks.Add(match);
            }
            notebookIdMap[nb.Id] = match.Id;
        }

        int importedCount = 0;
        foreach (var note in backup.Notes)
        {
            long? mappedNbId = null;
            if (note.NotebookId.HasValue && notebookIdMap.TryGetValue(note.NotebookId.Value, out var newId))
            {
                mappedNbId = newId;
            }
            var created = await _noteRepo.CreateAsync(note.Title, note.Content, mappedNbId, note.IsPinned, note.IsFavorite);
            if (note.Tags.Count > 0)
            {
                await _tagRepo.SetNoteTagsAsync(created.Id, note.Tags.Select(t => t.Name));
            }
            importedCount++;
        }

        return importedCount;
    }

    public async Task ExportPdfAsync(string filePath, Note? singleNote = null)
    {
        var notes = singleNote is not null
            ? [singleNote]
            : await _noteRepo.GetAllForExportAsync();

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
