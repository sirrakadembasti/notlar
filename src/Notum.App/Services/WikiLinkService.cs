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

        var title = targetNote.Title.Trim();
        return await noteRepo.GetBacklinksAsync(targetNote.Id, title);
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

    /// <summary>
    /// İmleç konumundan geriye bakarak etkin bir <c>[[sorgu</c> otomatik tamamlama bağlamı arar.
    /// Kod blokları, satır sonları veya kapanmış <c>]]</c> sonrası eşleşmez.
    /// </summary>
    public static bool TryExtractAutocompleteContext(
        string? text,
        int caretIndex,
        out int triggerStartIndex,
        out string query)
    {
        triggerStartIndex = -1;
        query = string.Empty;

        if (string.IsNullOrEmpty(text) || caretIndex < 2)
        {
            return false;
        }

        int clampedCaret = Math.Min(caretIndex, text.Length);
        int lineStart = text.LastIndexOf('\n', clampedCaret - 1) + 1;

        int openIndex = -1;
        for (int i = clampedCaret - 1; i >= lineStart + 1; i--)
        {
            char c = text[i];
            if (c is ']' or '\r' or '\n')
            {
                return false;
            }
            if (c == '[' && text[i - 1] == '[')
            {
                openIndex = i - 1;
                break;
            }
            if (c == '[')
            {
                return false;
            }
        }

        if (openIndex < 0)
        {
            return false;
        }

        if (IsInsideFencedCodeBlock(text, openIndex))
        {
            return false;
        }

        var candidate = text.Substring(openIndex + 2, clampedCaret - (openIndex + 2));
        if (candidate.Contains('|') || candidate.Contains('[') || candidate.Contains(']'))
        {
            return false;
        }

        triggerStartIndex = openIndex;
        query = candidate;
        return true;
    }

    /// <summary>
    /// Seçilen başlığı <c>[[Başlık]]</c> olarak yerleştirmek için değiştirilecek aralığı ve metni hesaplar.
    /// İmlecin hemen ardından zaten <c>]]</c> geliyorsa çift kapanışı önler.
    /// </summary>
    public static (int ReplaceStart, int ReplaceLength, string Insertion) BuildAutocompleteReplacement(
        string? text,
        int triggerStartIndex,
        int caretIndex,
        string selectedTitle)
    {
        var safeText = text ?? string.Empty;
        int start = Math.Clamp(triggerStartIndex, 0, safeText.Length);
        int end = Math.Clamp(caretIndex, start, safeText.Length);

        if (end + 1 < safeText.Length && safeText[end] == ']' && safeText[end + 1] == ']')
        {
            end += 2;
        }

        return (start, end - start, $"[[{selectedTitle.Trim()}]]");
    }

    private static bool IsInsideFencedCodeBlock(string text, int position)
    {
        bool inFence = false;
        int i = 0;
        while (i < position)
        {
            int lineEnd = text.IndexOf('\n', i);
            if (lineEnd < 0 || lineEnd >= position) break;

            int s = i;
            while (s < lineEnd && (text[s] == ' ' || text[s] == '\t')) s++;
            if (s + 2 < lineEnd && text[s] == '`' && text[s + 1] == '`' && text[s + 2] == '`')
            {
                inFence = !inFence;
            }

            i = lineEnd + 1;
        }
        return inFence;
    }
}
