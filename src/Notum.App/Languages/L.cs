using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Markup;

namespace Notum.App;

/// <param name="Name">Dilin kendi dilindeki adı; ayarlarda çevrilmeden gösterilir.</param>
public sealed record AppLanguage(string Code, string Name, string CultureName);

/// <summary>Bir dilin çevirileri: Türkçe metin → karşılığı. Karşılığı olmayan metin Türkçe kalır.</summary>
public sealed class Translations
{
    /// <summary>Tekil ve çoğul biçimi ayırır: "{0} note || {0} notes". İlk tam sayı 1 ise soldaki kullanılır.</summary>
    private const string PluralSeparator = " || ";

    private readonly Dictionary<string, string> _texts;

    private Translations(AppLanguage language, Dictionary<string, string> texts)
    {
        Language = language;
        Culture = CultureInfo.GetCultureInfo(language.CultureName);
        _texts = texts;
    }

    public AppLanguage Language { get; }
    public CultureInfo Culture { get; }
    public IReadOnlyDictionary<string, string> Texts => _texts;

    public static Translations Load(string? code)
    {
        var language = L.Languages.FirstOrDefault(l => l.Code == code) ?? L.Languages[0];
        using var stream = typeof(Translations).Assembly.GetManifestResourceStream($"Notum.Languages.{language.Code}.json");
        var texts = stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        return new Translations(language, texts);
    }

    public string Get(string text) => _texts.TryGetValue(text.Replace("\r\n", "\n"), out var translated) ? translated : text;

    public string Format(FormattableString text)
    {
        var format = Get(text.Format);
        var arguments = text.GetArguments();
        int split = format.IndexOf(PluralSeparator, StringComparison.Ordinal);
        if (split >= 0)
        {
            var count = arguments.FirstOrDefault(a => a is int or long);
            format = count is not null && Convert.ToInt64(count, CultureInfo.InvariantCulture) == 1
                ? format[..split]
                : format[(split + PluralSeparator.Length)..];
        }
        return string.Format(Culture, format, arguments);
    }
}

/// <summary>
/// Arayüz dili. Metinler kodda Türkçe yazılır: <c>L.T("Kaydet")</c>, <c>L.F($"{n} not")</c>, XAML'de <c>{l:T 'Kaydet'}</c>.
/// Diğer diller <c>Languages/&lt;kod&gt;.json</c> dosyasındadır. Dil açılışta bir kez seçilir; değişince Notum yeniden başlar.
/// </summary>
public static class L
{
    public static IReadOnlyList<AppLanguage> Languages { get; } =
    [
        new("tr", "Türkçe", "tr-TR"),
        new("en", "English", "en-US")
    ];

    private static Translations _current = Translations.Load("tr");

    public static AppLanguage Current => _current.Language;

    /// <summary>Gösterilen tarih ve sayılar için. Karşılaştırma ve sıralama her dilde Türkçe kurallarıyla yapılır.</summary>
    public static CultureInfo Culture => _current.Culture;

    public static void Use(string? code) => _current = Translations.Load(code);

    public static string T(string text) => _current.Get(text);

    public static string F(FormattableString text) => _current.Format(text);

    /// <summary>Seçili olmayan bir dildeki karşılığı.</summary>
    public static string In(string code, string text) => AllLanguages.Value.First(t => t.Language.Code == code).Get(text);

    /// <summary>Kayıtlı bir metin, verilen Türkçe metnin herhangi bir dildeki karşılığı mı? (Dil sonradan değişmiş olabilir.)</summary>
    public static bool IsAnyLanguage(string candidate, string text) =>
        AllLanguages.Value.Any(t => string.Equals(candidate, t.Get(text), StringComparison.OrdinalIgnoreCase));

    private static readonly Lazy<Translations[]> AllLanguages = new(() => [.. Languages.Select(l => Translations.Load(l.Code))]);
}

/// <summary>XAML'de çevrilen metin: <c>Text="{l:T 'Kaydet'}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")]
    public string Text { get; set; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        L.T(Text.StartsWith("{}", StringComparison.Ordinal) ? Text[2..] : Text); // "{}" XAML'de "{0} not" gibi metinlerin başına yazılır.
}
