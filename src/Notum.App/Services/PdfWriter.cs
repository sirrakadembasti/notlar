using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Notum.App.Services;

/// <summary>
/// WPF'in hazırladığı sayfaları PDF'e yazar. Yazıcı sürücüsü gerektirmez (bazı kurum bilgisayarlarında sanal PDF
/// yazıcısına dosya yolu vermek engellidir). Yazılar gömülü yazı tipiyle gerçek metin olarak kalır; aranıp kopyalanabilir.
/// </summary>
internal sealed class PdfWriter
{
    private const double PointsPerPixel = 72.0 / 96.0;

    private sealed class Font(string name, int objectId)
    {
        public string Name { get; } = name;
        public int ObjectId { get; } = objectId;
        public bool AsOutlines { get; set; }
        public SortedDictionary<ushort, string> Glyphs { get; } = [];
    }

    private readonly List<byte[]?> _objects = [];
    private readonly Dictionary<GlyphTypeface, Font> _fonts = [];
    private readonly Dictionary<ImageSource, (string Name, int Id)> _images = [];

    public static byte[] Write(DocumentPaginator pages, string title)
    {
        var writer = new PdfWriter();
        return writer.Build(pages, title);
    }

    private byte[] Build(DocumentPaginator pages, string title)
    {
        int catalog = Reserve(), tree = Reserve(), info = Reserve(), resources = Reserve();
        var pageIds = new List<int>();
        for (int i = 0; i < pages.PageCount; i++)
        {
            using var page = pages.GetPage(i);
            var content = new StringBuilder();
            // From here on coordinates are WPF pixels with y pointing down.
            content.Append(Invariant($"{PointsPerPixel} 0 0 {-PointsPerPixel} 0 {page.Size.Height * PointsPerPixel} cm\n"));
            DrawVisual(content, page.Visual);
            int stream = Reserve(), id = Reserve();
            SetStream(stream, string.Empty, Encoding.Latin1.GetBytes(content.ToString()));
            Set(id, Invariant($"<< /Type /Page /Parent {tree} 0 R /MediaBox [0 0 {page.Size.Width * PointsPerPixel} {page.Size.Height * PointsPerPixel}] /Resources {resources} 0 R /Contents {stream} 0 R >>"));
            pageIds.Add(id);
        }

        foreach (var (typeface, font) in _fonts.Where(f => !f.Value.AsOutlines)) WriteFont(typeface, font);
        var fonts = string.Join(' ', _fonts.Values.Where(f => !f.AsOutlines).Select(f => $"/{f.Name} {f.ObjectId} 0 R"));
        var images = string.Join(' ', _images.Values.Where(i => i.Id > 0).Select(i => $"/{i.Name} {i.Id} 0 R"));
        Set(resources, $"<< /Font << {fonts} >> /XObject << {images} >> >>");
        Set(tree, $"<< /Type /Pages /Count {pageIds.Count} /Kids [{string.Join(' ', pageIds.Select(p => $"{p} 0 R"))}] >>");
        Set(catalog, $"<< /Type /Catalog /Pages {tree} 0 R /Lang ({L.Culture.IetfLanguageTag}) >>");
        Set(info, $"<< /Title {HexText(title)} /Producer (Notum) /CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>");
        return Serialize(catalog, info);
    }

    // --- Drawing

