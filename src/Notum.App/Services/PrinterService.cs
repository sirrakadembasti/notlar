using System.Globalization;
using System.IO;
using System.Printing;
using System.Printing.Interop;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using System.Windows.Xps;

namespace Notum.App.Services;

/// <summary>Yazdırma penceresinde seçilenler. <see cref="Pages"/> boşsa bütün sayfalar yazdırılır.</summary>
public sealed record PrintSettings(bool Landscape = false, bool Color = false, int Copies = 1, string Pages = "")
{
    public const int MaxCopies = 99;

    public Size PageSize(Size paper)
    {
        double shortSide = Math.Min(paper.Width, paper.Height), longSide = Math.Max(paper.Width, paper.Height);
        return Landscape ? new Size(longSide, shortSide) : new Size(shortSide, longSide);
    }

    /// <summary><c>1-2, 5</c> gibi bir aralığı sıfırdan başlayan sayfa numaralarına çevirir; anlaşılmazsa <c>null</c>.</summary>
    public static int[]? ParsePages(string text, int pageCount)
    {
        if (string.IsNullOrWhiteSpace(text)) return Enumerable.Range(0, pageCount).ToArray();
        var pages = new SortedSet<int>();
        foreach (var part in text.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-', '–');
            if (ends.Length > 2
                || !int.TryParse(ends[0], NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int first)
                || !int.TryParse(ends[^1], NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int last)
                || first < 1 || last < first || first > pageCount)
            {
                return null;
            }
            for (int page = first; page <= Math.Min(last, pageCount); page++) pages.Add(page - 1);
        }
        return pages.Count == 0 ? null : [.. pages];
    }
}

/// <summary>Bir yazıcının geçerli ayarları. Yazıcı nesneleri tek iş parçacığına bağlı olduğundan ayarlar XML olarak taşınır.</summary>
public sealed record PrinterSetup(string Name, byte[] Ticket, Size Paper, bool SupportsColor, string? Warning = null);

public interface IPrinterService
{
    Task<(IReadOnlyList<string> Names, string? Default)> ListAsync();
    Task<PrinterSetup> GetSetupAsync(string name);
    Task PrintAsync(PrinterSetup setup, PrintableNote note, string fontFamily, PrintSettings settings);

    /// <summary>Yazıcının kendi ayar penceresi; vazgeçilirse <c>null</c>.</summary>
    (PrinterSetup Setup, PrintSettings Settings)? ShowProperties(IntPtr owner, PrinterSetup setup, PrintSettings settings);
}

/// <summary>Windows yazıcıları. Ulaşılamayan bir ağ yazıcısı uzun süre yanıt vermeyebildiği için her soru arka planda sorulur.</summary>
public sealed class PrinterService : IPrinterService
{
    private static readonly EnumeratedPrintQueueTypes[] AllQueues = [EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections];

    public Task<(IReadOnlyList<string> Names, string? Default)> ListAsync() => RunSta(() =>
    {
        using var server = new LocalPrintServer();
        var names = server.GetPrintQueues(AllQueues).Select(q => q.FullName).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        string? preferred = null;
        try
        {
            preferred = server.DefaultPrintQueue?.FullName;
        }
        catch (PrintSystemException ex)
        {
            AppLogger.LogError("PrinterService.Default", ex); // There may simply be no default printer.
        }
        return ((IReadOnlyList<string>)names, preferred);
    });

    public Task<PrinterSetup> GetSetupAsync(string name) => RunSta(() =>
    {
        using var server = new LocalPrintServer();
        using var queue = Find(server, name);
        var ticket = queue.UserPrintTicket ?? queue.DefaultPrintTicket ?? new PrintTicket();
        var capabilities = queue.GetPrintCapabilities(ticket);
        bool color = capabilities.OutputColorCapability.Contains(OutputColor.Color);
        string? warning = queue.IsOffline ? L.T("Yazıcı çevrimdışı görünüyor.")
            : queue.IsPaused ? L.T("Yazıcı duraklatılmış.")
            : queue.IsOutOfPaper ? L.T("Yazıcıda kâğıt yok.")
            : queue.IsPaperJammed ? L.T("Yazıcıda kâğıt sıkışmış.") : null;
        return new PrinterSetup(name, Save(ticket), PaperOf(ticket), color, warning);
    });

