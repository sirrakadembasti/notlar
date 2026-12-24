using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Notum.App.Data;
using Notum.App.Services;

namespace Notum.App.Controls;

/// <summary>
/// Notun biçimli metin editörü. Her satır bir paragraftır; liste imleri, numaralar ve görev kutuları metnin parçası
/// değildir, <see cref="NoteMarkerLayer"/> tarafından paragrafın soluna çizilir. İçerik <see cref="Markdown"/> ile alınıp verilir.
/// </summary>
public class NoteTextEditor : RichTextBox
{
    internal const string ClipboardFormat = "Notum.Markdown";

    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown), typeof(string), typeof(NoteTextEditor),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((NoteTextEditor)d).OnMarkdownChanged((string?)e.NewValue)));

    private static readonly DependencyPropertyKey CaretFormatKey = DependencyProperty.RegisterReadOnly(
        nameof(CaretFormat), typeof(NoteCaretFormat), typeof(NoteTextEditor), new PropertyMetadata(new NoteCaretFormat()));
    public static readonly DependencyProperty CaretFormatProperty = CaretFormatKey.DependencyProperty;

    private static readonly RoutedUICommand[] BlockedCommands =
    [
        EditingCommands.ToggleBold, EditingCommands.ToggleItalic, EditingCommands.ToggleUnderline,
        EditingCommands.ToggleBullets, EditingCommands.ToggleNumbering,
        EditingCommands.ToggleSubscript, EditingCommands.ToggleSuperscript,
        EditingCommands.IncreaseFontSize, EditingCommands.DecreaseFontSize,
        EditingCommands.IncreaseIndentation, EditingCommands.DecreaseIndentation
    ];

    private bool _loading;
    private bool _typingPending;
    private bool _formatDirty;
    private readonly Dictionary<LineKey, string> _writtenLines = [];
    private bool _refreshQueued;
    private bool _numbersDirty = true;
    private readonly Dictionary<Paragraph, int> _numbers = [];
    private NoteMarkerLayer? _markers;

    static NoteTextEditor()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(NoteTextEditor), new FrameworkPropertyMetadata(typeof(RichTextBox)));
        FontSizeProperty.OverrideMetadata(typeof(NoteTextEditor), new FrameworkPropertyMetadata((d, _) => ((NoteTextEditor)d).Reload()));
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // A colour that was "default" in the old theme would otherwise be read back as a chosen colour.
        if (e.Property == ForegroundProperty && IsInitialized) Reload();
    }

    public NoteTextEditor()
    {
        // The theme gives paragraphs a blank line of margin; here a line is just a line.
        var paragraphStyle = new Style(typeof(Paragraph));
        paragraphStyle.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
        Resources.Add(typeof(Paragraph), paragraphStyle);
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(NoteLanguageSource.Turkish.IetfLanguageTag);
        NoteLanguageSource.Register();
        Document.PagePadding = new Thickness(4, 0, 4, 0);
        AutoWordSelection = false;
        IsInactiveSelectionHighlightEnabled = true;
        ContextMenu = new ContextMenu();

        TextChanged += (_, _) => OnDocumentChanged();
        SelectionChanged += (_, _) => QueueCaretFormat();
        SizeChanged += (_, _) => FitImages();
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => QueueRefresh()));
        CommandManager.AddPreviewExecutedHandler(this, OnPreviewExecuted);
        DataObject.AddCopyingHandler(this, OnCopying);
        DataObject.AddPastingHandler(this, OnPasting);
        ContextMenuOpening += (_, _) => FillContextMenu();
    }

    /// <summary>Notun kayıt biçimindeki metni.</summary>
    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    /// <summary>İmlecin bulunduğu yerin biçimi; araç çubuğundaki düğmeleri vurgulamak için.</summary>
    public NoteCaretFormat CaretFormat
    {
        get
        {
            if (_formatDirty) UpdateCaretFormat();
            return (NoteCaretFormat)GetValue(CaretFormatProperty);
        }
    }

    /// <summary>Resim adresini (<c>attachment:…</c>) dosya yoluna çevirir.</summary>
    public Func<string, string?>? ResolveImagePath { get; set; }

    /// <summary>Panodaki dosya veya görseli nota ekler; panoda metin varsa <c>false</c> döner ve metin yapıştırılır.</summary>
    public Func<bool>? PasteFilesOrImage { get; set; }

    /// <summary>Metin sınırı aşacağı için yapılmayan işlemde çağrılır.</summary>
    public event EventHandler? LimitReached;

    /// <summary>Bir bağlantı açılmak istendiğinde; <c>[[Not]]</c> bağlantısında köşeli ayraçlarla birlikte gelir.</summary>
    public event EventHandler<string>? LinkActivated;

    public int MaxLength { get; set; } = CollectionLimits.MaxNoteContentLength;

    private IEnumerable<Paragraph> Paragraphs => Document.Blocks.OfType<Paragraph>();

    private Color? DefaultColor => (Foreground as SolidColorBrush)?.Color;

    // --- Content in and out

    /// <summary>Düz metin; satırlar <c>\n</c> ile ayrılır.</summary>
    public string PlainText => string.Join('\n', ReadLines().Select(l => l.PlainText));

    internal List<NoteLine> ReadLines() => Paragraphs.Select(p => NoteParagraphs.Read(p, DefaultColor)).ToList();

    private void OnMarkdownChanged(string? value)
    {
        if (!_loading) Load(value ?? string.Empty);
    }

    private void Reload()
    {
        if (!_loading && Markdown.Length > 0) Load(Markdown);
    }

    /// <summary>İçeriği baştan kurar. Geri alma geçmişi de silinir: önceki nota veya kilitlenen metne dönülememelidir.</summary>
    private void Load(string markdown)
    {
        _loading = true;
        try
        {
            IsUndoEnabled = false;
            _writtenLines.Clear(); // It may hold the text of a note that has just been locked.
            Document.Blocks.Clear();
            Document.Blocks.AddRange(NoteMarkdown.Parse(markdown).Select(CreateParagraph).ToList());
            CaretPosition = Document.ContentStart;
            IsUndoEnabled = true;
        }
        finally
        {
            _loading = false;
        }
        _numbersDirty = true;
        ScrollToHome();
        UpdateCaretFormat();
        QueueRefresh();
    }

    public void ClearHistory()
    {
        IsUndoEnabled = false;
        IsUndoEnabled = true;
    }

    /// <summary>
    /// WPF hızlı yazılan harfleri biriktirip sonra ekler. Kendi işlemlerimiz araya girip sırayı bozmasın diye önce
    /// bekleyen harfler metne yazılır: <c>Copy</c> bunu yapar ve seçim boşken panoya dokunmaz.
    /// </summary>
    private void FlushTyping()
    {
        if (!_typingPending) return;
        _typingPending = false;
        Copy();
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        _typingPending = true;
        base.OnTextInput(e);
    }

    private void OnDocumentChanged()
    {
        _typingPending = false;
        if (_loading) return;
        _numbersDirty = true;
        _loading = true;
        try
        {
            SetCurrentValue(MarkdownProperty, NoteMarkdown.Write(ReadLines(), _writtenLines));
        }
        finally
        {
            _loading = false;
        }
        QueueCaretFormat();
        QueueRefresh();
    }

    private Paragraph CreateParagraph(NoteLine line) => NoteParagraphs.Create(line, FontSize, LoadImage, MaxImageWidth);

    private ImageSource? LoadImage(string url) => NoteImages.Load(ResolveImagePath?.Invoke(url));

    private double MaxImageWidth => Math.Max(120, ActualWidth - 60);

    private void FitImages()
    {
        foreach (var image in Paragraphs.SelectMany(p => p.Inlines).OfType<InlineUIContainer>().Select(c => c.Child).OfType<Image>())
        {
            image.MaxWidth = MaxImageWidth;
        }
        QueueRefresh();
    }

    // --- Editing helpers

    /// <summary>İşlemi tek bir geri alma adımı yapar; not sınırını aşan işlemi geri alıp haber verir.</summary>
    private void Edit(Action action)
    {
        if (IsReadOnly) return;
        FlushTyping();
        int before = Markdown.Length;
        BeginChange();
        try
        {
            action();
        }
        finally
        {
            EndChange();
        }
        if (Markdown.Length > MaxLength && Markdown.Length > before)
        {
            Undo();
            LimitReached?.Invoke(this, EventArgs.Empty);
        }
    }

    private Paragraph CurrentParagraph()
    {
        if (CaretPosition.Paragraph is { } paragraph) return paragraph;
        if (Document.Blocks.LastBlock is Paragraph last) return last;
        var created = CreateParagraph(new NoteLine());
        Document.Blocks.Add(created);
        CaretPosition = created.ContentStart;
        return created;
    }

    private List<Paragraph> SelectedParagraphs()
    {
        if (Selection.IsEmpty) return [CurrentParagraph()];
        var result = Paragraphs.Where(p => p.ContentEnd.CompareTo(Selection.Start) >= 0 && p.ContentStart.CompareTo(Selection.End) <= 0).ToList();
        // A selection that ends at the very start of a line does not visibly include that line.
        if (result.Count > 1 && NoteParagraphs.OffsetOf(result[^1], Selection.End) == 0 && result[^1].Inlines.Count > 0) result.RemoveAt(result.Count - 1);
        return result.Count > 0 ? result : [CurrentParagraph()];
    }

    private void Reformat(Paragraph paragraph, Action<NoteLine> change)
    {
        var format = NoteParagraphs.ReadFormat(paragraph);
        change(format);
        if (!format.IsList) format.Number = 0;
        if (format.Kind != LineKind.Task) format.Checked = false;
        NoteParagraphs.SetFormat(paragraph, format, FontSize);
    }

    private void SetLine(Paragraph paragraph, NoteLine line)
    {
        NoteParagraphs.SetSpans(paragraph, line, LoadImage, MaxImageWidth);
        NoteParagraphs.SetFormat(paragraph, line, FontSize);
    }

    private NoteLine ReadLine(Paragraph paragraph) => NoteParagraphs.Read(paragraph, DefaultColor);

    private void SetCaret(Paragraph paragraph, int offset) => CaretPosition = NoteParagraphs.PointerAt(paragraph, offset);

    private void ToggleTask(Paragraph paragraph) => Reformat(paragraph, f => f.Checked = !f.Checked);

    /// <summary>İmleçten önceki satır metni; <c>[[</c> tamamlaması için.</summary>
    internal (string Text, int Caret, bool IsCode) CaretLine()
    {
        if (CaretPosition.Paragraph is not { } p) return (string.Empty, 0, false);
        return (ReadLine(p).PlainText, NoteParagraphs.OffsetOf(p, CaretPosition), NoteParagraphs.GetKind(p) == LineKind.Code);
    }

    internal Rect CaretRect => CaretPosition.GetCharacterRect(LogicalDirection.Forward);

    /// <summary>İmlecin satırında bir aralığı metinle değiştirir.</summary>
    internal void ReplaceInCaretLine(int start, int length, string text) => Edit(() =>
    {
        var p = CurrentParagraph();
        Selection.Select(NoteParagraphs.PointerAt(p, start), NoteParagraphs.PointerAt(p, start + length));
        Selection.Text = text;
        Selection.Select(Selection.End, Selection.End);
    });

    // --- Commands of the toolbar and shortcuts

    /// <summary>Araç çubuğu ve kısayol eylemi. Değer alan eylemler <c>Ad:değer</c> biçimindedir (ör. <c>Color:#dc2626</c>).</summary>
    public void Execute(string token)
    {
        if (IsReadOnly) return;
        FlushTyping();
        var (name, value) = token.IndexOf(':') is var colon && colon > 0 ? (token[..colon], token[(colon + 1)..]) : (token, string.Empty);
        switch (name)
        {
            case "Undo": Undo(); break;
            case "Redo": Redo(); break;
            case "Bold": ToggleStyle(s => s.Bold, (s, on) => s with { Bold = on }, TextElement.FontWeightProperty, on => on ? FontWeights.Bold : CaretParagraphWeight); break;
            case "Italic": ToggleStyle(s => s.Italic, (s, on) => s with { Italic = on }, TextElement.FontStyleProperty, on => on ? FontStyles.Italic : FontStyles.Normal); break;
            case "Underline": ToggleStyle(s => s.Underline, (s, on) => s with { Underline = on }, Inline.TextDecorationsProperty, on => NoteParagraphs.Decorations(on, CaretFormat.Strike)); break;
            case "Strike": ToggleStyle(s => s.Strike, (s, on) => s with { Strike = on }, Inline.TextDecorationsProperty, on => NoteParagraphs.Decorations(CaretFormat.Underline, on)); break;
            case "Color": SetStyle(s => s with { Color = NullIfEmpty(value) }, TextElement.ForegroundProperty, value.Length > 0 ? NoteParagraphs.ColorBrush(value) : Foreground); break;
            case "Highlight": SetStyle(s => s with { Highlight = NullIfEmpty(value) }, TextElement.BackgroundProperty, value.Length > 0 ? NoteParagraphs.HighlightBrush(value) : Brushes.Transparent); break;
            case "Size":
                int size = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
                SetStyle(s => s with { Size = size }, TextElement.FontSizeProperty, size > 0 ? (double)size : CurrentParagraph().FontSize);
                break;
            case "Code": ToggleCode(); break;
            case "ClearFormat": ClearFormat(); break;
            case "H1": ToggleKind(LineKind.Heading, 1); break;
            case "H2": ToggleKind(LineKind.Heading, 2); break;
            case "H3": ToggleKind(LineKind.Heading, 3); break;
            case "Normal": Edit(() => SelectedParagraphs().ForEach(p => Reformat(p, ToPlain))); break;
            case "List": ToggleKind(LineKind.Bullet); break;
            case "Numbered": ToggleKind(LineKind.Number); break;
            case "Checklist": ToggleKind(LineKind.Task); break;
            case "Quote": ToggleKind(LineKind.Quote); break;
            case "Indent": ChangeIndent(1); break;
            case "Outdent": ChangeIndent(-1); break;
            case "Align":
                var align = Enum.Parse<LineAlign>(value);
                Edit(() => SelectedParagraphs().Where(p => !IsListKind(NoteParagraphs.GetKind(p)) && NoteParagraphs.GetKind(p) != LineKind.Code).ToList()
                    .ForEach(p => Reformat(p, f => f.Align = align)));
                break;
            case "Rule": InsertRule(); break;
        }
        UpdateCaretFormat();
    }

    private static string? NullIfEmpty(string value) => value.Length > 0 ? value : null;

    private static bool IsListKind(LineKind kind) => kind is LineKind.Bullet or LineKind.Number or LineKind.Task;

    private static void ToPlain(NoteLine format)
    {
        format.Kind = LineKind.Text;
        format.Level = 1;
        format.Indent = 0;
    }

    private FontWeight CaretParagraphWeight => CurrentParagraph().FontWeight;

    private void ToggleStyle(Func<TextStyle, bool> has, Func<TextStyle, bool, TextStyle> set, DependencyProperty property, Func<bool, object> value)
    {
        if (Selection.IsEmpty)
        {
            bool turnOn = !has(CaretFormat.Style);
            Selection.ApplyPropertyValue(property, value(turnOn));
            return;
        }
        var spans = SelectedSpans().Where(s => s.Kind == SpanKind.Text && !string.IsNullOrWhiteSpace(s.Text)).ToList();
        bool on = spans.Count == 0 || !spans.All(s => has(s.Style));
        TransformSelection(s => set(s, on));
    }

    private void SetStyle(Func<TextStyle, TextStyle> change, DependencyProperty property, object caretValue)
    {
        if (Selection.IsEmpty) Selection.ApplyPropertyValue(property, caretValue);
        else TransformSelection(change);
    }

    private IEnumerable<(Paragraph Paragraph, int From, int To)> SelectedRanges()
    {
        foreach (var p in SelectedParagraphs())
        {
            int from = Selection.Start.CompareTo(p.ContentStart) <= 0 ? 0 : NoteParagraphs.OffsetOf(p, Selection.Start);
            int to = Selection.End.CompareTo(p.ContentEnd) >= 0 ? int.MaxValue : NoteParagraphs.OffsetOf(p, Selection.End);
            yield return (p, from, to);
        }
    }

    private IEnumerable<TextSpan> SelectedSpans() => SelectedRanges().SelectMany(r => ReadLine(r.Paragraph).Slice(r.From, r.To));

    private void TransformSelection(Func<TextStyle, TextStyle> change) => Edit(() =>
    {
        var ranges = SelectedRanges().Where(r => NoteParagraphs.GetKind(r.Paragraph) != LineKind.Code).ToList();
        if (ranges.Count == 0) return;
        foreach (var (p, from, to) in ranges)
        {
            var line = ReadLine(p);
            int end = Math.Min(to, line.Length);
            var middle = line.Slice(from, end).Select(s => s.Kind == SpanKind.Text ? s with { Style = change(s.Style) } : s);
            SetLine(p, line.WithSpans([.. line.Slice(0, from), .. middle, .. line.Slice(end, line.Length)]));
        }
        Selection.Select(
            NoteParagraphs.PointerAt(ranges[0].Paragraph, ranges[0].From),
            ranges[^1].To == int.MaxValue ? ranges[^1].Paragraph.ContentEnd : NoteParagraphs.PointerAt(ranges[^1].Paragraph, ranges[^1].To));
    });

    private void ToggleCode()
    {
        var paragraphs = SelectedParagraphs();
        bool partOfLine = !Selection.IsEmpty && paragraphs.Count == 1 && NoteParagraphs.GetKind(paragraphs[0]) != LineKind.Code
            && SelectedRanges().First() is var (p, from, to) && (from > 0 || to < ReadLine(p).Length);
        if (partOfLine)
        {
            bool on = !SelectedSpans().All(s => s.Style.Code);
            TransformSelection(s => s with { Code = on });
            return;
        }

        bool toCode = paragraphs.Any(x => NoteParagraphs.GetKind(x) != LineKind.Code);
        Edit(() =>
        {
            foreach (var x in paragraphs)
            {
                var line = ReadLine(x);
                var plain = NoteLine.FromText(line.PlainText.Replace("\n", " ").Replace("\uFFFC", string.Empty));
                plain.Kind = toCode ? LineKind.Code : LineKind.Text;
                SetLine(x, plain);
            }
            CaretPosition = paragraphs[^1].ContentEnd;
        });
    }

    private void ClearFormat()
    {
        if (!Selection.IsEmpty)
        {
            TransformSelection(s => TextStyle.Plain with { Link = s.Link });
            return;
        }
        Edit(() =>
        {
            var p = CurrentParagraph();
            int caret = NoteParagraphs.OffsetOf(p, CaretPosition);
            var line = ReadLine(p);
            if (line.Kind == LineKind.Code) return;
            var plain = NoteMarkdown.Normalize(line.Spans.Select(s => s.Kind == SpanKind.Text ? s with { Style = TextStyle.Plain with { Link = s.Style.Link } } : s));
            SetLine(p, new NoteLine { Spans = plain });
            SetCaret(p, caret);
        });
    }

    private void ToggleKind(LineKind kind, int level = 1)
    {
        var paragraphs = SelectedParagraphs();
        bool remove = paragraphs.All(p => NoteParagraphs.GetKind(p) == kind && NoteParagraphs.ReadFormat(p).Level == level);
        Edit(() =>
        {
            foreach (var p in paragraphs)
            {
                var old = NoteParagraphs.GetKind(p);
                Reformat(p, f =>
                {
                    if (remove)
                    {
                        ToPlain(f);
                        return;
                    }
                    f.Kind = kind;
                    f.Level = level;
                    f.Number = 0;
                    if (IsListKind(kind))
                    {
                        f.Align = LineAlign.Left;
                        if (!IsListKind(old)) f.Indent = 0;
                    }
                });
            }
        });
    }

    private void ChangeIndent(int step) => Edit(() =>
    {
        foreach (var p in SelectedParagraphs().Where(p => NoteParagraphs.GetKind(p) is not (LineKind.Code or LineKind.Rule)))
        {
            Reformat(p, f => f.Indent = Math.Clamp(f.Indent + step, 0, 8));
        }
    });

    private void InsertRule() => Edit(() =>
    {
        var p = CurrentParagraph();
        var rule = CreateParagraph(new NoteLine { Kind = LineKind.Rule });
        var next = CreateParagraph(new NoteLine());
        Document.Blocks.InsertAfter(p, rule);
        Document.Blocks.InsertAfter(rule, next);
        if (p.Inlines.Count == 0 || ReadLine(p).Length == 0) Document.Blocks.Remove(p);
        CaretPosition = next.ContentStart;
    });

    /// <summary>Seçime veya imlece bağlantı koyar; boş adres bağlantıyı kaldırır.</summary>
    public void SetLink(string url, string text) => Edit(() =>
    {
        if (url.Length == 0)
        {
            if (Selection.IsEmpty && LinkAt(CaretPosition) is { } link) Selection.Select(link.ContentStart, link.ContentEnd);
            TransformSelection(s => s with { Link = null });
            return;
        }
        if (Selection.IsEmpty && LinkAt(CaretPosition) is { } existing) Selection.Select(existing.ContentStart, existing.ContentEnd);
        if (Selection.IsEmpty || SelectedParagraphs().Count > 1 || Selection.Text != text)
        {
            InsertLines([new NoteLine { Spans = [new TextSpan(text.Length > 0 ? text : url, new TextStyle { Link = url })] }]);
        }
        else
        {
            TransformSelection(s => s with { Link = url });
        }
    });

    public (string Text, string Url) CurrentLink()
    {
        if (LinkAt(Selection.IsEmpty ? CaretPosition : Selection.Start.GetInsertionPosition(LogicalDirection.Forward)) is { } link)
        {
            return (Selection.IsEmpty ? new TextRange(link.ContentStart, link.ContentEnd).Text : Selection.Text, NoteParagraphs.LinkTarget(link) ?? string.Empty);
        }
        return (Selection.Text.ReplaceLineEndings(" "), string.Empty);
    }

    private static Hyperlink? LinkAt(TextPointer position)
    {
        for (var node = position.Parent as TextElement; node is not null; node = node.Parent as TextElement)
        {
            if (node is Hyperlink link) return link;
        }
        return null;
    }

    // --- Inserting text

    /// <summary>Kayıt biçimindeki metni imlecin yerine (veya seçimin yerine) biçimli olarak ekler.</summary>
    public void InsertMarkdown(string markdown) => InsertLines(NoteMarkdown.Parse(markdown));

    public void InsertPlainText(string text) =>
        InsertLines(text.ReplaceLineEndings("\n").Split('\n').Select(NoteLine.FromText).ToList());

    internal void InsertLines(IReadOnlyList<NoteLine> lines)
    {
        if (lines.Count == 0) return;
        Edit(() =>
        {
            if (!Selection.IsEmpty) Selection.Text = string.Empty;
            var p = CurrentParagraph();
            var current = ReadLine(p);
            int caret = Math.Min(NoteParagraphs.OffsetOf(p, CaretPosition), current.Length);
            List<TextSpan> left = current.Slice(0, caret), right = current.Slice(caret, current.Length);
            bool isEmpty = current.Length == 0;

            if (current.Kind == LineKind.Code)
            {
                lines = lines.Select(l => new NoteLine { Kind = LineKind.Code, Language = current.Language, Spans = NoteLine.FromText(l.PlainText).Spans }).ToList();
            }

            var first = lines[0];
            // Whole lines put in front of a heading or list item push it down as it is.
            bool pushesDown = caret == 0 && !isEmpty && lines.Count > 1 && lines[^1] is { Kind: LineKind.Text, Length: 0 };
            var result = new List<NoteLine>
            {
                // Into an empty plain line the pasted line keeps its own type, otherwise it joins the line it lands in.
                pushesDown || isEmpty && (current.Kind == LineKind.Text || first.Kind != LineKind.Text)
                    ? first.WithSpans(first.Spans)
                    : current.WithSpans([.. left, .. first.Spans])
            };
            result.AddRange(lines.Skip(1).Select(l => l.WithSpans(l.Spans)));
            if (pushesDown) result[^1] = current.WithSpans([]);
            int offset = result[^1].Length;
            result[^1].Spans.AddRange(right);

            var last = p;
            SetLine(p, result[0]);
            foreach (var line in result.Skip(1))
            {
                var added = CreateParagraph(line);
                Document.Blocks.InsertAfter(last, added);
                last = added;
            }
            SetCaret(last, offset);
        });
        ScrollToCaret();
    }

    private void ScrollToCaret()
    {
        var rect = CaretRect;
        if (!rect.IsEmpty && (rect.Top < 0 || rect.Bottom > ActualHeight)) ScrollToVerticalOffset(Math.Max(0, VerticalOffset + rect.Top - ActualHeight / 3));
    }

    // --- Keyboard

    private void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (BlockedCommands.Contains(e.Command))
        {
            e.Handled = true;
            return;
        }
        if (IsReadOnly) return;
        FlushTyping();

        string? align = e.Command == EditingCommands.AlignLeft ? "Left"
            : e.Command == EditingCommands.AlignCenter ? "Center"
            : e.Command == EditingCommands.AlignRight ? "Right"
            : e.Command == EditingCommands.AlignJustify ? "Justify" : null;
        if (align is not null)
        {
            Execute("Align:" + align);
            e.Handled = true;
        }
        else if (e.Command == EditingCommands.EnterParagraphBreak) e.Handled = HandleEnter();
        else if (e.Command == EditingCommands.EnterLineBreak) e.Handled = HandleLineBreak();
        else if (e.Command == EditingCommands.Backspace) e.Handled = HandleBackspace();
        else if (e.Command == EditingCommands.Delete) e.Handled = HandleDelete();
        else if (e.Command == EditingCommands.TabForward) e.Handled = HandleTab(1);
        else if (e.Command == EditingCommands.TabBackward) e.Handled = HandleTab(-1);
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        if (!IsReadOnly && Selection.IsEmpty && e.Text.Length > 0 && Markdown.Length + e.Text.Length > MaxLength)
        {
            e.Handled = true;
            return;
        }
        base.OnPreviewTextInput(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // The space key arrives as a command, never as text input.
        if (!e.Handled && e.Key == Key.Space && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && !IsReadOnly)
        {
            FlushTyping();
            e.Handled = HandleSpace() || (Selection.IsEmpty && Markdown.Length >= MaxLength);
            _typingPending = !e.Handled;
        }
    }

    internal bool HandleEnter()
    {
        if (Markdown.Length >= MaxLength && Selection.IsEmpty) return true;
        Edit(() =>
        {
            if (!Selection.IsEmpty) Selection.Text = string.Empty;
            var p = CurrentParagraph();
            var line = ReadLine(p);
            int caret = Math.Min(NoteParagraphs.OffsetOf(p, CaretPosition), line.Length);

            if (line.Length == 0 && (line.IsList || line.Kind == LineKind.Quote))
            {
                Reformat(p, f =>
                {
                    if (f.IsList && f.Indent > 0) f.Indent--;
                    else ToPlain(f);
                });
                return;
            }
            if (line.Kind == LineKind.Code && line.Length == 0
                && p.PreviousBlock is Paragraph above && NoteParagraphs.GetKind(above) == LineKind.Code
                && !(p.NextBlock is Paragraph below && NoteParagraphs.GetKind(below) == LineKind.Code))
            {
                Reformat(p, ToPlain);
                return;
            }
            if (line.Kind == LineKind.Text && caret == line.Length)
            {
                if (line.PlainText == "---")
                {
                    SetLine(p, new NoteLine { Kind = LineKind.Rule });
                    var after = CreateParagraph(new NoteLine());
                    Document.Blocks.InsertAfter(p, after);
                    CaretPosition = after.ContentStart;
                    return;
                }
                if (line.PlainText.StartsWith("```", StringComparison.Ordinal) && line.PlainText.LastIndexOf('`') == 2)
                {
                    SetLine(p, new NoteLine { Kind = LineKind.Code, Language = line.PlainText[3..].Trim() });
                    CaretPosition = p.ContentStart;
                    return;
                }
            }

            var typing = CaretFormat.Style;
            var rest = NoteParagraphs.ReadFormat(p);
            rest.Number = 0;
            rest.Spans = line.Slice(caret, line.Length);
            bool atStart = caret == 0 && line.Length > 0;
            if (line.Kind is LineKind.Heading or LineKind.Rule && !(line.Kind == LineKind.Heading && caret < line.Length)) ToPlain(rest);

            var next = CreateParagraph(rest);
            Document.Blocks.InsertAfter(p, next);
            if (caret < line.Length) NoteParagraphs.SetSpans(p, line.WithSpans(line.Slice(0, caret)), LoadImage, MaxImageWidth);
            if (atStart && line.Kind == LineKind.Heading) Reformat(p, ToPlain);
            // The check mark belongs to the text, so it moves with it; the emptied half starts unchecked.
            if (line.Checked) Reformat(atStart ? p : next, f => f.Checked = false);
            CaretPosition = next.ContentStart;
            if (rest.Length == 0 && line.Kind != LineKind.Heading && line.Kind != LineKind.Code) ContinueTyping(typing);
        });
        ScrollToCaret();
        return true;
    }

    /// <summary>Yeni satırda yazmaya aynı biçimle devam edilmesini sağlar.</summary>
    private void ContinueTyping(TextStyle style)
    {
        if (style.Bold) Selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
        if (style.Italic) Selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Italic);
        if (style.Underline || style.Strike) Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, NoteParagraphs.Decorations(style.Underline, style.Strike));
        if (style.Color is not null) Selection.ApplyPropertyValue(TextElement.ForegroundProperty, NoteParagraphs.ColorBrush(style.Color));
        if (style.Highlight is not null) Selection.ApplyPropertyValue(TextElement.BackgroundProperty, NoteParagraphs.HighlightBrush(style.Highlight));
        if (style.Size > 0) Selection.ApplyPropertyValue(TextElement.FontSizeProperty, (double)style.Size);
    }

    private bool HandleLineBreak() => NoteParagraphs.GetKind(CurrentParagraph()) == LineKind.Code && HandleEnter();

    internal bool HandleBackspace()
    {
        if (!Selection.IsEmpty) return false;
        var p = CurrentParagraph();
        if (NoteParagraphs.OffsetOf(p, CaretPosition) != 0) return false;

        var format = NoteParagraphs.ReadFormat(p);
        var above = p.PreviousBlock as Paragraph;
        bool continuesCode = format.Kind == LineKind.Code && above is not null && NoteParagraphs.GetKind(above) == LineKind.Code;
        Edit(() =>
        {
            if (format.Indent > 0) Reformat(p, f => f.Indent--);
            else if (format.Kind != LineKind.Text && !continuesCode) Reformat(p, ToPlain);
            else if (above is not null) Join(above, p);
        });
        return true;
    }

    internal bool HandleDelete()
    {
        if (!Selection.IsEmpty) return false;
        var p = CurrentParagraph();
        if (NoteParagraphs.OffsetOf(p, CaretPosition) < ReadLine(p).Length) return false;
        if (p.NextBlock is Paragraph below) Edit(() => Join(p, below));
        return true;
    }

    private void Join(Paragraph first, Paragraph second)
    {
        var kind = NoteParagraphs.GetKind(first);
        var line = ReadLine(first);
        int caret = line.Length;
        if (caret == 0 && kind is LineKind.Rule or LineKind.Text)
        {
            Document.Blocks.Remove(first);
            SetCaret(second, 0);
            return;
        }
        var rest = ReadLine(second);
        Document.Blocks.Remove(second);
        if (rest.Length > 0)
        {
            var added = kind == LineKind.Code ? NoteLine.FromText(rest.PlainText).Spans : rest.Spans;
            NoteParagraphs.SetSpans(first, line.WithSpans([.. line.Spans, .. added]), LoadImage, MaxImageWidth);
        }
        SetCaret(first, caret);
    }

    internal bool HandleTab(int direction)
    {
        var paragraphs = SelectedParagraphs();
        if (paragraphs.Count > 1 || IsListKind(NoteParagraphs.GetKind(paragraphs[0])) || direction < 0) ChangeIndent(direction);
        else InsertLines([NoteLine.FromText("\t")]);
        return true;
    }

    /// <summary>Satır başında <c>-</c>, <c>1.</c>, <c>[]</c>, <c>#</c> veya <c>&gt;</c> yazıp boşluğa basınca satırı o türe çevirir.</summary>
    internal bool HandleSpace()
    {
        if (!Selection.IsEmpty || CaretPosition.Paragraph is not { } p || NoteParagraphs.GetKind(p) is not (LineKind.Text or LineKind.Bullet)) return false;
        int caret = NoteParagraphs.OffsetOf(p, CaretPosition);
        if (caret is 0 or > 6) return false;

        var line = ReadLine(p);
        var mark = line.PlainText[..caret];
        var format = NoteParagraphs.ReadFormat(p);
        if (mark is "[]" or "[ ]" or "[x]")
        {
            format.Kind = LineKind.Task;
            format.Checked = mark == "[x]";
        }
        else if (format.Kind != LineKind.Text) return false;
        else if (mark is "-" or "*") format.Kind = LineKind.Bullet;
        else if (mark is ">") format.Kind = LineKind.Quote;
        else if (mark is "#" or "##" or "###")
        {
            format.Kind = LineKind.Heading;
            format.Level = mark.Length;
        }
        else if (mark[^1] == '.' && int.TryParse(mark[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0)
        {
            format.Kind = LineKind.Number;
            bool follows = p.PreviousBlock is Paragraph above && NoteParagraphs.GetKind(above) == LineKind.Number;
            format.Number = number == 1 || (follows && Numbers.GetValueOrDefault((Paragraph)p.PreviousBlock!) + 1 == number) ? 0 : number;
        }
        else return false;

        if (format.IsList) format.Align = LineAlign.Left;
        Edit(() =>
        {
            SetLine(p, format.WithSpans(line.Slice(caret, line.Length)));
            CaretPosition = p.ContentStart;
        });
        return true;
    }

    // --- Clipboard

    private void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        if (e.IsDragDrop)
        {
            // Dragged text would leave through WPF's own format, which does not know our line types.
            e.CancelCommand();
            return;
        }
        var lines = SelectedLines();
        e.DataObject.SetData(ClipboardFormat, NoteMarkdown.Write(lines));
        e.DataObject.SetData(DataFormats.UnicodeText, string.Join("\r\n", lines.Select(l => l.PlainText.Replace("\uFFFC", string.Empty))));
        e.DataObject.SetData(DataFormats.Rtf, ToRtf(lines));
    }

    internal List<NoteLine> SelectedLines() => SelectedRanges().Select(r =>
    {
        var line = ReadLine(r.Paragraph);
        int to = Math.Min(r.To, line.Length);
        bool whole = r.From == 0 && to == line.Length;
        // Part of a line is copied as bare text, so pasting a word does not turn its target into a heading or list.
        return whole || line.Kind == LineKind.Code ? line.WithSpans(line.Slice(r.From, to)) : new NoteLine { Spans = line.Slice(r.From, to) };
    }).ToList();

    private static string ToRtf(IReadOnlyList<NoteLine> lines)
    {
        var document = NotePrintDocument.CreateForClipboard(lines);
        using var stream = new MemoryStream();
        new TextRange(document.ContentStart, document.ContentEnd).Save(stream, DataFormats.Rtf);
        return Encoding.Latin1.GetString(stream.ToArray());
    }

    private void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        var data = e.SourceDataObject;
        e.CancelCommand();
        if (IsReadOnly) return;
        try
        {
            var lines = ReadClipboard(data);
            if (lines is not null) InsertLines(lines);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLogger.LogError("NoteTextEditor.Paste", ex);
        }
    }

    internal static List<NoteLine>? ReadClipboard(IDataObject data)
    {
        if (data.GetDataPresent(ClipboardFormat) && data.GetData(ClipboardFormat) is string own) return NoteMarkdown.Parse(own);
        if (data.GetDataPresent(DataFormats.Rtf) && data.GetData(DataFormats.Rtf) is string rtf && FromRtf(rtf) is { Count: > 0 } lines) return lines;
        return data.GetData(DataFormats.UnicodeText, autoConvert: true) is string { Length: > 0 } text ? NoteMarkdown.Parse(text) : null;
    }

    private static List<NoteLine>? FromRtf(string rtf)
    {
        try
        {
            var document = new FlowDocument { FontSize = 14.67, TextAlignment = TextAlignment.Left };
            using var stream = new MemoryStream(Encoding.Latin1.GetBytes(rtf));
            new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.Rtf);
            var lines = NoteParagraphs.ReadForeign(document);
            return lines.Any(l => l.Length > 0) ? lines : null;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Windows.Markup.XamlParseException or InvalidOperationException)
        {
            AppLogger.LogError("NoteTextEditor.FromRtf", ex); // The caller falls back to the plain text beside it.
            return null;
        }
    }

    public void PasteFromClipboard()
    {
        // WPF refuses its own paste command for copied files, so it must not be asked first.
        if (!IsReadOnly && PasteFilesOrImage?.Invoke() != true) Paste();
    }

    /// <summary>Panoda ne olduğu; başka bir program panoyu tutuyorsa denemeye izin verilir.</summary>
    private static (bool Any, bool Text) ClipboardState()
    {
        try
        {
            bool text = Clipboard.ContainsText();
            return (text || Clipboard.ContainsFileDropList() || Clipboard.ContainsImage()
                || Clipboard.ContainsData(ClipboardFormat) || Clipboard.ContainsData(DataFormats.Rtf) || Clipboard.ContainsData("FileGroupDescriptorW"), text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return (true, true);
        }
    }

    public void PastePlainText()
    {
        if (IsReadOnly) return;
        try
        {
            if (Clipboard.ContainsText()) InsertPlainText(Clipboard.GetText());
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLogger.LogError("NoteTextEditor.PastePlainText", ex);
        }
    }

    // --- Find and replace (positions are offsets in PlainText)

    internal (int Start, int Length) PlainSelection
    {
        get
        {
            int start = PlainOffset(Selection.Start);
            return (start, Selection.IsEmpty ? 0 : PlainOffset(Selection.End) - start);
        }
    }

    private int PlainOffset(TextPointer position)
    {
        int offset = 0;
        foreach (var p in Paragraphs)
        {
            if (position.CompareTo(p.ContentEnd) <= 0) return offset + NoteParagraphs.OffsetOf(p, position);
            offset += ReadLine(p).Length + 1;
        }
        return Math.Max(0, offset - 1);
    }

    private TextPointer PlainPointer(int offset)
    {
        foreach (var p in Paragraphs)
        {
            int length = ReadLine(p).Length;
            if (offset <= length) return NoteParagraphs.PointerAt(p, offset);
            offset -= length + 1;
        }
        return Document.ContentEnd;
    }

    internal void SelectPlain(int start, int length)
    {
        Selection.Select(PlainPointer(start), PlainPointer(start + length));
        var rect = Selection.Start.GetCharacterRect(LogicalDirection.Forward);
        if (!rect.IsEmpty && (rect.Top < 0 || rect.Bottom > ActualHeight)) ScrollToVerticalOffset(Math.Max(0, VerticalOffset + rect.Top - ActualHeight / 3));
    }

    /// <summary>Verilen konumlardaki metni değiştirir; her parça bulunduğu yerin biçimini korur.</summary>
    internal void ReplacePlain(IReadOnlyList<int> starts, int length, string replacement) => Edit(() =>
    {
        foreach (int start in starts.OrderDescending())
        {
            Selection.Select(PlainPointer(start), PlainPointer(start + length));
            Selection.Text = replacement;
        }
        Selection.Select(Selection.End, Selection.End);
    });

    // --- Mouse

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (e.Handled) return;
        var point = e.GetPosition(this);
        if (TaskAt(point) is { } task && !IsReadOnly)
        {
            Edit(() => ToggleTask(task));
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && TargetAt(point) is { } target)
        {
            LinkActivated?.Invoke(this, target);
            e.Handled = true;
        }
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonDown(e);
        if (GetPositionFromPoint(e.GetPosition(this), snapToText: true) is { } position
            && (Selection.IsEmpty || position.CompareTo(Selection.Start) < 0 || position.CompareTo(Selection.End) > 0))
        {
            CaretPosition = position;
        }
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        var point = e.GetPosition(this);
        if ((!IsReadOnly && TaskAt(point) is not null) || (Keyboard.Modifiers == ModifierKeys.Control && TargetAt(point) is not null))
        {
            e.Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }
        base.OnQueryCursor(e);
    }

    internal Paragraph? TaskAt(Point point) =>
        GetPositionFromPoint(point, snapToText: true)?.Paragraph is { } p
        && NoteParagraphs.GetKind(p) == LineKind.Task
        && MarkerArea(p).Contains(point) ? p : null;

    /// <summary>Paragrafın solundaki im alanı.</summary>
    internal static Rect MarkerArea(Paragraph p)
    {
        var rect = p.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        return rect.IsEmpty ? Rect.Empty : new Rect(rect.Left - NoteParagraphs.ListIndent, rect.Top, NoteParagraphs.ListIndent - 2, Math.Max(1, rect.Height));
    }

    private string? TargetAt(Point point) => GetPositionFromPoint(point, snapToText: false) is { } position ? TargetAt(position) : null;

    /// <summary>Konumdaki bağlantının adresi, düz yazılmış adres veya <c>[[Not]]</c>.</summary>
    internal string? TargetAt(TextPointer position)
    {
        if (LinkAt(position) is { } link) return NoteParagraphs.LinkTarget(link);
        if (position.Paragraph is not { } p || NoteParagraphs.GetKind(p) == LineKind.Code) return null;
        var text = ReadLine(p).PlainText;
        int offset = NoteParagraphs.OffsetOf(p, position);
        foreach (System.Text.RegularExpressions.Match m in NoteLinks.Matches(text))
        {
            if (offset >= m.Index && offset <= m.Index + m.Length) return m.Value;
        }
        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex NoteLinks =
        new(@"\[\[[^\[\]\r\n]+?\]\]|https?://[^\s<>]*[^\s<>.,;:!?)""'\]]", System.Text.RegularExpressions.RegexOptions.Compiled);

    private void FillContextMenu()
    {
        var menu = ContextMenu!;
        if (TryFindResource("GlassContextMenuStyle") is Style style) menu.Style = style;
        menu.Items.Clear();
        if (!IsReadOnly && SpellCheck.IsEnabled && GetSpellingError(CaretPosition) is { } error)
        {
            foreach (var suggestion in error.Suggestions.Take(5))
            {
                Add(suggestion, () => Edit(() => error.Correct(suggestion)), bold: true);
            }
            Add("Bu yazımı yoksay", error.IgnoreAll);
            menu.Items.Add(new Separator());
        }
        if (TargetAt(CaretPosition) is { } target) Add("Bağlantıyı aç (Ctrl + tıklama)", () => LinkActivated?.Invoke(this, target));
        if (!IsReadOnly) Add("Kes", Cut, enabled: !Selection.IsEmpty);
        Add("Kopyala", Copy, enabled: !Selection.IsEmpty);
        if (!IsReadOnly)
        {
            var clipboard = ClipboardState();
            Add("Yapıştır", PasteFromClipboard, enabled: clipboard.Any);
            Add("Düz metin olarak yapıştır", PastePlainText, enabled: clipboard.Text);
        }
        Add("Tümünü seç", SelectAll);

        void Add(string text, Action action, bool enabled = true, bool bold = false)
        {
            var item = new MenuItem { Header = new TextBlock { Text = text }, IsEnabled = enabled, Opacity = enabled ? 1 : 0.45 };
            if (bold) item.FontWeight = FontWeights.SemiBold;
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    // --- Caret state and markers

    /// <summary>Bir tuş hem metni hem seçimi değiştirir; biçim ikisi için bir kez hesaplanır, erken sorulursa hemen.</summary>
    private void QueueCaretFormat()
    {
        if (_loading || _formatDirty) return;
        _formatDirty = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_formatDirty) UpdateCaretFormat();
        });
    }

    private void UpdateCaretFormat()
    {
        _formatDirty = false;
        if (_loading) return;
        var line = CaretPosition.Paragraph is { } p ? NoteParagraphs.ReadFormat(p) : new NoteLine();
        var decorations = Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        bool underline = decorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true && (!Selection.IsEmpty || LinkAt(CaretPosition) is null);
        bool strike = decorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
        var family = Selection.GetPropertyValue(TextElement.FontFamilyProperty) as FontFamily;
        double baseSize = CaretPosition.Paragraph?.FontSize ?? FontSize;
        double size = Selection.GetPropertyValue(TextElement.FontSizeProperty) is double d ? d : 0;
        var color = (Selection.GetPropertyValue(TextElement.ForegroundProperty) as SolidColorBrush)?.Color;
        var highlight = (Selection.GetPropertyValue(TextElement.BackgroundProperty) as SolidColorBrush)?.Color;
        bool plainColor = color is null || color == DefaultColor || line.Checked || LinkAt(CaretPosition) is not null;
        bool code = line.Kind != LineKind.Code && family?.Source == NoteParagraphs.CodeFont;
        var format = new NoteCaretFormat
        {
            Style = new TextStyle
            {
                Bold = Selection.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w && w >= FontWeights.Bold,
                Italic = Selection.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle s && s != FontStyles.Normal,
                Underline = underline,
                Strike = strike,
                Code = code,
                Color = plainColor ? null : NoteParagraphs.Hex(color!.Value),
                Highlight = code || line.Kind is LineKind.Code or LineKind.Quote || highlight is null || highlight.Value.A == 0 ? null : NoteParagraphs.Hex(highlight.Value),
                Size = size > 0 && Math.Abs(size - baseSize) >= 0.6 ? (int)Math.Round(size) : 0
            },
            Kind = line.Kind,
            Level = line.Level,
            Align = line.Align
        };
        if (format != CaretFormat) SetValue(CaretFormatKey, format);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _markers = GetTemplateChild("PART_Markers") as NoteMarkerLayer;
        if (_markers is not null) _markers.Editor = this;
    }

    private void QueueRefresh()
    {
        if (_refreshQueued || _markers is null) return;
        _refreshQueued = true;
        // After layout, because the markers follow the measured text positions.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _refreshQueued = false;
            _markers?.InvalidateVisual();
        });
    }

    private Dictionary<Paragraph, int> Numbers
    {
        get
        {
            if (!_numbersDirty) return _numbers;
            _numbers.Clear();
            var counter = new ListCounter();
            foreach (var p in Paragraphs)
            {
                int number = counter.Advance(NoteParagraphs.GetKind(p), NoteParagraphs.GetIndent(p), NoteParagraphs.GetNumber(p));
                if (number > 0) _numbers[p] = number;
            }
            _numbersDirty = false;
            return _numbers;
        }
    }

    internal IEnumerable<(Paragraph Paragraph, Rect Area, int Number)> VisibleMarkers()
    {
        if (Document.Blocks.Count == 0 || ActualHeight <= 0) yield break;
        Block? block = GetPositionFromPoint(new Point(20, 1), snapToText: true)?.Paragraph ?? Document.Blocks.FirstBlock;
        for (; block is not null; block = block.NextBlock)
        {
            if (block is not Paragraph p || NoteParagraphs.GetKind(p) is LineKind.Text or LineKind.Heading or LineKind.Quote or LineKind.Code) continue;
            var area = MarkerArea(p);
            if (area.IsEmpty) continue;
            if (area.Top > ActualHeight) yield break;
            yield return (p, area, Numbers.GetValueOrDefault(p));
        }
    }
}

