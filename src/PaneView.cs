using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CollaborationChatPreview
{
    internal sealed class PaneView
    {
        public readonly ChatPane Data;
        public readonly Border Container;
        public readonly Border Grab;
        public readonly Button Options;
        public readonly Button ExpandButton;
        public readonly Button RuntimeButton;
        public readonly Button WorktreeButton;
        public readonly Button SettingsButton;
        public readonly Button ApprovalButton;
        public readonly Button QuotaButton;
        public readonly UniformGrid AgentChoices;
        public readonly TextBox Composer;

        private readonly ScrollViewer scroll;
        private readonly StackPanel messages;
        private readonly TextBlock placeholder;
        private readonly Button sendButton;
        private readonly Button stopButton;
        private readonly Border telemetryBar;
        private readonly TextBlock runtimeCaption;
        private readonly TextBlock worktreeCaption;
        private readonly TextBlock settingsCaption;
        private readonly TextBlock approvalCaption;
        private readonly TextBlock quotaCaption;
        private readonly DockPanel runStatusRow;
        private readonly Ellipse runStatusDot;
        private readonly TextBlock runStatusText;
        private readonly TextBlock runTimerText;
        private readonly Border activityBadge;
        private readonly TextBlock activity;
        private string currentSettingsCaption;
        private bool settingsAvailable = true;
        private readonly Func<bool> onRead;
        private readonly RowDefinition headerRow;
        private readonly Border inputArea;
        private bool compact;
        private bool busy;
        private AgentKind shownIcon;
        private ChatMessage streaming;
        private MessageBubble streamingBubble;
        private readonly DispatcherTimer streamRefresh;
        private readonly DispatcherTimer runClock;
        private readonly Stopwatch runWatch = new Stopwatch();
        private int lastToolCount;

        public PaneView(ChatPane pane, Action<PaneView, string> onMessage, Action<PaneView> onStop, Func<bool> onRead)
        {
            Data = pane;
            this.onRead = onRead;
            using (Stream layout = typeof(PaneView).Assembly.GetManifestResourceStream("Pane.xaml"))
                Container = (Border)XamlReader.Load(layout);
            Grab = Element<Border>("Grab");
            Options = Element<Button>("PaneOptions");
            ExpandButton = Element<Button>("ExpandButton");
            RuntimeButton = Element<Button>("RuntimeButton");
            runtimeCaption = Element<TextBlock>("RuntimeCaption");
            WorktreeButton = Element<Button>("WorktreeButton");
            worktreeCaption = Element<TextBlock>("WorktreeCaption");
            telemetryBar = Element<Border>("TelemetryBar");
            SettingsButton = Element<Button>("AgentSettingsButton");
            settingsCaption = Element<TextBlock>("AgentSettingsCaption");
            ApprovalButton = Element<Button>("ApprovalButton");
            approvalCaption = Element<TextBlock>("ApprovalCaption");
            QuotaButton = Element<Button>("QuotaButton");
            quotaCaption = Element<TextBlock>("QuotaCaption");
            runStatusRow = Element<DockPanel>("RunStatusRow");
            runStatusDot = Element<Ellipse>("RunStatusDot");
            runStatusText = Element<TextBlock>("RunStatusText");
            runTimerText = Element<TextBlock>("RunTimerText");
            activityBadge = Element<Border>("ActivityBadge");
            activity = Element<TextBlock>("Activity");
            currentSettingsCaption = pane.SettingsCaption;
            AgentChoices = Element<UniformGrid>("AgentChoices");
            Composer = Element<TextBox>("Composer");
            sendButton = Element<Button>("SendButton");
            stopButton = Element<Button>("StopButton");
            scroll = Element<ScrollViewer>("MessageScroll");
            messages = Element<StackPanel>("Messages");
            placeholder = Element<TextBlock>("Placeholder");
            if (Data.IsMain) placeholder.Text = "写消息…  ·  @窗格名 直接派发";
            headerRow = (RowDefinition)Container.FindName("HeaderRow");
            inputArea = Element<Border>("InputArea");
            messages.PreviewMouseWheel += (sender, args) =>
            {
                if (scroll.ScrollableHeight <= 0 || args.Delta == 0) return;
                int lines = SystemParameters.WheelScrollLines;
                double distance = lines < 0 ? scroll.ViewportHeight : lines * 16.0;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset - distance * args.Delta / 120.0);
                args.Handled = true;
            };
            streamRefresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            streamRefresh.Tick += (sender, args) =>
            {
                streamRefresh.Stop();
                if (streamingBubble != null) RefreshStream();
            };
            runClock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            runClock.Tick += (sender, args) => UpdateRunTimerText();
            Container.Unloaded += (sender, args) => { streamRefresh.Stop(); runClock.Stop(); };
            if (Data.IsMain)
            {
                Container.SetResourceReference(Border.BorderBrushProperty, "MainOutlineBrush");
                Element<Border>("PaneHeader").SetResourceReference(Border.BackgroundProperty, "MainHeaderBrush");
            }

            Composer.TextChanged += (sender, args) =>
            {
                placeholder.Visibility = Composer.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                sendButton.IsEnabled = !string.IsNullOrWhiteSpace(Composer.Text);
            };
            DataObject.AddPastingHandler(Composer, ChatClipboard.PasteOriginal);
            SurfaceMenus.AddEditorMenu(Composer);
            Composer.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
                args.Handled = true;
                Send(onMessage);
            };
            sendButton.Click += (sender, args) => Send(onMessage);
            stopButton.Click += (sender, args) => onStop(this);
            Container.SizeChanged += (sender, args) => ResizePane(args.NewSize.Height);

            foreach (ChatMessage message in Data.Messages)
                messages.Children.Add(new MessageBubble(message, Data.IsMain, onRead));
            Refresh();
            ScrollToEnd();
        }

        public static string AgentName(AgentKind agent)
        {
            return agent == AgentKind.None ? "主对话" : AgentCatalog.Get(agent).Name;
        }

        public static string PaneTitle(ChatPane pane)
        {
            if (pane == null || pane.Agent == AgentKind.None) return "主对话";
            return !string.IsNullOrWhiteSpace(pane.DisplayName) ? pane.DisplayName : AgentName(pane.Agent);
        }

        public static string NormalizeApprovalMode(string value)
        {
            if (value == "auto") return "auto";
            if (value == "bypass" || value == "never") return "bypass";
            return "manual";
        }

        public string CurrentApprovalMode()
        {
            string saved = null;
            if (Data.Preferences != null) Data.Preferences.TryGetValue("approval", out saved);
            return NormalizeApprovalMode(saved);
        }

        public string Name
        {
            get { return PaneTitle(Data); }
        }

        public string PaneId
        {
            get { return Data.Id; }
        }

        private T Element<T>(string name) where T : FrameworkElement
        {
            return (T)Container.FindName(name);
        }

        public void Refresh()
        {
            bool selected = Data.Agent != AgentKind.None;
            if (shownIcon != Data.Agent)
            {
                var icon = Element<ContentControl>("ProviderIcon");
                icon.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                icon.Content = selected ? SurfaceMenus.AgentIcon(Data.Agent, 24) : null;
                shownIcon = Data.Agent;
                currentSettingsCaption = Data.SettingsCaption;
                settingsAvailable = true;
                SetQuota(Data.LastQuotaSummary, Data.LastQuotaDetail, Data.LastQuotaLevel ?? "muted", false);
                ResetRunStatus();
            }
            Element<TextBlock>("Heading").Text = Name;
            Element<Border>("MainTag").Visibility = Data.IsMain && selected ? Visibility.Visible : Visibility.Collapsed;
            ExpandButton.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            telemetryBar.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            Element<StackPanel>("ChooseAgent").Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
            Options.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            SettingsButton.Visibility = selected && settingsAvailable ? Visibility.Visible : Visibility.Collapsed;
            RefreshWorktreeCaption();
            RefreshApprovalCaption();
            RefreshSettingsCaption();
            Element<TextBlock>("EmptyConversation").Visibility = selected && messages.Children.Count == 0 && streaming == null ? Visibility.Visible : Visibility.Collapsed;
            inputArea.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            scroll.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetExpanded(bool expanded)
        {
            ExpandButton.Content = expanded ? "⤡" : "⤢";
            ExpandButton.ToolTip = expanded ? "还原分屏布局" : "放大此窗格占满工作区";
        }

        public void RefreshWorktreeCaption()
        {
            if (Data.HasWorktree)
            {
                string shortBranch = Data.WorktreeBranch.StartsWith("baton/", StringComparison.Ordinal)
                    ? Data.WorktreeBranch.Substring("baton/".Length)
                    : Data.WorktreeBranch.StartsWith("relaypane/", StringComparison.Ordinal)
                        ? Data.WorktreeBranch.Substring("relaypane/".Length)
                        : Data.WorktreeBranch;
                worktreeCaption.Text = "🌿 " + shortBranch;
                WorktreeButton.SetResourceReference(Control.ForegroundProperty, "CompleteBrush");
                WorktreeButton.ToolTip = "已开启 Git Worktree 独立分支隔离\n分支: " + Data.WorktreeBranch
                    + "\n目录: " + Data.WorktreePath + "\n\n点击打开 Diff 审阅 / 合并 / 清理面板";
            }
            else
            {
                worktreeCaption.Text = "🌿 隔离";
                WorktreeButton.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
                WorktreeButton.ToolTip = "点击为此窗格创建独立 Git Worktree 分支，防止并发修改文件打架";
            }
        }

        public void RefreshRuntimeCaption(string sshHost, string effectiveDirectory = null, bool isCustomOverride = false)
        {
            string folder = ExtractFolderName(effectiveDirectory);
            string envPrefix = Data.UseSsh ? "🌐 SSH" : "💻 本机";
            runtimeCaption.Text = string.IsNullOrEmpty(folder) ? envPrefix : envPrefix + " · " + folder;
            RuntimeButton.SetResourceReference(Control.ForegroundProperty, Data.UseSsh || isCustomOverride ? "TransferBrush" : "MutedBrush");
            string modeNote = Data.HasWorktree ? "（Git Worktree 隔离中）"
                : isCustomOverride ? "（已手动指定专属工作区）"
                : (Data.IsMain ? "（主工作区）" : "（跟随主 Agent 工作区）");
            string pathLine = string.IsNullOrWhiteSpace(effectiveDirectory) ? "未指定项目目录（日常/默认）" : effectiveDirectory;
            RuntimeButton.ToolTip = "运行环境：" + (Data.UseSsh ? "SSH / WSL" + (string.IsNullOrWhiteSpace(sshHost) ? "" : " (" + sshHost + ")") : "本机 Windows")
                + "\n工作区：" + pathLine + " " + modeNote + "\n点击切换环境或调整此窗格的工作区目录";
        }

        private static string ExtractFolderName(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return null;
            string trimmed = directory.TrimEnd('\\', '/');
            int slash = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
            string name = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
            if (string.IsNullOrWhiteSpace(name)) return null;
            return name.Length > 15 ? name.Substring(0, 14) + "…" : name;
        }

        public void RefreshApprovalCaption()
        {
            string mode = CurrentApprovalMode();
            if (mode == "bypass")
            {
                approvalCaption.Text = "免审";
                ApprovalButton.SetResourceReference(Control.ForegroundProperty, "AttentionBrush");
                ApprovalButton.ToolTip = "审批模式：无需审批（所有工具与命令自动放行）\n点击切换";
            }
            else if (mode == "auto")
            {
                approvalCaption.Text = "自动审";
                ApprovalButton.SetResourceReference(Control.ForegroundProperty, "CompleteBrush");
                bool nativeAuto = Data.Agent == AgentKind.Codex || Data.Agent == AgentKind.Antigravity || Data.Agent == AgentKind.WorkBuddy;
                ApprovalButton.ToolTip = nativeAuto
                    ? "审批模式：自动审批（使用该 Harness 自带的原生自动审批模式）\n点击切换"
                    : "审批模式：自动审批（此工具无原生自动审批档位，按其默认策略运行）\n点击切换";
            }
            else
            {
                approvalCaption.Text = Data.IsMain ? "由我审" : "主代审";
                ApprovalButton.SetResourceReference(Control.ForegroundProperty, "TransferBrush");
                ApprovalButton.ToolTip = Data.IsMain
                    ? "审批模式：由我审批（主 Agent 敏感操作弹窗由你确认）\n点击切换"
                    : "审批模式：由我审批（副 Agent 敏感操作转交主 Agent 独立审阅，异常时降级弹窗由你兜底）\n点击切换";
            }
        }

        private void Send(Action<PaneView, string> onMessage)
        {
            string text = Composer.Text;
            if (Data.Agent == AgentKind.None || string.IsNullOrWhiteSpace(text)) return;
            onMessage(this, text);
        }

        public void AddMessage(ChatMessage message)
        {
            bool follow = message.FromUser || AtEnd();
            Data.Messages.Add(message);
            messages.Children.Add(new MessageBubble(message, Data.IsMain, onRead));
            Refresh();
            ResizeMessages();
            if (follow) ScrollToEnd();
        }

        public void SetBusy(bool value)
        {
            busy = value;
            sendButton.Content = busy ? "追加" : "发送";
            sendButton.IsEnabled = !string.IsNullOrWhiteSpace(Composer.Text);
            sendButton.ToolTip = busy ? "追加消息 (Enter) · 换行 (Shift+Enter)" : "发送 (Enter) · 换行 (Shift+Enter)";
            stopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            SettingsButton.IsEnabled = !busy;
            ApprovalButton.IsEnabled = !busy;
            RuntimeButton.IsEnabled = !busy;
            WorktreeButton.IsEnabled = !busy || Data.HasWorktree;
            RefreshSettingsCaption();
        }

        public void SetSettingsCaption(string value)
        {
            currentSettingsCaption = value;
            RefreshSettingsCaption();
        }

        public void SetSettingsAvailability(bool value)
        {
            settingsAvailable = value;
            SettingsButton.Visibility = value && Data.Agent != AgentKind.None ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetQuota(string summary, string detail, string level, bool remember = true)
        {
            quotaCaption.Text = string.IsNullOrWhiteSpace(summary) ? "额度: 待连接" : summary;
            string brush = level == "warn" ? "AttentionBrush" : level == "ok" ? "CompleteBrush" : "MutedBrush";
            QuotaButton.SetResourceReference(Control.ForegroundProperty, brush);
            QuotaButton.ToolTip = string.IsNullOrWhiteSpace(detail)
                ? "点击刷新此 Harness 的模型与额度信息"
                : detail + "\n\n(点击刷新)";
            if (remember && !string.IsNullOrWhiteSpace(summary) && summary != "检测中…" && summary != "刷新中…")
            {
                Data.LastQuotaSummary = summary;
                Data.LastQuotaDetail = detail;
                Data.LastQuotaLevel = level;
            }
        }

        public void ResetRunStatus()
        {
            runClock.Stop();
            runWatch.Reset();
            lastToolCount = 0;
            runStatusText.Text = "就绪";
            runTimerText.Text = "";
            runStatusRow.ToolTip = "当前空闲，等待任务。";
            runStatusDot.SetResourceReference(Shape.FillProperty, "MutedBrush");
            runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        }

        public void StartRunStatus(string label = "连接并准备中…")
        {
            lastToolCount = 0;
            runWatch.Restart();
            runClock.Start();
            runStatusText.Text = label;
            runStatusRow.ToolTip = label;
            runStatusDot.SetResourceReference(Shape.FillProperty, "TransferBrush");
            runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TransferBrush");
            UpdateRunTimerText();
        }

        public void UpdateLiveStatus(string label, int toolCount, string detail)
        {
            if (toolCount > lastToolCount) lastToolCount = toolCount;
            if (!string.IsNullOrWhiteSpace(label)) runStatusText.Text = label;
            if (!string.IsNullOrWhiteSpace(detail)) runStatusRow.ToolTip = detail;
            runStatusDot.SetResourceReference(Shape.FillProperty, "TransferBrush");
            runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TransferBrush");
            UpdateRunTimerText();
        }

        public void FinishRunStatus(bool success, bool cancelled, string errorDetail = null)
        {
            runClock.Stop();
            runWatch.Stop();
            string elapsed = FormatElapsed(runWatch.Elapsed);
            string steps = lastToolCount > 0 ? string.Format(" · {0} 次工具", lastToolCount) : "";
            if (success)
            {
                runStatusText.Text = "本轮完成" + steps;
                runStatusDot.SetResourceReference(Shape.FillProperty, "CompleteBrush");
                runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "CompleteBrush");
            }
            else if (cancelled)
            {
                runStatusText.Text = "已停止" + steps;
                runStatusDot.SetResourceReference(Shape.FillProperty, "AttentionBrush");
                runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
            }
            else
            {
                runStatusText.Text = "运行失败";
                if (!string.IsNullOrWhiteSpace(errorDetail)) runStatusRow.ToolTip = errorDetail;
                runStatusDot.SetResourceReference(Shape.FillProperty, "AttentionBrush");
                runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
            }
            runTimerText.Text = elapsed;
        }

        private void UpdateRunTimerText()
        {
            if (!runWatch.IsRunning) return;
            string elapsed = FormatElapsed(runWatch.Elapsed);
            runTimerText.Text = lastToolCount > 0 ? string.Format("{0} · {1}步", elapsed, lastToolCount) : elapsed;
        }

        private static string FormatElapsed(TimeSpan span)
        {
            int seconds = Math.Max(0, (int)Math.Floor(span.TotalSeconds));
            if (seconds < 60) return seconds + "s";
            return (seconds / 60) + "m" + (seconds % 60).ToString("00") + "s";
        }

        private void RefreshSettingsCaption()
        {
            settingsCaption.Text = string.IsNullOrEmpty(currentSettingsCaption) ? "模型: 默认" : currentSettingsCaption;
            SettingsButton.ToolTip = busy ? "本轮结束后可以调整模型与权限设置" :
                string.IsNullOrEmpty(currentSettingsCaption) ? "点击选择模型、思考强度、模式与权限" : currentSettingsCaption + "\n(点击切换)";
        }

        public void SetActivity(string text, string brush, string detail = null)
        {
            activity.Text = text ?? "";
            activityBadge.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
            activity.SetResourceReference(TextBlock.ForegroundProperty, brush);
            activityBadge.ToolTip = detail;
        }

        public void SetStream(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (streaming == null)
            {
                bool follow = AtEnd();
                streaming = new ChatMessage { Speaker = Name + " · 进展", Text = text, CreatedAt = DateTime.UtcNow };
                streamingBubble = new MessageBubble(streaming, Data.IsMain, onRead);
                messages.Children.Add(streamingBubble);
                Refresh();
                ResizeMessages();
                if (follow) ScrollToEnd();
            }
            streaming.Text = text;
            if (!streamRefresh.IsEnabled) streamRefresh.Start();
        }

        public void FinishStream(string text, bool success, string progress = null)
        {
            DateTime started = streaming == null ? DateTime.UtcNow : streaming.CreatedAt;
            if (streamingBubble != null)
            {
                streamRefresh.Stop();
                if (success) messages.Children.Remove(streamingBubble);
                else
                {
                    RefreshStream();
                    Data.Messages.Add(streaming);
                }
                streaming = null;
                streamingBubble = null;
            }
            if (!success) return;
            if (!string.IsNullOrWhiteSpace(progress))
                AddMessage(new ChatMessage { Speaker = Name + " · 进展", Text = progress, CreatedAt = started });
            if (!string.IsNullOrEmpty(text))
                AddMessage(new ChatMessage { Speaker = Name, Text = text, CreatedAt = DateTime.UtcNow, IsFinalReply = Data.IsMain });
        }

        private void RefreshStream()
        {
            bool follow = AtEnd();
            streamingBubble.Render();
            if (follow) ScrollToEnd();
        }

        private bool AtEnd()
        {
            return scroll.ScrollableHeight - scroll.VerticalOffset <= 4;
        }

        internal void ScrollToEnd()
        {
            Container.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => scroll.ScrollToEnd()));
        }

        private void ResizePane(double height)
        {
            bool useCompactLayout = height < 230;
            if (compact != useCompactLayout)
            {
                compact = useCompactLayout;
                headerRow.Height = new GridLength(compact ? 35 : 42);
                inputArea.Margin = compact ? new Thickness(6, 3, 6, 6) : new Thickness(10, 4, 10, 10);
                inputArea.Padding = new Thickness(compact ? 2 : 4);
                messages.Margin = compact ? new Thickness(8, 6, 8, 2) : new Thickness(15, 13, 15, 6);
                Composer.MinHeight = compact ? 28 : 38;
                Composer.Padding = compact ? new Thickness(6, 4, 3, 4) : new Thickness(9, 8, 4, 7);
                sendButton.MinHeight = compact ? 26 : 32;
                ScrollToEnd();
            }
            bool narrow = Container.ActualWidth > 0 && Container.ActualWidth < 240;
            stopButton.Content = narrow ? "■" : "停止";
            stopButton.MinWidth = narrow ? 26 : 46;
            stopButton.MinHeight = sendButton.MinHeight;
            Composer.MaxHeight = Math.Max(Composer.MinHeight, Math.Min(compact ? 56 : 110, height * 0.34));
            ResizeMessages();
        }

        private void ResizeMessages()
        {
            double available = Math.Max(120, Container.ActualWidth - (compact ? 24 : 38));
            foreach (MessageBubble group in messages.Children) group.Configure(available, compact);
        }
    }
}
