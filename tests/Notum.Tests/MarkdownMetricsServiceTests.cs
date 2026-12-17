using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

public class MarkdownMetricsServiceTests
{
    [Fact]
    public void Analyze_EmptyOrNull_ReturnsZeroWordsAndMinimumReadingTime()
    {
        var result = MarkdownMetricsService.Analyze("");
        Assert.Equal(0, result.WordCount);
        Assert.Equal(0, result.CharCount);
        Assert.Equal(1, result.ReadingMinutes);
        Assert.Equal(0, result.ChecklistTotal);
        Assert.Equal("note", result.NoteType);
        Assert.Equal(string.Empty, result.Excerpt);
    }

    [Fact]
    public void Analyze_TurkishTextAndChecklist_ComputesMetricsCorrectly()
    {
        var md = """
            # Öğrenme Planı
            Türkçe karakterler: şğüöçı İŞĞÜÖÇ.

            - [x] SQLite şeması hazırla
            - [X] FTS5 arama ekle
            - [ ] PDF dışa aktarımı test et
            """;

        var result = MarkdownMetricsService.Analyze(md);

        Assert.True(result.WordCount >= 12);
        Assert.Equal("checklist", result.NoteType);
        Assert.Equal(3, result.ChecklistTotal);
        Assert.Equal(2, result.ChecklistCompleted);
        Assert.Equal(3, result.ChecklistItems.Count);
        Assert.Contains("Öğrenme Planı", result.Excerpt);
    }

    [Fact]
    public void Analyze_FencedCodeBlock_DetectsCodeNoteType()
    {
        var md = """
            # SQLite Örneği
            ```sql
            SELECT * FROM Notes;
            ```
            """;

        var result = MarkdownMetricsService.Analyze(md);
        Assert.Equal("code", result.NoteType);
        Assert.Equal(0, result.ChecklistTotal);
    }

    [Fact]
    public void Analyze_ChecklistInsideFencedCodeBlock_IsIgnored()
    {
        var md = """
            # Kod Notu
            ```markdown
            - [ ] Bu kod bloğu içinde örnek
            - [x] Sayılmamalı
            ```
            """;

        var result = MarkdownMetricsService.Analyze(md);
        Assert.Equal("code", result.NoteType);
        Assert.Equal(0, result.ChecklistTotal);
    }

    [Fact]
    public void ToggleChecklistLine_FlipsCheckboxAndPreservesContent()
    {
        var md = "# Liste\n- [ ] İlk görev\n- [x] İkinci görev";

        var checkedFirst = MarkdownMetricsService.ToggleChecklistLine(md, 1, true);
        Assert.Contains("- [x] İlk görev", checkedFirst);
        Assert.Contains("- [x] İkinci görev", checkedFirst);

        var uncheckedSecond = MarkdownMetricsService.ToggleChecklistLine(checkedFirst, 2, false);
        Assert.Contains("- [ ] İkinci görev", uncheckedSecond);
    }
}
