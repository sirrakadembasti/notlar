using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Notum.App.Controls;
using Notum.App.Services;
using Notum.App.Views;
using Xunit;

namespace Notum.Tests;

/// <summary>Biçimli editörün, yazdırma belgesinin ve PDF yazıcısının davranışı.</summary>
[Collection("WpfUi")]
public class NoteTextEditorTests
{
    private static Task WithEditor(string markdown, Action<NoteTextEditor> test) => WpfTestHost.RunAsync(() =>
    {
        var editor = new NoteTextEditor
        {
            FontSize = 14, Foreground = Brushes.Black, AcceptsReturn = true, AcceptsTab = true,
            Width = 500, Height = 400
        };
        var window = new Window { Left = -20000, Top = -20000, Width = 540, Height = 460, ShowInTaskbar = false, ShowActivated = false, Content = editor };
        window.Show();
        try
        {
            editor.Markdown = markdown;
            editor.UpdateLayout();
            test(editor);
        }
        finally
        {
            window.Close();
        }
        return Task.CompletedTask;
    });

    private static List<Paragraph> Lines(NoteTextEditor editor) => editor.Document.Blocks.OfType<Paragraph>().ToList();

    private static void Caret(NoteTextEditor editor, int line, int offset) =>
        editor.CaretPosition = NoteParagraphs.PointerAt(Lines(editor)[line], offset);

    private static void Select(NoteTextEditor editor, int line, int from, int to) =>
        editor.Selection.Select(NoteParagraphs.PointerAt(Lines(editor)[line], from), NoteParagraphs.PointerAt(Lines(editor)[line], to));

