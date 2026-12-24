using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

public class NoteMarkdownTests
{
    private static string RoundTrip(string text) => NoteMarkdown.Write(NoteMarkdown.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("düz metin")]
    [InlineData("bir\niki\n\n\nüç\n")]
    [InlineData("# Başlık\n## Alt\n###### Altı")]
    [InlineData("- bir\n    - iç\n        - daha iç\n- iki")]
    [InlineData("1. a\n2. b\n    1. iç\n3. c")]
    [InlineData("3. kat\n5. kat\n2024. yılında")]
    [InlineData("- [ ] yapılacak\n- [x] bitti\n- [ ] ")]
    [InlineData("> alıntı\n>> iç alıntı")]
    [InlineData("```csharp\nvar x = 1; // **değil**\n\n- bu da değil\n```\nson")]
    [InlineData("````\n```\n````")]
    [InlineData("---")]
    [InlineData("**kalın** *italik* ***ikisi*** ~~çizili~~ `kod` <u>altı</u>")]
    [InlineData("<span style=\"color:#dc2626;background:#fde047;font-size:18px\">renkli</span> düz")]
    [InlineData("<span style=\"text-align:center\">orta **kalın**</span>\n# <span style=\"text-align:right;padding-left:48px\">başlık</span>")]
    [InlineData("[Notum](https://ornek.com/a_b_c?x=(1)) ve [[Başka Not]] ve https://ornek.com/a_b_c")]
    [InlineData("![ekran görüntüsü](attachment:ekran 1.png)")]
    [InlineData("üst<br>alt")]
    // Text of older notes that only looks like markup has to survive untouched.
    [InlineData(@"C:\Temp\*.txt ve C:\_eski\_yeni ve \\sunucu\[ortak]")]
    [InlineData("5 * 3 * 2 = 30, snake_case_ad, a ~ b, x < y > z, R&D, 2*3")]
    [InlineData("| Ad | Tutar |\n|----|------:|\n| Ali | 10 |")]
    [InlineData("1) parantezli\n#etiket\n-tire\n   girintili metin\n\tsekmeli")]
    [InlineData("<div>bilinmeyen</div> </u> <b>yarım &copy; &#8364;")]
    [InlineData("`` a`b `` ve `açık kalan")]
    public void Text_IsKeptExactly(string text) => Assert.Equal(text, RoundTrip(text));

    [Theory]
    [InlineData("* bir\n+ iki", "- bir\n- iki")]
    [InlineData("- a\n  - b\n    - c", "- a\n    - b\n        - c")]
    [InlineData("1. a\n1. b\n1. c", "1. a\n2. b\n3. c")]
    [InlineData("__kalın__ _italik_", "**kalın** *italik*")]
    [InlineData("```tek satır```", "`tek satır`")]
    [InlineData("a\r\nb\rc", "a\nb\nc")]
    [InlineData("```\naçık kalan kod", "```\naçık kalan kod\n```")]
    public void EquivalentMarkdown_IsWrittenOneWay(string text, string expected)
    {
        Assert.Equal(expected, RoundTrip(text));
        Assert.Equal(expected, RoundTrip(expected));
    }

    [Theory]
    [InlineData("**kalın değil**")]
    [InlineData("- liste değil")]
    [InlineData("# başlık değil")]
    [InlineData("1. numara değil")]
    [InlineData("> alıntı değil")]
    [InlineData("---")]
    [InlineData("```")]
    [InlineData("- [ ] görev değil")]
    [InlineData("<u>etiket değil</u> &#42; [bağ](http://x.y)")]
    [InlineData("`kod değil`")]
    public void TypedMarks_StayLiteralText(string typed)
    {
        var line = Assert.Single(NoteMarkdown.Parse(NoteMarkdown.Write([NoteLine.FromText(typed)])));
        Assert.Equal(LineKind.Text, line.Kind);
        Assert.Equal(new TextSpan(typed, TextStyle.Plain), Assert.Single(line.Spans));
        Assert.Equal(typed, NoteMarkdown.StripTags(NoteMarkdown.Write([NoteLine.FromText(typed)])).Replace("\\", ""));
    }

    [Fact]
    public void AnyCombinationOfFormats_ReadsBackTheSame()
    {
        var random = new Random(20261224);
        string[] words = ["a", " ", "ğüş", "*", "**", "_", "x y", "`", "[", "]", "(", ")", "<", ">", "&", "&#42;", "~~", "\\", "#", "- ", "1. ", "|", ".", "[[Not]]", "https://a.b/c_d", "\t", "!"];
        string?[] colors = [null, null, "#dc2626", "#16a34a"];
        var kinds = new[] { LineKind.Text, LineKind.Heading, LineKind.Bullet, LineKind.Number, LineKind.Task, LineKind.Quote };

        for (int round = 0; round < 6000; round++)
        {
            var line = new NoteLine
            {
                Kind = kinds[random.Next(kinds.Length)],
                Spans = Enumerable.Range(0, random.Next(1, 6)).Select(_ =>
                {
                    if (random.Next(12) == 0) return new TextSpan("", TextStyle.Plain, SpanKind.Break);
                    if (random.Next(14) == 0) return new TextSpan("resim", TextStyle.Plain, SpanKind.Image, "attachment:a (1).png");
                    var text = string.Concat(Enumerable.Range(0, random.Next(1, 4)).Select(_ => words[random.Next(words.Length)]));
                    return new TextSpan(text, new TextStyle
                    {
                        Bold = random.Next(3) == 0, Italic = random.Next(3) == 0, Strike = random.Next(5) == 0,
                        Underline = random.Next(5) == 0, Code = random.Next(8) == 0,
                        Color = colors[random.Next(4)], Highlight = colors[random.Next(4)],
                        Size = random.Next(4) == 0 ? 18 : 0,
                        Link = random.Next(6) == 0 ? "https://ornek.com/a_(b)" : null
                    });
                }).ToList()
            };
            if (!line.IsList)
            {
                line.Align = (LineAlign)random.Next(4);
                line.Indent = random.Next(3);
            }

            var text = NoteMarkdown.Write([line]);
            var back = Assert.Single(NoteMarkdown.Parse(text));
            var expected = NoteMarkdown.Normalize(line.Spans);
            Assert.True(back.Kind == line.Kind && back.Align == line.Align && back.Indent == line.Indent, $"{round}: {text}");
            Assert.True(expected.SequenceEqual(back.Spans), $"{round}: {text}\nbeklenen: {string.Join(" | ", expected)}\nokunan: {string.Join(" | ", back.Spans)}");
            Assert.Equal(text, RoundTrip(text));
        }
    }

    [Fact]
    public void Metrics_And_Excerpt_IgnoreFormatTags()
    {
        const string content = "<span style=\"color:#dc2626\">Mer<u>ha</u>ba</span> dünya&#42;\n- [ ] <u>iş</u>";
        var metrics = MarkdownMetricsService.Analyze(content);

        Assert.Equal(3, metrics.WordCount);
        Assert.Equal("Merhaba dünya iş", metrics.Excerpt);
        Assert.Equal("iş", Assert.Single(metrics.ChecklistItems).Text);
        Assert.Equal(1, metrics.ChecklistItems[0].LineIndex);
    }
}
