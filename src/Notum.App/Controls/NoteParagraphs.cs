using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Notum.App.Services;

namespace Notum.App.Controls;

/// <summary>
/// <see cref="NoteLine"/> ile WPF paragrafı arasındaki eşleme. Satırın türü, girintisi ve işareti paragrafa ekli
/// özelliklerde durur; WPF bunları geri al/yinele sırasında da korur.
/// </summary>
internal static class NoteParagraphs
{
    public const string CodeFont = "Cascadia Code, Consolas, Courier New";
    public const double ListIndent = 24;

    private static readonly FontFamily CodeFontFamily = new(CodeFont);
    // Half-transparent neutrals stay readable on both light and dark themes.
    private static readonly Brush CodeBackground = Frozen(0x22, 0x80, 0x80, 0x80);
    private static readonly Brush QuoteBar = Frozen(0xFF, 0x3B, 0x82, 0xF6);
    private static readonly Brush QuoteBackground = Frozen(0x14, 0x3B, 0x82, 0xF6);
    private static readonly Brush DoneText = Frozen(0xFF, 0x8A, 0x96, 0xA8);
    private static readonly Brush LinkText = Frozen(0xFF, 0x3B, 0x82, 0xF6);
    private const byte HighlightAlpha = 0x66;

    private static readonly DependencyProperty KindProperty = Register("Kind", LineKind.Text);
    private static readonly DependencyProperty LevelProperty = Register("Level", 1);
    private static readonly DependencyProperty IndentProperty = Register("Indent", 0);
    private static readonly DependencyProperty CheckedProperty = Register("Checked", false);
    private static readonly DependencyProperty NumberProperty = Register("Number", 0);
    private static readonly DependencyProperty LanguageProperty = Register("Language", string.Empty);

