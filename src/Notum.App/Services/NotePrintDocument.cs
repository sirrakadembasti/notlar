using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Notum.App.Controls;
using Notum.App.Models;

namespace Notum.App.Services;

/// <summary>Yazdırılacak bir not. Kilitli notta <see cref="IsLocked"/> verilir ve içerik hiç taşınmaz.</summary>
public sealed record PrintableNote(string Title, string Details, string Markdown, bool IsLocked = false, Func<string, string?>? ResolveImagePath = null);

/// <summary>Notlardan A4 sayfa düzeninde, açık renkli ve gerçek listeli bir belge kurar; yazıcı ve PDF aynı belgeyi kullanır.</summary>
public static class NotePrintDocument
{
    /// <summary>A4, 96 dpi.</summary>
    public static readonly Size A4 = new(793.7, 1122.5);

    private const double Margin = 56;
    private const double BodySize = 13.5;
    private static readonly Brush Ink = Frozen("#0F172A");
    private static readonly Brush Muted = Frozen("#64748B");
    private static readonly Brush Line = Frozen("#CBD5E1");
    private static readonly Brush CodeFill = Frozen("#F1F5F9");
    private static readonly Brush QuoteFill = Frozen("#EFF6FF");
    private static readonly Brush Accent = Frozen("#2563EB");

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public static string DescribeNote(Note note)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(note.NotebookName)) parts.Add(note.NotebookName);
        parts.Add(note.UpdatedAt.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture));
        if (note.Tags.Count > 0) parts.Add(string.Join(" ", note.Tags.Select(t => t.DisplayName)));
        return string.Join("   •   ", parts);
    }

    public static FlowDocument Create(IReadOnlyList<PrintableNote> notes, string fontFamily, Size page, bool color = true)
    {
        var document = NewDocument(fontFamily, page.Width - 2 * Margin);
        document.PageWidth = page.Width;
        document.PageHeight = page.Height;
        document.PagePadding = new Thickness(Margin, Margin, Margin, Margin + 14);
        document.ColumnWidth = double.PositiveInfinity;

        for (int i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            var title = new Paragraph(new Run(note.Title)) { FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 3), KeepWithNext = true };
            if (i > 0) title.BreakPageBefore = true;
            document.Blocks.Add(title);
            document.Blocks.Add(new Paragraph(new Run(note.Details))
            {
                FontSize = 10.5, Foreground = Muted, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(0, 0, 0, 8),
                BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1)
            });
            if (note.IsLocked)
            {
                document.Blocks.Add(new Paragraph(new Run("[Şifreli not: içeriği dışa aktarılmadı]")) { FontStyle = FontStyles.Italic, Foreground = Muted });
            }
            else
            {
                AddLines(document.Blocks, NoteMarkdown.Parse(note.Markdown), note.ResolveImagePath, page.Width - 2 * Margin);
            }
        }
        if (!color) MakeGray(document);
        return document;
    }

    /// <summary>Renkleri yazıcının sürücüsüne bırakmadan griye çevirir; böylece önizleme ile çıktı aynı olur.</summary>
    private static void MakeGray(DependencyObject element)
    {
        foreach (var property in new[] { TextElement.ForegroundProperty, TextElement.BackgroundProperty, Block.BorderBrushProperty, TableCell.BorderBrushProperty, ListItem.BorderBrushProperty })
        {
            if (element.ReadLocalValue(property) is not SolidColorBrush { Color: var c }) continue;
            byte gray = NoteImages.Luminance(c.R, c.G, c.B);
            var brush = new SolidColorBrush(Color.FromArgb(c.A, gray, gray, gray));
            brush.Freeze();
            element.SetValue(property, brush);
        }
        if (element is Image { Source: System.Windows.Media.Imaging.BitmapSource source } image) image.Source = NoteImages.ToGray(source);
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().ToList()) MakeGray(child);
    }

    /// <summary>Word gibi programlara yapıştırmak için; liste ve başlıklar oranın kendi biçimleri olur.</summary>
    internal static FlowDocument CreateForClipboard(IReadOnlyList<NoteLine> lines)
    {
        var document = NewDocument("Segoe UI", 600);
        AddLines(document.Blocks, lines, null, 600);
        return document;
    }

    private static FlowDocument NewDocument(string fontFamily, double width) => new()
    {
        // WPF cannot embed the variable font correctly; its static sibling looks the same on paper.
        FontFamily = new FontFamily(fontFamily.Contains("Variable", StringComparison.OrdinalIgnoreCase) ? "Segoe UI" : fontFamily),
        FontSize = BodySize,
        Foreground = Ink,
        TextAlignment = TextAlignment.Left,
        IsOptimalParagraphEnabled = false,
        IsHyphenationEnabled = false,
        MaxPageWidth = Math.Max(width, 100) + 2 * Margin,
        Language = System.Windows.Markup.XmlLanguage.GetLanguage("tr-TR")
    };

    private static void AddLines(BlockCollection target, IReadOnlyList<NoteLine> lines, Func<string, string?>? resolveImage, double width)
    {
        for (int i = 0; i < lines.Count;)
        {
            var line = lines[i];
            if (line.IsList)
            {
                AddList(target, lines, ref i, line.Indent, resolveImage, width);
                continue;
            }
            if (line.Kind == LineKind.Code)
            {
                var code = new Paragraph
                {
                    FontFamily = new FontFamily(NoteParagraphs.CodeFont), FontSize = BodySize * 0.88, Background = CodeFill,
                    Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 4, 0, 6)
                };
                for (bool first = true; i < lines.Count && lines[i].Kind == LineKind.Code; i++, first = false)
                {
                    if (!first) code.Inlines.Add(new LineBreak());
                    code.Inlines.Add(new Run(lines[i].PlainText));
                }
                target.Add(code);
                continue;
            }
            if (TryAddTable(target, lines, ref i)) continue;
            target.Add(CreateParagraph(line, resolveImage, width));
            i++;
        }
    }

    private static Paragraph CreateParagraph(NoteLine line, Func<string, string?>? resolveImage, double width)
    {
        var p = new Paragraph { Margin = new Thickness(line.IsList ? 0 : line.Indent * NoteMarkdown.IndentPixels, 0, 0, 2) };
        if (line.Kind == LineKind.Task)
        {
            p.Inlines.Add(new Run(line.Checked ? "☑ " : "☐ ") { FontFamily = new FontFamily("Segoe UI Symbol"), Foreground = line.Checked ? Accent : Ink });
        }
        AddSpans(p.Inlines, line.Spans, resolveImage, width);
        p.TextAlignment = line.Align switch
        {
            LineAlign.Center => TextAlignment.Center,
            LineAlign.Right => TextAlignment.Right,
            LineAlign.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left
        };
        switch (line.Kind)
        {
            case LineKind.Heading:
                p.FontSize = BodySize * NoteParagraphs.HeadingScale(line.Level);
                p.FontWeight = FontWeights.Bold;
                p.Margin = new Thickness(p.Margin.Left, 9, 0, 4);
                p.KeepWithNext = true;
                break;
            case LineKind.Quote:
                p.Background = QuoteFill;
                p.BorderBrush = Accent;
                p.BorderThickness = new Thickness(3 * Math.Max(1, line.Level), 0, 0, 0);
                p.Padding = new Thickness(10, 3, 8, 3);
                p.Margin = new Thickness(p.Margin.Left, 0, 0, 0);
                break;
            case LineKind.Rule when line.Spans.Count == 0:
                p.FontSize = 4;
                p.BorderBrush = Line;
                p.BorderThickness = new Thickness(0, 0, 0, 1);
                p.Margin = new Thickness(0, 4, 0, 10);
                break;
        }
        return p;
    }

    private static void AddSpans(InlineCollection target, List<TextSpan> spans, Func<string, string?>? resolveImage, double width)
    {
        for (int i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            var inline = NoteParagraphs.CreateInline(span, url => NoteImages.Load(resolveImage?.Invoke(url)), width - 40);
            if (span.Style.Highlight is not null) inline.Background = NoteParagraphs.HighlightBrush(span.Style.Highlight);
            target.Add(inline);
            if (span.Style.Link is not { } link) continue;
            if (span.Style.Color is null) inline.Foreground = Accent;
            // Paper has no clickable links, so the address follows the text unless it is the text.
            if (link.StartsWith("attachment:", StringComparison.OrdinalIgnoreCase)) continue;
            bool isEnd = i + 1 == spans.Count || spans[i + 1].Style.Link != link;
            if (isEnd && !link.Contains(span.Text.Trim(), StringComparison.OrdinalIgnoreCase)) target.Add(new Run($" ({link})") { Foreground = Muted, FontSize = BodySize * 0.8 });
        }
    }

    private static void AddList(BlockCollection target, IReadOnlyList<NoteLine> lines, ref int i, int indent, Func<string, string?>? resolveImage, double width)
    {
        List? list = null;
        var kind = LineKind.Text;
        while (i < lines.Count && lines[i].IsList && lines[i].Indent >= indent)
        {
            var line = lines[i];
            if (line.Indent > indent && list?.ListItems.LastListItem is { } parent)
            {
                AddList(parent.Blocks, lines, ref i, line.Indent, resolveImage, width - 24);
                continue;
            }
            if (list is null || line.Kind != kind || line.Number > 0)
            {
                kind = line.Kind;
                list = new List
                {
                    MarkerStyle = kind switch
                    {
                        LineKind.Number => TextMarkerStyle.Decimal,
                        LineKind.Task => TextMarkerStyle.None,
                        _ => indent % 2 == 0 ? TextMarkerStyle.Disc : TextMarkerStyle.Circle
                    },
                    StartIndex = Math.Max(1, line.Number),
                    Margin = new Thickness(0),
                    Padding = new Thickness(kind == LineKind.Task ? 6 : 26, 0, 0, 0)
                };
                target.Add(list);
            }
            list.ListItems.Add(new ListItem(CreateParagraph(line, resolveImage, width)));
            i++;
        }
    }

    /// <summary>İçe aktarılmış Markdown tabloları editörde düz satırdır ama kâğıtta tablo olarak çıkar.</summary>
    private static bool TryAddTable(BlockCollection target, IReadOnlyList<NoteLine> lines, ref int i)
    {
        static bool IsRow(NoteLine l) => l.Kind == LineKind.Text && l.PlainText.Trim() is { Length: > 2 } t && t[0] == '|' && t[^1] == '|';
        static bool IsSeparator(NoteLine l) => IsRow(l) && l.PlainText.Contains('-') && l.PlainText.All(c => c is '|' or '-' or ':' or ' ');
        if (i + 1 >= lines.Count || !IsRow(lines[i]) || !IsSeparator(lines[i + 1])) return false;

        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 8), BorderBrush = Line, BorderThickness = new Thickness(1, 1, 0, 0) };
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        bool header = true;
        for (; i < lines.Count && IsRow(lines[i]); i++)
        {
            if (IsSeparator(lines[i])) continue;
            var row = new TableRow { Background = header ? CodeFill : null, FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal };
            foreach (var cell in lines[i].PlainText.Trim()[1..^1].Split('|'))
            {
                row.Cells.Add(new TableCell(new Paragraph(new Run(cell.Trim()))) { BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(6, 3, 6, 3) });
            }
            group.Rows.Add(row);
            header = false;
        }
        target.Add(table);
        return true;
    }
}