/// <summary>
/// WPF yazılan metni klavye düzeninin diliyle işaretler; bu dil belgeninkinden farklıysa imleçte seçilen kalın, renk gibi
/// biçimleri düşürür ve yazımı o dilde denetler. Notlar Türkçe olduğundan klavye ne olursa olsun Türkçe bildirilir.
/// </summary>
internal sealed class NoteLanguageSource : IInputLanguageSource
{
    public static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly CultureInfo NoLanguage = CultureInfo.GetCultureInfo("zxx");

    [ThreadStatic] private static NoteLanguageSource? t_registered;

    public static void Register()
    {
        if (t_registered is not null) return;
        t_registered = new NoteLanguageSource();
        InputLanguageManager.Current.RegisterInputLanguageSource(t_registered);
    }

    /// <summary>Kod satırında dil yoktur, böylece kod yazım hatası sayılmaz.</summary>
    public CultureInfo CurrentInputLanguage
    {
        get => Keyboard.FocusedElement is NoteTextEditor { CaretPosition.Paragraph: { } p } && NoteParagraphs.GetKind(p) == LineKind.Code ? NoLanguage : Turkish;
        set { }
    }

    public System.Collections.IEnumerable InputLanguageList => new[] { Turkish };
    public void Initialize() { }
    public void Uninitialize() { }
}

