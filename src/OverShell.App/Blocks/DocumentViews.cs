using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using OverShell.Core;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;
using Paragraph = System.Windows.Documents.Paragraph;

namespace OverShell.App.Blocks;

internal static partial class DocumentViews
{
    private static readonly MarkdownPipeline MarkdownSyntax = new MarkdownPipelineBuilder().UsePipeTables().UseAutoLinks().DisableHtml().Build();
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    [GeneratedRegex(@"(//.*|#.*$|\b(?:public|private|const|def|fn|end|function|return|async|await|class|struct|enum|namespace|let|var|import|using|if|else|for|foreach|while|in|from|export|new|true|false|null|local|then|interface|static|void|string|int|bool|double)\b|""[^""\n]*""|'[^'\n]*'|\b\d+\b)", RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    private static void Highlight(Paragraph line, string source)
    {
        var at = 0;
        foreach (Match m in Tokens().Matches(source))
        {
            if (m.Index > at) line.Inlines.Add(new Run(source[at..m.Index]));
            var span = new Run(m.Value);
            span.SetResourceReference(TextElement.ForegroundProperty, m.Value[0] switch
            {
                '/' or '#' => "Text.Secondary", '\'' or '"' => "State.Done", >= '0' and <= '9' => "State.Blocked", _ => "Accent.Base"
            });
            line.Inlines.Add(span);
            at = m.Index + m.Length;
        }
        if (at < source.Length) line.Inlines.Add(new Run(source[at..]));
    }

    internal static RichTextBox Code(string source, int targetLine = 0, int column = 1)
    {
        var box = DocumentBlock.Document("");
        box.Document.Blocks.Clear();
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        var start = Math.Clamp(targetLine - 200, 0, Math.Max(0, lines.Length - 800));
        for (var i = start; i < Math.Min(start + 800, lines.Length); i++)
        {
            var line = new Paragraph { Margin = new(0), FontFamily = Mono };
            var number = new Run($"{i + 1,5}   ");
            number.SetResourceReference(TextElement.ForegroundProperty, "Text.Disabled");
            line.Inlines.Add(number);
            if (lines[i].Length > 1500) line.Inlines.Add(new Run(lines[i][..1500] + "…"));
            else Highlight(line, lines[i]);
            box.Document.Blocks.Add(line);
            if (i + 1 != targetLine) continue;
            line.SetResourceReference(TextElement.BackgroundProperty, "Surface.Pressed");
            box.Loaded += (_, _) =>
            {
                line.BringIntoView();
                var remaining = Math.Max(0, column - 1);
                foreach (var run in line.Inlines.OfType<Run>().Skip(1))
                {
                    if (remaining >= run.Text.Length) { remaining -= run.Text.Length; continue; }
                    var pos = run.ContentStart.GetPositionAtOffset(remaining)!;
                    box.Selection.Select(pos, pos.GetPositionAtOffset(1)!);
                    break;
                }
            };
        }
        if (lines.Length > 800) box.Document.Blocks.Add(new Paragraph(new Run($"Lines {start + 1}–{start + 800} of {lines.Length} · open with :line to jump")));
        return box;
    }

    internal static RichTextBox MarkdownView(string text, Action<string>? open = null)
    {
        if (text.Length > 128000) return DocumentBlock.Document(text);
        var box = DocumentBlock.Document("");
        box.IsDocumentEnabled = true;
        box.FontFamily = (FontFamily)Application.Current.FindResource("Font.Ui");
        box.FontSize = 15;
        var document = box.Document;
        document.Blocks.Clear();
        int budget = 6000;
        void InlineContent(InlineCollection dest, ContainerInline? values)
        {
            if (values == null) return;
            foreach (var part in values)
            {
                if (--budget < 0) break;
                switch (part)
                {
                    case LiteralInline literal: dest.Add(new Run(literal.Content.ToString())); break;
                    case LineBreakInline br: if (br.IsHard) dest.Add(new LineBreak()); else dest.Add(new Run(" ")); break;
                    case CodeInline code:
                        var snippet = new Run(code.Content) { FontFamily = Mono, FontSize = 13 };
                        snippet.SetResourceReference(TextElement.ForegroundProperty, "Accent.Base");
                        dest.Add(snippet); break;
                    case LinkInline link when open != null:
                        var anchor = new Hyperlink { ToolTip = link.Url };
                        anchor.SetResourceReference(TextElement.ForegroundProperty, "Accent.Base");
                        InlineContent(anchor.Inlines, link);
                        anchor.Click += (_, _) => { if (link.Url is { } url) open?.Invoke(url); };
                        dest.Add(anchor); break;
                    case EmphasisInline emphasis:
                        Span span = emphasis.DelimiterCount > 1 ? new Bold() : new Italic();
                        InlineContent(span.Inlines, emphasis); dest.Add(span); break;
                    case ContainerInline nested: InlineContent(dest, nested); break;
                    default: dest.Add(new Run(part.ToString())); break;
                }
            }
        }
        void AddBlocks(BlockCollection output, ContainerBlock blocks, int indent = 0)
        {
            foreach (var block in blocks)
            {
                if (--budget < 0) return;
                switch (block)
                {
                    case Markdig.Extensions.Tables.Table md:
                        var table = new System.Windows.Documents.Table { CellSpacing = 1, Margin = new(0, 8, 0, 14) };
                        var rows = new TableRowGroup(); table.RowGroups.Add(rows);
                        foreach (var row in md.OfType<Markdig.Extensions.Tables.TableRow>())
                        {
                            if (--budget < 0) break;
                            var tr = new System.Windows.Documents.TableRow(); rows.Rows.Add(tr);
                            foreach (var cell in row.OfType<Markdig.Extensions.Tables.TableCell>().Take(32))
                            {
                                var c = new System.Windows.Documents.TableCell { Padding = new(8, 6, 8, 0) };
                                c.SetResourceReference(TextElement.BackgroundProperty, row.IsHeader ? "Surface.Hover" : "Surface.Raised");
                                if (row.IsHeader) c.FontWeight = FontWeights.SemiBold;
                                AddBlocks(c.Blocks, cell); tr.Cells.Add(c);
                            }
                        }
                        output.Add(table); break;
                    case CodeBlock code:
                        foreach (var str in code.Lines.ToString().ReplaceLineEndings("\n").Split('\n').Take(800))
                        {
                            if (--budget < 0) break;
                            var line = new Paragraph { FontFamily = Mono, FontSize = 13, Margin = new(0), Padding = new(8, 3, 8, 3) };
                            line.SetResourceReference(TextElement.BackgroundProperty, "Surface.Raised");
                            Highlight(line, str); output.Add(line);
                        }
                        break;
                    case LeafBlock leaf:
                        var p = new Paragraph { Margin = new(indent * 14, 0, 0, 7) };
                        if (leaf is HeadingBlock h)
                        {
                            p.FontWeight = FontWeights.SemiBold; p.FontSize = Math.Max(16, 29 - h.Level * 3);
                            p.Margin = new(0, 12, 0, 10);
                        }
                        if (leaf.Parent is ListItemBlock li) p.Inlines.Add(new Run(li.Parent is ListBlock { IsOrdered: true } ? $"{li.Order}.  " : "•  "));
                        InlineContent(p.Inlines, leaf.Inline); output.Add(p); break;
                    case ContainerBlock child: AddBlocks(output, child, indent + 1); break;
                }
            }
        }
        AddBlocks(document.Blocks, Markdown.Parse(text, MarkdownSyntax));
        return box;
    }

    internal static FrameworkElement Tree(JsonNode? node)
    {
        var view = new TreeView { BorderThickness = new(0), Padding = new(12), Background = Brushes.Transparent };
        view.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
        var count = 0;
        TreeViewItem Item(string key, string value, string path)
        {
            var item = new TreeViewItem { Header = Text(key + "   " + value, 13), ToolTip = path, IsExpanded = count++ < 8 };
            var copy = new MenuItem { Header = "Copy path", Style = (Style)Application.Current.FindResource("ShellMenuItem") };
            copy.Click += (_, _) => { try { Clipboard.SetText(path); } catch (System.Runtime.InteropServices.COMException) { } };
            item.ContextMenu = new ContextMenu { Style = (Style)Application.Current.FindResource("ShellContextMenu"), Items = { copy } };
            return item;
        }
        void Append(ItemsControl parent, string key, JsonNode? node, string path)
        {
            if (count >= 1500) return;
            var value = node switch { JsonArray a => $"[{a.Count}]", JsonObject o => $"{{{o.Count}}}", _ => node?.ToString() ?? "null" };
            var item = Item(key, value, path);
            parent.Items.Add(item);
            if (node is JsonObject obj) foreach (var (name, child) in obj) Append(item, name, child, path + "." + name);
            else if (node is JsonArray array) for (int i = 0; i < array.Count && count < 1500; i++) Append(item, $"[{i}]", array[i], path + $"[{i}]");
        }
        Append(view, "$", node, "$");
        if (count >= 1500) view.Items.Add(Text("Preview limited to 1,500 nodes", 12, "Text.Secondary"));
        return view;
    }

    internal static FrameworkElement Picture(BitmapSource source)
    {
        var image = new Image { Source = source, Stretch = Stretch.Uniform };
        var scroll = new ScrollViewer { Content = image, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var host = new DockPanel();
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        void Zoom(double scale)
        {
            image.Width = source.PixelWidth * scale; image.Height = source.PixelHeight * scale;
        }
        tools.Children.Add(Button("Fit", () => Zoom(Math.Min(scroll.ViewportWidth / source.PixelWidth, scroll.ViewportHeight / source.PixelHeight))));
        tools.Children.Add(Button("1 : 1", () => Zoom(1 / VisualTreeHelper.GetDpi(image).PixelsPerDip)));
        tools.Children.Add(Button("−", () => Zoom(Math.Max(.05, image.ActualWidth / source.PixelWidth / 1.25))));
        tools.Children.Add(Button("+", () => Zoom(Math.Min(8, image.ActualWidth / source.PixelWidth * 1.25))));
        Dock(host, tools, System.Windows.Controls.Dock.Bottom);
        host.Children.Add(scroll);
        Point? from = null;
        scroll.Loaded += (_, _) => { if (double.IsNaN(image.Width)) Zoom(Math.Min(scroll.ActualWidth / source.PixelWidth, scroll.ActualHeight / source.PixelHeight)); };
        image.MouseLeftButtonDown += (_, e) => { from = e.GetPosition(scroll); image.CaptureMouse(); };
        image.MouseMove += (_, e) =>
        {
            if (from is not { } origin || e.LeftButton != MouseButtonState.Pressed) return;
            var point = e.GetPosition(scroll);
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + origin.X - point.X);
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + origin.Y - point.Y);
            from = point;
        };
        image.MouseLeftButtonUp += (_, _) => { image.ReleaseMouseCapture(); from = null; };
        return host;
    }
}
