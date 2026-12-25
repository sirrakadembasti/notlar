using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public partial class MarkdownImportService : IMarkdownImportService
{
    public const long MaxMarkdownFileBytes = 10L * 1024 * 1024;

    private readonly INoteRepository _noteRepo;
    private readonly INotebookRepository _notebookRepo;
    private readonly ITagRepository _tagRepo;

    [GeneratedRegex(@"(?<![\w/])#([A-Za-z0-9_\-çğıöşüÇĞİÖŞÜ]{2,32})", RegexOptions.Compiled)]
    private static partial Regex InlineTagRegex();

    [GeneratedRegex(@"^[0-9A-Fa-f]{3,8}$", RegexOptions.Compiled)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^[0-9]+$", RegexOptions.Compiled)]
    private static partial Regex PureDigitsRegex();

    [GeneratedRegex(@"https?://\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"`[^`]*`", RegexOptions.Compiled)]
    private static partial Regex InlineCodeRegex();

    public MarkdownImportService(
        INoteRepository noteRepo,
        INotebookRepository notebookRepo,
        ITagRepository tagRepo)
    {
        _noteRepo = noteRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
    }

    public async Task<MarkdownImportResult> ImportMarkdownFilesAsync(IEnumerable<string> filePaths, string? rootFolderForNotebooks = null)
    {
        var result = new MarkdownImportResult();
        var existingNotes = await _noteRepo.GetAllForExportAsync();
        var existingNotebooks = await _notebookRepo.GetAllWithCountsAsync();

        foreach (var path in filePaths.Where(File.Exists))
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Length > MaxMarkdownFileBytes)
                {
                    result.FailedCount++;
                    result.FailedFiles.Add(L.F($"{Path.GetFileName(path)} (boyut limiti 10 MB aşıldı)"));
                    continue;
                }

                var raw = await File.ReadAllTextAsync(path);
                var (meta, body) = ParseFrontmatter(raw);

                var title = meta.GetValueOrDefault("title");
                if (string.IsNullOrWhiteSpace(title))
                {
                    title = Path.GetFileNameWithoutExtension(path);
                }
                title = CollectionLimits.Shorten(title, CollectionLimits.MaxNoteTitleLength);

                if (body.Length > CollectionLimits.MaxNoteContentLength)
                {
                    result.TooLongCount++;
                    result.FailedCount++;
                    result.FailedFiles.Add(L.F($"{Path.GetFileName(path)} ({CollectionLimits.MaxNoteContentLength} karakter sınırı aşıldı)"));
                    continue;
                }

                var notebookName = meta.GetValueOrDefault("notebook") ?? meta.GetValueOrDefault("folder");
                if (string.IsNullOrWhiteSpace(notebookName) && !string.IsNullOrWhiteSpace(rootFolderForNotebooks))
                {
                    var relDir = Path.GetDirectoryName(Path.GetRelativePath(rootFolderForNotebooks, path));
                    if (!string.IsNullOrWhiteSpace(relDir) && relDir != ".")
                    {
                        notebookName = relDir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                    }
                }

                long? notebookId = null;
                if (!string.IsNullOrWhiteSpace(notebookName))
                {
                    var cleanNb = CollectionLimits.Shorten(notebookName, CollectionLimits.MaxNameLength);
                    var nb = existingNotebooks.FirstOrDefault(x => x.Name.Equals(cleanNb, StringComparison.OrdinalIgnoreCase));
                    if (nb is null)
                    {
                        try
                        {
                            nb = await _notebookRepo.CreateAsync(cleanNb, "#3B82F6");
                            existingNotebooks.Add(nb);
                        }
                        catch (LimitReachedException)
                        {
                            result.SkippedNotebooks.Add(cleanNb);
                        }
                    }
                    notebookId = nb?.Id;
                }

                bool isDuplicate = existingNotes.Any(x =>
                    string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(x.Content.Trim(), body.Trim(), StringComparison.Ordinal));
                if (isDuplicate)
                {
                    result.SkippedDuplicateCount++;
                    continue;
                }

                var createdAt = TryParseDate(meta.GetValueOrDefault("created")) ?? File.GetCreationTime(path);
                var updatedAt = TryParseDate(meta.GetValueOrDefault("updated")) ?? File.GetLastWriteTime(path);
                bool isPinned = bool.TryParse(meta.GetValueOrDefault("pinned"), out var p) && p;
                bool isFavorite = bool.TryParse(meta.GetValueOrDefault("favorite"), out var f) && f;

                var imported = await _noteRepo.ImportNoteAsync(new Note
                {
                    Title = title,
                    Content = body,
                    IsPinned = isPinned,
                    IsFavorite = isFavorite,
                    CreatedAt = createdAt,
                    UpdatedAt = updatedAt
                }, notebookId);

                var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (meta.TryGetValue("tags", out var tagMeta) && !string.IsNullOrWhiteSpace(tagMeta))
                {
                    foreach (var t in tagMeta.Trim('[', ']').Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var clean = t.Trim('"', '\'', '#', ' ');
                        if (!string.IsNullOrWhiteSpace(clean)) tags.Add(CollectionLimits.Shorten(clean, CollectionLimits.MaxTagNameLength));
                    }
                }

                foreach (var inlineTag in ExtractInlineTags(body))
                {
                    tags.Add(inlineTag);
                }

                if (tags.Count > 0)
                {
                    result.SkippedTags.UnionWith(await _tagRepo.SetNoteTagsAsync(imported.Id, tags));
                }

                existingNotes.Add(imported);
                result.ImportedCount++;
                result.ImportedTitles.Add(title);
            }
            catch (Exception ex)
            {
                AppLogger.LogError($"MarkdownImportService.ImportFile({path})", ex);
                result.FailedCount++;
                result.FailedFiles.Add(Path.GetFileName(path));
            }
        }

        return result;
    }

    private static (Dictionary<string, string> Meta, string Body) ParseFrontmatter(string raw)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var normalized = raw.Replace("\r\n", "\n");
        if (!normalized.StartsWith("---\n", StringComparison.Ordinal))
        {
            return (meta, raw);
        }

        int endIdx = normalized.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        int advance = 5;
        if (endIdx < 0 && normalized.EndsWith("\n---", StringComparison.Ordinal))
        {
            endIdx = normalized.Length - 4;
            advance = 4;
        }
        if (endIdx < 0)
        {
            return (meta, raw);
        }

        var yamlBlock = normalized[4..endIdx];
        string? activeListKey = null;
        var listItems = new List<string>();

        void FlushListIfAny()
        {
            if (activeListKey is not null && listItems.Count > 0)
            {
                meta[activeListKey] = string.Join(", ", listItems);
            }
            activeListKey = null;
            listItems.Clear();
        }

        foreach (var rawLine in yamlBlock.Split('\n'))
        {
            var trimmedLine = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmedLine))
            {
                continue;
            }

            if (activeListKey is not null && (rawLine.StartsWith(' ') || rawLine.StartsWith('\t') || trimmedLine.StartsWith("- ", StringComparison.Ordinal)) && trimmedLine.StartsWith("-", StringComparison.Ordinal))
            {
                var item = trimmedLine[1..].Trim();
                if (item.Length >= 2 && ((item.StartsWith('"') && item.EndsWith('"')) || (item.StartsWith('\'') && item.EndsWith('\''))))
                {
                    item = item[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
                }
                if (!string.IsNullOrWhiteSpace(item))
                {
                    listItems.Add(item);
                }
                continue;
            }

            int colon = rawLine.IndexOf(':');
            if (colon <= 0) continue;
            FlushListIfAny();

            var key = rawLine[..colon].Trim();
            var val = rawLine[(colon + 1)..].Trim();
            if (string.IsNullOrEmpty(val))
            {
                activeListKey = key;
                continue;
            }
            if (val.Length >= 2 && ((val.StartsWith('"') && val.EndsWith('"')) || (val.StartsWith('\'') && val.EndsWith('\''))))
            {
                val = val[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\");
            }
            meta[key] = val;
        }
        FlushListIfAny();

        var body = normalized[(endIdx + advance)..].TrimStart('\n');
        return (meta, body);
    }

    private static IEnumerable<string> ExtractInlineTags(string body)
    {
        bool inFence = false;
        foreach (var line in body.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }
            if (inFence) continue;
            if (line.TrimStart().StartsWith('#')) continue; // Skip Markdown headings

            var sanitizedLine = InlineCodeRegex().Replace(line, " ");
            sanitizedLine = UrlRegex().Replace(sanitizedLine, " ");

            foreach (Match m in InlineTagRegex().Matches(sanitizedLine))
            {
                var candidate = m.Groups[1].Value;
                if (PureDigitsRegex().IsMatch(candidate)) continue;
                if (candidate.Length is 3 or 4 or 6 or 8 && HexColorRegex().IsMatch(candidate)) continue;
                if (!candidate.Any(char.IsLetter)) continue;
                yield return candidate;
            }
        }
    }

    private static DateTime? TryParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
            ? dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt
            : null;
    }
}