    [Theory]
    [InlineData("düz **kalın** *italik* <u>altı</u> ~~üstü~~ `kod` [bağ](https://a.com) son")]
    [InlineData("# Başlık\n\n- madde\n    - alt **madde**\n1. bir\n2. iki\n- [ ] açık\n- [x] bitti\n> alıntı\n---\n```cs\nvar x = 1;\n\n```")]
    [InlineData("<span style=\"color:#dc2626\">renk</span> <span style=\"background:#fde047\">vurgu</span> <span style=\"font-size:20px\">büyük</span>")]
    [InlineData("## **Kalın** başlık\n<span style=\"text-align:center\">orta</span>\nC:\\klasör\\dosya")]
    public Task LoadingAndReadingBack_KeepsTheText(string markdown) => WithEditor(markdown, editor =>
    {
        Assert.Equal(markdown, NoteMarkdown.Write(editor.ReadLines()));
        editor.InsertPlainText("x"); // Forces a real save of the whole document.
        editor.Undo();
        Assert.Equal(markdown, editor.Markdown);
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public Task RandomDocuments_SurviveTheEditor() => WithEditor(string.Empty, editor =>
    {
        var random = new Random(7);
        string[] words = ["bir", "iki üç", "*", "[x]", "_a_", "ığüşöç", "1.", "<b>", "\\", "`"];
        for (int round = 0; round < 250; round++)
        {
            var lines = Enumerable.Range(0, random.Next(1, 6)).Select(_ => new NoteLine
            {
                Kind = (LineKind)random.Next(0, 6),
                Level = 1,
                Spans = NoteMarkdown.Normalize(Enumerable.Range(0, random.Next(1, 4)).Select(_ => new TextSpan(words[random.Next(words.Length)], new TextStyle
                {
                    Bold = random.Next(3) == 0, Italic = random.Next(3) == 0, Underline = random.Next(4) == 0, Strike = random.Next(4) == 0,
                    Color = random.Next(5) == 0 ? "#2563eb" : null, Highlight = random.Next(5) == 0 ? "#86efac" : null, Size = random.Next(6) == 0 ? 20 : 0
                })))
            }).ToList();
            var markdown = NoteMarkdown.Write(lines);
            editor.Markdown = markdown;
            Assert.Equal(NoteMarkdown.Write(NoteMarkdown.Parse(markdown)), NoteMarkdown.Write(editor.ReadLines()));
        }
    });

    [Fact]
    public Task FormattingASelection_TogglesOnAndOff_AndIsOneUndoStep() => WithEditor("bir iki üç", editor =>
    {
        Select(editor, 0, 4, 7);
        editor.Execute("Bold");
        Assert.Equal("bir **iki** üç", editor.Markdown);
        Assert.Equal("iki", editor.Selection.Text);
        Assert.True(editor.CaretFormat.Bold);
        editor.Execute("Underline");
        editor.Execute("Strike");
        Assert.True(editor.CaretFormat is { Underline: true, Strike: true });
        editor.Execute("Color:#dc2626");
        editor.Execute("Highlight:#fde047");
        editor.Execute("Size:20");
        Assert.Equal(new TextStyle { Bold = true, Underline = true, Strike = true, Color = "#dc2626", Highlight = "#fde047", Size = 20 }, editor.CaretFormat.Style);
        editor.Execute("ClearFormat");
        Assert.Equal("bir iki üç", editor.Markdown);
        editor.Undo();
        Assert.Contains("font-size:20px", editor.Markdown);
        for (int i = 0; i < 6; i++) editor.Undo();
        Assert.Equal("bir iki üç", editor.Markdown);
        editor.Redo();
        Assert.Equal("bir **iki** üç", editor.Markdown);
        editor.Execute("Bold");
        Assert.Equal("bir iki üç", editor.Markdown);
    });

    [Fact]
    public Task FormattingAcrossLines_KeepsLineTypes() => WithEditor("# Baş\n- bir\n- [x] iki\n```\nkod\n```", editor =>
    {
        editor.SelectAll();
        editor.Execute("Italic");
        Assert.Equal("# *Baş*\n- *bir*\n- [x] *iki*\n```\nkod\n```", editor.Markdown);
    });

    [Fact]
    public Task ParagraphCommands_ChangeAndRestoreTheLine() => WithEditor("bir\niki", editor =>
    {
        foreach (var (token, expected) in new[]
        {
            ("H1", "# bir"), ("H2", "## bir"), ("H3", "### bir"), ("List", "- bir"), ("Numbered", "1. bir"), ("Checklist", "- [ ] bir"), ("Quote", "> bir")
        })
        {
            Caret(editor, 0, 1);
            editor.Execute(token);
            Assert.Equal(expected + "\niki", editor.Markdown);
        }
        editor.Execute("Quote");
        Assert.Equal("bir\niki", editor.Markdown);
        editor.Execute("Align:Center");
        Assert.Contains("text-align:center", editor.Markdown);
        editor.Execute("Align:Left");
        Assert.Equal("bir\niki", editor.Markdown);

        editor.SelectAll();
        editor.Execute("Numbered");
        Assert.Equal("1. bir\n2. iki", editor.Markdown);
        editor.Execute("Code");
        Assert.Equal("```\nbir\niki\n```", editor.Markdown);
        editor.SelectAll();
        editor.Execute("Code");
        Assert.Equal("bir\niki", editor.Markdown);
    });

    [Fact]
    public Task Enter_ContinuesLists_AndLeavesThemOnAnEmptyItem() => WithEditor("- [x] bir", editor =>
    {
        Caret(editor, 0, 3);
        editor.HandleEnter();
        Assert.Equal("- [x] bir\n- [ ] ", editor.Markdown);
        editor.HandleTab(1);
        Assert.Equal("- [x] bir\n    - [ ] ", editor.Markdown);
        editor.HandleEnter();
        Assert.Equal("- [x] bir\n- [ ] ", editor.Markdown);
        editor.HandleEnter();
        Assert.Equal("- [x] bir\n", editor.Markdown);
        Caret(editor, 0, 1);
        editor.HandleEnter();
        Assert.Equal("- [x] b\n- [ ] ir\n", editor.Markdown);
        editor.Undo();
        Assert.Equal("- [x] bir\n", editor.Markdown);
    });

    [Fact]
    public Task Enter_AfterAHeading_GoesBackToPlainText_AndSplitsFormattedText() => WithEditor("# Başlık\n**ka[lın](https://a.com)** x", editor =>
    {
        Caret(editor, 0, 6);
        editor.HandleEnter();
        Assert.Equal("# Başlık\n\n**ka[lın](https://a.com)** x", editor.Markdown);
        Caret(editor, 2, 3);
        editor.HandleEnter();
        Assert.Equal("# Başlık\n\n**ka[l](https://a.com)**\n[**ın**](https://a.com) x", editor.Markdown);
    });

    [Fact]
    public Task Backspace_AtLineStart_RemovesTheMarkerFirst_ThenJoins() => WithEditor("bir\n    - iki", editor =>
    {
        Caret(editor, 1, 0);
        editor.HandleBackspace();
        Assert.Equal("bir\n- iki", editor.Markdown);
        editor.HandleBackspace();
        Assert.Equal("bir\niki", editor.Markdown);
        editor.HandleBackspace();
        Assert.Equal("biriki", editor.Markdown);
        Assert.Equal(3, NoteParagraphs.OffsetOf(Lines(editor)[0], editor.CaretPosition));
        editor.Undo();
        Caret(editor, 0, 3);
        editor.HandleDelete();
        Assert.Equal("biriki", editor.Markdown);
    });

    [Theory]
    [InlineData("-", "- ")]
    [InlineData("1.", "1. ")]
    [InlineData("[]", "- [ ] ")]
    [InlineData("##", "## ")]
    [InlineData(">", "> ")]
    public Task TypingAMarker_AndSpace_ConvertsTheLine(string typed, string expected) => WithEditor(string.Empty, editor =>
    {
        editor.InsertPlainText(typed);
        Assert.True(editor.HandleSpace());
        Assert.Equal(expected.TrimEnd(), editor.Markdown.TrimEnd());
        editor.InsertPlainText("metin");
        Assert.Equal(expected + "metin", editor.Markdown);
    });

    [Fact]
    public Task CodeFence_AndRule_ConvertOnEnter() => WithEditor(string.Empty, editor =>
    {
        editor.InsertPlainText("---");
        editor.HandleEnter();
        Assert.Equal("---\n", editor.Markdown);
        editor.InsertPlainText("```cs");
        editor.HandleEnter();
        editor.InsertPlainText("a");
        editor.HandleEnter();
        editor.InsertPlainText("b");
        editor.HandleEnter();
        editor.HandleEnter();
        editor.InsertPlainText("son");
        Assert.Equal("---\n```cs\na\nb\n```\nson", editor.Markdown);
    });

    [Fact]
    public Task Paste_UnderstandsOwnFormat_Markdown_AndWord() => WithEditor("önce son", editor =>
    {
        Caret(editor, 0, 5);
        editor.InsertMarkdown("**a**\n- b");
        Assert.Equal("önce **a**\n- bson", editor.Markdown);

        editor.SelectAll();
        var copied = editor.SelectedLines();
        editor.Markdown = string.Empty;
        editor.InsertLines(copied);
        Assert.Equal("önce **a**\n- bson", editor.Markdown);

        const string word = @"{\rtf1\ansi\ansicpg1254{\fonttbl{\f0 Calibri;}}{\colortbl;\red0\green0\blue0;\red192\green0\blue0;}\f0\fs22\cf1 D\'fcz \b kal\u305?n\b0  \ul alt\ulnone  {\cf2 k\u305?rm\u305?z\u305?}\par \i italik\i0\par}";
        var lines = NoteTextEditor.ReadClipboard(new DataObject(DataFormats.Rtf, word))!;
        Assert.Equal("Düz **kalın** <u>alt</u> <span style=\"color:#c00000\">kırmızı</span>\n*italik*", NoteMarkdown.Write(lines));

        // Text pasted literally must stay as typed.
        editor.Markdown = string.Empty;
        editor.InsertPlainText("**yıldız** # x");
        Assert.Equal("**yıldız** # x", editor.PlainText);
        Assert.DoesNotContain(Lines(editor)[0].Inlines.OfType<Run>(), r => r.FontWeight == FontWeights.Bold);
    });

    [Fact]
    public Task RtfForWord_CarriesRealListsAndHeadings() => WithEditor("# Baş\n- bir\n- iki\n**kalın**", editor =>
    {
        editor.SelectAll();
        var data = new DataObject();
        editor.RaiseEvent(new DataObjectCopyingEventArgs(data, isDragDrop: false));
        Assert.Equal("Baş\r\nbir\r\niki\r\nkalın", data.GetData(DataFormats.UnicodeText));
        var foreign = new DataObject(DataFormats.Rtf, data.GetData(DataFormats.Rtf));
        Assert.Equal("# Baş\n- bir\n- iki\n**kalın**", NoteMarkdown.Write(NoteTextEditor.ReadClipboard(foreign)!));
    });

    [Fact]
    public Task Links_CanBeAddedChangedAndRemoved_AndOnlySafeOnesOpen() => WithEditor("bkz rapor ve [[Diğer Not]]", editor =>
    {
        Select(editor, 0, 4, 9);
        editor.SetLink("https://a.com", "rapor");
        Assert.Equal("bkz [rapor](https://a.com) ve [[Diğer Not]]", editor.Markdown);
        Caret(editor, 0, 6);
        Assert.Equal(("rapor", "https://a.com"), editor.CurrentLink());
        Assert.Equal("https://a.com", editor.TargetAt(editor.CaretPosition));
        editor.SetLink("https://b.com", "rapor");
        Assert.Equal("bkz [rapor](https://b.com) ve [[Diğer Not]]", editor.Markdown);
        Caret(editor, 0, 6);
        editor.SetLink(string.Empty, string.Empty);
        Assert.Equal("bkz rapor ve [[Diğer Not]]", editor.Markdown);
        Caret(editor, 0, 18);
        Assert.Equal("[[Diğer Not]]", editor.TargetAt(editor.CaretPosition));

        Assert.Equal("https://ornek.com/a", NoteEditorView.NormalizeLink(" ornek.com/a "));
        Assert.Equal("mailto:a@b.com", NoteEditorView.NormalizeLink("a@b.com"));
        Assert.Equal("http://localhost:8080/x", NoteEditorView.NormalizeLink("http://localhost:8080/x"));
        foreach (var bad in new[] { "", "javascript:alert(1)", "file:///C:/Windows/notepad.exe", @"\\sunucu\pay", "C:\\a.exe", "ms-settings:display" })
        {
            Assert.Null(NoteEditorView.NormalizeLink(bad));
        }
    });

    [Fact]
    public Task ChangingTheText_FromOutside_CannotBeUndone() => WithEditor("gizli metin", editor =>
    {
        editor.InsertPlainText("x");
        Assert.True(editor.CanUndo);
        editor.Markdown = string.Empty;
        Assert.False(editor.CanUndo);
        Assert.Equal(string.Empty, editor.PlainText);
    });

    [Fact]
    public Task FontSizeAndThemeChanges_DoNotTouchTheNote() => WithEditor("# Baş\nmetin <span style=\"color:#dc2626\">renk</span>", editor =>
    {
        var before = editor.Markdown;
        int changes = 0;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(NoteTextEditor.MarkdownProperty, typeof(NoteTextEditor)).AddValueChanged(editor, (_, _) => changes++);
        editor.FontSize = 18;
        editor.Foreground = Brushes.White;
        Assert.Equal(0, changes);
        Assert.Equal(before, NoteMarkdown.Write(editor.ReadLines()));
        editor.CaretPosition = editor.Document.ContentStart;
        editor.InsertPlainText("y");
        Assert.DoesNotContain("font-size", editor.Markdown);
        Assert.DoesNotContain("#ffffff", editor.Markdown);
    });

    [Fact]
    public Task LongNote_StaysResponsive() => WithEditor(string.Empty, editor =>
    {
        var line = "- [ ] **Uzun** not satırı *biçimli* ve normal metinle devam ediyor\n";
        editor.Markdown = string.Concat(Enumerable.Repeat(line, 19_000 / line.Length));
        editor.UpdateLayout();
        Caret(editor, 5, 3);
        Type(editor, "ısınma");
        // The least interrupted letter shows what the code costs; the others also show how busy the computer is.
        var times = Enumerable.Range(0, 31).Select(_ =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Type(editor, "a");
            editor.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            return watch.Elapsed.TotalMilliseconds;
        }).Order().ToList();
        Assert.Contains("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", editor.Markdown);
        Assert.True(times[0] < 60, $"Bir harf en az {times[0]:F0} ms sürüyor (ortanca {times[15]:F0}).");
    });

    private static void Press(NoteTextEditor editor, Key key)
    {
        var source = PresentationSource.FromVisual(editor)!;
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        editor.RaiseEvent(preview);
        if (!preview.Handled) editor.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    private static void Type(NoteTextEditor editor, string text)
    {
        foreach (char c in text)
        {
            if (c == ' ')
            {
                Press(editor, Key.Space);
                continue;
            }
            var composition = new TextComposition(InputManager.Current, editor, c.ToString());
            var preview = new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
            editor.RaiseEvent(preview);
            if (!preview.Handled) editor.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.TextInputEvent });
        }
        editor.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); // Typing is batched by WPF.
    }

    [Fact]
    public Task RealKeyEvents_WriteAFormattedNote() => WithEditor(string.Empty, editor =>
    {
        Type(editor, "# Baş");
        Press(editor, Key.Enter);
        editor.Execute("Bold");
        Type(editor, "kalın");
        editor.Execute("Bold");
        Type(editor, " düz");
        Press(editor, Key.Enter);
        Type(editor, "- bir");
        Press(editor, Key.Enter);
        Press(editor, Key.Tab);
        Type(editor, "alt");
        Press(editor, Key.Enter);
        Press(editor, Key.Back);
        Press(editor, Key.Back);
        Type(editor, "son");
        Assert.Equal("# Baş\n**kalın** düz\n- bir\n    - alt\nson", editor.Markdown);

        editor.Execute("Color:#dc2626");
        Type(editor, "x");
        editor.Execute("Color:");
        Type(editor, "y");
        Assert.EndsWith("son<span style=\"color:#dc2626\">x</span>y", editor.Markdown);
    });

    [Fact]
    public Task OnlyTheBoxOfATask_IsClickable_AndNumbersFollowTheList() => WithEditor("metin\n- [ ] görev\n3. üç\n4. dört\n    - alt\n5. beş", editor =>
    {
        var task = Lines(editor)[1];
        var box = NoteTextEditor.MarkerArea(task);
        Assert.Same(task, editor.TaskAt(new Point(box.Left + box.Width / 2, box.Top + box.Height / 2)));
        Assert.Null(editor.TaskAt(new Point(box.Right + 20, box.Top + box.Height / 2)));
        Assert.Null(editor.TaskAt(new Point(box.Left + 5, box.Top - box.Height / 2)));
        Assert.Equal([0, 3, 4, 0, 5], editor.VisibleMarkers().Select(m => m.Number));
        Assert.Equal("metin\n- [ ] görev\n3. üç\n4. dört\n    - alt\n5. beş", NoteMarkdown.Write(editor.ReadLines()));
    });

    // --- Printing and PDF

    private static string PdfText(byte[] pdf)
    {
        // Undo the compression and translate glyph numbers through each font's ToUnicode table, like a PDF reader does.
        var raw = Encoding.Latin1.GetString(pdf);
        var objects = Regex.Matches(raw, @"(\d+) 0 obj\n(.*?)\nendobj", RegexOptions.Singleline).ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        string Inflate(string body)
        {
            var data = body[(body.IndexOf("stream\n", StringComparison.Ordinal) + 7)..body.LastIndexOf("\nendstream", StringComparison.Ordinal)];
            using var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(data)), System.IO.Compression.CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            return Encoding.Latin1.GetString(output.ToArray());
        }
        var fonts = new Dictionary<string, Dictionary<string, string>>();
        foreach (Match m in Regex.Matches(objects.Values.Single(o => o.Contains("/XObject <<")), @"/(F\d+) (\d+) 0 R"))
        {
            int unicode = int.Parse(Regex.Match(objects[int.Parse(m.Groups[2].Value)], @"/ToUnicode (\d+)").Groups[1].Value);
            fonts[m.Groups[1].Value] = Regex.Matches(Inflate(objects[unicode]), @"<(\w{4})> <(\w+)>\n")
                .ToDictionary(g => g.Groups[1].Value, g => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(g.Groups[2].Value)));
        }
        var text = new StringBuilder();
        foreach (var page in objects.Values.Where(o => o.Contains("/Type /Page ")))
        {
            var content = Inflate(objects[int.Parse(Regex.Match(page, @"/Contents (\d+)").Groups[1].Value)]);
            foreach (Match run in Regex.Matches(content, @"/(F\d+) [\d.]+ Tf .*?\[(.*?)\] TJ", RegexOptions.Singleline))
            {
                foreach (Match glyph in Regex.Matches(run.Groups[2].Value, "<(\\w{4})>")) text.Append(fonts[run.Groups[1].Value].GetValueOrDefault(glyph.Groups[1].Value));
                text.Append('\n');
            }
        }
        return text.ToString();
    }

    [Fact]
    public async Task Pdf_ContainsRealSearchableTurkishText_ListsAndPageNumbers()
    {
        var path = Path.Combine(Path.GetTempPath(), $"notum-{Guid.NewGuid():N}.bin");
        var image = Path.ChangeExtension(path, ".png");
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(40, 20, 96, 96, PixelFormats.Bgr24, null, new byte[40 * 20 * 3], 120)));
            using (var stream = File.Create(image)) encoder.Save(stream);

            var markdown = "# Şığüöç İĞÜŞÖÇ\n- [x] bitti\n1. birinci\n2. ikinci\n![r](attachment:r.png)\n| A | B |\n| - | - |\n| hücre | x |\n[site](https://a.com)\n"
                           + string.Join("\n", Enumerable.Range(1, 90).Select(i => $"Satır numarası {i}"));
            await NotePrinter.SavePdfAsync(path,
                [new PrintableNote("Deneme Notu", "bugün", markdown, OpenImage: _ => NoteImages.OpenFile(image)), new PrintableNote("Kasa", "dün", "ENCv2:sızmamalı", IsLocked: true)],
                "Segoe UI Variable Text, Segoe UI", "Deneme");

            var bytes = await File.ReadAllBytesAsync(path);
            var text = PdfText(bytes);
            foreach (var expected in new[] { "Deneme Notu", "Şığüöç İĞÜŞÖÇ", "bitti", "ikinci", "hücre", "(https://a.com)", "Satır numarası 90", "Sayfa 1 / 4", "Kasa", "Şifreli not" })
            {
                Assert.Contains(expected, text);
            }
            Assert.DoesNotContain("sızmamalı", text);
            Assert.DoesNotContain("| - |", text);
            Assert.Contains("/DCTDecode", Encoding.Latin1.GetString(bytes));
            Assert.True(bytes.Length < 400_000, $"PDF {bytes.Length} bayt.");
        }
        finally
        {
            File.Delete(path);
            File.Delete(image);
        }
    }

    [Fact]
    public Task SelectionStatistics_CountWordsAndCharacters() => WpfTestHost.RunAsync(() =>
    {
        Assert.Equal(string.Empty, NoteEditorView.DescribeSelection(""));
        Assert.Equal("Seçili: 3 kelime, 11 karakter", NoteEditorView.DescribeSelection("bir iki\r\ndört"));
        Assert.Equal("a-b-c", NoteEditorView.SafeFileName("a/b:c. "));
        Assert.Equal("Not", NoteEditorView.SafeFileName("..."));
        return Task.CompletedTask;
    });
}
