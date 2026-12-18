using System.Text.RegularExpressions;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public static partial class WikiLinkService
{
    [GeneratedRegex(@"\[\[([^\[\]\r\n]+?)\]\]", RegexOptions.Compiled)]
    private static partial Regex WikiLinkRegex();

    public static List<string> ExtractWikiLinks(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        var stripped = StripFencedCodeBlocks(markdown);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (Match match in WikiLinkRegex().Matches(stripped))
        {
            var raw = match.Groups[1].Value.Trim();
            int pipe = raw.IndexOf('|');
            var target = pipe >= 0 ? raw[..pipe].Trim() : raw;
            if (!string.IsNullOrWhiteSpace(target) && seen.Add(target))
            {
                result.Add(target);
            }
        }

        return result;
    }

    public static async Task<List<Note>> FindBacklinksAsync(INoteRepository noteRepo, Note targetNote)
    {
        ArgumentNullException.ThrowIfNull(targetNote);
        if (string.IsNullOrWhiteSpace(targetNote.Title))
        {
            return [];
        }

        var allNotes = await noteRepo.GetAllForExportAsync();
        var title = targetNote.Title.Trim();
        var backlinks = new List<Note>();

        foreach (var candidate in allNotes)
        {
            if (candidate.Id == targetNote.Id || candidate.IsLocked)
            {
                continue;
            }

            var links = ExtractWikiLinks(candidate.Content);
            if (links.Any(l => string.Equals(l, title, StringComparison.OrdinalIgnoreCase)))
            {
                backlinks.Add(candidate);
            }
        }

        return backlinks;
    }

    private static string StripFencedCodeBlocks(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        bool inFence = false;
        var filtered = new List<string>(lines.Length);

        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            if (!inFence)
            {
                filtered.Add(line);
            }
        }

        return string.Join('\n', filtered);
    }
}
