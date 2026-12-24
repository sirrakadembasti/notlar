using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps.Packaging;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Controls;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

/// <summary>Dosya ve görsel yapıştırma ile önizlemeli yazdırma. Kullanıcının panosuna ve yazıcılarına dokunmaz.</summary>
[Collection("WpfUi")]
public sealed class PasteAndPrintTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"NotumPaste_{Guid.NewGuid():N}");
    private readonly SqliteConnectionFactory _factory;

    public PasteAndPrintTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "notum.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // --- Pictures

    private static BitmapSource Picture(int width, int height, bool noise = false)
    {
        var pixels = new byte[width * height * 4];
        if (noise) new Random(1).NextBytes(pixels);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        if (!noise) (pixels[0], pixels[1], pixels[2]) = (0, 0, 255); // The top left corner is red, the rest black.
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    private string Save(string name, BitmapSource image, BitmapEncoder encoder, ushort orientation = 0)
    {
        BitmapMetadata? metadata = null;
        if (orientation > 0)
        {
            metadata = new BitmapMetadata("tiff");
            metadata.SetQuery("/ifd/{ushort=274}", orientation);
        }
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));
        var path = Path.Combine(_dir, name);
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    private string Text(string name, string text = "x")
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static byte[] Pixel(ImageSource image, int x, int y)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap((BitmapSource)image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel;
    }

    [Theory]
    [InlineData(1, 0, 0, 40)]
    [InlineData(3, 39, 19, 40)]
    [InlineData(6, 19, 0, 20)]
    [InlineData(8, 0, 39, 20)]
    public void PhonePictures_AreShownUpright(int orientation, int redX, int redY, int width)
    {
        var path = Save("foto.tif", Picture(40, 20), new TiffBitmapEncoder { Compression = TiffCompressOption.None }, (ushort)orientation);
        var image = (BitmapSource)NoteImages.Load(path)!;
        Assert.Equal(width, image.PixelWidth);
        Assert.Equal(255, Pixel(image, redX, redY)[2]);
    }

    [Fact]
    public void Prepare_ShrinksOnlyWhatIsTooLarge_AndExplainsWhatCannotBeShown()
    {
        var small = Save("küçük.png", Picture(50, 40), new PngBitmapEncoder());
        Assert.Equal(new PreparedImage("küçük.png"), NoteImages.Prepare(small, 1_000_000));

        const long limit = 700_000;
        var large = Save("büyük.png", Picture(1500, 1000, noise: true), new PngBitmapEncoder());
        Assert.True(new FileInfo(large).Length > limit);
        var shrunk = NoteImages.Prepare(large, limit);
        Assert.Equal("büyük.jpg", shrunk.FileName);
        Assert.InRange(shrunk.Data!.Length, 1000, limit);
        Assert.NotNull(BitmapDecoder.Create(new MemoryStream(shrunk.Data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]);

        Assert.Contains("bozuk", NoteImages.Prepare(Text("sahte.png", "resim değil"), limit).Problem);
        Assert.Contains("bozuk", NoteImages.Prepare(Text("boş.jpg", ""), limit).Problem);
        Assert.Null(NoteImages.Load(Text("sahte.png", "resim değil")));
        Assert.NotNull(NoteImages.Prepare(Text("telefon.heic", "ftypheic"), limit).Problem);
        Assert.Null(NoteImages.Load(Path.Combine(_dir, "yok.png")));
    }

    [Fact]
    public void Transparency_BecomesWhite_InGreyCopies()
    {
        var clear = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 0, 0 }, 4);
        Assert.Equal(255, Pixel(NoteImages.ToGray(clear), 0, 0)[0]);
    }

    // --- Adding files

    private MainViewModel CreateMainViewModel()
    {
        var tags = new TagRepository(_factory);
        var notes = new NoteRepository(_factory, tags);
        var notebooks = new NotebookRepository(_factory);
        var reminders = new ReminderRepository(_factory);
        var attachments = new AttachmentRepository(_factory);
        var settings = new SettingsRepository(_factory);
        return new MainViewModel(notes, notebooks, tags, reminders, attachments, settings, new ThemeRepository(_factory), new AutoSaveService(10_000),
            new AttachmentService(_factory, attachments),
            new ExportService(notes, notebooks, tags, reminders, settings, attachmentRepo: attachments, connectionFactory: _factory));
    }

    private Task WithEditorAsync(Func<MainViewModel, NoteEditorView, List<string>, Task> test) => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        var window = new MainWindow(vm, new SettingsRepository(_factory), _factory.DatabasePath)
        {
            Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        try
        {
            var messages = new List<string>();
            vm.ShowWarningMessage = messages.Add;
            var note = await new NoteRepository(_factory).CreateAsync("Not", "");
            await vm.OpenNoteByIdAsync(note.Id);
            await Task.Delay(100);
            window.UpdateLayout();
            await test(vm, Descendants<NoteEditorView>(window).Single(), messages);
        }
        finally
        {
            window.Close();
        }
        Assert.Empty(bindingGate.Errors);
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static async Task WaitAsync(Func<bool> done)
    {
        for (int i = 0; i < 250 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }

    private static List<Image> Pictures(NoteTextEditor editor) =>
        editor.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<InlineUIContainer>().Select(c => c.Child).OfType<Image>().ToList();

    [Fact]
    public Task PastedFiles_AppearInTheNote_AndProblemsComeInOneMessage() => WithEditorAsync(async (vm, view, messages) =>
    {
        var box = (NoteTextEditor)view.FindName("EditorTextBox");
        var folder = Path.Combine(_dir, "Klasör");
        Directory.CreateDirectory(folder);
        var big = Path.Combine(_dir, "video.mp4");
        File.WriteAllBytes(big, new byte[4 * 1024 * 1024]);
        var busy = Text("açık.docx");
        using var hold = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None);

        var data = new DataObject(DataFormats.FileDrop, new[]
        {
            folder, big, busy, Path.Combine(_dir, "yok.txt"), Text("sahte.png", "resim değil"),
            Save("geniş (1).png", Picture(3000, 300), new PngBitmapEncoder()), Text("rapor_son (2).pdf")
        });
        Assert.True(view.TryPaste(data));
        await WaitAsync(() => messages.Count > 0);

        Assert.Equal(["geniş (1).png", "rapor_son (2).pdf", "sahte.png"], vm.Workspace.Editor.Attachments.Select(a => a.FileName).Order());
        var picture = Assert.Single(Pictures(box));
        view.UpdateLayout();
        Assert.InRange(picture.ActualWidth, 100, box.ActualWidth); // Fits the note, however wide the file is.
        Assert.Contains("rapor_son (2).pdf", box.PlainText);

        var message = Assert.Single(messages);
        foreach (var part in new[] { "Klasör: klasörler eklenemez", "video.mp4 (4 MB): 3 MB", "açık.docx: dosya okunamadı", "yok.txt: dosya bulunamadı", "sahte.png: notta gösterilemiyor" })
            Assert.Contains(part, message);

        // The name in the text leads to the attachment, also after the note is opened again.
        var link = box.ReadLines().SelectMany(l => l.Spans).First(s => s.Text == "rapor_son (2).pdf").Style.Link!;
        Assert.Equal("rapor_son (2).pdf", vm.Workspace.Editor.FindAttachment(link)!.FileName);
        await vm.Workspace.Editor.SaveNowCommand.ExecuteAsync(null);
        long id = vm.Workspace.Editor.CurrentNote!.Id;
        var other = await new NoteRepository(_factory).CreateAsync("Başka", "");
        await vm.OpenNoteByIdAsync(other.Id);
        Assert.Empty(Pictures(box));
        Assert.Null(vm.Workspace.Editor.FindAttachment(link));
        await vm.OpenNoteByIdAsync(id);
        Assert.Single(Pictures(box));
        Assert.NotNull(vm.Workspace.Editor.FindAttachment(link));
    });

    [Fact]
    public Task FilesWithTheSameName_KeepTheirOwnPictures_AndTheLimitIsReported() => WithEditorAsync(async (vm, view, messages) =>
    {
        var editor = vm.Workspace.Editor;
        Directory.CreateDirectory(Path.Combine(_dir, "b"));
        var first = Save("resim.png", Picture(30, 10), new PngBitmapEncoder());
        var second = Save(Path.Combine("b", "resim.png"), Picture(60, 10), new PngBitmapEncoder());
        await editor.AddFilesAsync([first, second]);
        var box = (NoteTextEditor)view.FindName("EditorTextBox");
        Assert.Equal([30, 60], Pictures(box).Select(i => ((BitmapSource)i.Source).PixelWidth));

        await editor.AddFilesAsync(Enumerable.Range(1, 10).Select(i => Text($"belge{i}.txt")).ToList());
        Assert.Equal(10, editor.Attachments.Count);
        Assert.Contains("belge9.txt, belge10.txt: Bir nota en fazla 10 dosya", Assert.Single(messages));
    });

    [Fact]
    public Task FileInFrontOfAHeading_LeavesTheHeading_AndActiveToolsAreHighlighted() => WithEditorAsync(async (vm, view, _) =>
    {
        var editor = vm.Workspace.Editor;
        editor.Content = "# Başlık\nmetin";
        await editor.AddFilesAsync([Save("a.png", Picture(9, 9), new PngBitmapEncoder())]);
        Assert.EndsWith("a.png)\n# Başlık\nmetin", editor.Content);

        editor.IsSpellCheckEnabled = true;
        await Task.Delay(100);
        var buttons = Descendants<Button>((DependencyObject)view.FindName("ToolbarBorder")).ToList();
        Button Tool(string name) => buttons.Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);
        Assert.Same(view.FindResource("AccentBlueLightBrush"), Tool("Yazım Denetimi").Foreground);
        Assert.NotSame(view.FindResource("AccentBlueLightBrush"), Tool("Kalın").Foreground);
    });

    [Fact]
    public Task CopiedPicture_IsAdded_ButTextWins_AndOversizedOnesAreShrunk() => WithEditorAsync(async (vm, view, messages) =>
    {
        var editor = vm.Workspace.Editor;
        Assert.False(view.TryPaste(new DataObject(DataFormats.UnicodeText, "yalnızca metin")));
        var word = new DataObject(DataFormats.UnicodeText, "Word metni");
        word.SetImage(Picture(20, 20));
        Assert.False(view.TryPaste(word));

        Assert.True(view.TryPaste(new DataObject(DataFormats.Bitmap, Picture(20, 20))));
        await WaitAsync(() => editor.Attachments.Count == 1);
        Assert.Empty(messages);

        Assert.True(view.TryPaste(new DataObject(DataFormats.Bitmap, Picture(1300, 1000, noise: true))));
        await WaitAsync(() => messages.Count == 1);
        Assert.Contains("küçültülerek eklendi", messages[0]);
        Assert.EndsWith(".jpg", editor.Attachments[0].FileName);
        Assert.Equal(2, Pictures((NoteTextEditor)view.FindName("EditorTextBox")).Count);

        editor.IsDeleted = true;
        Assert.False(view.TryPaste(new DataObject(DataFormats.FileDrop, new[] { Text("a.txt") })));
    });

    [Fact]
    public Task LockedNote_StoresPastedFilesOnlyEncrypted_AndStillShowsPictures() => WithEditorAsync(async (vm, _, _) =>
    {
        var editor = vm.Workspace.Editor;
        editor.ConfirmAction = (_, _) => throw new InvalidOperationException("Artık soru sorulmamalı.");
        await editor.LockWithPasswordAsync("GucluParola123!");
        await editor.AddFilesAsync([Text("gizli.txt", "çok gizli metin")]);
        Assert.Empty(editor.Attachments);

        Assert.True(await editor.UnlockWithPasswordAsync("GucluParola123!"));
        await editor.AddFilesAsync([Text("gizli.txt", "çok gizli metin"), Save("resim.png", Picture(40, 20), new PngBitmapEncoder())]);
        Assert.Equal(2, editor.Attachments.Count);
        Assert.All(editor.Attachments, a => Assert.True(a.IsEncrypted));
        Assert.All(Directory.GetFiles(_factory.AttachmentsRoot, "*", SearchOption.AllDirectories), f =>
        {
            Assert.EndsWith(AttachmentVault.EncryptedExtension, f);
            Assert.DoesNotContain("gizli metin", File.ReadAllText(f));
        });
        Assert.Equal(40, ((BitmapSource)NoteImages.Load(editor.OpenImage("attachment:resim.png"))!).PixelWidth);
    });

    // --- Printing

    [Theory]
    [InlineData("", "0,1,2,3,4")]
    [InlineData("1-2, 5", "0,1,4")]
    [InlineData("3", "2")]
    [InlineData("4-99", "3,4")]
    [InlineData("2,2,1", "0,1")]
    [InlineData("0", null)]
    [InlineData("6", null)]
    [InlineData("3-1", null)]
    [InlineData("a", null)]
    [InlineData("1-2-3", null)]
    [InlineData(",", null)]
    public void PageRanges_AreUnderstood(string text, string? expected) =>
        Assert.Equal(expected, PrintSettings.ParsePages(text, 5) is { } pages ? string.Join(',', pages) : null);

    private PrintableNote ColorfulNote(int paragraphs = 1)
    {
        var picture = Save("renkli.png", BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr24, null, new byte[] { 200, 30, 10 }, 3), new PngBitmapEncoder());
        var body = "<span style=\"color:#dc2626\">Kırmızı</span> ve <span style=\"background:#fde047\">vurgu</span>\n> Alıntı\n[adres](https://ornek.com)\n![r](attachment:renkli.png)\n[ek](attachment:ek.pdf)\n";
        return new PrintableNote("Not", "Klasör", body + string.Concat(Enumerable.Repeat("Uzun bir satır.\n\n\n", paragraphs)), OpenImage: _ => NoteImages.OpenFile(picture));
    }

    private static bool HasColor(DocumentPage page)
    {
        var bitmap = new RenderTargetBitmap((int)page.Size.Width, (int)page.Size.Height, 96, 96, PixelFormats.Pbgra32);
        var white = new DrawingVisual();
        using (var dc = white.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(page.Size));
        bitmap.Render(white);
        bitmap.Render(page.Visual);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (Math.Abs(pixels[i] - pixels[i + 1]) > 3 || Math.Abs(pixels[i + 1] - pixels[i + 2]) > 3) return true;
        }
        return false;
    }

    [Fact]
    public Task Pages_AreGreyByDefault_AndFollowTheLayout() => WpfTestHost.RunAsync(() =>
    {
        var note = ColorfulNote(120);
        var gray = NotePrinter.CreatePages([note], "Segoe UI", new PrintSettings(), NotePrintDocument.A4);
        Assert.True(gray.PageCount > 1);
        Assert.False(HasColor(gray.GetPage(0)));
        Assert.True(HasColor(NotePrinter.CreatePages([note], "Segoe UI", new PrintSettings(Color: true), NotePrintDocument.A4).GetPage(0)));

        var wide = NotePrinter.CreatePages([note], "Segoe UI", new PrintSettings(Landscape: true, Pages: "2"), NotePrintDocument.A4, repeat: 3);
        Assert.Equal(3, wide.PageCount);
        for (int i = 0; i < 3; i++) Assert.True(wide.GetPage(i).Size.Width > wide.GetPage(i).Size.Height);

        // The same call a printer gets, written to a file instead.
        var file = Path.Combine(_dir, "cikti.xps");
        var ticket = PrinterService.CreateTicket(new PrintTicket().GetXmlStream().ToArray(), new PrintSettings(Copies: 2), null);
        Assert.Equal((PageOrientation.Portrait, OutputColor.Grayscale, 2), (ticket.PageOrientation!.Value, ticket.OutputColor!.Value, ticket.CopyCount!.Value));
        using (var xps = new XpsDocument(file, FileAccess.ReadWrite))
        {
            PrinterService.Write(XpsDocument.CreateXpsDocumentWriter(xps), ticket, NotePrintDocument.A4, note, "Segoe UI", new PrintSettings());
        }
        using (var xps = new XpsDocument(file, FileAccess.Read))
        {
            Assert.Equal(gray.PageCount, xps.GetFixedDocumentSequence().DocumentPaginator.PageCount);
        }
        return Task.CompletedTask;
    });

    private sealed class FakePrinters : IPrinterService
    {
        public List<string> Names { get; } = ["Ofis", "Bozuk"];
        public PrintSettings? Printed { get; private set; }
        public Exception? PrintError { get; set; }

        public Task<(IReadOnlyList<string> Names, string? Default)> ListAsync() => Task.FromResult(((IReadOnlyList<string>)Names, (string?)"Bozuk"));

        public Task<PrinterSetup> GetSetupAsync(string name) => name == "Bozuk"
            ? Task.FromException<PrinterSetup>(new InvalidOperationException("yanıt yok"))
            : Task.FromResult(new PrinterSetup(name, [], new Size(816, 1056), SupportsColor: false, "Yazıcı çevrimdışı görünüyor."));

        public Task PrintAsync(PrinterSetup setup, PrintableNote note, string fontFamily, PrintSettings settings)
        {
            if (PrintError is not null) return Task.FromException(PrintError);
            Printed = settings;
            return Task.CompletedTask;
        }

        public (PrinterSetup Setup, PrintSettings Settings)? ShowProperties(IntPtr owner, PrinterSetup setup, PrintSettings settings) => null;
    }

    private PrintDialogWindow Show(FakePrinters printers, string? last, PrintableNote? note = null)
    {
        var window = new PrintDialogWindow(note ?? ColorfulNote(120), "Segoe UI", last, printers)
        {
            Left = -20000, Top = -20000, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static T Named<T>(Window window, string name) => (T)window.FindName(name);
    private static void Click(Window window, string name) => Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Fact]
    public Task PrintWindow_StartsPortraitAndGrey_PreviewsWhatItPrints() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var printers = new FakePrinters();
        var window = Show(printers, "Ofis");
        await Task.Delay(100);

        Assert.Equal(new PrintSettings(), window.Settings);
        Assert.Contains("çevrimdışı", Named<TextBlock>(window, "PrinterStatus").Text);
        var view = Named<DocumentPageView>(window, "PageView");
        Assert.Equal(816, view.DocumentPage.Size.Width);
        Assert.False(HasColor(view.DocumentPage));
        int all = view.DocumentPaginator.PageCount;
        Click(window, "NextButton");
        Click(window, "PreviousButton");
        Assert.StartsWith($"Sayfa 1 / {all}", Named<TextBlock>(window, "PageText").Text);

        Named<ComboBox>(window, "OrientationCombo").SelectedIndex = 1;
        window.UpdateLayout();
        Assert.Equal(1056, view.DocumentPage.Size.Width);

        Named<ComboBox>(window, "PagesCombo").SelectedIndex = 1;
        Assert.False(Named<Button>(window, "PrintButton").IsEnabled); // No range was typed yet.
        Named<TextBox>(window, "PagesBox").Text = "2";
        Assert.Equal(1, view.DocumentPaginator.PageCount);
        Named<TextBox>(window, "CopiesBox").Text = "0";
        Assert.False(Named<Button>(window, "PrintButton").IsEnabled);
        Named<TextBox>(window, "CopiesBox").Text = "3";

        printers.PrintError = new InvalidOperationException("kâğıt yok");
        Click(window, "PrintButton");
        await Task.Delay(50);
        Assert.Contains("kâğıt yok", Named<TextBlock>(window, "StatusText").Text);
        Assert.Null(window.UsedPrinter);

        printers.PrintError = null;
        Click(window, "PrintButton");
        await Task.Delay(50);
        Assert.Equal(new PrintSettings(Landscape: true, Copies: 3, Pages: "2"), printers.Printed);
        Assert.Equal("Ofis", window.UsedPrinter);
        Assert.False(window.IsVisible);
        Assert.Empty(bindingGate.Errors);
    });

    [Fact]
    public Task UnreachableOrMissingPrinter_StillLeavesPreviewAndPdf() => WpfTestHost.RunAsync(async () =>
    {
        var printers = new FakePrinters();
        var window = Show(printers, last: null);
        await Task.Delay(50);
        Assert.Contains("ulaşılamadı", Named<TextBlock>(window, "PrinterStatus").Text);
        Assert.False(Named<Button>(window, "PrintButton").IsEnabled);
        Assert.True(Named<Button>(window, "PdfButton").IsEnabled);
        Named<ComboBox>(window, "PrinterCombo").SelectedItem = "Ofis";
        await Task.Delay(50);
        Assert.True(Named<Button>(window, "PrintButton").IsEnabled);
        window.Close();

        printers.Names.Clear();
        window = Show(printers, last: "Eski");
        await Task.Delay(50);
        Assert.Contains("yazıcı bulunamadı", Named<TextBlock>(window, "PrinterStatus").Text);
        Assert.False(Named<Button>(window, "PrintButton").IsEnabled);
        Assert.NotNull(Named<DocumentPageView>(window, "PageView").DocumentPage.Visual);
        window.Close();
    });

    [Fact]
    public async Task LastPrinter_IsRemembered_ButNotExported()
    {
        using var vm = CreateMainViewModel();
        await vm.InitializeAsync();
        vm.Workspace.Editor.RememberPrinter(@"\\sunucu\Ofis");
        var settings = new SettingsRepository(_factory);
        for (int i = 0; i < 100 && await settings.GetAsync(MainViewModel.LastPrinterKey) == ""; i++) await Task.Delay(20);
        await vm.LoadSettingsAsync();
        Assert.Equal(@"\\sunucu\Ofis", vm.Workspace.Editor.LastPrinter);

        var file = Path.Combine(_dir, "yedek.json");
        await new ExportService(new NoteRepository(_factory), new NotebookRepository(_factory), new TagRepository(_factory), new ReminderRepository(_factory), settings).ExportJsonAsync(file);
        Assert.DoesNotContain("sunucu", await File.ReadAllTextAsync(file));
    }
}
