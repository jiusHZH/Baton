using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CollaborationChatPreview
{
    internal sealed class MessageBubble : StackPanel
    {
        private readonly ChatMessage message;
        private readonly bool mainPane;
        private readonly TextBlock speaker;
        private readonly Border bubble;
        private readonly Button copyBtn;
        private TextBoxBase presentation;
        private string shownText;
        private bool compact;
        private bool narrow;
        private bool configured;

        public MessageBubble(ChatMessage message, bool mainPane, Func<bool> onRead)
        {
            this.message = message;
            this.mainPane = mainPane;
            HorizontalAlignment = message.FromUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            speaker = new TextBlock
            {
                Text = (message.Speaker ?? (message.FromUser ? "你" : "回复")) +
                    (message.IsFinalReply ? " · 最终回复" : "") + " · " + message.CreatedAt.ToLocalTime().ToString("HH:mm"),
                FontSize = 11,
                FontWeight = message.IsFinalReply ? FontWeights.SemiBold : FontWeights.Normal,
                TextAlignment = message.FromUser ? TextAlignment.Right : TextAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };

            copyBtn = new Button
            {
                Content = UiIcons.Icon("copy", 12, "MutedBrush", 1.8),
                MinWidth = 22,
                MinHeight = 20,
                Padding = new Thickness(3, 1, 3, 1),
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = "复制此条消息",
                Opacity = 0,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            copyBtn.SetResourceReference(Button.StyleProperty, "QuietButton");
            copyBtn.Click += (sender, args) =>
            {
                ChatClipboard.CopyMessage(message.Text, presentation);
                copyBtn.Content = UiIcons.Icon("check", 12, "CompleteBrush", 2.0);
                var reset = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                reset.Tick += (s2, e2) =>
                {
                    reset.Stop();
                    copyBtn.Content = UiIcons.Icon("copy", 12, "MutedBrush", 1.8);
                };
                reset.Start();
            };

            var header = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(copyBtn, message.FromUser ? Dock.Left : Dock.Right);
            header.Children.Add(copyBtn);

            if (message.IsFinalReply && !message.Acknowledged)
            {
                var markRead = new Button
                {
                    Content = UiIcons.Icon("check", 12, "CompleteBrush", 2.1),
                    MinWidth = 24,
                    MinHeight = 22,
                    Padding = new Thickness(4, 1, 4, 1),
                    Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = "标为已读并取消高亮",
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center
                };
                markRead.SetResourceReference(Button.StyleProperty, "QuietButton");
                markRead.SetResourceReference(Button.BackgroundProperty, "FinalReplyButtonBrush");
                markRead.SetResourceReference(Button.BorderBrushProperty, "FinalReplyBorderBrush");
                System.Windows.Automation.AutomationProperties.SetName(markRead, "将最终回复标为已读");
                DockPanel.SetDock(markRead, Dock.Right);
                markRead.Click += (sender, args) =>
                {
                    message.Acknowledged = true;
                    if (!onRead())
                    {
                        message.Acknowledged = false;
                        return;
                    }
                    markRead.Visibility = Visibility.Collapsed;
                    UpdateHighlight();
                    FitDocument();
                };
                header.Children.Add(markRead);
            }
            header.Children.Add(speaker);
            Children.Add(header);

            bubble = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true };
            Children.Add(bubble);

            MouseEnter += (sender, args) => { copyBtn.Opacity = 0.9; copyBtn.IsHitTestVisible = true; };
            MouseLeave += (sender, args) => { copyBtn.Opacity = 0; copyBtn.IsHitTestVisible = false; };

            UpdateHighlight();
        }

        private void UpdateHighlight()
        {
            bool highlighted = message.IsFinalReply && !message.Acknowledged;
            speaker.SetResourceReference(TextBlock.ForegroundProperty, highlighted ? "CompleteBrush" : "MutedBrush");
            bubble.SetResourceReference(Border.BackgroundProperty, highlighted ? "FinalReplyBrush" : message.FromUser ? "BubbleBrush" : "InputBrush");
            bubble.BorderThickness = new Thickness(highlighted ? 1 : 0);
            if (highlighted) bubble.SetResourceReference(Border.BorderBrushProperty, "FinalReplyBorderBrush");
            else bubble.ClearValue(Border.BorderBrushProperty);

            if (presentation != null)
            {
                presentation.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : "TextBrush");
                var rich = presentation as RichTextBox;
                if (rich != null && rich.Document != null)
                    rich.Document.SetResourceReference(TextElement.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : "TextBrush");
            }
        }

        public void Configure(double availableWidth, bool compactMode)
        {
            double ratio = message.FromUser ? 0.86 : 0.96;
            double width = Math.Min(mainPane ? 860 : 820, Math.Max(120, availableWidth * ratio));
            bool useNarrowTables = width < 360;
            bool reformat = !configured || compact != compactMode || narrow != useNarrowTables;
            compact = compactMode;
            narrow = useNarrowTables;
            configured = true;
            MaxWidth = width;
            Margin = new Thickness(0, 0, 0, compact ? 7 : 14);
            speaker.Margin = new Thickness(2, 0, 2, compact ? 3 : 5);
            bubble.Padding = compact ? new Thickness(8, 5, 8, 5) : new Thickness(12, 9, 12, 9);
            if (reformat) Render(true);
            FitDocument();
        }

        public void Render(bool force = false)
        {
            string source = message.Text ?? "";
            if (!force && shownText == source) return;
            shownText = source;
            bool highlighted = message.IsFinalReply && !message.Acknowledged;
            FlowDocument document = new MarkdownFlow(compact, narrow).Render(source);
            if (document == null)
            {
                var plain = presentation as TextBox;
                if (plain == null)
                {
                    plain = new TextBox { TextWrapping = TextWrapping.Wrap };
                    ApplyReaderStyle(plain);
                }
                plain.FontSize = compact ? 12.5 : 13.5;
                plain.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : "TextBrush");
                plain.Text = source;
            }
            else
            {
                document.SetResourceReference(TextElement.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : "TextBrush");
                var rich = presentation as RichTextBox;
                if (rich == null)
                {
                    rich = new RichTextBox { IsDocumentEnabled = true };
                    ApplyReaderStyle(rich);
                }
                rich.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : "TextBrush");
                rich.Document = document;
                FitDocument();
            }
        }

        private void FitDocument()
        {
            var rich = presentation as RichTextBox;
            if (rich == null || !configured) return;
            double maxInner = Math.Max(1, MaxWidth - bubble.Padding.Left - bubble.Padding.Right - bubble.BorderThickness.Left - bubble.BorderThickness.Right);
            string src = shownText ?? "";
            bool shortInline = src.Length < 48 && src.IndexOf('\n') < 0 && src.IndexOf('|') < 0 && src.IndexOf("```", StringComparison.Ordinal) < 0;
            if (shortInline)
            {
                double est = Math.Min(maxInner, Math.Max(110, src.Length * (compact ? 11.5 : 13.0) + 28));
                rich.Width = est;
            }
            else
            {
                rich.Width = maxInner;
            }
        }

        private void ApplyReaderStyle(TextBoxBase box)
        {
            bool highlighted = message.IsFinalReply && !message.Acknowledged;
            box.IsReadOnly = true;
            box.IsReadOnlyCaretVisible = false;
            box.BorderThickness = new Thickness(0);
            box.Padding = new Thickness(0);
            box.Background = Brushes.Transparent;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            box.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : "TextBrush");
            box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "SelectionBrush");

            var menu = new ContextMenu();
            menu.Opened += (sender, args) => SurfaceMenus.Apply(menu, box);
            menu.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
            menu.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            var copySelection = new MenuItem { Header = "复制选中内容", InputGestureText = "Ctrl+C", Command = ApplicationCommands.Copy, CommandTarget = box };
            copySelection.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            var copySource = new MenuItem { Header = "复制整条消息" };
            copySource.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            copySource.Click += (sender, args) => ChatClipboard.CopyMessage(message.Text, box);
            CommandManager.AddPreviewExecutedHandler(box, (sender, args) =>
            {
                if (args.Command != ApplicationCommands.Copy || !ChatClipboard.WholeMessageSelected(box)) return;
                args.Handled = true;
                ChatClipboard.CopyMessage(message.Text, box);
            });
            menu.Items.Add(copySelection);
            menu.Items.Add(copySource);
            box.ContextMenu = menu;
            presentation = box;
            bubble.Child = box;
        }
    }
}
