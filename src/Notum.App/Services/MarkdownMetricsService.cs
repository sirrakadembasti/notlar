using System.Text.RegularExpressions;

namespace Notum.App.Services;

public record ChecklistItemInfo(int LineIndex, string Text, bool IsChecked);

public record MarkdownMetricsResult(
    int WordCount,
    int CharCount,
    int ReadingMinutes,
    string Excerpt,
    int ChecklistTotal,
    int ChecklistCompleted,
    string NoteType,
    IReadOnlyList<ChecklistItemInfo> ChecklistItems);

public static partial class MarkdownMetricsService
{
    /// <summary>Resimler özetten tümüyle çıkar, bağlantıların yalnızca görünen metni kalır.</summary>
    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)|\[([^\[\]]+)\]\([^)]*\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"^\s*[-*+]\s+\[([ xX])\]\s*(.*)$")]
    private static partial Regex ChecklistLineRegex();

    [GeneratedRegex(@"```")]
    private static partial Regex CodeFenceRegex();

    [GeneratedRegex(@"^#{1,6}\s*")]
    private static partial Regex HeadingPrefixRegex();

    [GeneratedRegex(@"^\s*[-*+]\s+(\[[ xX]\]\s*)?")]
    private static partial Regex ListPrefixRegex();

    [GeneratedRegex(@"^\s*\d+\.\s+")]
    private static partial Regex OrderedListPrefixRegex();

    [GeneratedRegex(@"^\s*>\s?")]
    private static partial Regex QuotePrefixRegex();

    [GeneratedRegex(@"[*_~`]+")]
    private static partial Regex InlineMarkdownRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    public static MarkdownMetricsResult Analyze(string? markdown)
    {
        var text = NoteMarkdown.StripTags(markdown);
        var charCount = text.Length;

        var wordCount = CountWords(text);
        var readingMinutes = Math.Max(1, (int)Math.Ceiling(wordCount / 200.0));

        var lines = text.Replace("\r\n", "\n").Split('\n');
        var checklistItems = new List<ChecklistItemInfo>();
        int checklistCompleted = 0;
        bool insideCodeFence = false;

        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                insideCodeFence = !insideCodeFence;
                continue;
            }
            if (insideCodeFence)
            {
                continue;
            }

            var match = ChecklistLineRegex().Match(lines[i]);
            if (match.Success)
            {
                bool isChecked = match.Groups[1].Value.Equals("x", StringComparison.OrdinalIgnoreCase);
                string itemText = match.Groups[2].Value.Trim();
                checklistItems.Add(new ChecklistItemInfo(i, itemText, isChecked));
                if (isChecked)
                {
                    checklistCompleted++;
                }
            }
        }

        string noteType = checklistItems.Count > 0
            ? "checklist"
            : CodeFenceRegex().IsMatch(text)
                ? "code"
                : "note";

        var excerpt = BuildExcerpt(lines);

        return new MarkdownMetricsResult(
            WordCount: wordCount,
            CharCount: charCount,
            ReadingMinutes: readingMinutes,
            Excerpt: excerpt,
            ChecklistTotal: checklistItems.Count,
            ChecklistCompleted: checklistCompleted,
            NoteType: noteType,
            ChecklistItems: checklistItems);
    }

    private static int CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        int count = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (!inWord)
                {
                    count++;
                    inWord = true;
                }
            }
            else if (c != '\'' && c != '’' && c != '-')
            {
                inWord = false;
            }
        }
        return count;
    }

    private static string BuildExcerpt(string[] lines)
    {
        var parts = new List<string>();
        bool insideCodeFence = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                insideCodeFence = !insideCodeFence;
                continue;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            if (insideCodeFence)
            {
                parts.Add(line);
            }
            else
            {
                var cleaned = HeadingPrefixRegex().Replace(line, "");
                cleaned = ListPrefixRegex().Replace(cleaned, "");
                cleaned = OrderedListPrefixRegex().Replace(cleaned, "");
                cleaned = QuotePrefixRegex().Replace(cleaned, "");
                cleaned = LinkRegex().Replace(cleaned, "$1");
                cleaned = InlineMarkdownRegex().Replace(cleaned, "");
                cleaned = cleaned.Trim();
                if (!string.IsNullOrWhiteSpace(cleaned))
                {
                    parts.Add(cleaned);
                }
            }

            if (string.Join(" ", parts).Length >= 170)
            {
                break;
            }
        }

        var joined = WhitespaceRegex().Replace(string.Join(" ", parts), " ").Trim();
        if (joined.Length <= 155)
        {
            return joined;
        }
        return string.Concat(joined.AsSpan(0, 152).TrimEnd(), "...");
    }
}
