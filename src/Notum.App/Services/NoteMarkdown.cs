using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Notum.App.Services;

public enum LineKind { Text, Heading, Bullet, Number, Task, Quote, Code, Rule }

public enum LineAlign { Left, Center, Right, Justify }

public enum SpanKind { Text, Break, Image }

public sealed record TextStyle
{
    public static readonly TextStyle Plain = new();

    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strike { get; init; }
    public bool Code { get; init; }
    /// <summary>"#rrggbb"; varsayılan renkte <c>null</c>.</summary>
    public string? Color { get; init; }
    public string? Highlight { get; init; }
    /// <summary>Piksel; varsayılan boyutta 0.</summary>
    public int Size { get; init; }
    public string? Link { get; init; }
}

/// <summary>Satırdaki aynı biçimli bir parça. Resimde <see cref="Text"/> açıklama, <see cref="Url"/> kaynaktır.</summary>
public sealed record TextSpan(string Text, TextStyle Style, SpanKind Kind = SpanKind.Text, string? Url = null)
{
    /// <summary>İmleç konumu hesabındaki uzunluk; satır sonu ve resim tek karakter sayılır.</summary>
    public int Length => Kind == SpanKind.Text ? Text.Length : 1;
}

/// <summary>Notun bir satırı: editörde bir paragraf, kayıtta bir Markdown satırıdır.</summary>
public sealed class NoteLine
{
    public LineKind Kind { get; set; }
    /// <summary>Başlık düzeyi (1–6) veya alıntı derinliği.</summary>
    public int Level { get; set; } = 1;
    public int Indent { get; set; }
    public bool Checked { get; set; }
    /// <summary>Listede sıradaki sayıdan farklı yazılmış numara; sıradaysa 0.</summary>
    public int Number { get; set; }
    public LineAlign Align { get; set; }
    public string Language { get; set; } = string.Empty;
    public List<TextSpan> Spans { get; set; } = [];

    public int Length => Spans.Sum(s => s.Length);
    public bool IsList => Kind is LineKind.Bullet or LineKind.Number or LineKind.Task;

    /// <summary>Konumları <see cref="TextSpan.Length"/> ile birebir uyuşan düz metin.</summary>
    public string PlainText => string.Concat(Spans.Select(s => s.Kind switch
    {
        SpanKind.Break => "\n",
        SpanKind.Image => "\uFFFC",
        _ => s.Text
    }));

    public NoteLine WithSpans(IEnumerable<TextSpan> spans)
    {
        var copy = (NoteLine)MemberwiseClone();
        copy.Spans = spans.ToList();
        return copy;
    }

    public static NoteLine FromText(string text) => new() { Spans = text.Length == 0 ? [] : [new TextSpan(text, TextStyle.Plain)] };

    /// <summary>Satırın <paramref name="start"/>–<paramref name="end"/> arasındaki parçaları.</summary>
    public List<TextSpan> Slice(int start, int end)
    {
        var result = new List<TextSpan>();
        int pos = 0;
        foreach (var span in Spans)
        {
            int from = Math.Max(start - pos, 0), to = Math.Min(end - pos, span.Length);
            if (from < to) result.Add(span.Kind == SpanKind.Text ? span with { Text = span.Text[from..to] } : span);
            pos += span.Length;
        }
        return result;
    }
}

/// <summary>Bir satırın yazımını belirleyen her şey; içerikçe eşit satırlar aynı anahtardır.</summary>
public readonly struct LineKey(NoteLine line, int number) : IEquatable<LineKey>
{
    private readonly NoteLine _line = line;
    private readonly int _number = number;

    public bool Equals(LineKey other) =>
        _number == other._number && _line.Kind == other._line.Kind && _line.Level == other._line.Level && _line.Indent == other._line.Indent
        && _line.Checked == other._line.Checked && _line.Align == other._line.Align && _line.Spans.SequenceEqual(other._line.Spans);

    public override bool Equals(object? obj) => obj is LineKey other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(_number);
        hash.Add(_line.Kind);
        foreach (var span in _line.Spans) hash.Add(span.Text);
        return hash.ToHashCode();
    }
}

/// <summary>Numaralı listelerin sayılarını hesaplar; okuma, yazma ve çizim aynı kuralı kullanır.</summary>
public sealed class ListCounter
{
    private readonly Dictionary<int, int> _counters = [];

    public int Expected(int indent) => _counters.GetValueOrDefault(indent) + 1;

    public int Advance(NoteLine line) => Advance(line.Kind, line.Indent, line.Number);