    public Task PrintAsync(PrinterSetup setup, PrintableNote note, string fontFamily, PrintSettings settings) => RunSta(() =>
    {
        using var server = new LocalPrintServer();
        using var queue = Find(server, setup.Name);
        var wanted = CreateTicket(setup.Ticket, settings, queue.GetPrintCapabilities());
        var ticket = queue.MergeAndValidatePrintTicket(queue.DefaultPrintTicket, wanted).ValidatedPrintTicket;
        // A driver that cannot repeat the job itself gets the pages repeated.
        int repeat = (ticket.CopyCount ?? 1) >= settings.Copies ? 1 : settings.Copies;
        queue.CurrentJobSettings.Description = string.IsNullOrWhiteSpace(note.Title) ? "Notum" : note.Title;
        Write(PrintQueue.CreateXpsDocumentWriter(queue), ticket, setup.Paper, note, fontFamily, settings, repeat);
        return true;
    });

    internal static void Write(XpsDocumentWriter writer, PrintTicket ticket, Size paper, PrintableNote note, string fontFamily, PrintSettings settings, int repeat = 1)
    {
        var paginator = NotePrinter.CreatePages([note], fontFamily, settings, paper, repeat);
        writer.Write(paginator, ticket);
    }

    internal static PrintTicket CreateTicket(byte[] source, PrintSettings settings, PrintCapabilities? capabilities)
    {
        var ticket = Load(source);
        ticket.PageOrientation = settings.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        ticket.CopyCount = settings.Copies;
        // The page itself is already grey, so the driver may use grey tones; pure black and white is the fallback.
        ticket.OutputColor = settings.Color ? OutputColor.Color
            : capabilities?.OutputColorCapability.Contains(OutputColor.Grayscale) != false ? OutputColor.Grayscale : OutputColor.Monochrome;
        return ticket;
    }

    public (PrinterSetup Setup, PrintSettings Settings)? ShowProperties(IntPtr owner, PrinterSetup setup, PrintSettings settings)
    {
        if (!OpenPrinter(setup.Name, out var printer, IntPtr.Zero)) throw new System.ComponentModel.Win32Exception();
        IntPtr buffer = IntPtr.Zero;
        try
        {
            using var converter = new PrintTicketConverter(setup.Name, PrintTicketConverter.MaxPrintSchemaVersion);
            var input = converter.ConvertPrintTicketToDevMode(CreateTicket(setup.Ticket, settings, null), BaseDevModeType.UserDefault);
            int size = DocumentProperties(owner, printer, setup.Name, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) throw new System.ComponentModel.Win32Exception();
            size = Math.Max(size, input.Length);
            buffer = Marshal.AllocHGlobal(size);
            Marshal.Copy(new byte[size], 0, buffer, size);
            Marshal.Copy(input, 0, buffer, input.Length);

            const int outBuffer = 2, inPrompt = 4, inBuffer = 8, ok = 1;
            if (DocumentProperties(owner, printer, setup.Name, buffer, buffer, outBuffer | inPrompt | inBuffer) != ok) return null;

            const int sizeOffset = 68, extraOffset = 70; // DEVMODEW.dmSize and dmDriverExtra
            var output = new byte[Math.Min(size, (ushort)Marshal.ReadInt16(buffer, sizeOffset) + (ushort)Marshal.ReadInt16(buffer, extraOffset))];
            Marshal.Copy(buffer, output, 0, output.Length);
            var ticket = converter.ConvertDevModeToPrintTicket(output);
            return (setup with { Ticket = Save(ticket), Paper = PaperOf(ticket) }, settings with
            {
                Landscape = ticket.PageOrientation is PageOrientation.Landscape or PageOrientation.ReverseLandscape,
                Copies = Math.Clamp(ticket.CopyCount ?? settings.Copies, 1, PrintSettings.MaxCopies),
                Color = ticket.OutputColor is { } color ? color == OutputColor.Color : settings.Color
            });
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            ClosePrinter(printer);
        }
    }

    /// <summary>Ağ yazıcısının adı <c>\\sunucu\yazıcı</c> biçimindedir ve yerel sunucudan adıyla istenemez.</summary>
    private static PrintQueue Find(LocalPrintServer server, string name) =>
        server.GetPrintQueues(AllQueues).FirstOrDefault(q => string.Equals(q.FullName, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(L.T("Yazıcı bulunamadı; kaldırılmış olabilir."));

    private static Size PaperOf(PrintTicket ticket) =>
        ticket.PageMediaSize is { Width: > 200 and { } width, Height: > 200 and { } height } ? new Size(width, height) : NotePrintDocument.A4;

    private static byte[] Save(PrintTicket ticket)
    {
        using var stream = ticket.GetXmlStream();
        return stream.ToArray();
    }

    private static PrintTicket Load(byte[] xml)
    {
        using var stream = new MemoryStream(xml);
        return new PrintTicket(stream);
    }

    internal static Task<T> RunSta<T>(Func<T> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(work());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true, Name = L.T("Notum Yazdırma") };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", EntryPoint = "DocumentPropertiesW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DocumentProperties(IntPtr owner, IntPtr printer, string name, IntPtr output, IntPtr input, int mode);
}