    private void DrawVisual(StringBuilder sb, Visual visual)
    {
        if (visual is UIElement { Visibility: not Visibility.Visible }) return;
        sb.Append("q\n");
        var offset = VisualTreeHelper.GetOffset(visual);
        if (offset.X != 0 || offset.Y != 0) Transform(sb, new Matrix(1, 0, 0, 1, offset.X, offset.Y));
        if (VisualTreeHelper.GetTransform(visual) is { } transform) Transform(sb, transform.Value);
        if (VisualTreeHelper.GetClip(visual) is { } clip) Clip(sb, clip);
        if (VisualTreeHelper.GetDrawing(visual) is { } drawing) DrawDrawing(sb, drawing);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is Visual child) DrawVisual(sb, child);
        }
        sb.Append("Q\n");
    }

    private void DrawDrawing(StringBuilder sb, Drawing drawing)
    {
        switch (drawing)
        {
            case DrawingGroup group:
                sb.Append("q\n");
                if (group.Transform is { } transform) Transform(sb, transform.Value);
                if (group.ClipGeometry is { } clip) Clip(sb, clip);
                foreach (var child in group.Children) DrawDrawing(sb, child);
                sb.Append("Q\n");
                break;
            case GlyphRunDrawing { GlyphRun: { } run } glyphs:
                DrawGlyphs(sb, run, glyphs.ForegroundBrush);
                break;
            case GeometryDrawing geometry when geometry.Geometry is not null:
                DrawGeometry(sb, geometry.Geometry, geometry.Brush, geometry.Pen);
                break;
            case ImageDrawing image when image.ImageSource is not null:
                DrawImage(sb, image.ImageSource, image.Rect);
                break;
        }
    }

    private static void Transform(StringBuilder sb, Matrix m)
    {
        if (!m.IsIdentity) sb.Append(Invariant($"{m.M11} {m.M12} {m.M21} {m.M22} {m.OffsetX} {m.OffsetY} cm\n"));
    }

    private static void Clip(StringBuilder sb, Geometry geometry)
    {
        if (geometry.Bounds.IsEmpty) return;
        AppendPath(sb, geometry);
        sb.Append("W n\n");
    }

    private static void DrawGeometry(StringBuilder sb, Geometry geometry, Brush? brush, Pen? pen)
    {
        var fill = Paint(brush);
        var stroke = pen is { Thickness: > 0 } ? Paint(pen.Brush) : null;
        if ((fill is null && stroke is null) || geometry.Bounds.IsEmpty) return;
        if (fill is not null) sb.Append(fill).Append(" rg\n");
        if (stroke is not null) sb.Append(stroke).Append(Invariant($" RG {pen!.Thickness} w\n"));
        AppendPath(sb, geometry);
        sb.Append(fill is null ? "S\n" : stroke is null ? "f\n" : "B\n");
    }

    private static void AppendPath(StringBuilder sb, Geometry geometry)
    {
        foreach (var figure in geometry.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute).Figures)
        {
            sb.Append(Invariant($"{figure.StartPoint.X} {figure.StartPoint.Y} m\n"));
            foreach (var segment in figure.Segments)
            {
                switch (segment)
                {
                    case LineSegment line:
                        sb.Append(Invariant($"{line.Point.X} {line.Point.Y} l\n"));
                        break;
                    case PolyLineSegment lines:
                        foreach (var p in lines.Points) sb.Append(Invariant($"{p.X} {p.Y} l\n"));
                        break;
                }
            }
            if (figure.IsClosed) sb.Append("h\n");
        }
    }

    /// <summary>Saydamlık beyaz sayfaya karıştırılır; sayfada üst üste binen saydam alan yoktur.</summary>
    private static string? Paint(Brush? brush)
    {
        if (brush is not SolidColorBrush { Color: var c } solid) return null;
        double alpha = c.A / 255.0 * solid.Opacity;
        if (alpha <= 0) return null;
        double Mix(byte value) => (value * alpha + 255 * (1 - alpha)) / 255;
        return Invariant($"{Mix(c.R)} {Mix(c.G)} {Mix(c.B)}");
    }

    private void DrawGlyphs(StringBuilder sb, GlyphRun run, Brush brush)
    {
        if (Paint(brush) is not { } color || run.GlyphIndices.Count == 0) return;
        var font = GetFont(run.GlyphTypeface);
        // Right-to-left runs and fonts that may not or cannot be embedded are drawn as shapes: exact, only not selectable.
        if (font.AsOutlines || run.IsSideways || run.BidiLevel % 2 != 0)
        {
            DrawGeometry(sb, run.BuildGeometry(), brush, null);
            return;
        }

        Remember(font, run);
        double size = run.FontRenderingEmSize;
        var simulations = run.GlyphTypeface.StyleSimulations;
        double slant = simulations.HasFlag(StyleSimulations.ItalicSimulation) ? 0.342 : 0;
        sb.Append(color).Append(" rg BT ");
        if (simulations.HasFlag(StyleSimulations.BoldSimulation)) sb.Append(color).Append(Invariant($" RG {size * 0.03} w 2 Tr "));
        sb.Append(Invariant($"/{font.Name} {size} Tf 1 0 {slant} -1 {run.BaselineOrigin.X} {run.BaselineOrigin.Y} Tm ["));
        double pending = 0;
        for (int i = 0; i < run.GlyphIndices.Count; i++)
        {
            ushort glyph = run.GlyphIndices[i];
            double shift = run.GlyphOffsets is { Count: > 0 } offsets ? offsets[i].X : 0;
            double before = pending - shift * 1000 / size;
            if (Math.Abs(before) > 0.5) sb.Append(Invariant($"{before} "));
            sb.Append('<').Append(glyph.ToString("X4", CultureInfo.InvariantCulture)).Append("> ");
            pending = Width(run.GlyphTypeface, glyph) - (run.AdvanceWidths[i] - shift) * 1000 / size;
        }
        sb.Append("] TJ ET 0 Tr\n");
    }

    private static double Width(GlyphTypeface typeface, ushort glyph) => Math.Round(typeface.AdvanceWidths[glyph] * 1000, 1);

    private Font GetFont(GlyphTypeface typeface)
    {
        if (_fonts.TryGetValue(typeface, out var font)) return font;
        font = new Font("F" + (_fonts.Count + 1), Reserve());
        font.AsOutlines = typeface.EmbeddingRights == FontEmbeddingRight.RestrictedLicense || !IsTrueType(typeface);
        return _fonts[typeface] = font;
    }

    private static bool IsTrueType(GlyphTypeface typeface)
    {
        try
        {
            using var stream = typeface.GetFontStream();
            Span<byte> tag = stackalloc byte[4];
            stream.ReadExactly(tag);
            return tag.SequenceEqual("\0\u0001\0\0"u8) || tag.SequenceEqual("true"u8) || tag.SequenceEqual("ttcf"u8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Remember(Font font, GlyphRun run)
    {
        var text = run.Characters is { Count: > 0 } c ? new string(c.ToArray()) : string.Empty;
        var clusters = run.ClusterMap;
        for (int i = 0; i < run.GlyphIndices.Count; i++) font.Glyphs.TryAdd(run.GlyphIndices[i], string.Empty);
        for (int i = 0; i < text.Length;)
        {
            int glyph = clusters is { Count: > 0 } ? clusters[i] : i;
            int end = i + 1;
            while (end < text.Length && clusters is { Count: > 0 } && clusters[end] == glyph) end++;
            if (glyph < run.GlyphIndices.Count) font.Glyphs[run.GlyphIndices[glyph]] = text[i..end];
            i = end;
        }
    }

    private void DrawImage(StringBuilder sb, ImageSource source, Rect rect)
    {
        if (!_images.TryGetValue(source, out var image))
        {
            image = ("I" + (_images.Count + 1), source is BitmapSource bitmap ? WriteImage(bitmap) : 0);
            _images[source] = image;
        }
        if (image.Id > 0) sb.Append(Invariant($"q {rect.Width} 0 0 {-rect.Height} {rect.X} {rect.Bottom} cm /{image.Name} Do Q\n"));
    }

    private int WriteImage(BitmapSource bitmap)
    {
        // JPEG has no transparency, so the picture is laid on white like the page.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var area = new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, area);
            dc.DrawImage(bitmap, area);
        }
        var flat = new RenderTargetBitmap(bitmap.PixelWidth, bitmap.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        flat.Render(visual);
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(flat, PixelFormats.Bgr24, null, 0)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        int id = Reserve();
        SetStream(id, $"/Type /XObject /Subtype /Image /Width {bitmap.PixelWidth} /Height {bitmap.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8", stream.ToArray(), "/DCTDecode");
        return id;
    }

    // --- Fonts

    private void WriteFont(GlyphTypeface typeface, Font font)
    {
        var data = typeface.ComputeSubset(font.Glyphs.Keys.ToList());
        var family = typeface.Win32FamilyNames.Values.FirstOrDefault() ?? "Font";
        var name = $"NOTUM{(char)('A' + _fonts.Count % 26)}+" + new string(family.Where(char.IsAsciiLetterOrDigit).ToArray())
                   + (typeface.Weight >= FontWeights.SemiBold ? "-Bold" : string.Empty) + (typeface.Style != FontStyles.Normal ? "Italic" : string.Empty);

        int file = Reserve(), descriptor = Reserve(), descendant = Reserve(), unicode = Reserve();
        SetStream(file, $"/Length1 {data.Length}", data);
        int ascent = (int)(typeface.Baseline * 1000), descent = -(int)((typeface.Height - typeface.Baseline) * 1000);
        Set(descriptor, $"<< /Type /FontDescriptor /FontName /{name} /Flags 4 /FontBBox [-500 {descent} 1500 {ascent}] /ItalicAngle {(typeface.Style != FontStyles.Normal ? -12 : 0)} /Ascent {ascent} /Descent {descent} /CapHeight {(int)(typeface.CapsHeight * 1000)} /StemV 80 /FontFile2 {file} 0 R >>");
        var widths = string.Join(' ', font.Glyphs.Keys.Select(g => Invariant($"{g} [{Width(typeface, g)}]")));
        Set(descendant, $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {descriptor} 0 R /DW 1000 /W [{widths}] /CIDToGIDMap /Identity >>");

        var map = new StringBuilder("/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CMapName /Notum def /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange\n");
        foreach (var chunk in font.Glyphs.Where(g => g.Value.Length > 0).Chunk(100))
        {
            map.Append(chunk.Length).Append(" beginbfchar\n");
            foreach (var (glyph, text) in chunk)
            {
                map.Append('<').Append(glyph.ToString("X4", CultureInfo.InvariantCulture)).Append("> <").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))).Append(">\n");
            }
            map.Append("endbfchar\n");
        }
        map.Append("endcmap CMapName currentdict /CMap defineresource pop end end");
        SetStream(unicode, string.Empty, Encoding.ASCII.GetBytes(map.ToString()));
        Set(font.ObjectId, $"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{descendant} 0 R] /ToUnicode {unicode} 0 R >>");
    }

    // --- File structure

    private int Reserve()
    {
        _objects.Add(null);
        return _objects.Count;
    }

    private void Set(int id, string content) => _objects[id - 1] = Encoding.Latin1.GetBytes(content);

    private void SetStream(int id, string entries, byte[] data, string filter = "/FlateDecode")
    {
        if (filter == "/FlateDecode")
        {
            using var packed = new MemoryStream();
            using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(data);
            data = packed.ToArray();
        }
        _objects[id - 1] = [.. Encoding.Latin1.GetBytes($"<< {entries} /Filter {filter} /Length {data.Length} >>\nstream\n"), .. data, .. "\nendstream"u8];
    }

    private byte[] Serialize(int catalog, int info)
    {
        using var file = new MemoryStream();
        void Text(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        Text("%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n");
        var offsets = new List<long>();
        for (int i = 0; i < _objects.Count; i++)
        {
            offsets.Add(file.Position);
            Text($"{i + 1} 0 obj\n");
            file.Write(_objects[i] ?? "null"u8.ToArray());
            Text("\nendobj\n");
        }
        long xref = file.Position;
        Text($"xref\n0 {_objects.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets) Text($"{offset:D10} 00000 n \n");
        Text($"trailer\n<< /Size {_objects.Count + 1} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return file.ToArray();
    }

    private static string HexText(string text) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";

    /// <summary>PDF ondalık ayracı noktadır ve üslü yazımı tanımaz.</summary>
    private static string Invariant(FormattableString text)
    {
        var arguments = text.GetArguments().Select(a => a is double d ? d.ToString("0.####", CultureInfo.InvariantCulture) : a).ToArray();
        return string.Format(CultureInfo.InvariantCulture, text.Format, arguments);
    }
}
