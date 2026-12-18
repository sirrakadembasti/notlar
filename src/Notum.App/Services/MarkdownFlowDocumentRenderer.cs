using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MdTables = Markdig.Extensions.Tables;
using MdTasks = Markdig.Extensions.TaskLists;

namespace Notum.App.Services;

public static partial class MarkdownFlowDocumentRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    [GeneratedRegex(@"\[\[([^\[\]\r\n]+?)\]\]", RegexOptions.Compiled)]
    private static partial Regex WikiLinkRegex();

    [GeneratedRegex(@"(#[^\s,;]+|\b(?:" +
                    @"public|private|protected|internal|class|interface|struct|enum|record|void|async|await|return|if|else|for|foreach|while|switch|case|var|const|readonly|new|using|namespace|import|from|def|function|SELECT|FROM|WHERE|INSERT|UPDATE|DELETE|PRAGMA|true|false|null" +
                    @")\b|""[^""\r\n]*""|'[^'\r\n]*'|//[^\r\n]*|--[^\r\n]*)", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex CodeTokenRegex();

    public static FlowDocument Render(
        string? markdown,
        double baseFontSize = 14,
        Func<string, string?>? resolveAttachmentPath = null,
        Action<string>? onWikiLinkClick = null)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(6, 4, 12, 16),
            FontSize = baseFontSize > 0 ? baseFontSize : 14,
            TextAlignment = TextAlignment.Left
        };
        doc.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");
        doc.SetResourceReference(TextElement.FontFamilyProperty, "PrimaryFont");

        if (string.IsNullOrWhiteSpace(markdown))
        {
            var empty = new Paragraph(new Run("Önizlenecek içerik yok."))
            {
                FontStyle = FontStyles.Italic
            };
            empty.SetResourceReference(TextElement.ForegroundProperty, "TextMutedBrush");
            doc.Blocks.Add(empty);
            return doc;
        }

        var parsed = Markdown.Parse(markdown, Pipeline);
        foreach (var block in parsed)
        {
            var wpfBlock = ConvertBlock(block, baseFontSize, resolveAttachmentPath, onWikiLinkClick);
            if (wpfBlock is not null)
            {
                doc.Blocks.Add(wpfBlock);
            }
        }

        return doc;
    }

    private static System.Windows.Documents.Block? ConvertBlock(
        Markdig.Syntax.Block block,
        double baseFontSize,
        Func<string, string?>? resolveAttachmentPath,
        Action<string>? onWikiLinkClick)
    {
        switch (block)
        {
            case HeadingBlock heading:
                {
                    var p = new Paragraph
                    {
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, heading.Level <= 2 ? 12 : 8, 0, 5),
                        FontSize = heading.Level switch
                        {
                            1 => baseFontSize + 9,
                            2 => baseFontSize + 5,
                            3 => baseFontSize + 2.5,
                            _ => baseFontSize + 1
                        }
                    };
                    p.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");
                    AddContainerInlines(p.Inlines, heading.Inline, resolveAttachmentPath, onWikiLinkClick);
                    return p;
                }

            case ParagraphBlock para:
                {
                    var p = new Paragraph
                    {
                        Margin = new Thickness(0, 0, 0, 8),
                        LineHeight = Math.Round(baseFontSize * 1.55)
                    };
                    AddContainerInlines(p.Inlines, para.Inline, resolveAttachmentPath, onWikiLinkClick);
                    return p;
                }

            case QuoteBlock quote:
                {
                    var inner = new Section();
                    foreach (var child in quote)
                    {
                        var cb = ConvertBlock(child, baseFontSize, resolveAttachmentPath, onWikiLinkClick);
                        if (cb is not null) inner.Blocks.Add(cb);
                    }

                    inner.Padding = new Thickness(12, 6, 8, 6);
                    inner.Margin = new Thickness(0, 4, 0, 10);
                    inner.BorderThickness = new Thickness(3, 0, 0, 0);
                    inner.SetResourceReference(Section.BorderBrushProperty, "AccentBlueLightBrush");
                    inner.SetResourceReference(TextElement.ForegroundProperty, "TextSecondaryBrush");
                    inner.SetResourceReference(Section.BackgroundProperty, "GlassFillBrush");
                    return inner;
                }

            case CodeBlock codeBlock:
                {
                    var lines = codeBlock.Lines.Lines?
                        .Take(codeBlock.Lines.Count)
                        .Select(l => l.Slice.ToString()) ?? [];
                    var codeText = string.Join("\n", lines);

                    var p = new Paragraph
                    {
                        Margin = new Thickness(0, 4, 0, 10),
                        Padding = new Thickness(12, 9, 12, 9),
                        FontSize = Math.Max(11.5, baseFontSize - 1)
                    };
                    p.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                    p.SetResourceReference(Paragraph.BackgroundProperty, "BgInputBrush");
                    p.SetResourceReference(Paragraph.BorderBrushProperty, "BorderCardBrush");
                    p.BorderThickness = new Thickness(1);
                    AddSyntaxHighlightedRuns(p.Inlines, codeText);
                    return p;
                }

            case ListBlock listBlock:
                {
                    var wpfList = new List
                    {
                        Margin = new Thickness(0, 2, 0, 8),
                        Padding = new Thickness(18, 0, 0, 0),
                        MarkerStyle = listBlock.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc
                    };
                    foreach (var child in listBlock)
                    {
                        if (child is ListItemBlock itemBlock)
                        {
                            var li = new ListItem { Margin = new Thickness(0, 1, 0, 3) };
                            bool isTaskItem = ContainsTaskInline(itemBlock);
                            if (isTaskItem)
                            {
                                wpfList.MarkerStyle = TextMarkerStyle.None;
                                wpfList.Padding = new Thickness(4, 0, 0, 0);
                            }

                            foreach (var sub in itemBlock)
                            {
                                var cb = ConvertBlock(sub, baseFontSize, resolveAttachmentPath, onWikiLinkClick);
                                if (cb is not null) li.Blocks.Add(cb);
                            }
                            wpfList.ListItems.Add(li);
                        }
                    }
                    return wpfList;
                }

            case MdTables.Table mdTable:
                {
                    var table = new Table
                    {
                        CellSpacing = 0,
                        Margin = new Thickness(0, 4, 0, 10),
                        BorderThickness = new Thickness(1)
                    };
                    table.SetResourceReference(Table.BorderBrushProperty, "BorderCardBrush");

                    int colCount = mdTable.ColumnDefinitions.Count > 0 ? mdTable.ColumnDefinitions.Count : 1;
                    for (int i = 0; i < colCount; i++)
                    {
                        table.Columns.Add(new TableColumn());
                    }

                    var rowGroup = new TableRowGroup();
                    foreach (var rowObj in mdTable)
                    {
                        if (rowObj is not MdTables.TableRow mdRow) continue;
                        var wpfRow = new TableRow();
                        if (mdRow.IsHeader)
                        {
                            wpfRow.SetResourceReference(TableRow.BackgroundProperty, "GlassFillBrush");
                        }

                        foreach (var cellObj in mdRow)
                        {
                            if (cellObj is not MdTables.TableCell mdCell) continue;
                            var cell = new TableCell
                            {
                                Padding = new Thickness(8, 5, 8, 5),
                                BorderThickness = new Thickness(0.5)
                            };
                            cell.SetResourceReference(TableCell.BorderBrushProperty, "DividerBrush");

                            foreach (var sub in mdCell)
                            {
                                var cb = ConvertBlock(sub, baseFontSize, resolveAttachmentPath, onWikiLinkClick);
                                if (cb is Paragraph cp)
                                {
                                    cp.Margin = new Thickness(0);
                                    if (mdRow.IsHeader) cp.FontWeight = FontWeights.SemiBold;
                                    cell.Blocks.Add(cp);
                                }
                                else if (cb is not null)
                                {
                                    cell.Blocks.Add(cb);
                                }
                            }
                            wpfRow.Cells.Add(cell);
                        }
                        rowGroup.Rows.Add(wpfRow);
                    }

                    table.RowGroups.Add(rowGroup);
                    return table;
                }

            case ThematicBreakBlock:
                {
                    var hr = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8), Width = 420 };
                    hr.SetResourceReference(Border.BackgroundProperty, "DividerBrush");
                    return new BlockUIContainer(hr);
                }

            default:
                return null;
        }
    }

    private static bool ContainsTaskInline(ListItemBlock itemBlock)
    {
        foreach (var sub in itemBlock)
        {
            if (sub is ParagraphBlock p && p.Inline is not null)
            {
                if (p.Inline.Any(i => i is MdTasks.TaskList))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static void AddContainerInlines(
        InlineCollection target,
        ContainerInline? container,
        Func<string, string?>? resolveAttachmentPath,
        Action<string>? onWikiLinkClick)
    {
        if (container is null) return;

        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline lit:
                    AddTextWithWikiLinks(target, lit.Content.ToString(), onWikiLinkClick);
                    break;

                case MdTasks.TaskList task:
                    var chkRun = new Run(task.Checked ? "☑ " : "☐ ") { FontWeight = FontWeights.Bold };
                    chkRun.SetResourceReference(TextElement.ForegroundProperty, task.Checked ? "AccentGreenLightBrush" : "AccentBlueLightBrush");
                    target.Add(chkRun);
                    break;

                case EmphasisInline emph:
                    {
                        Span span;
                        if (emph.DelimiterChar == '~')
                        {
                            span = new Span();
                            span.TextDecorations.Add(TextDecorations.Strikethrough);
                        }
                        else if (emph.DelimiterCount >= 2)
                        {
                            span = new Bold();
                        }
                        else
                        {
                            span = new Italic();
                        }
                        AddContainerInlines(span.Inlines, emph, resolveAttachmentPath, onWikiLinkClick);
                        target.Add(span);
                        break;
                    }

                case CodeInline codeInline:
                    {
                        var span = new Span();
                        span.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
                        span.SetResourceReference(TextElement.BackgroundProperty, "GlassFillBrush");
                        span.SetResourceReference(TextElement.ForegroundProperty, "AccentBlueLightBrush");
                        span.Inlines.Add(new Run($" {codeInline.Content} "));
                        target.Add(span);
                        break;
                    }

                case LinkInline link when link.IsImage:
                    {
                        var ui = BuildImageInline(link.Url, link.Title, resolveAttachmentPath);
                        if (ui is not null)
                        {
                            target.Add(ui);
                        }
                        else
                        {
                            target.Add(new Run($"[Görsel: {link.Url}]"));
                        }
                        break;
                    }

                case LinkInline link:
                    {
                        var hyperlink = new Hyperlink();
                        hyperlink.SetResourceReference(TextElement.ForegroundProperty, "AccentBlueLightBrush");
                        hyperlink.Cursor = Cursors.Hand;
                        var url = link.Url ?? string.Empty;
                        hyperlink.ToolTip = url;
                        hyperlink.Click += (_, _) => OpenSafeExternalUrl(url);
                        AddContainerInlines(hyperlink.Inlines, link, resolveAttachmentPath, onWikiLinkClick);
                        if (hyperlink.Inlines.Count == 0 && !string.IsNullOrWhiteSpace(url))
                        {
                            hyperlink.Inlines.Add(new Run(url));
                        }
                        target.Add(hyperlink);
                        break;
                    }

                case AutolinkInline autoLink:
                    {
                        var hyperlink = new Hyperlink(new Run(autoLink.Url));
                        hyperlink.SetResourceReference(TextElement.ForegroundProperty, "AccentBlueLightBrush");
                        hyperlink.Cursor = Cursors.Hand;
                        var url = autoLink.Url;
                        hyperlink.Click += (_, _) => OpenSafeExternalUrl(url);
                        target.Add(hyperlink);
                        break;
                    }

                case LineBreakInline:
                    target.Add(new LineBreak());
                    break;

                case ContainerInline nested:
                    AddContainerInlines(target, nested, resolveAttachmentPath, onWikiLinkClick);
                    break;
            }
        }
    }

    private static void AddTextWithWikiLinks(InlineCollection target, string text, Action<string>? onWikiLinkClick)
    {
        if (string.IsNullOrEmpty(text)) return;

        int lastIdx = 0;
        foreach (Match match in WikiLinkRegex().Matches(text))
        {
            if (match.Index > lastIdx)
            {
                target.Add(new Run(text[lastIdx..match.Index]));
            }

            var raw = match.Groups[1].Value.Trim();
            int pipe = raw.IndexOf('|');
            var noteTitle = pipe >= 0 ? raw[..pipe].Trim() : raw;
            var display = pipe >= 0 ? raw[(pipe + 1)..].Trim() : noteTitle;

            var link = new Hyperlink(new Run($"[[{display}]]"))
            {
                Cursor = Cursors.Hand,
                TextDecorations = TextDecorations.Underline,
                ToolTip = $"Nota git: {noteTitle}"
            };
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentPurpleLightBrush");
            link.Click += (_, _) => onWikiLinkClick?.Invoke(noteTitle);
            target.Add(link);

            lastIdx = match.Index + match.Length;
        }

        if (lastIdx < text.Length)
        {
            target.Add(new Run(text[lastIdx..]));
        }
    }

    private static InlineUIContainer? BuildImageInline(string? url, string? alt, Func<string, string?>? resolveAttachmentPath)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        string? filePath = null;
        if (url.StartsWith("attachment:", StringComparison.OrdinalIgnoreCase))
        {
            var relOrName = url["attachment:".Length..];
            filePath = resolveAttachmentPath?.Invoke(relOrName);
        }
        else if (File.Exists(url))
        {
            filePath = url;
        }

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            var img = new System.Windows.Controls.Image
            {
                Source = bmp,
                MaxWidth = 540,
                MaxHeight = 360,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 6, 0, 6),
                ToolTip = alt ?? Path.GetFileName(filePath)
            };
            return new InlineUIContainer(img);
        }
        catch
        {
            return null;
        }
    }

    private static void AddSyntaxHighlightedRuns(InlineCollection target, string code)
    {
        if (string.IsNullOrEmpty(code)) return;

        int pos = 0;
        foreach (Match match in CodeTokenRegex().Matches(code))
        {
            if (match.Index > pos)
            {
                target.Add(new Run(code[pos..match.Index]));
            }

            var val = match.Value;
            var run = new Run(val);
            if (val.StartsWith("//", StringComparison.Ordinal) || val.StartsWith("--", StringComparison.Ordinal) || val.StartsWith('#'))
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "TextMutedBrush");
            }
            else if (val.StartsWith('"') || val.StartsWith('\''))
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "AccentGreenLightBrush");
            }
            else
            {
                run.SetResourceReference(TextElement.ForegroundProperty, "AccentPurpleLightBrush");
                run.FontWeight = FontWeights.SemiBold;
            }
            target.Add(run);
            pos = match.Index + match.Length;
        }

        if (pos < code.Length)
        {
            target.Add(new Run(code[pos..]));
        }
    }

    private static void OpenSafeExternalUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch
            {
                // Ignore browser launch errors
            }
        }
    }
}
