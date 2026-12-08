using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Md = Markdig.Extensions.Tables;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;

namespace CollaborationChatPreview
{
    internal sealed class MarkdownFlow
    {
        private static readonly MarkdownPipeline parser = new MarkdownPipelineBuilder()
            .DisableHtml().UsePipeTables().UseAutoLinks().UseEmphasisExtras().Build();
        private static readonly FontFamily mono = new FontFamily("Cascadia Code, Consolas, Microsoft YaHei UI");
        private readonly bool compact;
        private readonly bool narrow;

        public MarkdownFlow(bool compact, bool narrow)
        {
            this.compact = compact;
            this.narrow = narrow;
        }

        public FlowDocument Render(string source)
        {
            MarkdownDocument parsed = Markdown.Parse(source, parser);
            if (parsed.Count == 0 || IsPlainLine(parsed, source)) return null;
            var flow = new FlowDocument
            {
                PagePadding = new Thickness(0),
                ColumnWidth = double.PositiveInfinity,
                FontSize = compact ? 12 : 13.5,
                IsHyphenationEnabled = false
            };
            flow.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            AddBlocks(parsed, flow.Blocks);
            if (flow.Blocks.Count == 0) return null;
            flow.Blocks.LastBlock.Margin = new Thickness(flow.Blocks.LastBlock.Margin.Left, flow.Blocks.LastBlock.Margin.Top, flow.Blocks.LastBlock.Margin.Right, 0);
            return flow;
        }

        private static bool IsPlainLine(MarkdownDocument parsed, string source)
        {
            var paragraph = parsed.Count == 1 ? parsed[0] as ParagraphBlock : null;
            var literal = paragraph == null || paragraph.Inline == null ? null : paragraph.Inline.FirstChild as LiteralInline;
            return literal != null && literal.NextSibling == null && literal.Content.ToString() == source;
        }

        private void AddBlocks(ContainerBlock source, BlockCollection target)
        {
            foreach (Markdig.Syntax.Block item in source)
            {
                WpfBlock rendered = RenderBlock(item);
                if (rendered != null) target.Add(rendered);
            }
        }

        private WpfBlock RenderBlock(Markdig.Syntax.Block source)
        {
            var heading = source as HeadingBlock;
            if (heading != null)
            {
                Paragraph title = MakeParagraph(heading.Inline);
                title.FontSize = (compact ? 13 : 14.5) + Math.Max(0, 3 - heading.Level) * (compact ? 1 : 1.8);
                title.FontWeight = FontWeights.SemiBold;
                title.Margin = new Thickness(0, compact ? 6 : 11, 0, compact ? 4 : 6);
                return title;
            }

            var body = source as ParagraphBlock;
            if (body != null) return MakeParagraph(body.Inline);
            var fenced = source as FencedCodeBlock;
            if (fenced != null) return MakeCodeBlock(fenced.Lines.ToString(), fenced.Info);
            var code = source as CodeBlock;
            if (code != null) return MakeCodeBlock(code.Lines.ToString(), null);
            var list = source as ListBlock;
            if (list != null) return MakeList(list);
            var table = source as Md.Table;
            if (table != null) return narrow ? RenderNarrowTable(table) : RenderTable(table);
            if (source is ThematicBreakBlock)
            {
                var line = new Paragraph { FontSize = 1, Margin = new Thickness(0, 6, 0, 10), BorderThickness = new Thickness(0, 1, 0, 0) };
                line.SetResourceReference(WpfBlock.BorderBrushProperty, "MarkdownRuleBrush");
                return line;
            }
            var container = source as ContainerBlock;
            if (container != null)
            {
                var section = new Section();
                AddBlocks(container, section.Blocks);
                if (container is QuoteBlock)
                {
                    section.BorderThickness = new Thickness(3, 0, 0, 0);
                    section.SetResourceReference(WpfBlock.BorderBrushProperty, "MainOutlineBrush");
                    section.SetResourceReference(TextElement.BackgroundProperty, "ProgressBgBrush");
                    section.Padding = new Thickness(10, 5, 8, 5);
                    section.Margin = new Thickness(0, 2, 0, 8);
                }
                return section;
            }
            var leaf = source as LeafBlock;
            return leaf == null ? null : new Paragraph(new Run(leaf.Lines.ToString()));
        }