    public int Advance(LineKind kind, int indent, int number)
    {
        if (kind is not (LineKind.Bullet or LineKind.Number or LineKind.Task))
        {
            _counters.Clear();
            return 0;
        }
        foreach (var deeper in _counters.Keys.Where(k => k > indent).ToList()) _counters.Remove(deeper);
        if (kind != LineKind.Number)
        {
            _counters.Remove(indent);
            return 0;
        }
        return _counters[indent] = number > 0 ? number : Expected(indent);
    }
}

/// <summary>
/// Notların kayıt biçimi: Markdown ve onda karşılığı olmayan biçimler için küçük HTML etiketleri
/// (<c>&lt;u&gt;</c>, <c>&lt;span style="color:…"&gt;</c>). Her kaynak satır tek bir <see cref="NoteLine"/> olur;
/// böylece eski notların satırları, boşlukları ve tanınmayan işaretleri olduğu gibi korunur.
/// </summary>
public static partial class NoteMarkdown
{
    public const int IndentPixels = 24;
    private const int MaxIndent = 8;

    [GeneratedRegex(@"^\s*(`{3,})([^`]*)$")] private static partial Regex FenceRegex();
    [GeneratedRegex(@"^ {0,3}(?:-{3,}|\*{3,}|_{3,})[ \t]*$")] private static partial Regex RuleRegex();
    [GeneratedRegex(@"^([ \t]*)[-*+][ \t]+\[([ xX])\](?:[ \t](.*))?$")] private static partial Regex TaskRegex();
    [GeneratedRegex(@"^([ \t]*)[-*+][ \t](.*)$")] private static partial Regex BulletRegex();
    [GeneratedRegex(@"^([ \t]*)(\d{1,9})\.[ \t](.*)$")] private static partial Regex NumberRegex();
    [GeneratedRegex(@"^(#{1,6})[ \t](.*)$")] private static partial Regex HeadingRegex();
    [GeneratedRegex(@"^ {0,3}(>(?: ?>)*) ?(.*)$")] private static partial Regex QuoteRegex();
    [GeneratedRegex(@"^<span style=""((?:text-align:[a-z]+|padding-left:\d+px)(?:;(?:text-align:[a-z]+|padding-left:\d+px))*)"">(.*)</span>$")] private static partial Regex BlockSpanRegex();

    [GeneratedRegex(@"\G<(/?)(u|b|i|s|strong|em|del)>")] private static partial Regex TagRegex();
    [GeneratedRegex(@"\G<span style=""((?:(?:color|background):#[0-9a-fA-F]{6}|font-size:\d{1,3}px)(?:;(?:(?:color|background):#[0-9a-fA-F]{6}|font-size:\d{1,3}px))*)"">")] private static partial Regex SpanOpenRegex();
    [GeneratedRegex(@"\G<br\s*/?>")] private static partial Regex BreakRegex();
    [GeneratedRegex(@"\G!\[([^\[\]]*)\]\(((?:[^()]|\([^()]*\))+)\)")] private static partial Regex ImageRegex();
    [GeneratedRegex(@"\G\[\[[^\[\]\r\n]+?\]\]")] private static partial Regex WikiRegex();
    [GeneratedRegex(@"\G\]\(((?:[^()\s]|\([^()\s]*\))+)\)")] private static partial Regex LinkEndRegex();
    [GeneratedRegex(@"\Ghttps?://(?:(?!&#\d)[^\s<>\[\]`])*(?<![*_~).,;:!?""'])")] private static partial Regex UrlRegex();
    [GeneratedRegex(@"\G&#(9|32|35|38|42|43|45|46|60|62|91|92|93|95|96|126);")] private static partial Regex EntityRegex();

    [GeneratedRegex(@"</?(?:u|b|i|s|strong|em|del)>|<span style=""[^""<>]*"">|</span>")] private static partial Regex AnyTagRegex();
    [GeneratedRegex(@"<br\s*/?>")] private static partial Regex AnyBreakRegex();
    [GeneratedRegex(@"&#(9|32|35|38|42|43|45|46|60|62|91|92|93|95|96|126);")] private static partial Regex AnyEntityRegex();

