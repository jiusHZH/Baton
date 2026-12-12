using System;
using System.Globalization;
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
        private enum BubbleKind { Standard, SystemEvent, Progress, DispatchCard }

        private readonly ChatMessage message;
        private readonly bool mainPane;
        private readonly BubbleKind kind;
        private readonly TextBlock speaker;
        private readonly Border bubble;
        private readonly Border finalAccentBar;
        private Border contentPad;
        private readonly Button copyBtn;
        private Button retryBtn;
        private Button editBtn;
        private readonly ContentControl progressChevron;
        private readonly TextBlock progressSummary;
        private readonly Border progressBodyHost;
        private TextBoxBase presentation;
        private string shownText;
        private bool compact;
        private bool narrow;
        private bool configured;
        private bool progressCollapsed;
        private bool renderDirty;
        private DispatcherTimer copyResetTimer;
        private DispatcherTimer flashResetTimer;

        public ChatMessage Message { get { return message; } }

        public MessageBubble(ChatMessage message, bool mainPane, Func<bool> onRead, Action<ChatMessage> onDispatchClick = null,
            string imageDirectory = null, Action onRetry = null, Action onEdit = null)
        {
            this.message = message;
            this.mainPane = mainPane;
            kind = Classify(message, mainPane);

            if (kind == BubbleKind.DispatchCard)
            {
                HorizontalAlignment = HorizontalAlignment.Left;
                bubble = BuildDispatchCard(message, onDispatchClick);
                Children.Add(bubble);
                return;
            }

            if (kind == BubbleKind.SystemEvent)
            {
                HorizontalAlignment = HorizontalAlignment.Stretch;
                bubble = BuildSystemEventPill(message);
                Children.Add(bubble);
                if (message.HasReplyActions) AddReplyActions(onRetry);
                return;
            }

            if (kind == BubbleKind.Progress)
            {
                HorizontalAlignment = HorizontalAlignment.Left;
                bubble = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(2.5, 1, 1, 1),
                    ClipToBounds = true
                };
                bubble.SetResourceReference(Border.BackgroundProperty, "ProgressBgBrush");
                bubble.SetResourceReference(Border.BorderBrushProperty, "ProgressBorderBrush");

                var progressStack = new StackPanel();
                var toggleBar = new Border
                {
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    Padding = new Thickness(9, 5, 8, 5)
                };
                var barDock = new DockPanel { LastChildFill = true };

                progressChevron = new ContentControl
                {
                    Content = UiIcons.Icon("chevron-down", 12, "MutedBrush", 1.9),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                    IsHitTestVisible = false
                };
                DockPanel.SetDock(progressChevron, Dock.Left);
                barDock.Children.Add(progressChevron);

                var timeLabel = new TextBlock
                {
                    Text = message.CreatedAt.ToLocalTime().ToString("HH:mm"),
                    FontSize = 10.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                timeLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                DockPanel.SetDock(timeLabel, Dock.Right);
                barDock.Children.Add(timeLabel);

                copyBtn = BuildCopyButton();
                DockPanel.SetDock(copyBtn, Dock.Right);
                barDock.Children.Add(copyBtn);

                var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                speaker = new TextBlock
                {
                    Text = message.Speaker ?? "进展",
                    FontSize = 11.2,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                speaker.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                titleStack.Children.Add(speaker);

                progressSummary = new TextBlock
                {
                    FontSize = 11,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Visibility = Visibility.Collapsed
                };
                progressSummary.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                titleStack.Children.Add(progressSummary);
                barDock.Children.Add(titleStack);

                toggleBar.Child = barDock;
                toggleBar.ToolTip = "点击折叠或展开过程详情";
                toggleBar.MouseLeftButtonUp += (s, e) =>
                {
                    if (e.OriginalSource is DependencyObject && IsInsideButton((DependencyObject)e.OriginalSource)) return;
                    SetProgressCollapsed(!progressCollapsed);
                    e.Handled = true;
                };
                progressStack.Children.Add(toggleBar);

                progressBodyHost = new Border
                {
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(10, 7, 10, 8)
                };
                progressBodyHost.SetResourceReference(Border.BorderBrushProperty, "SubtleLineBrush");
                progressStack.Children.Add(progressBodyHost);

                bubble.Child = progressStack;
                Children.Add(bubble);

                MouseEnter += (sender, args) => { copyBtn.Opacity = 0.9; copyBtn.IsHitTestVisible = true; };
                MouseLeave += (sender, args) => { copyBtn.Opacity = 0; copyBtn.IsHitTestVisible = false; };
                return;
            }

            // Standard user / assistant / final reply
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

            var header = new DockPanel { LastChildFill = true };
            if (!message.FromUser && string.IsNullOrEmpty(message.ImageId) && !string.IsNullOrEmpty(message.Text) && !message.HasReplyActions)
            {
                copyBtn = BuildCopyButton();
                DockPanel.SetDock(copyBtn, Dock.Right);
                header.Children.Add(copyBtn);
            }

            if (message.IsFinalReply && !message.Acknowledged)
            {
                var markRead = new Button
                {
                    Content = UiIcons.Label("check", "已读", 11, "CompleteBrush"),
                    MinHeight = 20,
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(4, 0, 0, 0),
                    FontSize = 10.5,
                    ToolTip = "标为已读并取消高亮",
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center
                };
                markRead.SetResourceReference(Button.StyleProperty, "QuietButton");
                markRead.SetResourceReference(Button.BackgroundProperty, "FinalReplyButtonBrush");
                markRead.SetResourceReference(Button.BorderBrushProperty, "FinalReplyBorderBrush");
                markRead.SetResourceReference(Control.ForegroundProperty, "CompleteBrush");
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

            bubble = new Border
            {
                CornerRadius = message.FromUser ? new CornerRadius(12, 12, 4, 12) : new CornerRadius(10),
                ClipToBounds = true
            };
            if (!message.FromUser)
            {
                finalAccentBar = new Border
                {
                    Width = 3,
                    Visibility = Visibility.Collapsed
                };
                finalAccentBar.SetResourceReference(Border.BackgroundProperty, "FinalReplyBorderBrush");
            }
            Children.Add(bubble);

            if (message.Attachments != null && message.Attachments.Length != 0)
            {
                if (string.IsNullOrWhiteSpace(message.Text)) bubble.Visibility = Visibility.Collapsed;
                var files = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                foreach (ChatAttachment attachment in message.Attachments)
                {
                    if (attachment == null || string.IsNullOrEmpty(attachment.Name)) continue;
                    var name = UiIcons.Label("paperclip", attachment.Name, 11, "MutedBrush");
                    name.Margin = new Thickness(5, 2, 5, 2);
                    name.ToolTip = attachment.Name;
                    files.Children.Add(name);
                }
                Children.Add(files);
            }

            if (message.FromUser) AddUserActions(onEdit);

            if (!string.IsNullOrEmpty(message.ImageId))
            {
                bubble.Child = AgentImages.BuildThumbnail(imageDirectory, message.ImageId, message.ImageAlt);
                UpdateHighlight();
                return;
            }

            if (message.HasReplyActions)
                AddReplyActions(onRetry);
            else if (copyBtn != null)
            {
                MouseEnter += (sender, args) => { copyBtn.Opacity = 0.9; copyBtn.IsHitTestVisible = true; };
                MouseLeave += (sender, args) => { copyBtn.Opacity = 0; copyBtn.IsHitTestVisible = false; };
            }

            UpdateHighlight();
        }

        private static BubbleKind Classify(ChatMessage msg, bool isMainPane)
        {
            if (msg == null) return BubbleKind.Standard;
            if (isMainPane && (!string.IsNullOrEmpty(msg.TargetPaneId) ||
                (msg.Speaker != null && msg.Speaker.IndexOf(" → ", StringComparison.Ordinal) > 0)))
                return BubbleKind.DispatchCard;
            if (msg.FromUser) return BubbleKind.Standard;
            if (!string.IsNullOrEmpty(msg.Kind))
            {
                if (msg.Kind == "system") return BubbleKind.SystemEvent;
                if (msg.Kind == "progress") return BubbleKind.Progress;
                if (msg.Kind == "assistant" || msg.Kind == "user") return BubbleKind.Standard;
            }
            string sp = msg.Speaker ?? "";
            if (sp == "协作工具" || sp == "协作工具 · 自动唤醒" || sp == "连接状态" || sp == "审批记录" || sp == "主 Agent 审批" || sp == "安全规则")
                return BubbleKind.SystemEvent;
            if (sp.EndsWith(" · 进展", StringComparison.Ordinal))
                return BubbleKind.Progress;
            return BubbleKind.Standard;
        }

        private static string ExtractDispatchTargetName(ChatMessage msg)
        {
            if (msg != null && !string.IsNullOrWhiteSpace(msg.Speaker))
            {
                int arrow = msg.Speaker.IndexOf(" → ", StringComparison.Ordinal);
                if (arrow >= 0 && arrow + 3 < msg.Speaker.Length)
                    return msg.Speaker.Substring(arrow + 3).Trim();
            }
            return !string.IsNullOrWhiteSpace(msg == null ? null : msg.TargetPaneId) ? msg.TargetPaneId : "副 Agent";
        }

        private static Border BuildDispatchCard(ChatMessage msg, Action<ChatMessage> onDispatchClick)
        {
            string targetName = ExtractDispatchTargetName(msg);
            string preview = (msg.Text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (msg.Attachments != null && msg.Attachments.Length != 0)
            {
                string attachments = string.Join("、", Array.ConvertAll(msg.Attachments, file => file == null ? "" : file.Name));
                preview = string.IsNullOrEmpty(preview) ? attachments : preview + " · " + attachments;
            }
            if (preview.Length > 220) preview = preview.Substring(0, 219) + "…";

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 9, 7),
                Cursor = Cursors.Hand,
                ToolTip = string.IsNullOrEmpty(preview)
                    ? "点击定位并在 " + targetName + " 窗格中高亮查看"
                    : "点击定位并在 " + targetName + " 窗格中高亮查看：\n\n" + preview
            };
            card.SetResourceReference(Border.BackgroundProperty, "ActivePillBgBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "ActivePillBorderBrush");

            var dock = new DockPanel { LastChildFill = true };

            var iconBadge = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            iconBadge.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            iconBadge.Child = UiIcons.Icon("send", 12.5, "TransferBrush", 1.85);
            DockPanel.SetDock(iconBadge, Dock.Left);
            dock.Children.Add(iconBadge);

            var rightStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var time = new TextBlock
            {
                Text = msg.CreatedAt.ToLocalTime().ToString("HH:mm"),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
                Opacity = 0.8
            };
            time.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            rightStack.Children.Add(time);
            rightStack.Children.Add(UiIcons.Icon("chevron-right", 12.5, "TransferBrush", 1.9));
            DockPanel.SetDock(rightStack, Dock.Right);
            dock.Children.Add(rightStack);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var headline = new TextBlock
            {
                Text = "向 " + targetName + " 发送了一条消息",
                FontSize = 12.2,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            headline.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            textStack.Children.Add(headline);

            if (!string.IsNullOrEmpty(preview))
            {
                string shortPreview = preview.Length > 42 ? preview.Substring(0, 41) + "…" : preview;
                var sub = new TextBlock
                {
                    Text = shortPreview,
                    FontSize = 10.8,
                    Margin = new Thickness(0, 2, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Opacity = 0.82
                };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                textStack.Children.Add(sub);
            }
            dock.Children.Add(textStack);
            card.Child = dock;

            card.MouseEnter += (s, e) => card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            card.MouseLeave += (s, e) => card.SetResourceReference(Border.BorderBrushProperty, "ActivePillBorderBrush");
            card.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (onDispatchClick != null) onDispatchClick(msg);
            };
            return card;
        }

        public void FlashHighlight()
        {
            if (bubble == null) return;
            if (flashResetTimer != null) flashResetTimer.Stop();

            bubble.BorderThickness = new Thickness(2);
            bubble.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            var pulse = new System.Windows.Media.Animation.DoubleAnimation(0.55, 1.0, new Duration(TimeSpan.FromMilliseconds(260)))
            {
                AutoReverse = true,
                RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(3)
            };
            bubble.BeginAnimation(UIElement.OpacityProperty, pulse);

            flashResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1850) };
            flashResetTimer.Tick += (s, e) =>
            {
                flashResetTimer.Stop();
                bubble.BeginAnimation(UIElement.OpacityProperty, null);
                bubble.Opacity = 1.0;
                if (kind == BubbleKind.Standard) UpdateHighlight();
                else if (kind == BubbleKind.Progress)
                {
                    bubble.BorderThickness = new Thickness(2.5, 1, 1, 1);
                    bubble.SetResourceReference(Border.BorderBrushProperty, "ProgressBorderBrush");
                }
                else if (kind == BubbleKind.DispatchCard)
                {
                    bubble.BorderThickness = new Thickness(1);
                    bubble.SetResourceReference(Border.BorderBrushProperty, "ActivePillBorderBrush");
                }
                else
                {
                    bubble.BorderThickness = new Thickness(1);
                    bubble.SetResourceReference(Border.BorderBrushProperty, "EventBorderBrush");
                }
            };
            flashResetTimer.Start();
        }

        private static bool IsInsideButton(DependencyObject source)
        {
            DependencyObject current = source;
            while (current != null)
            {
                if (current is ButtonBase) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private Border BuildSystemEventPill(ChatMessage msg)
        {
            string sp = msg.Speaker ?? "系统";
            string iconName = sp == "连接状态" ? "alert"
                : sp.IndexOf("审批", StringComparison.Ordinal) >= 0 || sp == "安全规则" ? "shield"
                : sp.IndexOf("唤醒", StringComparison.Ordinal) >= 0 ? "zap"
                : "info";
            string iconBrush = sp == "连接状态" ? "AttentionBrush"
                : sp.IndexOf("审批", StringComparison.Ordinal) >= 0 || sp == "安全规则" ? "CompleteBrush"
                : "MutedBrush";

            var pill = new Border
            {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 5, 9, 5)
            };
            pill.SetResourceReference(Border.BackgroundProperty, "EventBgBrush");
            pill.SetResourceReference(Border.BorderBrushProperty, "EventBorderBrush");

            var row = new DockPanel { LastChildFill = true };
            FrameworkElement glyph = UiIcons.Icon(iconName, 12.5, iconBrush, 1.85);
            glyph.Margin = new Thickness(0, 1.5, 7, 0);
            glyph.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(glyph, Dock.Left);
            row.Children.Add(glyph);

            var time = new TextBlock
            {
                Text = msg.CreatedAt.ToLocalTime().ToString("HH:mm"),
                FontSize = 10.2,
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Opacity = 0.72
            };
            time.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);

            var contentBox = new TextBox
            {
                Text = (msg.Text ?? "").Trim(),
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            contentBox.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
            contentBox.SetResourceReference(TextBoxBase.SelectionBrushProperty, "SelectionBrush");
            SurfaceMenus.AddEditorMenu(contentBox, true);
            row.Children.Add(contentBox);

            pill.Child = row;
            pill.ToolTip = sp + " · " + msg.CreatedAt.ToLocalTime().ToString("HH:mm:ss");
            return pill;
        }

        private void AddReplyActions(Action onRetry)
        {
            var actions = new WrapPanel
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 3, 0, 0)
            };
            if (onRetry != null)
            {
                retryBtn = new Button
                {
                    Content = UiIcons.Label("refresh", "重试", 11.5),
                    Padding = new Thickness(6, 1, 6, 1),
                    MinHeight = 24,
                    FontSize = 11.5,
                    ToolTip = "在此窗格重新发送原消息"
                };
                retryBtn.SetResourceReference(Button.StyleProperty, "QuietButton");
                retryBtn.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
                System.Windows.Automation.AutomationProperties.SetName(retryBtn, "重试");
                retryBtn.Click += (sender, args) => onRetry();
                actions.Children.Add(retryBtn);
            }
            actions.Children.Add(BuildCopyButton(true));
            Children.Add(actions);
        }

        public void SetRetryEnabled(bool enabled)
        {
            if (retryBtn != null) retryBtn.IsEnabled = enabled;
        }

        private void AddUserActions(Action onEdit)
        {
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 3, 0, 0)
            };
            if (!string.IsNullOrWhiteSpace(message.Text)) actions.Children.Add(BuildCopyButton(true));
            if (onEdit != null)
            {
                editBtn = new Button
                {
                    Content = UiIcons.Icon("edit", 13, "MutedBrush", 1.8),
                    MinWidth = 28,
                    MinHeight = 24,
                    Padding = new Thickness(6, 1, 6, 1),
                    ToolTip = "回退并编辑此条消息",
                    Visibility = Visibility.Collapsed
                };
                editBtn.SetResourceReference(Button.StyleProperty, "QuietButton");
                System.Windows.Automation.AutomationProperties.SetName(editBtn, "回退并编辑消息");
                editBtn.Click += (sender, args) => onEdit();
                actions.Children.Add(editBtn);
            }
            if (actions.Children.Count != 0) Children.Add(actions);
        }

        public void SetEditState(bool visible, bool enabled)
        {
            if (editBtn == null) return;
            editBtn.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            editBtn.IsEnabled = enabled;
        }

        private Button BuildCopyButton(bool labeled = false)
        {
            object copy = labeled ? UiIcons.Label("copy", "复制", 11.5, "MutedBrush")
                : UiIcons.Icon("copy", 11.5, "MutedBrush", 1.8);
            var btn = new Button
            {
                Content = copy,
                MinWidth = 22,
                MinHeight = labeled ? 24 : 20,
                Padding = new Thickness(labeled ? 6 : 3, 1, labeled ? 6 : 3, 1),
                Margin = new Thickness(labeled ? 0 : 6, 0, 0, 0),
                FontSize = 11.5,
                ToolTip = "复制此条消息",
                Opacity = labeled ? 1 : 0,
                IsHitTestVisible = labeled,
                VerticalAlignment = VerticalAlignment.Center
            };
            btn.SetResourceReference(Button.StyleProperty, "QuietButton");
            if (labeled) btn.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
            System.Windows.Automation.AutomationProperties.SetName(btn, "复制");
            btn.Click += (sender, args) =>
            {
                if (!ChatClipboard.CopyMessage(message.Text, presentation)) return;
                btn.Content = labeled ? UiIcons.Label("check", "已复制", 11.5, "CompleteBrush")
                    : UiIcons.Icon("check", 11.5, "CompleteBrush", 2.0);
                if (copyResetTimer == null)
                {
                    copyResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
                    copyResetTimer.Tick += (s2, e2) =>
                    {
                        copyResetTimer.Stop();
                        btn.Content = copy;
                    };
                }
                copyResetTimer.Stop();
                copyResetTimer.Start();
            };
            return btn;
        }

        public void SetProgressCollapsed(bool collapsed)
        {
            if (kind != BubbleKind.Progress || progressBodyHost == null) return;
            progressCollapsed = collapsed;
            progressBodyHost.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            progressChevron.Content = UiIcons.Icon(collapsed ? "chevron-right" : "chevron-down", 12, "MutedBrush", 1.9);
            UpdateProgressSummary();
            if (!collapsed && renderDirty) Render(true);
        }

        private void UpdateProgressSummary()
        {
            if (progressSummary == null) return;
            if (!progressCollapsed)
            {
                progressSummary.Visibility = Visibility.Collapsed;
                return;
            }
            string raw = (message.Text ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (raw.Length > 68) raw = raw.Substring(0, 67) + "…";
            progressSummary.Text = raw;
            progressSummary.Visibility = string.IsNullOrEmpty(raw) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateHighlight()
        {
            if (kind != BubbleKind.Standard) return;
            bool highlighted = message.IsFinalReply && !message.Acknowledged;
            speaker.SetResourceReference(TextBlock.ForegroundProperty, highlighted ? "CompleteBrush" : "MutedBrush");
            bubble.SetResourceReference(Border.BackgroundProperty, highlighted ? "FinalReplyBrush" : message.FromUser ? "BubbleBrush" : "InputBrush");
            if (highlighted)
            {
                bubble.BorderThickness = new Thickness(1);
                bubble.SetResourceReference(Border.BorderBrushProperty, "FinalReplyBorderBrush");
            }
            else if (!message.FromUser)
            {
                bubble.BorderThickness = new Thickness(1);
                bubble.SetResourceReference(Border.BorderBrushProperty, "SubtleLineBrush");
            }
            else
            {
                bubble.BorderThickness = new Thickness(0);
                bubble.ClearValue(Border.BorderBrushProperty);
            }
            if (finalAccentBar != null)
                finalAccentBar.Visibility = highlighted ? Visibility.Visible : Visibility.Collapsed;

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
            if (kind == BubbleKind.DispatchCard)
            {
                compact = compactMode;
                configured = true;
                MaxWidth = Math.Min(420, Math.Max(180, availableWidth * 0.88));
                Margin = new Thickness(0, 0, 0, compact ? 6 : 11);
                return;
            }
            if (kind == BubbleKind.SystemEvent)
            {
                compact = compactMode;
                configured = true;
                MaxWidth = Math.Min(mainPane ? 860 : 820, Math.Max(140, availableWidth));
                Margin = new Thickness(0, 0, 0, compact ? 5 : 9);
                return;
            }

            double ratio = message.FromUser ? 0.84 : 0.98;
            double width = Math.Min(mainPane ? 860 : 820, Math.Max(140, availableWidth * ratio));
            bool useNarrowTables = width < 360;
            bool reformat = !configured || compact != compactMode || narrow != useNarrowTables;
            compact = compactMode;
            narrow = useNarrowTables;
            configured = true;
            MaxWidth = width;
            Margin = new Thickness(0, 0, 0, compact ? 7 : 13);

            if (kind == BubbleKind.Progress)
            {
                Width = width;
                if (reformat) Render(true);
                FitDocument();
                return;
            }

            speaker.Margin = new Thickness(2, 0, 2, compact ? 3 : 4);
            if (!string.IsNullOrEmpty(message.ImageId)) return;
            if (finalAccentBar == null)
                bubble.Padding = compact ? new Thickness(9, 6, 9, 6) : new Thickness(12, 9, 12, 9);
            else
            {
                bubble.Padding = new Thickness(0);
                if (contentPad != null)
                    contentPad.Padding = compact ? new Thickness(9, 6, 9, 6) : new Thickness(12, 9, 12, 9);
            }
            if (reformat) Render(true);
            FitDocument();
        }

        public void Render(bool force = false, bool streamingPlain = false)
        {
            if (kind == BubbleKind.SystemEvent || kind == BubbleKind.DispatchCard || !string.IsNullOrEmpty(message.ImageId)) return;
            string source = message.Text ?? "";
            if (kind == BubbleKind.Progress && progressCollapsed)
            {
                renderDirty = true;
                UpdateProgressSummary();
                return;
            }
            if (!force && !renderDirty && shownText == source) return;
            renderDirty = false;
            shownText = source;
            bool highlighted = kind == BubbleKind.Standard && message.IsFinalReply && !message.Acknowledged;
            FlowDocument document = streamingPlain ? null : new MarkdownFlow(compact, narrow).Render(source);
            if (document == null)
            {
                var plain = presentation as TextBox;
                if (plain == null)
                {
                    plain = new TextBox { TextWrapping = TextWrapping.Wrap };
                    ApplyReaderStyle(plain);
                }
                plain.FontSize = kind == BubbleKind.Progress ? (compact ? 11.5 : 12.2) : (compact ? 12.5 : 13.5);
                plain.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : kind == BubbleKind.Progress ? "MutedBrush" : "TextBrush");
                plain.Text = source;
            }
            else
            {
                if (kind == BubbleKind.Progress) document.FontSize = compact ? 11.5 : 12.2;
                document.SetResourceReference(TextElement.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : kind == BubbleKind.Progress ? "MutedBrush" : "TextBrush");
                var rich = presentation as RichTextBox;
                if (rich == null)
                {
                    rich = new RichTextBox { IsDocumentEnabled = true };
                    ApplyReaderStyle(rich);
                }
                rich.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : kind == BubbleKind.Progress ? "MutedBrush" : "TextBrush");
                rich.Document = document;
                FitDocument();
            }
            if (kind == BubbleKind.Progress && progressCollapsed) UpdateProgressSummary();
        }

        private void FitDocument()
        {
            var rich = presentation as RichTextBox;
            if (rich == null || !configured) return;
            double horizontalChrome = kind == BubbleKind.Progress
                ? 24
                : (compact ? 22 : 28) + (finalAccentBar != null && finalAccentBar.Visibility == Visibility.Visible ? 3 : 0);
            double maxInner = Math.Max(1, MaxWidth - horizontalChrome);
            if (kind == BubbleKind.Progress)
            {
                rich.Width = maxInner;
                return;
            }
            string src = shownText ?? "";
            bool shortInline = src.Length < 64 && src.IndexOf('\n') < 0 && src.IndexOf('|') < 0 && src.IndexOf("```", StringComparison.Ordinal) < 0;
            if (shortInline)
            {
                double measured = MeasureSingleLineWidth(src, compact ? 12.5 : 13.8);
                rich.Width = Math.Min(maxInner, Math.Max(72, measured + 16));
            }
            else
            {
                rich.Width = maxInner;
            }
        }

        private double MeasureSingleLineWidth(string text, double fontSize)
        {
            try
            {
                double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                var ft = new FormattedText(
                    text,
                    CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                    fontSize,
                    Brushes.Black,
                    ppd);
                return Math.Ceiling(ft.WidthIncludingTrailingWhitespace);
            }
            catch
            {
                return text.Length * fontSize;
            }
        }

        private void ApplyReaderStyle(TextBoxBase box)
        {
            bool highlighted = kind == BubbleKind.Standard && message.IsFinalReply && !message.Acknowledged;
            box.IsReadOnly = true;
            box.IsReadOnlyCaretVisible = false;
            box.BorderThickness = new Thickness(0);
            box.Padding = new Thickness(0);
            box.Background = Brushes.Transparent;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            box.SetResourceReference(Control.ForegroundProperty, highlighted ? "FinalReplyTextBrush" : kind == BubbleKind.Progress ? "MutedBrush" : "TextBrush");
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

            if (kind == BubbleKind.Progress)
            {
                progressBodyHost.Child = box;
            }
            else if (finalAccentBar != null)
            {
                var oldParent = VisualTreeHelper.GetParent(finalAccentBar) as Panel;
                if (oldParent != null) oldParent.Children.Remove(finalAccentBar);
                if (contentPad != null) contentPad.Child = null;
                var dock = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(finalAccentBar, Dock.Left);
                dock.Children.Add(finalAccentBar);
                contentPad = new Border { Child = box, Padding = compact ? new Thickness(9, 6, 9, 6) : new Thickness(12, 9, 12, 9) };
                dock.Children.Add(contentPad);
                bubble.Child = dock;
            }
            else
            {
                bubble.Child = box;
            }
        }
    }
}