/// <summary>Sayfaların altına tarih ve sayfa numarası ekler.</summary>
public sealed class NumberedPaginator : DocumentPaginator
{
    private readonly DocumentPaginator _inner;
    private readonly FontFamily _font;
    private readonly string _stamp = "Notum  •  " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public NumberedPaginator(FlowDocument document)
    {
        _inner = ((IDocumentPaginatorSource)document).DocumentPaginator;
        _inner.PageSize = new Size(document.PageWidth, document.PageHeight);
        _inner.ComputePageCount();
        _font = document.FontFamily;
    }

    public override bool IsPageCountValid => true;
    public override int PageCount => _inner.PageCount;
    public override Size PageSize { get => _inner.PageSize; set => _inner.PageSize = value; }
    public override IDocumentPaginatorSource Source => _inner.Source;

    public override DocumentPage GetPage(int pageNumber)
    {
        var page = _inner.GetPage(pageNumber);
        if (page == DocumentPage.Missing) return page;
        // The preview asks for the same page again when the user goes back to it.
        if (VisualTreeHelper.GetParent(page.Visual) is ContainerVisual previous) previous.Children.Remove(page.Visual);

        var footer = new DrawingVisual();
        using (var dc = footer.RenderOpen())
        {
            double y = page.Size.Height - 44;
            dc.DrawText(Text(_stamp), new Point(56, y));
            var number = Text($"Sayfa {pageNumber + 1} / {PageCount}");
            dc.DrawText(number, new Point(page.Size.Width - 56 - number.Width, y));
        }
        var visual = new ContainerVisual();
        visual.Children.Add(page.Visual);
        visual.Children.Add(footer);
        return new DocumentPage(visual, page.Size, page.BleedBox, page.ContentBox);

        FormattedText Text(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(_font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10, Brushes.DimGray, 1);
    }
}

public static class NotePrinter
{
    /// <summary>Önizlemenin, yazıcının ve PDF'in ortak sayfaları.</summary>
    public static DocumentPaginator CreatePages(IReadOnlyList<PrintableNote> notes, string fontFamily, PrintSettings settings, Size paper, int repeat = 1)
    {
        var all = new NumberedPaginator(NotePrintDocument.Create(notes, fontFamily, settings.PageSize(paper), settings.Color));
        var pages = PrintSettings.ParsePages(settings.Pages, all.PageCount) ?? throw new InvalidOperationException("Sayfa aralığı anlaşılamadı.");
        if (repeat > 1) pages = Enumerable.Repeat(pages, repeat).SelectMany(p => p).ToArray();
        return pages.Length == all.PageCount && repeat == 1 ? all : new SelectedPagesPaginator(all, pages);
    }