        private Paragraph MakeParagraph(ContainerInline source)
        {
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, compact ? 5 : 8),
                LineHeight = compact ? 17.5 : 21.5
            };
            AddInlines(source, paragraph.Inlines);
            return paragraph;
        }

        private WpfBlock MakeCodeBlock(string source, string rawInfo)
        {
            string codeText = (source ?? "").Replace("\r\n", "\n").TrimEnd('\r', '\n');
            string language = "";
            if (!string.IsNullOrWhiteSpace(rawInfo))
            {
                string trimmed = rawInfo.Trim();
                int space = trimmed.IndexOfAny(new[] { ' ', '\t' });
                language = space > 0 ? trimmed.Substring(0, space) : trimmed;
            }
            string displayLang = string.IsNullOrEmpty(language) ? "code" : language.ToLowerInvariant();

            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            card.SetResourceReference(Border.BackgroundProperty, "MarkdownCodeBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var stack = new StackPanel();

            // Code header bar with language tag and copy button
            var headerBar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = compact ? new Thickness(8, 3, 5, 3) : new Thickness(10, 4, 6, 4)
            };
            headerBar.SetResourceReference(Border.BackgroundProperty, "CodeHeaderBrush");
            headerBar.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var headerDock = new DockPanel { LastChildFill = true };
            var copyBtn = new Button
            {
                Content = UiIcons.Label("copy", "复制", 11.5, "MutedBrush"),
                MinHeight = 20,
                Padding = new Thickness(6, 1.5, 6, 1.5),
                FontSize = 10.8,
                Cursor = Cursors.Hand,
                ToolTip = "复制此代码块"
            };
            copyBtn.SetResourceReference(FrameworkElement.StyleProperty, "InlineMetaButton");
            copyBtn.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
            string capturedCode = codeText;
            DispatcherTimer copyReset = null;
            copyBtn.Click += (s, e) =>
            {
                if (!ChatClipboard.CopyText(capturedCode)) return;
                copyBtn.Content = UiIcons.Label("check", "已复制", 11.5, "CompleteBrush");
                copyBtn.SetResourceReference(Control.ForegroundProperty, "CompleteBrush");
                if (copyReset == null)
                {
                    copyReset = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                    copyReset.Tick += (s2, e2) =>
                    {
                        copyReset.Stop();
                        copyBtn.Content = UiIcons.Label("copy", "复制", 11.5, "MutedBrush");
                        copyBtn.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
                    };
                }
                copyReset.Stop();
                copyReset.Start();
            };
            DockPanel.SetDock(copyBtn, Dock.Right);
            headerDock.Children.Add(copyBtn);

            var langRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            FrameworkElement codeGlyph = UiIcons.Icon("code", 11.5, "MutedBrush", 1.7);
            codeGlyph.Margin = new Thickness(0, 0, 5, 0);
            langRow.Children.Add(codeGlyph);
            var langText = new TextBlock
            {
                Text = displayLang,
                FontFamily = mono,
                FontSize = 10.8,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            langText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            langRow.Children.Add(langText);
            headerDock.Children.Add(langRow);
            headerBar.Child = headerDock;
            stack.Children.Add(headerBar);

            // Horizontally scrollable read-only code box
            var codeBox = new TextBox
            {
                Text = codeText,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                FontFamily = mono,
                FontSize = compact ? 11.2 : 12.2,
                Padding = compact ? new Thickness(8, 6, 8, 6) : new Thickness(11, 8, 11, 9),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            codeBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            codeBox.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.SelectionBrushProperty, "SelectionBrush");
            SurfaceMenus.AddEditorMenu(codeBox, true);
            stack.Children.Add(codeBox);

            card.Child = stack;
            return new BlockUIContainer(card)
            {
                Margin = new Thickness(0, 3, 0, compact ? 6 : 10)
            };
        }

        private System.Windows.Documents.List MakeList(ListBlock source)
        {
            int start;
            var list = new System.Windows.Documents.List
            {
                MarkerStyle = source.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                StartIndex = int.TryParse(source.OrderedStart, out start) ? Math.Max(1, start) : 1,
                MarkerOffset = compact ? 4 : 6,
                Padding = new Thickness(compact ? 17 : 22, 0, 0, 0),
                Margin = new Thickness(0, 0, 0, compact ? 5 : 8)
            };
            foreach (ListItemBlock entry in source.OfType<ListItemBlock>())
            {
                var item = new ListItem();
                AddBlocks(entry, item.Blocks);
                if (item.Blocks.Count > 0) item.Blocks.LastBlock.Margin = new Thickness(0, 0, 0, compact ? 2 : 4);
                list.ListItems.Add(item);
            }
            return list;
        }

        private WpfBlock RenderTable(Md.Table source)
        {
            var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
            int width = Math.Max(source.ColumnDefinitions.Count, source.OfType<Md.TableRow>().Select(row => row.Count).DefaultIfEmpty(0).Max());
            for (int index = 0; index < width; index++)
                table.Columns.Add(new TableColumn { Width = width > 4 ? new GridLength(130, GridUnitType.Pixel) : new GridLength(1, GridUnitType.Star) });
            var group = new TableRowGroup();
            table.RowGroups.Add(group);
            int rowIndex = 0;
            foreach (Md.TableRow entry in source.OfType<Md.TableRow>())
            {
                var row = new TableRow();
                double topBorder = rowIndex == 0 ? 1 : 0;
                int colIndex = 0;
                foreach (Md.TableCell node in entry.OfType<Md.TableCell>())
                {
                    var cell = new TableCell
                    {
                        Padding = new Thickness(8, 5, 8, 5),
                        BorderThickness = new Thickness(1, topBorder, 0, 1),
                        FontWeight = entry.IsHeader ? FontWeights.SemiBold : FontWeights.Normal
                    };
                    if (colIndex < source.ColumnDefinitions.Count)
                    {
                        var align = source.ColumnDefinitions[colIndex].Alignment;
                        if (align == Md.TableColumnAlign.Center) cell.TextAlignment = TextAlignment.Center;
                        else if (align == Md.TableColumnAlign.Right) cell.TextAlignment = TextAlignment.Right;
                    }
                    cell.SetResourceReference(TableCell.BorderBrushProperty, "LineBrush");
                    if (entry.IsHeader) cell.SetResourceReference(TextElement.BackgroundProperty, "MarkdownHeaderBrush");
                    else if (rowIndex % 2 == 0) cell.SetResourceReference(TextElement.BackgroundProperty, "ProgressBgBrush");
                    AddBlocks(node, cell.Blocks);
                    if (cell.Blocks.Count > 0) cell.Blocks.LastBlock.Margin = new Thickness(0);
                    row.Cells.Add(cell);
                    colIndex++;
                }
                if (row.Cells.Count > 0) row.Cells[row.Cells.Count - 1].BorderThickness = new Thickness(1, topBorder, 1, 1);
                group.Rows.Add(row);
                rowIndex++;
            }
            if (width <= 4)
            {
                table.Margin = new Thickness(0, 2, 0, 9);
                return table;
            }
            var tableDoc = new FlowDocument(table) { PagePadding = new Thickness(0), PageWidth = width * 130.0 };
            var tableView = new FlowDocumentScrollViewer
            {
                Document = tableDoc,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                IsToolBarVisible = false,
                Padding = new Thickness(0)
            };
            var scroller = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = tableView
            };
            return new BlockUIContainer(scroller) { Margin = new Thickness(0, 2, 0, 9) };
        }

        private WpfBlock RenderNarrowTable(Md.Table source)
        {
            var section = new Section { Margin = new Thickness(0, 1, 0, 6) };
            if (!source.OfType<Md.TableRow>().Any(row => !row.IsHeader)) return RenderTable(source);
            var labels = new List<string>();
            Md.TableRow header = source.OfType<Md.TableRow>().FirstOrDefault(row => row.IsHeader);
            if (header != null)
                foreach (Md.TableCell cell in header.OfType<Md.TableCell>())
                {
                    var paragraph = cell.OfType<ParagraphBlock>().FirstOrDefault();
                    Paragraph rendered = MakeParagraph(paragraph == null ? null : paragraph.Inline);
                    labels.Add(new TextRange(rendered.ContentStart, rendered.ContentEnd).Text.Trim());
                }
            foreach (Md.TableRow row in source.OfType<Md.TableRow>().Where(item => !item.IsHeader))
            {
                var record = new Section { Padding = new Thickness(8, 5, 6, 4), BorderThickness = new Thickness(2.5, 0, 0, 0), Margin = new Thickness(0, 0, 0, 6) };
                record.SetResourceReference(WpfBlock.BorderBrushProperty, "MainOutlineBrush");
                record.SetResourceReference(TextElement.BackgroundProperty, "ProgressBgBrush");
                int position = 0;
                foreach (Md.TableCell cell in row.OfType<Md.TableCell>())
                {
                    var label = position < labels.Count ? labels[position] : "";
                    var paragraph = cell.OfType<ParagraphBlock>().FirstOrDefault();
                    Paragraph line = MakeParagraph(paragraph == null ? null : paragraph.Inline);
                    if (label.Length != 0)
                    {
                        var prefix = new Run(label + "  ·  ") { FontWeight = FontWeights.SemiBold };
                        if (line.Inlines.FirstInline == null) line.Inlines.Add(prefix);
                        else line.Inlines.InsertBefore(line.Inlines.FirstInline, prefix);
                    }
                    line.Margin = new Thickness(0, 0, 0, 3);
                    record.Blocks.Add(line);
                    position++;
                }
                section.Blocks.Add(record);
            }
            return section;
        }

        private void AddInlines(ContainerInline source, InlineCollection target)
        {
            if (source == null) return;
            foreach (Markdig.Syntax.Inlines.Inline item in source)
            {
                WpfInline rendered = RenderInline(item);
                if (rendered != null) target.Add(rendered);
            }
        }

        private WpfInline RenderInline(Markdig.Syntax.Inlines.Inline source)
        {
            var literal = source as LiteralInline;
            if (literal != null) return new Run(literal.Content.ToString());
            var entity = source as HtmlEntityInline;
            if (entity != null) return new Run(entity.Transcoded.ToString());
            var line = source as LineBreakInline;
            if (line != null) return line.IsHard ? (WpfInline)new LineBreak() : new Run(" ");
            var code = source as CodeInline;
            if (code != null)
            {
                var label = new Run(" " + code.Content + " ") { FontFamily = mono, FontSize = compact ? 11.2 : 12.2 };
                label.SetResourceReference(TextElement.BackgroundProperty, "MarkdownCodeBrush");
                return label;
            }
            var emphasis = source as EmphasisInline;
            if (emphasis != null)
            {
                var span = new Span();
                if (emphasis.DelimiterChar == '~') span.TextDecorations = TextDecorations.Strikethrough;
                else if (emphasis.DelimiterCount >= 2) span.FontWeight = FontWeights.SemiBold;
                else span.FontStyle = FontStyles.Italic;
                AddInlines(emphasis, span.Inlines);
                return span;
            }
            var link = source as LinkInline;
            if (link != null)
            {
                string url = link.GetDynamicUrl == null ? link.Url : link.GetDynamicUrl();
                Span span = MakeLink(url);
                AddInlines(link, span.Inlines);
                if (link.IsImage && span is Hyperlink && span.Inlines.Count == 0) span.Inlines.Add(new Run("查看图片"));
                return span;
            }
            var auto = source as AutolinkInline;
            if (auto != null)
            {
                Span span = MakeLink(auto.Url);
                span.Inlines.Add(new Run(auto.Url));
                return span;
            }
            var container = source as ContainerInline;
            if (container == null) return null;
            var fallback = new Span();
            AddInlines(container, fallback.Inlines);
            return fallback;
        }

        private static Span MakeLink(string target)
        {
            Uri uri;
            if (!Uri.TryCreate(target, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return new Span();
            var link = new Hyperlink { NavigateUri = uri };
            link.SetResourceReference(TextElement.ForegroundProperty, "MarkdownLinkBrush");
            link.RequestNavigate += OpenLink;
            return link;
        }

        private static void OpenLink(object sender, RequestNavigateEventArgs args)
        {
            args.Handled = true;
            if (args.Uri.Scheme != Uri.UriSchemeHttp && args.Uri.Scheme != Uri.UriSchemeHttps) return;
            try { Process.Start(new ProcessStartInfo { FileName = args.Uri.AbsoluteUri, UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