    // AffectsRender matters: the text tree reports a change (and saves it) only for properties that can alter the look.
    private static DependencyProperty Register<T>(string name, T defaultValue) =>
        DependencyProperty.RegisterAttached("Note" + name, typeof(T), typeof(NoteParagraphs),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender));

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    public static LineKind GetKind(Paragraph p) => (LineKind)p.GetValue(KindProperty);
    public static int GetIndent(Paragraph p) => (int)p.GetValue(IndentProperty);
    public static int GetNumber(Paragraph p) => (int)p.GetValue(NumberProperty);
    public static bool IsChecked(Paragraph p) => (bool)p.GetValue(CheckedProperty);
    public static LineAlign GetAlign(Paragraph p) => p.TextAlignment switch
    {
        TextAlignment.Center => LineAlign.Center,
        TextAlignment.Right => LineAlign.Right,
        TextAlignment.Justify => LineAlign.Justify,
        _ => LineAlign.Left
    };

    // --- Line → paragraph

    public static Paragraph Create(NoteLine line, double fontSize, Func<string, ImageSource?> loadImage, double maxImageWidth)
    {
        var paragraph = new Paragraph();
        SetSpans(paragraph, line, loadImage, maxImageWidth);
        SetFormat(paragraph, line, fontSize);
        return paragraph;
    }

    public static void SetSpans(Paragraph paragraph, NoteLine line, Func<string, ImageSource?> loadImage, double maxImageWidth)
    {
        paragraph.Inlines.Clear();
        bool code = line.Kind == LineKind.Code;
        for (int i = 0; i < line.Spans.Count; i++)
        {
            var span = line.Spans[i];
            if (code || span.Style.Link is null || span.Kind != SpanKind.Text)
            {
                paragraph.Inlines.Add(CreateInline(code ? span with { Style = TextStyle.Plain } : span, loadImage, maxImageWidth));
                continue;
            }
            var link = new Hyperlink { Tag = span.Style.Link, Foreground = LinkText };
            for (; i < line.Spans.Count && line.Spans[i].Kind == SpanKind.Text && line.Spans[i].Style.Link == span.Style.Link; i++)
            {
                link.Inlines.Add(CreateInline(line.Spans[i], loadImage, maxImageWidth));
            }
            i--;
            paragraph.Inlines.Add(link);
        }
    }

    public static Inline CreateInline(TextSpan span, Func<string, ImageSource?> loadImage, double maxImageWidth)
    {
        if (span.Kind == SpanKind.Break) return new LineBreak();
        if (span.Kind == SpanKind.Image) return CreateImage(span, loadImage, maxImageWidth);

        var run = new Run(span.Text);
        ApplyStyle(run, span.Style);
        return run;
    }

    public static void ApplyStyle(Run run, TextStyle style)
    {
        if (style.Bold) run.FontWeight = FontWeights.Bold;
        if (style.Italic) run.FontStyle = FontStyles.Italic;
        if (style.Underline || style.Strike) run.TextDecorations = Decorations(style.Underline, style.Strike);
        if (style.Color is not null) run.Foreground = ColorBrush(style.Color);
        if (style.Highlight is not null) run.Background = HighlightBrush(style.Highlight);
        if (style.Size > 0) run.FontSize = style.Size;
        if (style.Code)
        {
            run.FontFamily = CodeFontFamily;
            run.Background = CodeBackground;
        }
    }

    public static TextDecorationCollection Decorations(bool underline, bool strike)
    {
        var result = new TextDecorationCollection();
        if (underline) result.Add(TextDecorations.Underline);
        if (strike) result.Add(TextDecorations.Strikethrough);
        return result;
    }

    public static Brush ColorBrush(string hex) => ToBrush(hex, 0xFF);
    public static Brush HighlightBrush(string hex) => ToBrush(hex, HighlightAlpha);

    private static Brush ToBrush(string hex, byte alpha)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        return Frozen(alpha, color.R, color.G, color.B);
    }

    private static InlineUIContainer CreateImage(TextSpan span, Func<string, ImageSource?> loadImage, double maxWidth)
    {
        UIElement child = loadImage(span.Url ?? string.Empty) is { } source
            ? new Image
            {
                Source = source,
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                MaxHeight = 320,
                MaxWidth = maxWidth,
                ToolTip = span.Text
            }
            : new TextBlock { Text = $"[Görsel: {span.Text}]", FontStyle = FontStyles.Italic, Opacity = 0.7 };
        return new InlineUIContainer(child) { Tag = span };
    }

    /// <summary>Resmi dosyayı kilitlemeden ve gereğinden büyük açmadan yükler; açılamıyorsa <c>null</c>.</summary>
    public static ImageSource? LoadImage(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            int width = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0].PixelWidth;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 1600) image.DecodePixelWidth = 1600;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or ArgumentException or OverflowException)
        {
            AppLogger.LogError("NoteParagraphs.LoadImage", ex);
            return null;
        }
    }

    public static void SetFormat(Paragraph p, NoteLine line, double fontSize)
    {
        Set(p, KindProperty, line.Kind);
        Set(p, LevelProperty, line.Level);
        Set(p, IndentProperty, line.Indent);
        Set(p, CheckedProperty, line.Checked);
        Set(p, NumberProperty, line.Number);
        Set(p, LanguageProperty, line.Language);

        double left = line.Kind switch
        {
            LineKind.Bullet or LineKind.Number or LineKind.Task => ListIndent * (line.Indent + 1),
            _ => ListIndent * line.Indent
        };
        bool heading = line.Kind == LineKind.Heading, quote = line.Kind == LineKind.Quote, code = line.Kind == LineKind.Code;
        Set(p, Block.MarginProperty, new Thickness(left, heading ? 6 : 0, 0, heading ? 2 : 0));
        Set(p, Block.TextAlignmentProperty, line.Align switch
        {
            LineAlign.Center => TextAlignment.Center,
            LineAlign.Right => TextAlignment.Right,
            LineAlign.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left
        });
        SetOrClear(p, TextElement.FontSizeProperty, heading ? Math.Round(fontSize * HeadingScale(line.Level), 1) : null);
        SetOrClear(p, TextElement.FontWeightProperty, heading ? FontWeights.SemiBold : null);
        SetOrClear(p, TextElement.FontFamilyProperty, code ? CodeFontFamily : null);
        SetOrClear(p, TextElement.BackgroundProperty, code ? CodeBackground : quote ? QuoteBackground : null);
        SetOrClear(p, TextElement.ForegroundProperty, line is { Kind: LineKind.Task, Checked: true } ? DoneText : null);
        SetOrClear(p, Block.BorderBrushProperty, quote ? QuoteBar : null);
        SetOrClear(p, Block.BorderThicknessProperty, quote ? new Thickness(3 * Math.Max(1, line.Level), 0, 0, 0) : null);
        SetOrClear(p, Block.PaddingProperty, quote ? new Thickness(9, 1, 6, 1) : code ? new Thickness(10, 0, 10, 0) : null);
        SetOrClear(p, FrameworkContentElement.LanguageProperty, code ? System.Windows.Markup.XmlLanguage.GetLanguage("zxx") : null);
    }

    public static double HeadingScale(int level) => level switch { 1 => 1.6, 2 => 1.35, 3 => 1.18, _ => 1.05 };

    private static void Set(DependencyObject target, DependencyProperty property, object value)
    {
        if (!Equals(target.GetValue(property), value)) target.SetValue(property, value);
    }

    private static void SetOrClear(DependencyObject target, DependencyProperty property, object? value)
    {
        if (value is not null) Set(target, property, value);
        else if (target.ReadLocalValue(property) != DependencyProperty.UnsetValue) target.ClearValue(property);
    }

    // --- Paragraph → line

    /// <summary>Paragrafın yalnızca türü ve biçimi; metni boştur.</summary>
    public static NoteLine ReadFormat(Paragraph p) => new()
    {
        Kind = GetKind(p),
        Level = (int)p.GetValue(LevelProperty),
        Indent = GetIndent(p),
        Checked = IsChecked(p),
        Number = GetNumber(p),
        Language = (string)p.GetValue(LanguageProperty),
        Align = GetAlign(p)
    };

    public static NoteLine Read(Paragraph p, Color? defaultColor)
    {
        var line = ReadFormat(p);
        ReadInlines(p.Inlines, p, line.Spans, defaultColor);
        return line;
    }

    public static void ReadInlines(InlineCollection inlines, Paragraph paragraph, List<TextSpan> result, Color? defaultColor, string? link = null)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case Run run when run.Text.Length > 0:
                    result.Add(new TextSpan(run.Text, ReadStyle(run, paragraph, defaultColor) with { Link = link }));
                    break;
                case LineBreak:
                    result.Add(new TextSpan(string.Empty, TextStyle.Plain, SpanKind.Break));
                    break;
                case InlineUIContainer { Tag: TextSpan image }:
                    result.Add(image);
                    break;
                case Hyperlink hyperlink:
                    ReadInlines(hyperlink.Inlines, paragraph, result, defaultColor, LinkTarget(hyperlink) ?? link);
                    break;
                case Span span:
                    ReadInlines(span.Inlines, paragraph, result, defaultColor, link);
                    break;
            }
        }
    }

    public static string? LinkTarget(Hyperlink link)
    {
        var url = link.Tag as string ?? link.NavigateUri?.OriginalString;
        return string.IsNullOrWhiteSpace(url) || url.Any(char.IsWhiteSpace) ? null : url;
    }

    private static TextStyle ReadStyle(Run run, Paragraph paragraph, Color? defaultColor)
    {
        bool underline = false, strike = false;
        Color? color = null, highlight = null;
        double size = 0;
        for (DependencyObject? node = run; node is Inline inline; node = inline.Parent)
        {
            if (inline is not Hyperlink)
            {
                foreach (var decoration in inline.TextDecorations ?? [])
                {
                    underline |= decoration.Location == TextDecorationLocation.Underline;
                    strike |= decoration.Location == TextDecorationLocation.Strikethrough;
                }
                color ??= (inline.ReadLocalValue(TextElement.ForegroundProperty) as SolidColorBrush)?.Color;
            }
            highlight ??= (inline.ReadLocalValue(TextElement.BackgroundProperty) as SolidColorBrush)?.Color;
            if (size == 0 && inline.ReadLocalValue(TextElement.FontSizeProperty) is double local) size = local;
        }
        bool code = GetKind(paragraph) != LineKind.Code && run.FontFamily.Source == CodeFont;
        return new TextStyle
        {
            Bold = run.FontWeight >= FontWeights.Bold,
            Italic = run.FontStyle != FontStyles.Normal,
            Underline = underline,
            Strike = strike,
            Code = code,
            Color = color is null || color == defaultColor ? null : Hex(color.Value),
            Highlight = highlight is null || highlight.Value.A == 0 || code ? null : Hex(highlight.Value),
            Size = size > 0 && Math.Abs(size - paragraph.FontSize) >= 0.6 ? (int)Math.Round(size) : 0
        };
    }

    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    // --- Positions

    /// <summary>Paragrafın başından konuma kadar <see cref="TextSpan.Length"/> birimiyle uzaklık.</summary>
    public static int OffsetOf(Paragraph p, TextPointer position)
    {
        int offset = 0;
        for (var at = p.ContentStart; at is not null && at.CompareTo(position) < 0; at = at.GetNextContextPosition(LogicalDirection.Forward))
        {
            switch (at.GetPointerContext(LogicalDirection.Forward))
            {
                case TextPointerContext.Text:
                    int length = at.GetTextRunLength(LogicalDirection.Forward);
                    int before = at.GetOffsetToPosition(position);
                    if (before <= length) return offset + before;
                    offset += length;
                    break;
                case TextPointerContext.EmbeddedElement:
                    offset++;
                    break;
                case TextPointerContext.ElementStart when at.GetAdjacentElement(LogicalDirection.Forward) is LineBreak:
                    offset++;
                    break;
            }
        }
        return offset;
    }

    public static TextPointer PointerAt(Paragraph p, int offset)
    {
        var at = p.ContentStart;
        while (at is not null && at.CompareTo(p.ContentEnd) < 0)
        {
            switch (at.GetPointerContext(LogicalDirection.Forward))
            {
                case TextPointerContext.Text:
                    int length = at.GetTextRunLength(LogicalDirection.Forward);
                    if (offset <= length) return at.GetPositionAtOffset(offset) ?? at;
                    offset -= length;
                    break;
                case TextPointerContext.EmbeddedElement:
                case TextPointerContext.ElementStart when at.GetAdjacentElement(LogicalDirection.Forward) is LineBreak:
                    if (offset == 0) return at;
                    offset--;
                    break;
            }
            at = at.GetNextContextPosition(LogicalDirection.Forward);
        }
        return p.ContentEnd;
    }

    // --- Rich text from other programs

    /// <summary>Word gibi programlardan gelen belgeyi not satırlarına çevirir.</summary>
    public static List<NoteLine> ReadForeign(FlowDocument document)
    {
        var lines = new List<NoteLine>();
        ReadBlocks(document.Blocks, lines, 0);
        while (lines.Count > 1 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static void ReadBlocks(BlockCollection blocks, List<NoteLine> lines, int indent, Func<NoteLine>? listLine = null)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph p:
                    var line = listLine?.Invoke() ?? new NoteLine { Align = GetAlign(p) };
                    listLine = null;
                    ReadInlines(p.Inlines, p, line.Spans, null);
                    CleanForeign(line, p);
                    lines.Add(line);
                    break;
                case Section section:
                    ReadBlocks(section.Blocks, lines, indent, listLine);
                    break;
                case List list:
                    bool numbered = list.MarkerStyle is TextMarkerStyle.Decimal or TextMarkerStyle.LowerLatin or TextMarkerStyle.UpperLatin
                        or TextMarkerStyle.LowerRoman or TextMarkerStyle.UpperRoman;
                    foreach (var item in list.ListItems)
                    {
                        ReadBlocks(item.Blocks, lines, indent + 1, () => new NoteLine { Kind = numbered ? LineKind.Number : LineKind.Bullet, Indent = Math.Min(8, indent) });
                    }
                    break;
                case Table table:
                    foreach (var row in table.RowGroups.SelectMany(g => g.Rows))
                    {
                        var cells = row.Cells.Select(c => new TextRange(c.ContentStart, c.ContentEnd).Text.ReplaceLineEndings(" ").Trim());
                        lines.Add(NoteLine.FromText("| " + string.Join(" | ", cells) + " |"));
                    }
                    break;
            }
        }
    }

    private static void CleanForeign(NoteLine line, Paragraph p)
    {
        var sizes = line.Spans.Where(s => s.Kind == SpanKind.Text && !string.IsNullOrWhiteSpace(s.Text))
            .Select(s => s.Style.Size > 0 ? s.Style.Size : p.FontSize).Distinct().ToList();
        if (line.Kind == LineKind.Text && sizes.Count == 1 && sizes[0] >= 17 && line.Length < 200)
        {
            line.Kind = LineKind.Heading;
            line.Level = sizes[0] >= 21 ? 1 : 2;
        }
        // Word marks every run with its own size and black colour; keeping those would fight the note's font and dark themes.
        line.Spans = NoteMarkdown.Normalize(line.Spans.Select(s => s with
        {
            Text = s.Text.Replace('\u00A0', ' '),
            Style = s.Style with
            {
                Size = 0,
                Bold = s.Style.Bold && line.Kind != LineKind.Heading,
                Color = IsColorful(s.Style.Color) ? s.Style.Color : null,
                Highlight = IsColorful(s.Style.Highlight) ? s.Style.Highlight : null
            }
        }));
    }

    private static bool IsColorful(string? hex)
    {
        if (hex is null) return false;
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 60;
    }
}
