using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

/// <summary>
/// Arayüz dili. İlk iki test kaynak dosyaları tarar: çevirisi unutulan ya da L.T dışında bırakılan bir metin testi düşürür.
/// L.Use burada çağrılmaz; seçili dil bütün testler için ortaktır.
/// </summary>
public class LanguageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "NotumLanguageTests_" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_dir, "notum.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void EveryText_IsTranslated_WithTheSamePlaceholders()
    {
        var used = SourceTexts().Where(t => t.IsTranslated).Select(t => t.Text).Concat(XamlTexts().Keys).Concat(BuiltInTexts()).ToHashSet();
        Assert.True(used.Count > 700, $"Yalnızca {used.Count} metin bulundu; tarayıcı kaynakları okuyamıyor.");

        foreach (var language in L.Languages.Skip(1))
        {
            var texts = Translations.Load(language.Code).Texts;
            Assert.Equal([], used.Where(t => !texts.TryGetValue(t, out var v) || string.IsNullOrWhiteSpace(v)));
            Assert.Equal([], texts.Keys.Where(t => !used.Contains(t))); // Artık kullanılmayan çeviri
            Assert.Equal([], texts.Where(t => t.Value.Split(" || ").Any(form => Placeholders(form) != Placeholders(t.Key))).Select(t => t.Key));
            // Tekil/çoğul seçimini yalnızca L.F yapar; XAML metninde " || " ekranda görünür.
            Assert.Equal([], XamlTexts().Keys.Where(t => texts[t].Contains(" || ")));
            // Şekil bozulmasın: baştaki/sondaki boşluk ve satır sayısı anlam taşır (" (Kopya)", "Parola Gücü: ").
            Assert.Equal([], texts.Where(t => t.Value.StartsWith(' ') != t.Key.StartsWith(' ') || t.Value.EndsWith(' ') != t.Key.EndsWith(' ')).Select(t => t.Key));
        }

        static string Placeholders(string text) =>
            string.Join(",", Regex.Matches(text, @"(?<!\{)\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order());
    }

    [Fact]
    public void NoText_IsLeftOutsideTheTranslations()
    {
        // Ekranda görünmeyen metinler: aranan/karşılaştırılan sözcükler, desenler, SQL içinde saklanan sabit değer.
        string[] allowed = ["klasör", "etiket", "en", "en-US", "Türkçe", "🔒 Şifreli not — kilidi açın"];
        var turkishWord = new Regex(@"[çğıöşüÇĞİÖŞÜ]|\b(bir|bu|ve|en|not|notu|dosya|dosyalar|etiket|olarak|mevcut|hizala|kaydet|kilitle|sil)\b");
        var code = SourceTexts().Where(t => !t.IsTranslated && !t.IsPattern && turkishWord.IsMatch(t.Text)
                                            && !Regex.IsMatch(t.Text, @"\b(SELECT|INSERT|UPDATE|DELETE|WHERE|IS NOT|NOT NULL)\b")
                                            && t.File != "DatabaseInitializer.cs" // Yerleşik adlar; BuiltInTexts denetler.
                                            && !allowed.Contains(t.Text));
        Assert.Equal(string.Empty, string.Join("\n", code.Select(t => $"{t.File}: {t.Text}")));

        string[] sameInEveryLanguage = ["Notum", "ESC", "Markdown", ".NET 9 • Windows Desktop", "Dil / Language", "False"];
        var visible = new Regex(@"(?<=\s)(Text|Content|Header|ToolTip|Title|AutomationProperties\.(Name|HelpText)|FallbackValue|TargetNullValue)=""([^""{][^""]*)""");
        foreach (var file in Sources("*.xaml"))
        {
            var xaml = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", string.Empty, RegexOptions.Singleline);
            Assert.Equal([], visible.Matches(xaml).Select(m => WebUtility.HtmlDecode(m.Groups[3].Value))
                .Where(t => Regex.IsMatch(t, @"\p{L}{2}") && !sameInEveryLanguage.Contains(t)).Select(t => $"{Path.GetFileName(file)}: {t}"));
            Assert.DoesNotMatch("[çğıöşüÇĞİÖŞÜ]", Regex.Replace(xaml, @"\{l:T '(?:[^'\\]|\\.)*'\}", string.Empty));
        }
    }

    [Fact]
    public void Texts_FollowTheLanguage_AndFallBackToTurkish()
    {
        var en = Translations.Load("en");
        Assert.Equal("Save", en.Get("Kaydet"));
        Assert.Equal("Çevirisi olmayan", en.Get("Çevirisi olmayan"));
        Assert.Equal("1 note", en.Format($"{1} not"));
        Assert.Equal("0 notes", en.Format($"{0} not"));
        Assert.Contains("1.5 KB → 0.5 KB", en.Format($"Veritabanı optimize edildi ({1.5:0.#} KB → {0.5:0.#} KB)."));
        Assert.Contains("1,5 KB", Translations.Load("tr").Format($"Veritabanı optimize edildi ({1.5:0.#} KB → {0.5:0.#} KB)."));
        Assert.Equal("tr", Translations.Load("bilinmeyen").Language.Code);
        Assert.Equal("{0} not", new TExtension("{}{0} not").ProvideValue(null!));
        // Dil değişmeden önce oluşturulan not da yeni not sayılır.
        Assert.True(NoteEditorViewModel.IsDefaultPlaceholderTitle("New Note Title"));
        Assert.True(NoteEditorViewModel.IsDefaultPlaceholderTitle("Yeni Not Başlığı"));
    }

    [Theory]
    [InlineData("tr-TR", "tr")]
    [InlineData("en-US", "en")]
    [InlineData("de-DE", "en")]
    public void NewInstallation_UsesTheWindowsLanguage(string windows, string expected)
    {
        Assert.Equal(expected, LanguageSetting.Read(DatabasePath, new CultureInfo(windows)));
    }

    [Fact]
    public void ExistingUser_StaysInTurkish_UntilAnotherLanguageIsChosen()
    {
        var factory = new SqliteConnectionFactory(DatabasePath);
        new DatabaseInitializer(factory).Initialize();
        var english = new CultureInfo("en-US");
        Assert.Equal("tr", LanguageSetting.Read(DatabasePath, english));

        LanguageSetting.SaveIfMissing(DatabasePath, "en");
        Assert.Equal("en", LanguageSetting.Read(DatabasePath, new CultureInfo("tr-TR")));
        LanguageSetting.SaveIfMissing(DatabasePath, "tr"); // Seçimi değiştirmez.
        Assert.Equal("en", LanguageSetting.Read(DatabasePath, new CultureInfo("tr-TR")));
    }

    [Fact]
    public async Task ChoosingALanguage_OffersARestart_AndSavesTheChoice()
    {
        var factory = new SqliteConnectionFactory(DatabasePath);
        new DatabaseInitializer(factory).Initialize();
        var settings = new SettingsRepository(factory);
        int restarts = 0;
        var vm = new SettingsViewModel(settings, new ThemeRepository(factory), new NotebookRepository(factory), new TagRepository(factory),
            DatabasePath, () => Task.CompletedTask) { RestartRequested = () => restarts++ };
        await vm.InitializeAsync();
        Assert.Equal("tr", vm.SelectedLanguage.Code);
        Assert.False(vm.IsRestartNeeded);

        vm.SelectedLanguage = L.Languages.First(l => l.Code == "en");
        Assert.True(vm.IsRestartNeeded);
        Assert.Equal("Restart now", vm.RestartNowText); // Yeni dili bilen de anlar.
        await vm.RestartForLanguageCommand.ExecuteAsync(null);
        Assert.Equal(1, restarts);
        Assert.Equal("en", LanguageSetting.Read(DatabasePath, new CultureInfo("tr-TR")));
    }

    /// <summary>Veritabanına Türkçe yazılan ve gösterilirken çevrilen adlar.</summary>
    private IEnumerable<string> BuiltInTexts()
    {
        var factory = new SqliteConnectionFactory(DatabasePath);
        new DatabaseInitializer(factory).Initialize();
        using var conn = factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Name FROM AppThemes WHERE IsBuiltIn = 1
            UNION SELECT Name FROM NoteTemplates WHERE IsBuiltIn = 1
            UNION SELECT Category FROM NoteTemplates WHERE IsBuiltIn = 1
            UNION SELECT Content FROM NoteTemplates WHERE IsBuiltIn = 1;
            """;
        var texts = new List<string> { "🔒 Şifreli not — kilidi açın" };
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) texts.Add(reader.GetString(0).Replace("\r\n", "\n"));
        return texts;
    }

    private static IEnumerable<string> Sources(string pattern, [CallerFilePath] string here = "")
    {
        var app = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Notum.App"));
        // Services/Sync: henüz hiçbir ekrana bağlı değil.
        return Directory.EnumerateFiles(app, pattern, SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(Path.GetRelativePath(app, f), @"^(obj|bin|Services[\\/]Sync)[\\/]"));
    }

    private static Dictionary<string, string> XamlTexts()
    {
        var texts = new Dictionary<string, string>();
        foreach (var file in Sources("*.xaml"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\{l:T '((?:[^'\\]|\\.)*)'\}"))
            {
                var text = Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\\(.)", "$1");
                texts[text.StartsWith("{}") ? text[2..] : text] = Path.GetFileName(file);
            }
        return texts;
    }

    private sealed record SourceText(string File, string Text, bool IsTranslated, bool IsPattern);

    private static List<SourceText> SourceTexts()
    {
        var texts = new List<SourceText>();
        foreach (var file in Sources("*.cs")) ReadCode(File.ReadAllText(file), Path.GetFileName(file), texts);
        return texts;
    }

    /// <summary>C# dizgilerini, iç içe olanlarla birlikte bulur. $"{n} not" → "{0} not" (FormattableString.Format ile aynı).</summary>
    private static void ReadCode(string code, string file, List<SourceText> texts)
    {
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '/' && i + 1 < code.Length && (code[i + 1] is '/' or '*'))
            {
                int end = code[i + 1] == '/' ? code.IndexOf('\n', i) : code.IndexOf("*/", i + 2, StringComparison.Ordinal) + 1;
                if (end <= 0) return;
                i = end;
            }
            else if (code[i] == '\'')
            {
                i = code[i + 1] == '\\' ? code.IndexOf('\'', i + 3) : i + 2;
            }
            else if (code[i] == '"')
            {
                int start = i;
                while (start > 0 && (code[start - 1] is '$' or '@')) start--;
                bool interpolated = code[start..i].Contains('$'), verbatim = code[start..i].Contains('@');
                var before = code[Math.Max(0, start - 60)..start];
                bool translated = Regex.IsMatch(before, @"\bL\.([TF]|In)\((\w+(\.\w+)*, )?$") || Regex.IsMatch(before, @"L\.IsAnyLanguage\([^""]*, $");
                bool log = Regex.IsMatch(before, @"\b(LogError|LogCrash)\($");
                var text = new StringBuilder();
                if (code.AsSpan(i).StartsWith("\"\"\""))
                {
                    int end = code.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
                    texts.Add(new SourceText(file, code[(i + 3)..end], false, true));
                    i = end + 2;
                    continue;
                }

                int holes = 0;
                for (i++; code[i] != '"' || verbatim && code[i + 1] == '"'; i++)
                {
                    if (code[i] == '"') { text.Append('"'); i++; }
                    else if (code[i] == '\\' && !verbatim) text.Append(Unescape(code, ref i));
                    else if (interpolated && (code[i] is '{' or '}') && code[i + 1] == code[i]) { text.Append(code[i]).Append(code[i]); i++; }
                    else if (interpolated && code[i] == '{')
                    {
                        int end = HoleEnd(code, i, out int format);
                        ReadCode(code[(i + 1)..end], file, texts);
                        text.Append('{').Append(holes++).Append(format > 0 ? code[format..end] : string.Empty).Append('}');
                        i = end;
                    }
                    else text.Append(code[i]);
                }
                texts.Add(new SourceText(file, text.ToString(), translated, verbatim || log));
            }
        }
    }

    private static char Unescape(string code, ref int i)
    {
        char c = code[++i];
        if (c != 'u') return c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => c };
        i += 4;
        return (char)int.Parse(code.AsSpan(i - 3, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static int HoleEnd(string code, int start, out int format)
    {
        format = 0;
        int braces = 0, parentheses = 0;
        for (int i = start; ; i++)
        {
            switch (code[i])
            {
                case '"': for (i++; code[i] != '"'; i++) if (code[i] == '\\') i++; break;
                case '(' or '[': parentheses++; break;
                case ')' or ']': parentheses--; break;
                case '{': braces++; break;
                case '}' when --braces == 0: return i;
                case ':' when parentheses == 0 && braces == 1 && format == 0: format = i; break;
            }
        }
    }
}
