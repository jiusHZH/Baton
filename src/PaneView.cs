using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CollaborationChatPreview
{
    internal sealed class PaneView
    {
        public readonly ChatPane Data;
        public readonly Border Container;
        public readonly Border Header;
        public readonly Border Grab;
        public readonly Button Options;
        public readonly Button CloseButton;
        public readonly Button ExpandButton;
        public readonly Button FoldButton;
        public readonly Button RuntimeButton;
        public readonly Button WorktreeButton;
        public readonly Button SettingsButton;
        public readonly Button ApprovalButton;
        public readonly Button QuotaButton;
        public readonly UniformGrid AgentChoices;
        public readonly TextBox Composer;

        public Action<PaneView> OnRenameRequested;
        public Action<PaneView> OnFoldToggled;

        private readonly ScrollViewer scroll;
        private readonly StackPanel messages;
        private readonly Border collapsedSummary;
        private readonly TextBlock collapsedStatusLine;
        private readonly TextBlock collapsedPreviewLine;
        private readonly TextBlock collapsedMetaLine;
        private readonly TextBlock placeholder;
        private readonly Button sendButton;
        private readonly Button stopButton;
        private readonly Border telemetryBar;
        private readonly ContentControl runtimeIconHost;
        private readonly ContentControl worktreeIconHost;
        private readonly ContentControl settingsIconHost;
        private readonly ContentControl approvalIconHost;
        private readonly ContentControl quotaIconHost;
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
        private bool isCollapsed;
        private bool showFoldButton;
        private bool isActiveFocus;
        private bool singlePaneMode;
        private bool consumeWheelInCanvas;
        private AgentKind shownIcon;
        private ChatMessage streaming;
        private MessageBubble streamingBubble;
        private readonly ReplyStream previewReply = new ReplyStream();
        private readonly ReplyStream progressReply = new ReplyStream();
        private readonly ReplyStream finalReply = new ReplyStream();
        private readonly DispatcherTimer streamRefresh;
        private readonly DispatcherTimer runClock;
        private readonly DispatcherTimer resizeDebounce;
        private readonly Stopwatch runWatch = new Stopwatch();
        private int lastToolCount;

        public bool IsCollapsed { get { return isCollapsed; } }
        public bool IsBusy { get { return busy; } }
        public int LastToolCount { get { return lastToolCount; } }
        public TimeSpan RunElapsed { get { return runWatch.Elapsed; } }
        public string CurrentRunStatus { get { return runStatusText.Text; } }

        public PaneView(ChatPane pane, Action<PaneView, string> onMessage, Action<PaneView> onStop, Func<bool> onRead)
        {
            Data = pane;
            this.onRead = onRead;
            using (Stream layout = typeof(PaneView).Assembly.GetManifestResourceStream("Pane.xaml"))
                Container = (Border)XamlReader.Load(layout);
            Header = Element<Border>("PaneHeader");
            Grab = Element<Border>("Grab");
            Options = Element<Button>("PaneOptions");
            CloseButton = Element<Button>("ClosePaneButton");
            ExpandButton = Element<Button>("ExpandButton");
            FoldButton = Element<Button>("FoldButton");
            RuntimeButton = Element<Button>("RuntimeButton");
            runtimeIconHost = Element<ContentControl>("RuntimeIconHost");
            runtimeCaption = Element<TextBlock>("RuntimeCaption");
            WorktreeButton = Element<Button>("WorktreeButton");
            worktreeIconHost = Element<ContentControl>("WorktreeIconHost");
            worktreeCaption = Element<TextBlock>("WorktreeCaption");
            telemetryBar = Element<Border>("TelemetryBar");
            SettingsButton = Element<Button>("AgentSettingsButton");
            settingsIconHost = Element<ContentControl>("SettingsIconHost");
            settingsCaption = Element<TextBlock>("AgentSettingsCaption");
            ApprovalButton = Element<Button>("ApprovalButton");
            approvalIconHost = Element<ContentControl>("ApprovalIconHost");
            approvalCaption = Element<TextBlock>("ApprovalCaption");
            QuotaButton = Element<Button>("QuotaButton");
            quotaIconHost = Element<ContentControl>("QuotaIconHost");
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
            collapsedSummary = Element<Border>("CollapsedSummary");
            collapsedStatusLine = Element<TextBlock>("CollapsedStatusLine");
            collapsedPreviewLine = Element<TextBlock>("CollapsedPreviewLine");
            collapsedMetaLine = Element<TextBlock>("CollapsedMetaLine");
            placeholder = Element<TextBlock>("Placeholder");
            if (Data.IsMain) placeholder.Text = "写消息…  ·  @窗格名 直接派发";
            headerRow = (RowDefinition)Container.FindName("HeaderRow");
            inputArea = Element<Border>("InputArea");

            Options.Content = UiIcons.Icon("more", 14, null, 2.0);
            CloseButton.Content = UiIcons.Icon("close", 12.5, null, 1.9);
            ExpandButton.Content = UiIcons.Icon("expand", 13, null, 1.8);
            FoldButton.Content = UiIcons.Icon("chevron-up", 13, null, 1.9);
            runtimeIconHost.Content = UiIcons.Icon("monitor", 12, null, 1.8);
            worktreeIconHost.Content = UiIcons.Icon("branch", 12, null, 1.8);
            settingsIconHost.Content = UiIcons.Icon("cpu", 12, null, 1.8);
            approvalIconHost.Content = UiIcons.Icon("shield", 12, null, 1.8);
            quotaIconHost.Content = UiIcons.Icon("gauge", 12, null, 1.8);

            Grab.MouseLeftButtonDown += (sender, args) =>
            {
                if (args.ClickCount == 2 && Data.Agent != AgentKind.None && OnRenameRequested != null)
                {
                    args.Handled = true;
                    OnRenameRequested(this);
                }
            };
            FoldButton.Click += (sender, args) =>
            {
                if (OnFoldToggled != null) OnFoldToggled(this);
            };

            messages.PreviewMouseWheel += (sender, args) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
                if (args.Delta == 0) return;
                if (scroll.ScrollableHeight > 0)
                {
                    int lines = SystemParameters.WheelScrollLines;
                    double distance = lines < 0 ? scroll.ViewportHeight : lines * 16.0;
                    scroll.ScrollToVerticalOffset(scroll.VerticalOffset - distance * args.Delta / 120.0);
                    args.Handled = true;
                }
                else if (consumeWheelInCanvas)
                {
                    args.Handled = true;
                }
            };

            streamRefresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            streamRefresh.Tick += (sender, args) =>
            {
                streamRefresh.Stop();
                if (streamingBubble != null) RefreshStream();
            };
            runClock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            runClock.Tick += (sender, args) => UpdateRunTimerText();
            resizeDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(75) };
            resizeDebounce.Tick += (sender, args) =>
            {
                resizeDebounce.Stop();
                ResizeMessages();
            };

            Container.Unloaded += (sender, args) => { streamRefresh.Stop(); runClock.Stop(); };
            Container.Loaded += (sender, args) =>
            {
                if (runWatch.IsRunning && !runClock.IsEnabled) runClock.Start();
                if (streamingBubble != null) RefreshStream();
            };

            if (Data.IsMain)
            {
                Element<Border>("PaneHeader").SetResourceReference(Border.BackgroundProperty, "MainHeaderBrush");
            }
            UpdateBorderFocusStyle();

            Composer.TextChanged += (sender, args) =>
            {
                placeholder.Visibility = Composer.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                sendButton.IsEnabled = !string.IsNullOrWhiteSpace(Composer.Text);
            };
            Composer.GotKeyboardFocus += (sender, args) =>
            {
                inputArea.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                SetActiveFocus(true);
            };
            Composer.LostKeyboardFocus += (sender, args) =>
            {
                inputArea.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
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

        public void SetSinglePaneMode(bool single)
        {
            if (singlePaneMode == single) return;
            singlePaneMode = single;
            messages.MaxWidth = single ? 860 : double.PositiveInfinity;
            messages.HorizontalAlignment = single ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            inputArea.MaxWidth = single ? 860 : double.PositiveInfinity;
            inputArea.HorizontalAlignment = single ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            ResizeMessages();
        }

        public void SetCanvasInteraction(bool inCanvas, bool allowFold, bool consumeScrollWheel)
        {
            showFoldButton = inCanvas && allowFold;
            consumeWheelInCanvas = inCanvas && consumeScrollWheel;
            FoldButton.Visibility = showFoldButton && Data.Agent != AgentKind.None ? Visibility.Visible : Visibility.Collapsed;
        }

        public void SetCollapsedView(bool collapsed)
        {
            isCollapsed = collapsed;
            FoldButton.Content = UiIcons.Icon(collapsed ? "chevron-down" : "chevron-up", 13, null, 1.9);
            FoldButton.ToolTip = collapsed ? "展开完整对话卡片" : "折叠为精简摘要卡";
            Refresh();
            UpdateCollapsedSummary();
        }

        public void SetActiveFocus(bool active)
        {
            if (isActiveFocus == active) return;
            isActiveFocus = active;
            UpdateBorderFocusStyle();
        }

        private void UpdateBorderFocusStyle()
        {
            if (isActiveFocus)
            {
                Container.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                Container.BorderThickness = new Thickness(Data.IsMain ? 1.5 : 1.35);
            }
            else if (Data.IsMain)
            {
                Container.SetResourceReference(Border.BorderBrushProperty, "MainOutlineBrush");
                Container.BorderThickness = new Thickness(1);
            }
            else
            {
                Container.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                Container.BorderThickness = new Thickness(1);
            }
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
            FoldButton.Visibility = selected && showFoldButton ? Visibility.Visible : Visibility.Collapsed;
            telemetryBar.Visibility = selected && !isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Element<StackPanel>("ChooseAgent").Visibility = selected ? Visibility.Collapsed : Visibility.Visible;
            Options.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
            CloseButton.Visibility = selected && !Data.IsMain ? Visibility.Visible : Visibility.Collapsed;
            SettingsButton.Visibility = selected && settingsAvailable ? Visibility.Visible : Visibility.Collapsed;
            RefreshWorktreeCaption();
            RefreshApprovalCaption();
            RefreshSettingsCaption();
            collapsedSummary.Visibility = selected && isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            Element<StackPanel>("EmptyConversation").Visibility = selected && !isCollapsed && messages.Children.Count == 0 && streaming == null ? Visibility.Visible : Visibility.Collapsed;
            inputArea.Visibility = selected && !isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            scroll.Visibility = selected && !isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            if (selected && isCollapsed) UpdateCollapsedSummary();
        }

        public void UpdateCollapsedSummary()
        {
            if (!isCollapsed) return;
            string statusLine = string.IsNullOrWhiteSpace(runStatusText.Text) ? "就绪" : runStatusText.Text;
            if (!string.IsNullOrWhiteSpace(runTimerText.Text)) statusLine += " · " + runTimerText.Text;
            collapsedStatusLine.Text = statusLine;

            string preview = "暂无对话消息";
            if (streaming != null && !string.IsNullOrWhiteSpace(streaming.Text))
                preview = streaming.Text.Trim();
            else if (Data.Messages != null && Data.Messages.Count > 0)
            {
                for (int i = Data.Messages.Count - 1; i >= 0; i--)
                {
                    if (!string.IsNullOrWhiteSpace(Data.Messages[i].Text))
                    {
                        preview = Data.Messages[i].Text.Trim();
                        break;
                    }
                }
            }
            preview = preview.Replace('\r', ' ').Replace('\n', ' ');
            if (preview.Length > 96) preview = preview.Substring(0, 95) + "…";
            collapsedPreviewLine.Text = preview;

            string meta = runtimeCaption.Text;
            if (Data.HasWorktree) meta += "  ·  " + worktreeCaption.Text;
            if (!string.IsNullOrWhiteSpace(currentSettingsCaption)) meta += "  ·  " + currentSettingsCaption;
            collapsedMetaLine.Text = meta;
        }

        public void SetExpanded(bool expanded)
        {
            ExpandButton.Content = UiIcons.Icon(expanded ? "collapse" : "expand", 13, null, 1.8);
            ExpandButton.ToolTip = expanded ? "还原工作区视图 (Esc)" : "放大此窗格占满工作区";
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
                worktreeCaption.Text = shortBranch;
                WorktreeButton.SetResourceReference(Control.ForegroundProperty, "CompleteBrush");
                WorktreeButton.ToolTip = "已开启 Git Worktree 独立分支隔离\n分支: " + Data.WorktreeBranch
                    + "\n目录: " + Data.WorktreePath + "\n\n点击打开 Diff 审阅 / 合并 / 清理面板";
            }
            else
            {
                worktreeCaption.Text = "隔离";
                WorktreeButton.SetResourceReference(Control.ForegroundProperty, "MutedBrush");
                WorktreeButton.ToolTip = "点击为此窗格创建独立 Git Worktree 分支，防止并发修改文件打架";
            }
            if (isCollapsed) UpdateCollapsedSummary();
        }

        public void RefreshRuntimeCaption(string sshHost, string effectiveDirectory = null, bool isCustomOverride = false)
        {
            string folder = ExtractFolderName(effectiveDirectory);
            string envPrefix = Data.UseSsh ? "SSH" : "本机";
            runtimeIconHost.Content = UiIcons.Icon(Data.UseSsh ? "globe" : "monitor", 12, null, 1.8);
            runtimeCaption.Text = string.IsNullOrEmpty(folder) ? envPrefix : envPrefix + " · " + folder;
            RuntimeButton.SetResourceReference(Control.ForegroundProperty, Data.UseSsh || isCustomOverride ? "TransferBrush" : "MutedBrush");
            string modeNote = Data.HasWorktree ? "（Git Worktree 隔离中）"
                : isCustomOverride ? "（已手动指定专属工作区）"
                : (Data.IsMain ? "（主工作区）" : "（跟随主 Agent 工作区）");
            string pathLine = string.IsNullOrWhiteSpace(effectiveDirectory) ? "未指定项目目录（日常/默认）" : effectiveDirectory;
            RuntimeButton.ToolTip = "运行环境：" + (Data.UseSsh ? "SSH / WSL" + (string.IsNullOrWhiteSpace(sshHost) ? "" : " (" + sshHost + ")") : "本机 Windows")
                + "\n工作区：" + pathLine + " " + modeNote + "\n点击切换环境或调整此窗格的工作区目录";
            if (isCollapsed) UpdateCollapsedSummary();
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
            WorktreeButton.IsEnabled = !busy;
            RefreshSettingsCaption();
        }

        public void SetSettingsCaption(string value)
        {
            currentSettingsCaption = value;
            RefreshSettingsCaption();
            if (isCollapsed) UpdateCollapsedSummary();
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

        private void SetDotPulse(bool pulsing)
        {
            if (pulsing)
            {
                var anim = new DoubleAnimation(1.0, 0.28, new Duration(TimeSpan.FromMilliseconds(850)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                Timeline.SetDesiredFrameRate(anim, 24);
                runStatusDot.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            else
            {
                runStatusDot.BeginAnimation(UIElement.OpacityProperty, null);
                runStatusDot.Opacity = 1.0;
            }
        }

        public void ResetRunStatus()
        {
            runClock.Stop();
            runWatch.Reset();
            SetDotPulse(false);
            lastToolCount = 0;
            runStatusText.Text = "就绪";
            runTimerText.Text = "";
            runStatusRow.ToolTip = "当前空闲，等待任务。";
            runStatusDot.SetResourceReference(Shape.FillProperty, "CompleteBrush");
            runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "CompleteBrush");
            if (isCollapsed) UpdateCollapsedSummary();
        }

        public void StartRunStatus(string label = "连接并准备中…")
        {
            lastToolCount = 0;
            runWatch.Restart();
            runClock.Start();
            SetDotPulse(true);
            runStatusText.Text = label;
            runStatusRow.ToolTip = label;
            runStatusDot.SetResourceReference(Shape.FillProperty, "AttentionBrush");
            runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
            UpdateRunTimerText();
        }

        public void UpdateLiveStatus(string label, int toolCount, string detail)
        {
            if (toolCount > lastToolCount) lastToolCount = toolCount;
            if (!string.IsNullOrWhiteSpace(label)) runStatusText.Text = label;
            if (!string.IsNullOrWhiteSpace(detail)) runStatusRow.ToolTip = detail;
            runStatusDot.SetResourceReference(Shape.FillProperty, "AttentionBrush");
            runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
            UpdateRunTimerText();
        }

        public void FinishRunStatus(bool success, bool cancelled, string errorDetail = null)
        {
            runClock.Stop();
            runWatch.Stop();
            SetDotPulse(false);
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
                runStatusDot.SetResourceReference(Shape.FillProperty, "MutedBrush");
                runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            }
            else
            {
                bool isTimeout = !string.IsNullOrWhiteSpace(errorDetail) && errorDetail.IndexOf("超时", StringComparison.Ordinal) >= 0;
                runStatusText.Text = (isTimeout ? "运行超时" : "运行失败") + steps;
                if (!string.IsNullOrWhiteSpace(errorDetail)) runStatusRow.ToolTip = errorDetail;
                runStatusDot.SetResourceReference(Shape.FillProperty, "ErrorBrush");
                runStatusText.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
            }
            runTimerText.Text = elapsed;
            if (isCollapsed) UpdateCollapsedSummary();
        }

        private void UpdateRunTimerText()
        {
            if (!runWatch.IsRunning) return;
            string elapsed = FormatElapsed(runWatch.Elapsed);
            runTimerText.Text = lastToolCount > 0 ? string.Format("{0} · {1}步", elapsed, lastToolCount) : elapsed;
            if (isCollapsed) UpdateCollapsedSummary();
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

        private sealed class ReplyStream
        {
            public readonly System.Text.StringBuilder Text = new System.Text.StringBuilder();
            public int NextSequence;

            public void Clear()
            {
                Text.Clear();
                NextSequence = 0;
            }
        }

        public void BeginReplyStream()
        {
            if (streamingBubble != null) FinishStream(false);
            else ClearReplyStreams();
        }

        public bool AppendReplyDelta(string channel, int sequence, string delta)
        {
            ReplyStream target;
            switch (channel)
            {
                case "preview": target = previewReply; break;
                case "progress": target = progressReply; break;
                case "final": target = finalReply; break;
                default: return false;
            }
            if (delta == null || sequence < 0 || sequence > target.NextSequence) return false;
            if (sequence < target.NextSequence) return true;
            target.Text.Append(delta);
            target.NextSequence++;
            if (target != previewReply || delta.Length == 0) return true;
            if (streaming == null)
            {
                bool follow = AtEnd();
                streaming = new ChatMessage { Speaker = Name + " · 进展", Text = delta, CreatedAt = DateTime.UtcNow };
                streamingBubble = new MessageBubble(streaming, Data.IsMain, onRead);
                messages.Children.Add(streamingBubble);
                Refresh();
                ResizeMessages();
                if (follow) ScrollToEnd();
            }
            if (!streamRefresh.IsEnabled) streamRefresh.Start();
            return true;
        }

        public void FinishStream(bool success)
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
            else if (!success && (progressReply.Text.Length != 0 || finalReply.Text.Length != 0))
            {
                string partial = progressReply.Text.Length != 0 ? progressReply.Text.ToString() : finalReply.Text.ToString();
                AddMessage(new ChatMessage { Speaker = Name + " · 进展", Text = partial, CreatedAt = started });
            }
            if (success)
            {
                string progress = progressReply.Text.ToString();
                if (!string.IsNullOrWhiteSpace(progress))
                    AddMessage(new ChatMessage { Speaker = Name + " · 进展", Text = progress, CreatedAt = started });
                if (finalReply.Text.Length != 0)
                    AddMessage(new ChatMessage { Speaker = Name, Text = finalReply.Text.ToString(), CreatedAt = DateTime.UtcNow, IsFinalReply = Data.IsMain });
            }
            ClearReplyStreams();
        }

        private void ClearReplyStreams()
        {
            previewReply.Clear();
            progressReply.Clear();
            finalReply.Clear();
        }

        private void RefreshStream()
        {
            bool follow = AtEnd();
            streaming.Text = previewReply.Text.ToString();
            streamingBubble.Render();
            if (isCollapsed) UpdateCollapsedSummary();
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
                inputArea.Margin = compact ? new Thickness(6, 3, 6, 6) : new Thickness(12, 4, 12, 12);
                inputArea.Padding = new Thickness(compact ? 2 : 4);
                messages.Margin = compact ? new Thickness(8, 6, 8, 2) : new Thickness(16, 14, 16, 8);
                Composer.MinHeight = compact ? 28 : 38;
                Composer.Padding = compact ? new Thickness(6, 4, 3, 4) : new Thickness(9, 8, 4, 7);
                placeholder.Margin = compact ? new Thickness(8, 5, 4, 0) : new Thickness(11, 9, 4, 0);
                sendButton.MinHeight = compact ? 26 : 32;
                ScrollToEnd();
            }
            bool narrow = Container.ActualWidth > 0 && Container.ActualWidth < 240;
            stopButton.Content = narrow ? (object)UiIcons.Icon("stop", 11, null, 2.0) : "停止";
            stopButton.MinWidth = narrow ? 28 : 46;
            stopButton.MinHeight = sendButton.MinHeight;
            Composer.MaxHeight = Math.Max(Composer.MinHeight, Math.Min(compact ? 56 : 116, height * 0.34));
            if (!resizeDebounce.IsEnabled) resizeDebounce.Start();
            else { resizeDebounce.Stop(); resizeDebounce.Start(); }
        }

        internal void ResizeMessages()
        {
            if (isCollapsed) return;
            double hostWidth = Container.ActualWidth > 0 ? Container.ActualWidth : (double.IsNaN(Container.Width) ? 500 : Container.Width);
            double effectiveWidth = singlePaneMode ? Math.Min(hostWidth, 860) : hostWidth;
            double available = Math.Max(120, effectiveWidth - (compact ? 24 : 38));
            foreach (MessageBubble group in messages.Children) group.Configure(available, compact);
        }
    }
}