    /// <summary>
    /// Notları PDF dosyasına yazar. Belge ayrı bir iş parçacığında kurulur, bu yüzden uzun dışa aktarımlar arayüzü dondurmaz.
    /// </summary>
    public static Task SavePdfAsync(string filePath, IReadOnlyList<PrintableNote> notes, string fontFamily, string title, PrintSettings? settings = null, Size? paper = null)
    {
        return PrinterService.RunSta(() =>
        {
            var bytes = PdfWriter.Write(CreatePages(notes, fontFamily, settings ?? new PrintSettings(Color: true), paper ?? NotePrintDocument.A4), title);
            System.IO.File.WriteAllBytes(filePath, bytes);
            return true;
        });
    }
}

/// <summary>Bir belgenin yalnızca verilen sayfaları; aynı sayfa birden çok kez istenebilir.</summary>
internal sealed class SelectedPagesPaginator(DocumentPaginator inner, int[] pages) : DocumentPaginator
{
    public override bool IsPageCountValid => true;
    public override int PageCount => pages.Length;
    public override Size PageSize { get => inner.PageSize; set => inner.PageSize = value; }
    public override IDocumentPaginatorSource Source => inner.Source;
    public override DocumentPage GetPage(int pageNumber) => pageNumber < pages.Length ? inner.GetPage(pages[pageNumber]) : DocumentPage.Missing;
}