    /// <summary>Biçim etiketlerini çıkarır; arama, özet ve kelime sayımı yalnızca kullanıcının yazdığını görsün diye.</summary>
    public static string StripTags(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown)) return string.Empty;
        var text = markdown;
        if (text.Contains('<')) text = AnyBreakRegex().Replace(AnyTagRegex().Replace(text, string.Empty), " ");
        if (text.Contains("&#", StringComparison.Ordinal))
        {
            text = AnyEntityRegex().Replace(text, m => ((char)int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToString());
        }
        return text;
    }

    // --- Lines

    public static List<NoteLine> Parse(string? markdown)
    {
        var lines = new List<NoteLine>();
        var counter = new ListCounter();
        var indents = new List<int>();
        int fence = 0, codeStart = 0;
        string language = string.Empty;

        foreach (var raw in (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var fenceMatch = FenceRegex().Match(raw);
            if (fence > 0)
            {
                if (fenceMatch.Success && fenceMatch.Groups[1].Length >= fence && string.IsNullOrWhiteSpace(fenceMatch.Groups[2].Value))
                {
                    if (lines.Count == codeStart) lines.Add(new NoteLine { Kind = LineKind.Code, Language = language });
                    fence = 0;
                }
                else
                {
                    var code = NoteLine.FromText(raw);
                    code.Kind = LineKind.Code;
                    code.Language = language;
                    lines.Add(code);
                }
                continue;
            }
            if (fenceMatch.Success)
            {
                fence = fenceMatch.Groups[1].Length;
                language = fenceMatch.Groups[2].Value.Trim();
                codeStart = lines.Count;
                counter = new ListCounter();
                indents.Clear();
                continue;
            }

            var line = ParseLine(raw, out int width);
            if (line.IsList)
            {
                // The nesting depth is the number of less-indented list lines above, whatever width their author used.
                while (indents.Count > 0 && indents[^1] >= width) indents.RemoveAt(indents.Count - 1);
                line.Indent = Math.Min(MaxIndent, indents.Count > 0 ? indents.Count : width / 4);
                while (indents.Count < line.Indent) indents.Add(-1);
                indents.Add(width);
                if (line.Kind == LineKind.Number)
                {
                    int expected = counter.Expected(line.Indent);
                    if (line.Number == expected || (line.Number == 1 && expected > 1)) line.Number = 0;
                }
            }
            else
            {
                indents.Clear();
            }
            counter.Advance(line);
            lines.Add(line);
        }

        if (fence > 0 && lines.Count == codeStart) lines.Add(new NoteLine { Kind = LineKind.Code, Language = language });
        return lines;
    }

    private static NoteLine ParseLine(string raw, out int width)
    {
        width = 0;
        if (RuleRegex().IsMatch(raw)) return new NoteLine { Kind = LineKind.Rule };

        Match m;
        if ((m = TaskRegex().Match(raw)).Success)
        {
            width = IndentWidth(m.Groups[1].Value);
            return new NoteLine
            {
                Kind = LineKind.Task,
                Checked = m.Groups[2].Value is "x" or "X",
                Spans = ParseInline(m.Groups[3].Value.TrimStart(' ', '\t'))
            };
        }
        if ((m = BulletRegex().Match(raw)).Success)
        {
            width = IndentWidth(m.Groups[1].Value);
            return new NoteLine { Kind = LineKind.Bullet, Spans = ParseInline(m.Groups[2].Value.TrimStart(' ', '\t')) };
        }
        if ((m = NumberRegex().Match(raw)).Success)
        {
            width = IndentWidth(m.Groups[1].Value);
            return new NoteLine
            {
                Kind = LineKind.Number,
                Number = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                Spans = ParseInline(m.Groups[3].Value.TrimStart(' ', '\t'))
            };
        }
        if ((m = HeadingRegex().Match(raw)).Success)
        {
            return WithBlockStyle(new NoteLine { Kind = LineKind.Heading, Level = m.Groups[1].Length }, m.Groups[2].Value.TrimStart(' ', '\t'));
        }
        if ((m = QuoteRegex().Match(raw)).Success)
        {
            return WithBlockStyle(new NoteLine { Kind = LineKind.Quote, Level = m.Groups[1].Value.Count(c => c == '>') }, m.Groups[2].Value);
        }
        return WithBlockStyle(new NoteLine(), raw);
    }

    private static NoteLine WithBlockStyle(NoteLine line, string content)
    {
        if (content.StartsWith("<span", StringComparison.Ordinal) && BlockSpanRegex().Match(content) is { Success: true } m)
        {
            foreach (var part in m.Groups[1].Value.Split(';'))
            {
                var value = part[(part.IndexOf(':') + 1)..];
                if (part.StartsWith("text-align", StringComparison.Ordinal))
                {
                    if (Enum.TryParse<LineAlign>(value, ignoreCase: true, out var align)) line.Align = align;
                }
                else if (int.TryParse(value[..^2], out int px))
                {
                    line.Indent = Math.Clamp(px / IndentPixels, 0, MaxIndent);
                }
            }
            content = m.Groups[2].Value;
        }
        line.Spans = ParseInline(content);
        return line;
    }

    private static int IndentWidth(string whitespace) => whitespace.Sum(c => c == '\t' ? 4 : 1);

    /// <param name="cache">Verilirse değişmeyen satırların yazımı yeniden hesaplanmaz; her tuşta çağıran editör için.</param>
    public static string Write(IReadOnlyList<NoteLine> lines, Dictionary<LineKey, string>? cache = null)
    {
        var sb = new StringBuilder();
        var counter = new ListCounter();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            var line = lines[i];
            if (line.Kind != LineKind.Code)
            {
                int number = counter.Advance(line);
                if (cache is null)
                {
                    WriteLine(sb, line, number);
                    continue;
                }
                var key = new LineKey(line, number);
                if (!cache.TryGetValue(key, out var written))
                {
                    var single = new StringBuilder();
                    WriteLine(single, line, number);
                    if (cache.Count > 2000) cache.Clear();
                    cache[key] = written = single.ToString();
                }
                sb.Append(written);
                continue;
            }

            int end = i;
            while (end + 1 < lines.Count && lines[end + 1].Kind == LineKind.Code) end++;
            var texts = lines.Skip(i).Take(end - i + 1).Select(l => l.PlainText).ToList();
            int longest = texts.Select(t => t.TrimStart()).Select(t => t.Length - t.TrimStart('`').Length).Max();
            var fence = new string('`', Math.Max(3, longest + 1));
            sb.Append(fence).Append(line.Language).Append('\n').AppendJoin('\n', texts).Append('\n').Append(fence);
            counter = new ListCounter();
            i = end;
        }
        return sb.ToString();
    }

    private static void WriteLine(StringBuilder sb, NoteLine line, int number)
    {
        if (line.Kind == LineKind.Rule && line.Spans.Count == 0)
        {
            sb.Append("---");
            return;
        }

        var prefix = line.Kind switch
        {
            LineKind.Heading => new string('#', Math.Clamp(line.Level, 1, 6)) + " ",
            LineKind.Quote => new string('>', Math.Max(1, line.Level)) + " ",
            LineKind.Bullet => "- ",
            LineKind.Task => line.Checked ? "- [x] " : "- [ ] ",
            LineKind.Number => number.ToString(CultureInfo.InvariantCulture) + ". ",
            _ => string.Empty
        };
        if (line.IsList) prefix = new string(' ', line.Indent * 4) + prefix;

        var expected = Normalize(line.Spans);
        var blockStyle = new List<string>(2);
        if (!line.IsList && line.Align != LineAlign.Left) blockStyle.Add("text-align:" + line.Align.ToString().ToLowerInvariant());
        if (!line.IsList && line.Indent > 0) blockStyle.Add($"padding-left:{line.Indent * IndentPixels}px");

        var expectedKind = line.Kind == LineKind.Rule ? LineKind.Text : line.Kind;
        for (int mode = 0; ; mode++)
        {
            // Plain marks first; what would be read back differently gets escaped, and as a last resort explicit tags.
            var content = WriteInline(expected, (WriteMode)mode);
            if (mode > 0) content = ProtectStart(content, expectedKind);
            if (blockStyle.Count > 0) content = $"<span style=\"{string.Join(';', blockStyle)}\">{content}</span>";
            var text = prefix + content;
            if (mode == (int)WriteMode.Tags || ReadsBack(text, expectedKind, expected))
            {
                sb.Append(text);
                return;
            }
        }
    }

    private static bool ReadsBack(string text, LineKind kind, List<TextSpan> spans)
    {
        if (FenceRegex().IsMatch(text)) return false;
        var line = ParseLine(text, out _);
        return line.Kind == kind && line.Spans.SequenceEqual(spans);
    }

    private static string ProtectStart(string content, LineKind kind)
    {
        if (content.Length == 0) return content;
        if (kind != LineKind.Text) return content[0] is ' ' or '\t' ? Entity(content[0]) + content[1..] : content;

        int start = content.Length - content.TrimStart(' ', '\t').Length;
        if (start == content.Length) return content;
        if (content[start] is '-' or '+' or '#' or '>') return content[..start] + Entity(content[start]) + content[(start + 1)..];
        int dot = start;
        while (dot < content.Length && char.IsAsciiDigit(content[dot])) dot++;
        return dot > start && dot < content.Length && content[dot] == '.' ? content[..dot] + Entity('.') + content[(dot + 1)..] : content;
    }

    private static string Entity(char c) => $"&#{(int)c};";

    // --- Inline writing

    private enum WriteMode { Marks, EscapedMarks, Tags }

    private static string WriteInline(List<TextSpan> spans, WriteMode mode)
    {
        var sb = new StringBuilder();
        var open = new List<(string Key, string Close)>();
        foreach (var span in spans)
        {
            if (span.Kind == SpanKind.Text)
            {
                var wanted = Markers(span.Style, mode);
                int keep = open.FindIndex(o => wanted.All(w => w.Key != o.Key));
                CloseTo(keep < 0 ? open.Count : keep);
                foreach (var (key, start, close) in wanted.Where(w => open.All(o => o.Key != w.Key)))
                {
                    sb.Append(start);
                    open.Add((key, close));
                }
                sb.Append(span.Style.Code ? CodeSpan(span.Text) : mode == WriteMode.Marks ? span.Text : Escape(span.Text));
            }
            else
            {
                CloseTo(Math.Max(0, open.FindIndex(o => o.Key.StartsWith("link:", StringComparison.Ordinal)) is var link && link >= 0 ? link : open.Count));
                sb.Append(span.Kind == SpanKind.Break ? "<br>" : $"![{span.Text}]({span.Url})");
            }
        }
        CloseTo(0);
        return sb.ToString();

        void CloseTo(int count)
        {
            for (int i = open.Count - 1; i >= count; i--)
            {
                sb.Append(open[i].Close);
                open.RemoveAt(i);
            }
        }
    }

    private static List<(string Key, string Start, string Close)> Markers(TextStyle style, WriteMode mode)
    {
        var list = new List<(string, string, string)>();
        var css = new List<string>(3);
        if (style.Color is not null) css.Add($"color:{style.Color}");
        if (style.Highlight is not null) css.Add($"background:{style.Highlight}");
        if (style.Size > 0) css.Add($"font-size:{style.Size}px");
        if (css.Count > 0)
        {
            var value = string.Join(';', css);
            list.Add(("span:" + value, $"<span style=\"{value}\">", "</span>"));
        }
        if (style.Underline) list.Add(("u", "<u>", "</u>"));
        if (style.Link is not null) list.Add(("link:" + style.Link, "[", $"]({style.Link})"));
        bool tags = mode == WriteMode.Tags;
        if (style.Bold) list.Add(("b", tags ? "<b>" : "**", tags ? "</b>" : "**"));
        if (style.Italic) list.Add(("i", tags ? "<i>" : "*", tags ? "</i>" : "*"));
        if (style.Strike) list.Add(("s", tags ? "<s>" : "~~", tags ? "</s>" : "~~"));
        return list;
    }

    private static string CodeSpan(string text)
    {
        int longest = 0, run = 0;
        foreach (char c in text)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        var fence = new string('`', longest + 1);
        return longest == 0 ? $"`{text}`" : $"{fence} {text} {fence}";
    }

    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool special = (c == '\\' && i == text.Length - 1) || c is '*' or '_' or '~' or '`' or '[' or ']' or '<' || (c == '&' && i + 1 < text.Length && text[i + 1] == '#');
            if (special) sb.Append(Entity(c)); else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Aynı biçimli komşu parçaları birleştirir. Kalın/italik/üstü çizili bir parçanın kenarındaki boşluklar
    /// biçimsiz sayılır; Windows bir kelimeyi çift tıklayınca sonundaki boşluğu da seçer.
    /// </summary>
    public static List<TextSpan> Normalize(IEnumerable<TextSpan> spans)
    {
        var chars = Merge(spans.Select(s => s.Kind == SpanKind.Text ? s with { Url = null } : s with { Style = TextStyle.Plain }));
        chars = DropAtEdges(chars, s => s.Bold, s => s with { Bold = false });
        chars = DropAtEdges(chars, s => s.Italic, s => s with { Italic = false });
        return DropAtEdges(chars, s => s.Strike, s => s with { Strike = false });
    }

    private static List<TextSpan> DropAtEdges(List<TextSpan> spans, Func<TextStyle, bool> has, Func<TextStyle, TextStyle> drop)
    {
        if (!spans.Any(s => has(s.Style))) return spans;
        var result = new List<TextSpan>();
        for (int i = 0; i < spans.Count; i++)
        {
            if (!Has(i))
            {
                result.Add(spans[i]);
                continue;
            }
            int end = i;
            while (end + 1 < spans.Count && Has(end + 1)) end++;
            var run = spans.GetRange(i, end - i + 1);
            int lead = 0, total = run.Sum(s => s.Length);
            var text = string.Concat(run.Select(s => s.Text));
            while (lead < total && char.IsWhiteSpace(text[lead])) lead++;
            int tail = total;
            while (tail > lead && char.IsWhiteSpace(text[tail - 1])) tail--;
            var line = new NoteLine { Spans = run };
            result.AddRange(line.Slice(0, lead).Select(s => s with { Style = drop(s.Style) }));
            result.AddRange(line.Slice(lead, tail));
            result.AddRange(line.Slice(tail, total).Select(s => s with { Style = drop(s.Style) }));
            i = end;
        }
        return Merge(result);

        bool Has(int i) => spans[i].Kind == SpanKind.Text && has(spans[i].Style);
    }

    private static List<TextSpan> Merge(IEnumerable<TextSpan> spans)
    {
        var result = new List<TextSpan>();
        foreach (var span in spans)
        {
            if (span.Kind == SpanKind.Text && span.Text.Length == 0) continue;
            if (result.Count > 0 && result[^1] is { Kind: SpanKind.Text } last && span.Kind == SpanKind.Text && last.Style == span.Style)
            {
                result[^1] = last with { Text = last.Text + span.Text };
            }
            else
            {
                result.Add(span);
            }
        }
        return result;
    }

    // --- Inline reading

    private enum NodeType { Text, Code, Break, Image, Tag, SpanTag, Link, Delimiter }

    private sealed class Node(NodeType type, string text)
    {
        public NodeType Type { get; } = type;
        public string Text { get; } = text;
        public bool IsClose { get; init; }
        public string Name { get; init; } = string.Empty;
        public string? Url { get; init; }
        public bool Matched { get; set; }
        // Delimiter runs only:
        public char Char { get; init; }
        public int Count { get; set; }
        public int Original { get; init; }
        public bool CanOpen { get; init; }
        public bool CanClose { get; init; }
        public List<int> Opens { get; } = [];
        public List<int> Closes { get; } = [];
    }

    public static List<TextSpan> ParseInline(string text)
    {
        if (text.Length == 0) return [];
        if (text.AsSpan().IndexOfAny("*_~`[<&") < 0) return [new TextSpan(text, TextStyle.Plain)];

        var nodes = new List<Node>();
        Scan(text, 0, text.Length, nodes, insideLink: false);
        MatchTags(nodes);
        MatchEmphasis(nodes);
        return Render(nodes);
    }

    private static void Scan(string s, int from, int to, List<Node> nodes, bool insideLink)
    {
        int plain = from, i = from;
        while (i < to)
        {
            char c = s[i];
            int start = i;
            Node? node = null;
            Match m;
            switch (c)
            {
                case '`':
                {
                    int n = RunLength(s, i, to);
                    int end = CodeEnd(s, i, n, to);
                    if (end > 0)
                    {
                        var code = s[(i + n)..end];
                        if (n > 1 && code.Length > 2 && code[0] == ' ' && code[^1] == ' ') code = code[1..^1];
                        if (code.Length > 0) node = new Node(NodeType.Code, code);
                        i = end + n;
                    }
                    if (node is null) i = start + n;
                    break;
                }
                case '<':
                    if ((m = TagRegex().Match(s, i)).Success && Fits(m))
                    {
                        node = new Node(NodeType.Tag, m.Value)
                        {
                            IsClose = m.Groups[1].Length > 0,
                            Name = m.Groups[2].Value switch { "strong" => "b", "em" => "i", "del" => "s", var name => name }
                        };
                    }
                    else if ((m = SpanOpenRegex().Match(s, i)).Success && Fits(m))
                    {
                        node = new Node(NodeType.SpanTag, m.Value) { Name = "span", Url = m.Groups[1].Value };
                    }
                    else if (string.CompareOrdinal(s, i, "</span>", 0, 7) == 0 && i + 7 <= to)
                    {
                        node = new Node(NodeType.SpanTag, "</span>") { Name = "span", IsClose = true };
                    }
                    else if ((m = BreakRegex().Match(s, i)).Success && Fits(m))
                    {
                        node = new Node(NodeType.Break, m.Value);
                    }
                    i += node?.Text.Length ?? 1;
                    break;
                case '&':
                    if ((m = EntityRegex().Match(s, i)).Success && Fits(m))
                    {
                        node = new Node(NodeType.Text, ((char)int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToString());
                        i += m.Length;
                    }
                    else i++;
                    break;
                case '!':
                    if ((m = ImageRegex().Match(s, i)).Success && Fits(m))
                    {
                        node = new Node(NodeType.Image, m.Groups[1].Value) { Url = m.Groups[2].Value };
                        i += m.Length;
                    }
                    else i++;
                    break;
                case '[':
                    if ((m = WikiRegex().Match(s, i)).Success && Fits(m))
                    {
                        i += m.Length;
                    }
                    else if (!insideLink && FindLinkEnd(s, i, to, out int labelEnd, out m))
                    {
                        Flush(start);
                        nodes.Add(new Node(NodeType.Link, "[") { Url = m.Groups[1].Value });
                        Scan(s, i + 1, labelEnd, nodes, insideLink: true);
                        nodes.Add(new Node(NodeType.Link, "]") { IsClose = true });
                        i = plain = labelEnd + m.Length;
                    }
                    else i++;
                    break;
                case 'h':
                    if ((m = UrlRegex().Match(s, i)).Success && Fits(m)) i += m.Length; else i++;
                    break;
                case '\\':
                    // Kept visible on purpose: unescaping would eat backslashes from Windows paths such as C:\*.txt.
                    i += i + 1 < to && s[i + 1] is '*' or '_' or '~' or '`' or '[' or ']' or '<' ? 2 : 1;
                    break;
                case '*' or '_' or '~':
                {
                    int n = RunLength(s, i, to);
                    if (c != '~' || n == 2) node = Delimiter(s, i, n, c);
                    i += n;
                    break;
                }
                default:
                    i++;
                    break;
            }

            if (node is null) continue;
            Flush(start);
            nodes.Add(node);
            plain = i;

            bool Fits(Match match) => match.Index + match.Length <= to;
        }
        Flush(to);

        void Flush(int end)
        {
            if (end > plain) nodes.Add(new Node(NodeType.Text, s[plain..end]));
        }
    }

    private static int RunLength(string s, int start, int to)
    {
        int end = start;
        while (end < to && s[end] == s[start]) end++;
        return end - start;
    }

    /// <summary>Kodu kapatan ters tırnakların başladığı yer; kapanmıyorsa -1.</summary>
    private static int CodeEnd(string s, int start, int fence, int to)
    {
        for (int i = start + fence; i < to; i++)
        {
            if (s[i] != '`') continue;
            int run = RunLength(s, i, to);
            if (run == fence) return i;
            i += run - 1;
        }
        return -1;
    }

    private static bool FindLinkEnd(string s, int start, int to, out int labelEnd, out Match end)
    {
        int depth = 0;
        for (labelEnd = start; labelEnd < to; labelEnd++)
        {
            if (s[labelEnd] == '`')
            {
                int run = RunLength(s, labelEnd, to), code = CodeEnd(s, labelEnd, run, to);
                labelEnd = (code > 0 ? code : labelEnd) + run - 1;
            }
            else if (s[labelEnd] == '[') depth++;
            else if (s[labelEnd] == ']' && --depth == 0) break;
        }
        end = labelEnd < to ? LinkEndRegex().Match(s, labelEnd) : Match.Empty;
        return end.Success && end.Length > 0 && labelEnd + end.Length <= to && labelEnd > start + 1;
    }

    private static Node Delimiter(string s, int start, int count, char c)
    {
        char before = start > 0 ? s[start - 1] : ' ';
        char after = start + count < s.Length ? s[start + count] : ' ';
        bool spaceBefore = char.IsWhiteSpace(before), spaceAfter = char.IsWhiteSpace(after);
        bool punctBefore = IsPunctuation(before), punctAfter = IsPunctuation(after);
        bool left = !spaceAfter && (!punctAfter || spaceBefore || punctBefore);
        bool right = !spaceBefore && (!punctBefore || spaceAfter || punctAfter);
        return new Node(NodeType.Delimiter, new string(c, count))
        {
            Char = c,
            Count = count,
            Original = count,
            CanOpen = left && (c != '_' || !right || punctBefore),
            CanClose = right && (c != '_' || !left || punctAfter)
        };
    }

    private static bool IsPunctuation(char c) => char.IsPunctuation(c) || char.IsSymbol(c);

    private static void MatchTags(List<Node> nodes)
    {
        var open = new Dictionary<string, Stack<Node>>();
        foreach (var node in nodes.Where(n => n.Type is NodeType.Tag or NodeType.SpanTag))
        {
            if (!open.TryGetValue(node.Name, out var stack)) open[node.Name] = stack = new Stack<Node>();
            if (!node.IsClose) stack.Push(node);
            else if (stack.Count > 0) stack.Pop().Matched = node.Matched = true;
        }
    }

    /// <summary>CommonMark'ın vurgu eşleştirme kuralı.</summary>
    private static void MatchEmphasis(List<Node> nodes)
    {
        var active = nodes.Where(n => n.Type == NodeType.Delimiter).ToList();
        int c = 0;
        while (c < active.Count)
        {
            var closer = active[c];
            if (!closer.CanClose || closer.Count == 0)
            {
                c++;
                continue;
            }
            int o = c - 1;
            for (; o >= 0; o--)
            {
                var candidate = active[o];
                if (candidate.Char != closer.Char || !candidate.CanOpen || candidate.Count == 0) continue;
                bool blocked = (candidate.CanClose || closer.CanOpen)
                               && (candidate.Original + closer.Original) % 3 == 0
                               && (candidate.Original % 3 != 0 || closer.Original % 3 != 0);
                if (!blocked) break;
            }
            if (o < 0)
            {
                c++;
                continue;
            }

            var opener = active[o];
            int used = opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
            opener.Opens.Add(used);
            closer.Closes.Add(used);
            opener.Count -= used;
            closer.Count -= used;
            active.RemoveRange(o + 1, c - o - 1);
            c = o + 1;
            if (opener.Count == 0)
            {
                active.RemoveAt(o);
                c--;
            }
            if (closer.Count == 0) active.RemoveAt(c);
        }
    }

    private static List<TextSpan> Render(List<Node> nodes)
    {
        var result = new List<TextSpan>();
        int bold = 0, italic = 0, strike = 0, underline = 0;
        var styles = new List<string>();
        string? link = null;

        foreach (var node in nodes)
        {
            switch (node.Type)
            {
                case NodeType.Text: Add(node.Text); break;
                case NodeType.Code: result.Add(new TextSpan(node.Text, Current() with { Code = true })); break;
                case NodeType.Break: result.Add(new TextSpan(string.Empty, TextStyle.Plain, SpanKind.Break)); break;
                case NodeType.Image: result.Add(new TextSpan(node.Text, TextStyle.Plain, SpanKind.Image, node.Url)); break;
                case NodeType.Link: link = node.IsClose ? null : node.Url; break;
                case NodeType.Tag or NodeType.SpanTag when !node.Matched: Add(node.Text); break;
                case NodeType.SpanTag:
                    if (node.IsClose) styles.RemoveAt(styles.Count - 1); else styles.Add(node.Url!);
                    break;
                case NodeType.Tag:
                {
                    int step = node.IsClose ? -1 : 1;
                    switch (node.Name)
                    {
                        case "b": bold += step; break;
                        case "i": italic += step; break;
                        case "s": strike += step; break;
                        default: underline += step; break;
                    }
                    break;
                }
                case NodeType.Delimiter:
                    foreach (int used in node.Closes) Step(node.Char, used, -1);
                    if (node.Count > 0) Add(new string(node.Char, node.Count));
                    foreach (int used in node.Opens) Step(node.Char, used, 1);
                    break;
            }
        }
        return Normalize(result);

        void Add(string value) => result.Add(new TextSpan(value, Current()));

        void Step(char c, int used, int step)
        {
            if (c == '~') strike += step;
            else if (used == 2) bold += step;
            else italic += step;
        }

        TextStyle Current()
        {
            string? color = null, highlight = null;
            int size = 0;
            foreach (var part in styles.SelectMany(s => s.Split(';')))
            {
                var value = part[(part.IndexOf(':') + 1)..];
                if (part.StartsWith("color", StringComparison.Ordinal)) color = value.ToLowerInvariant();
                else if (part.StartsWith("background", StringComparison.Ordinal)) highlight = value.ToLowerInvariant();
                else size = int.Parse(value[..^2], CultureInfo.InvariantCulture);
            }
            return new TextStyle
            {
                Bold = bold > 0, Italic = italic > 0, Strike = strike > 0, Underline = underline > 0,
                Color = color, Highlight = highlight, Size = size, Link = link
            };
        }
    }
}