/// <summary>İmlecin bulunduğu yerin biçimi.</summary>
public sealed record NoteCaretFormat
{
    public TextStyle Style { get; init; } = TextStyle.Plain;
    public LineKind Kind { get; init; }
    public int Level { get; init; } = 1;
    public LineAlign Align { get; init; }

    public bool Bold => Style.Bold;
    public bool Italic => Style.Italic;
    public bool Underline => Style.Underline;
    public bool Strike => Style.Strike;
    public bool IsBullet => Kind == LineKind.Bullet;
    public bool IsNumber => Kind == LineKind.Number;
    public bool IsTask => Kind == LineKind.Task;
    public bool IsQuote => Kind == LineKind.Quote;
    public bool IsCode => Kind == LineKind.Code || Style.Code;
    public bool IsLink => Style.Link is not null;
    public string BlockName => Kind == LineKind.Heading ? $"Başlık {Level}" : "Metin";
    public string SizeName => Style.Size > 0 ? Style.Size.ToString(CultureInfo.InvariantCulture) : "Boyut";
}

/// <summary>Madde imlerini, numaraları, görev kutularını ve ayırıcı çizgileri metnin üstüne çizer.</summary>
public class NoteMarkerLayer : FrameworkElement
{
    public static readonly DependencyProperty MarkerBrushProperty = DependencyProperty.Register(
        nameof(MarkerBrush), typeof(Brush), typeof(NoteMarkerLayer), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(NoteMarkerLayer), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush MarkerBrush { get => (Brush)GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }
    public Brush AccentBrush { get => (Brush)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }

    internal NoteTextEditor? Editor { get; set; }

    protected override void OnRender(DrawingContext dc)
    {
        if (Editor is not { IsVisible: true } editor) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(editor.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        foreach (var (p, area, number) in editor.VisibleMarkers())
        {
            double middle = area.Top + area.Height / 2;
            switch (NoteParagraphs.GetKind(p))
            {
                case LineKind.Bullet:
                    var center = new Point(area.Right - 7, middle);
                    if (NoteParagraphs.GetIndent(p) % 2 == 0) dc.DrawEllipse(MarkerBrush, null, center, 2.6, 2.6);
                    else dc.DrawEllipse(null, new Pen(MarkerBrush, 1.2), center, 2.4, 2.4);
                    break;
                case LineKind.Number:
                    var text = new FormattedText(number.ToString(CultureInfo.InvariantCulture) + ".", CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, typeface, editor.FontSize * 0.93, MarkerBrush, dpi);
                    dc.DrawText(text, new Point(area.Right - 1 - text.Width, middle - text.Height / 2));
                    break;
                case LineKind.Task:
                    var box = new Rect(Math.Round(area.Right - 17), Math.Round(middle - 7), 14, 14);
                    bool done = NoteParagraphs.IsChecked(p);
                    dc.DrawRoundedRectangle(done ? AccentBrush : Brushes.Transparent, new Pen(done ? AccentBrush : MarkerBrush, 1.4), box, 3.5, 3.5);
                    if (done)
                    {
                        var pen = new Pen(Brushes.White, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                        dc.DrawLine(pen, new Point(box.Left + 3.2, box.Top + 7.2), new Point(box.Left + 6, box.Top + 10));
                        dc.DrawLine(pen, new Point(box.Left + 6, box.Top + 10), new Point(box.Left + 10.8, box.Top + 4.4));
                    }
                    break;
                case LineKind.Rule:
                    double left = area.Right + 2, right = Math.Max(left, editor.ViewportWidth - 8);
                    dc.DrawLine(new Pen(MarkerBrush, 1) { DashCap = PenLineCap.Flat }, new Point(left, Math.Round(middle) + 0.5), new Point(right, Math.Round(middle) + 0.5));
                    break;
            }
        }
    }
}
