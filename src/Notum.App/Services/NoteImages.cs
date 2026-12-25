using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Notum.App.Services;

/// <summary>
/// Nota eklenmek üzere denetlenmiş bir görsel. <see cref="Data"/> doluysa dosya sınırı aştığı için küçültülmüştür;
/// <see cref="Problem"/> doluysa görsel notta gösterilemez, yalnızca dosya olarak eklenebilir.
/// </summary>
public sealed record PreparedImage(string FileName, byte[]? Data = null, string? Problem = null);

/// <summary>Notun içinde gösterilen görselleri güvenle açar ve gerekirse küçültür.</summary>
public static class NoteImages
{
    /// <summary>Notta bundan büyük gösterilmediği için daha büyüğü belleğe açılmaz.</summary>
    private const int DisplaySide = 1600;

    /// <summary>Küçük bir dosya bile açılınca belleği doldurabilir; bunun üstü hiç açılmaz.</summary>
    internal const long MaxPixels = 250_000_000;

    /// <summary>Sınırı aşan görsel ancak bu boyuta kadarsa küçültülür.</summary>
    internal const long MaxSourceBytes = 100L * 1024 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".ico"
    };

    public static bool IsImageFile(string? fileName) => Extensions.Contains(Path.GetExtension(fileName ?? string.Empty));

    /// <summary>Notta gösterilecek görseli dosyayı kilitlemeden açar; açılamıyorsa <c>null</c>.</summary>
    public static ImageSource? Load(string? path)
    {
        return string.IsNullOrEmpty(path) || !File.Exists(path) ? null : Load(OpenFile(path));
    }

    /// <summary>Görseli akıştan açar ve akışı kapatır.</summary>
    public static ImageSource? Load(Stream? stream)
    {
        if (stream is null) return null;
        using (stream)
        {
            try
            {
                return Decode(stream, DisplaySide);
            }
            catch (Exception ex) when (IsImageError(ex))
            {
                AppLogger.LogError("NoteImages.Load", ex);
                return null;
            }
        }
    }

    /// <summary>Dosyayı kilitlemeden açar; okunamıyorsa <c>null</c>.</summary>
    public static Stream? OpenFile(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.LogError("NoteImages.OpenFile", ex);
            return null;
        }
    }

    /// <summary>Dosyanın gösterilip gösterilemeyeceğini denetler; <paramref name="maxBytes"/> değerini aşıyorsa küçük bir kopyasını hazırlar.</summary>
    public static PreparedImage Prepare(string path, long maxBytes)
    {
        var name = Path.GetFileName(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxSourceBytes) return new PreparedImage(name, Problem: L.T("görsel küçültülemeyecek kadar büyük"));
            return Prepare(stream, name, maxBytes);
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException) && IsImageError(ex))
        {
            AppLogger.LogError("NoteImages.Prepare", ex);
            return new PreparedImage(name, Problem: DescribeProblem(ex, name));
        }
    }

    internal static PreparedImage Prepare(Stream stream, string name, long maxBytes)
    {
        if (stream.Length <= maxBytes)
        {
            Decode(stream, 64); // Opening it once is the only reliable check; extensions and headers can lie.
            return new PreparedImage(name);
        }
        foreach (int side in new[] { 2560, 1920, 1280, 800 })
        {
            stream.Position = 0;
            var data = EncodeJpeg(Decode(stream, side));
            if (data.LongLength <= maxBytes) return new PreparedImage(Path.ChangeExtension(name, ".jpg"), data);
        }
        return new PreparedImage(name, Problem: L.T("görsel sınıra sığacak kadar küçültülemedi"));
    }

    public static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Uzun kenarı en fazla <paramref name="maxSide"/> olacak biçimde, telefon fotoğraflarının yönünü düzelterek açar.</summary>
    private static BitmapSource Decode(Stream stream, int maxSide)
    {
        stream.Position = 0;
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if ((long)width * height > MaxPixels) throw new InvalidDataException(L.F($"Görselin çözünürlüğü çok yüksek ({width}x{height})."));
        var orientation = ReadOrientation(frame);

        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (width >= height && width > maxSide) image.DecodePixelWidth = maxSide;
        else if (height > maxSide) image.DecodePixelHeight = maxSide;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        if (orientation.IsIdentity) return image;

        var turned = new CachedBitmap(new TransformedBitmap(image, new MatrixTransform(orientation)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        turned.Freeze();
        return turned;
    }

    private static Matrix ReadOrientation(BitmapFrame frame)
    {
        object? value = null;
        try
        {
            value = (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation");
        }
        catch (Exception ex) when (IsImageError(ex))
        {
            // Many formats carry no metadata at all; the picture is then shown as it is.
        }
        return value is ushort orientation ? orientation switch
        {
            2 => new Matrix(-1, 0, 0, 1, 0, 0),
            3 => new Matrix(-1, 0, 0, -1, 0, 0),
            4 => new Matrix(1, 0, 0, -1, 0, 0),
            5 => new Matrix(0, 1, 1, 0, 0, 0),
            6 => new Matrix(0, 1, -1, 0, 0, 0),
            7 => new Matrix(0, -1, -1, 0, 0, 0),
            8 => new Matrix(0, -1, 1, 0, 0, 0),
            _ => Matrix.Identity
        } : Matrix.Identity;
    }

    /// <summary>JPEG saydamlık taşımaz; saydam yerler beyaz olur. Konum gibi fotoğraf bilgileri kopyaya geçmez.</summary>
    private static byte[] EncodeJpeg(BitmapSource image)
    {
        var pixels = FlattenOnWhite(image, out int stride);
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Siyah beyaz yazdırmak için gri tonlu kopya.</summary>
    public static BitmapSource ToGray(BitmapSource image)
    {
        var pixels = FlattenOnWhite(image, out _);
        var gray = new byte[pixels.Length / 4];
        for (int i = 0; i < gray.Length; i++) gray[i] = Luminance(pixels[4 * i + 2], pixels[4 * i + 1], pixels[4 * i]);
        var result = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY, PixelFormats.Gray8, null, gray, image.PixelWidth);
        result.Freeze();
        return result;
    }

    internal static byte Luminance(byte r, byte g, byte b) => (byte)Math.Round(0.299 * r + 0.587 * g + 0.114 * b);

    private static byte[] FlattenOnWhite(BitmapSource image, out int stride)
    {
        var source = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int white = 255 - pixels[i + 3];
            if (white == 0) continue;
            for (int c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Min(255, pixels[i + c] + white);
        }
        return pixels;
    }

    private static string DescribeProblem(Exception ex, string name) => ex switch
    {
        InvalidDataException => L.T("görselin çözünürlüğü çok yüksek"),
        NotSupportedException when Path.GetExtension(name).ToLowerInvariant() is ".heic" or ".heif" or ".webp" or ".avif" =>
            L.T("bu görsel türünü gösterecek Windows bileşeni bu bilgisayarda kurulu değil"),
        _ => L.T("görsel bozuk ya da içeriği dosya türüyle uyuşmuyor")
    };

    internal static bool IsImageError(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException
        or ArgumentException or ArithmeticException or FormatException or InvalidDataException or COMException or OutOfMemoryException;
}
