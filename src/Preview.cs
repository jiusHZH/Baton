using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CollaborationChatPreview
{
    internal static class Preview
    {
        [STAThread]
        private static void Main()
        {
            bool firstInstance;
            using (var singleInstance = new Mutex(true, @"Local\Baton", out firstInstance))
            {
                if (!firstInstance)
                {
                    MessageBox.Show("Baton 已经打开。", "Baton", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                EmbeddedLibraries.Initialize();
                AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
                string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string dataDir = Path.Combine(localData, "Baton");
                MigrateLegacyHistoryIfNeeded(Path.Combine(localData, "RelayPaneCustom"), dataDir);
                var store = new StateStore(dataDir);
                new Application().Run(new ChatWindow(store));
            }
        }

        private static void MigrateLegacyHistoryIfNeeded(string legacyDir, string targetDir)
        {
            try
            {
                string targetHistory = Path.Combine(targetDir, "history.json");
                string legacyHistory = Path.Combine(legacyDir, "history.json");
                if (File.Exists(targetHistory) || !File.Exists(legacyHistory)) return;
                Directory.CreateDirectory(targetDir);
                File.Copy(legacyHistory, targetHistory, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed partial class ChatWindow : Window
    {
        private static readonly AgentKind[] Agents = AgentCatalog.All.Select(entry => entry.Kind).ToArray();
        private const int PaneLimit = 9;

        private readonly StateStore store;
        private readonly ChatState state;
        private readonly bool stateLoadBlocked;
        private readonly string stateLoadWarning;
        private readonly DispatcherTimer persistTimer;
        private readonly object persistQueueLock = new object();
        private Task persistQueue = Task.FromResult(0);
        private bool persistDirty;
        private bool stateWarnedBlocked;
        private readonly Grid view;
        private readonly Grid stageHost;
        private readonly TextBlock status;
        private readonly System.Windows.Shapes.Ellipse globalStatusDot;
        private readonly TextBlock paneCount;
        private readonly Button historyButton;
        private readonly Button newButton;
        private readonly Button conversationTitleButton;
        private readonly TextBlock conversationTitleText;
        private readonly Button themeButton;
        private readonly Button addButton;
        private readonly Border layoutSegmented;
        private readonly Button splitModeButton;
        private readonly Button canvasModeButton;
        private readonly StackPanel historyList;
        private readonly Grid historyLayer;
        private readonly Border historyBackdrop;
        private readonly TranslateTransform historySlide;
        private readonly TextBox historySearchBox;
        private readonly TextBlock historySearchPlaceholder;
        private readonly Grid transitionOverlay;
        private readonly RotateTransform transitionSpinnerRotate;
        private readonly TextBlock transitionLabel;
        private readonly StackPanel toastHost;
        private int transitionToken;
        private bool compactTopBar;
        private bool topBarDensityInitialized;
        private bool globalDotPulsing;
        private DispatcherTimer historySearchDebounce;
        private NodeCanvasWorkspace nodeCanvas;
        private bool showArchivedHistory;
        private readonly Dictionary<ChatPane, PaneView> views = new Dictionary<ChatPane, PaneView>();
        private List<ChatPane> visiblePanes = new List<ChatPane>();
        private Conversation workspace;
        private ChatPane activePane;
        private ChatPane focusedPane;
        private bool darkTheme;

        public ChatWindow(StateStore store)
        {
            EmbeddedLibraries.Initialize();
            this.store = store;
            state = store.Load(out stateLoadWarning, out stateLoadBlocked);
            persistTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            persistTimer.Tick += (sender, args) =>
            {
                persistTimer.Stop();
                if (persistDirty) Persist(true);
            };
            Title = "Baton";
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            FontSize = 13;
            MinWidth = 640;
            MinHeight = 460;
            Width = Math.Max(MinWidth, Math.Min(1320, SystemParameters.WorkArea.Width - 36));
            Height = Math.Max(MinHeight, Math.Min(860, SystemParameters.WorkArea.Height - 36));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SetResourceReference(BackgroundProperty, "StageBrush");

            var assembly = typeof(ChatWindow).Assembly;
            using (Stream iconStream = assembly.GetManifestResourceStream("Baton.ico"))
            {
                var decoder = new IconBitmapDecoder(iconStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                Icon = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault() ?? decoder.Frames[0];
            }
            using (Stream layout = assembly.GetManifestResourceStream("Preview.xaml"))
                view = (Grid)XamlReader.Load(layout);
            Content = view;

            stageHost = Element<Grid>("StageHost");
            status = Element<TextBlock>("Status");
            globalStatusDot = Element<System.Windows.Shapes.Ellipse>("GlobalStatusDot");
            paneCount = Element<TextBlock>("PaneCount");
            historyButton = Element<Button>("HistoryButton");
            newButton = Element<Button>("NewButton");
            conversationTitleButton = Element<Button>("ConversationTitleButton");
            conversationTitleText = Element<TextBlock>("ConversationTitleText");
            themeButton = Element<Button>("ThemeButton");
            addButton = Element<Button>("AddAgentButton");
            layoutSegmented = Element<Border>("LayoutSegmented");
            splitModeButton = Element<Button>("SplitModeButton");
            canvasModeButton = Element<Button>("CanvasModeButton");
            historyList = Element<StackPanel>("HistoryList");
            historyLayer = Element<Grid>("HistoryLayer");
            historyBackdrop = Element<Border>("HistoryBackdrop");
            historySlide = (TranslateTransform)view.FindName("HistorySlide");
            historySearchBox = Element<TextBox>("HistorySearchBox");
            historySearchPlaceholder = Element<TextBlock>("HistorySearchPlaceholder");
            var searchIconHost = Element<ContentControl>("HistorySearchIcon");
            if (searchIconHost != null) searchIconHost.Content = UiIcons.Icon("search", 13, "MutedBrush", 1.8);
            if (historySearchBox != null)
            {
                SurfaceMenus.AddEditorMenu(historySearchBox);
                historySearchDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
                historySearchDebounce.Tick += (sender, args) =>
                {
                    historySearchDebounce.Stop();
                    RenderHistory();
                };
                historySearchBox.TextChanged += (sender, args) =>
                {
                    if (historySearchPlaceholder != null)
                        historySearchPlaceholder.Visibility = string.IsNullOrEmpty(historySearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                    historySearchDebounce.Stop();
                    historySearchDebounce.Start();
                };
            }
            transitionOverlay = Element<Grid>("TransitionOverlay");
            var spinnerArc = Element<System.Windows.Shapes.Path>("TransitionSpinnerArc");
            transitionSpinnerRotate = new RotateTransform(0);
            if (spinnerArc != null) spinnerArc.RenderTransform = transitionSpinnerRotate;
            transitionLabel = Element<TextBlock>("TransitionLabel");
            toastHost = Element<StackPanel>("ToastHost");

            historyButton.Click += (sender, args) => ShowHistory();
            newButton.Click += (sender, args) => OpenWorkspace(null);
            conversationTitleButton.Click += (sender, args) => RenameHistory(workspace);

            var closeHistoryBtn = Element<Button>("CloseHistoryButton");
            closeHistoryBtn.Content = UiIcons.Icon("close", 13.5, "MutedBrush", 1.9);
            closeHistoryBtn.Click += (sender, args) => CloseHistory();

            addButton.Content = UiIcons.Label("plus", "添加窗格", 13);
            Element<Button>("AgentInventoryButton").Content = UiIcons.Label("gear", "安装检测", 12);
            Element<Button>("LaunchAgentButton").Content = UiIcons.Label("external", "一键打开", 12);

            Element<Button>("RecentHistoryButton").Click += (sender, args) => { showArchivedHistory = false; RenderHistory(); };
            Element<Button>("ArchivedHistoryButton").Click += (sender, args) => { showArchivedHistory = true; RenderHistory(); };
            Element<Border>("HistoryBackdrop").MouseLeftButtonDown += (sender, args) => CloseHistory();
            themeButton.Click += (sender, args) => ShowThemeMenu();
            addButton.Click += (sender, args) => ShowAddMenu();
            splitModeButton.Click += (sender, args) => { if (IsCanvasMode()) SetLayoutMode("split"); };
            canvasModeButton.Click += (sender, args) => { if (!IsCanvasMode()) SetLayoutMode("canvas"); };
            SizeChanged += (sender, args) => UpdateTopBarDensity(args.NewSize.Width);
            PreviewKeyDown += HandleWindowKey;
            PreviewKeyUp += HandleWindowKeyUp;
            LocationChanged += (sender, args) => CloseAllMentionPopups();
            StateChanged += (sender, args) => CloseAllMentionPopups();
            Deactivated += (sender, args) =>
            {
                CloseAllMentionPopups();
                if (nodeCanvas != null) nodeCanvas.CancelActiveInteractions();
            };
            SourceInitialized += (sender, args) => SetCaptionTheme();
            SystemEvents.UserPreferenceChanged += FollowSystemTheme;
            Closed += (sender, args) => SystemEvents.UserPreferenceChanged -= FollowSystemTheme;
            Loaded += (sender, args) =>
            {
                UpdateTopBarDensity(ActualWidth);
                RenderLayout();
                FocusActivePane();
                if (!string.IsNullOrWhiteSpace(stateLoadWarning))
                {
                    SetStatus(stateLoadWarning);
                    ShowToast(stateLoadWarning, stateLoadBlocked ? "error" : "warn");
                }
            };

            InitializeLive();
            InitializeLaunchers();
            NativeAgentPrograms.PreloadCodexAsync();
            UpdateTopBarDensity(Width);
            ApplyTheme();
            var initial = state.ActiveConversationId == null
                ? state.Conversations.Where(item => !item.ArchivedAt.HasValue).OrderByDescending(item => item.UpdatedAt).FirstOrDefault()
                : state.Conversations.FirstOrDefault(item => item.Id == state.ActiveConversationId);
            OpenWorkspace(initial);
        }

        private T Element<T>(string name) where T : FrameworkElement
        {
            return (T)view.FindName(name);
        }

        private ChatPane MainPane
        {
            get { return workspace.Panes.First(pane => pane.IsMain); }
        }

        private bool HasConversationMessages()
        {
            return workspace.Panes.Any(pane => pane.Messages.Any(message => message.FromUser));
        }

        private string NextPaneId(AgentKind agent)
        {
            string baseId = agent == AgentKind.None ? "main" : agent.ToString().ToLowerInvariant();
            string candidate = baseId;
            int index = 2;
            while (workspace.Panes.Any(p => string.Equals(p.Id, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidate = baseId + "-" + index;
                index++;
            }
            return candidate;
        }

        private string NextDisplayName(AgentKind agent)
        {
            string baseName = PaneView.AgentName(agent);
            int existing = workspace.Panes.Count(p => !p.IsClosed && p.Agent == agent);
            if (existing == 0 && !workspace.Panes.Any(p => !p.IsClosed && string.Equals(PaneView.PaneTitle(p), baseName, StringComparison.OrdinalIgnoreCase)))
                return baseName;
            int num = existing + 1;
            string candidate = baseName + " #" + num;
            while (workspace.Panes.Any(p => !p.IsClosed && string.Equals(PaneView.PaneTitle(p), candidate, StringComparison.OrdinalIgnoreCase)))
            {
                num++;
                candidate = baseName + " #" + num;
            }
            return candidate;
        }

        private bool CanSwitchWorkspace(out string reason)
        {
            if (liveTurns.Count != 0 || pendingFollowups.Count != 0) { reason = "请求正在进行，可先在聊天框里停止。"; return false; }
            if (worktreeMutations.Count != 0 || handoffPendingPanes.Count != 0) { reason = "请等待 Git Worktree 或交接单操作结束。"; return false; }
            if (connectionRun != null) { reason = "连接检测正在进行，请稍等。"; return false; }
            if (pendingAgentSettings.Count != 0) { reason = "正在读取或更改 Agent 设置，请稍等。"; return false; }
            reason = null;
            return true;
        }

        private bool CanClosePane(ChatPane pane, out string reason)
        {
            if (pane == null || pane.IsMain || pane.IsClosed) { reason = "该窗格不可关闭。"; return false; }
            if (worktreeMutations.Contains(pane.Id) || handoffPendingPanes.Contains(pane.Id)) { reason = "请等待此窗格的 Git Worktree 或交接单操作结束。"; return false; }
            if (connectionRun != null) { reason = "连接检测正在进行，请稍等。"; return false; }
            if (pendingAgentSettings.ContainsKey(pane.Id)) { reason = "正在更改这个窗格的设置，请稍等。"; return false; }
            reason = null;
            return true;
        }

        private void CloseAllMentionPopups()
        {
            foreach (PaneView pane in views.Values) pane.CloseMentionPopup();
        }

        private void OpenWorkspace(Conversation saved)
        {
            string busyReason;
            if (!CanSwitchWorkspace(out busyReason)) { SetStatus(busyReason); return; }
            if (workspace != null && bridge.IsRunning) BridgeNotify(new { type = "closeWorkspace", workspace = workspace.Id });
            workspaceEpoch++;
            focusedPane = null;
            recoveryInputs.Clear();
            if (nodeCanvas != null) nodeCanvas.Reset();
            foreach (PaneView oldView in views.Values) oldView.Dispose();
            stageHost.Children.Clear();
            views.Clear();
            workspace = saved ?? new Conversation
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = "新对话",
                UpdatedAt = DateTime.UtcNow,
                LayoutMode = "split",
                Ssh = state.DefaultSsh == null ? null : state.DefaultSsh.Clone()
            };
            if (workspace.Panes == null || workspace.Panes.Count == 0)
            {
                var ssh = EffectiveSsh();
                var main = new ChatPane
                {
                    Id = "main",
                    IsMain = true,
                    UseSsh = ssh != null && ssh.IsConfigured && ssh.DefaultForNewPanes,
                    Messages = workspace.Messages ?? new List<ChatMessage>()
                };
                workspace.Panes = new List<ChatPane> { main };
                workspace.Messages = null;
            }
            foreach (ChatPane p in workspace.Panes)
                if (string.IsNullOrWhiteSpace(p.Id)) p.Id = p.IsMain ? "main" : NextPaneId(p.Agent);
            if (!HasConversationMessages())
            {
                workspace.RosterNotice = null;
                MainPane.Messages.RemoveAll(message => message.Speaker == "协作工具" && message.Text != null &&
                    (message.Text.StartsWith("用户已添加 ", StringComparison.Ordinal) ||
                     message.Text.StartsWith("用户已移除 ", StringComparison.Ordinal)));
            }
            activePane = MainPane;
            RestoreConnections();
            UpdatePanes();
            CloseHistory();
            string activeId = saved == null ? string.Empty : saved.Id;
            if (state.ActiveConversationId != activeId)
            {
                state.ActiveConversationId = activeId;
                Persist();
            }
            if (MainPane.Agent != AgentKind.None) ScheduleAutoConnect();
        }

        private void UpdatePanes(bool syncAgents = true)
        {
            visiblePanes = workspace.Panes.Where(pane => !pane.IsClosed).ToList();
            if (focusedPane != null && !visiblePanes.Contains(focusedPane)) focusedPane = null;
            foreach (ChatPane data in visiblePanes)
            {
                PaneView pane;
                if (!views.TryGetValue(data, out pane))
                {
                    pane = CreatePane(data);
                    views.Add(data, pane);
                }
                pane.Refresh();
                pane.SetExpanded(focusedPane == data);
            }
            bool mainSelected = MainPane.Agent != AgentKind.None;
            addButton.Visibility = mainSelected ? Visibility.Visible : Visibility.Collapsed;
            addButton.IsEnabled = mainSelected && visiblePanes.Count < PaneLimit && connectionRun == null;
            addButton.ToolTip = visiblePanes.Count >= PaneLimit
                ? string.Format("当前工作区最多打开 {0} 个窗格。合并或清理 Worktree 后，仍需关闭一个窗格以腾出位置。", PaneLimit)
                : "添加新的辅助窗格（支持同种 Harness 并发多开）";
            layoutSegmented.Visibility = mainSelected ? Visibility.Visible : Visibility.Collapsed;
            UpdateLayoutModeButton();
            UpdateConversationTitle();
            paneCount.Visibility = mainSelected ? Visibility.Visible : Visibility.Collapsed;
            paneCount.Text = visiblePanes.Count(pane => pane.Agent != AgentKind.None) + " / " + PaneLimit + " 窗格";
            foreach (ChatPane pane in visiblePanes)
                if (pane.Agent != AgentKind.None) UpdateActivity(pane.Id);
            RefreshAllRuntimeCaptions();
            RenderLayout();
            if (syncAgents) SyncVisibleAgents();
            UpdateConnectButton();
            UpdateSshButton();
            UpdateProjectButton();
            UpdateGlobalStatusIndicator();
        }

        private bool IsCanvasMode()
        {
            return workspace != null && string.Equals(workspace.LayoutMode, "canvas", StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureNodeCanvas()
        {
            if (nodeCanvas != null) return;
            nodeCanvas = new NodeCanvasWorkspace(
                this,
                () => PersistViewportOnly(),
                pane => SetActivePaneFocus(pane.Data),
                peer =>
                {
                    if (peer == null) return;
                    if (peer.Data.HasWorktree) OpenWorktreeDiff(peer);
                    else { SetActivePaneFocus(peer.Data); SelectPane(peer.Data); }
                });
        }

        private void RenderLayout()
        {
            if (visiblePanes.Count == 0) return;
            var paneViews = visiblePanes.Where(p => views.ContainsKey(p)).Select(p => views[p]).ToList();
            PaneView mainView = views.ContainsKey(MainPane) ? views[MainPane] : null;
            PaneView focusedView = focusedPane != null && views.ContainsKey(focusedPane) ? views[focusedPane] : null;
            if (mainView != null) mainView.SetOnlyPane(paneViews.Count == 1);
            if (IsCanvasMode() && MainPane.Agent != AgentKind.None)
            {
                EnsureNodeCanvas();
                nodeCanvas.Render(stageHost, workspace, paneViews, mainView, focusedView, BuildCanvasEdgeStates());
                return;
            }
            if (nodeCanvas != null) nodeCanvas.DetachAllPanes();
            var splitterStyle = view.TryFindResource("PaneSplitter") as Style;
            SplitWorkspace.Render(stageHost, paneViews, mainView, focusedView, workspace.LayoutMode ?? "split", splitterStyle);
        }

        private void RunWithTransitionOverlay(string message, Action work)
        {
            if (transitionOverlay == null || !IsLoaded)
            {
                work();
                return;
            }
            int token = ++transitionToken;
            transitionOverlay.BeginAnimation(UIElement.OpacityProperty, null);
            transitionLabel.Text = string.IsNullOrWhiteSpace(message) ? "正在切换视图…" : message;
            transitionOverlay.Opacity = 1.0;
            transitionOverlay.Visibility = Visibility.Visible;
            if (transitionSpinnerRotate != null)
            {
                var spin = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromMilliseconds(780)))
                {
                    RepeatBehavior = RepeatBehavior.Forever
                };
                transitionSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, spin);
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
            {
                if (token != transitionToken) return;
                try { work(); }
                finally
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, (Action)(() =>
                    {
                        if (token != transitionToken) return;
                        var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(130)));
                        fade.Completed += (s, e) =>
                        {
                            if (token != transitionToken) return;
                            transitionOverlay.Visibility = Visibility.Collapsed;
                            transitionOverlay.BeginAnimation(UIElement.OpacityProperty, null);
                            transitionOverlay.Opacity = 1.0;
                            if (transitionSpinnerRotate != null)
                                transitionSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
                        };
                        transitionOverlay.BeginAnimation(UIElement.OpacityProperty, fade);
                    }));
                }
            }));
        }

        private void ToggleLayoutMode()
        {
            SetLayoutMode(IsCanvasMode() ? "split" : "canvas");
        }

        private void SetLayoutMode(string mode)
        {
            bool targetCanvas = string.Equals(mode, "canvas", StringComparison.OrdinalIgnoreCase);
            string overlayText = targetCanvas ? "正在切换为节点画布…" : "正在切换为主副分屏…";
            RunWithTransitionOverlay(overlayText, () =>
            {
                focusedPane = null;
                workspace.LayoutMode = targetCanvas ? "canvas" : "split";
                UpdateLayoutModeButton();
                foreach (PaneView pane in views.Values) pane.SetExpanded(false);
                RenderLayout();
                RememberWorkspace();
                SetStatus(IsCanvasMode() ? "已切换到节点画布" : "已切换到主副分屏");
            });
        }

        private void UpdateLayoutModeButton()
        {
            bool canvas = IsCanvasMode();
            splitModeButton.Tag = canvas ? null : "active";
            canvasModeButton.Tag = canvas ? "active" : null;
            splitModeButton.Content = UiIcons.Label("split", compactTopBar ? "" : "分屏", 13, canvas ? "MutedBrush" : "TransferBrush");
            canvasModeButton.Content = UiIcons.Label("canvas", compactTopBar ? "" : "画布", 13, canvas ? "TransferBrush" : "MutedBrush");
        }

        private void UpdateConversationTitle()
        {
            if (conversationTitleButton == null || conversationTitleText == null || workspace == null) return;
            double effectiveWidth = ActualWidth > 0 ? ActualWidth : Width;
            bool show = MainPane.Agent != AgentKind.None && effectiveWidth >= 860;
            conversationTitleButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            string title = string.IsNullOrWhiteSpace(workspace.Title) ? "新对话" : workspace.Title;
            conversationTitleText.Text = title;
            conversationTitleButton.ToolTip = title + "\n点击重命名当前对话";
        }

        private void UpdateTopBarDensity(double windowWidth)
        {
            bool nextCompact = windowWidth > 0 && windowWidth < 1120;
            if (conversationTitleButton != null)
            {
                double nextMax = windowWidth < 1020 ? 130 : 210;
                if (Math.Abs(conversationTitleButton.MaxWidth - nextMax) > 0.5)
                {
                    conversationTitleButton.MaxWidth = nextMax;
                    UpdateConversationTitle();
                }
            }
            if (topBarDensityInitialized && compactTopBar == nextCompact) return;
            topBarDensityInitialized = true;
            compactTopBar = nextCompact;
            historyButton.Content = nextCompact ? UiIcons.Icon("history", 14) : UiIcons.Label("history", "历史", 13.5);
            newButton.Content = nextCompact ? UiIcons.Icon("plus", 14) : UiIcons.Label("plus", "新对话", 13.5);
            var refreshBtn = Element<Button>("RefreshQuotaButton");
            if (refreshBtn != null)
                refreshBtn.Content = nextCompact ? UiIcons.Icon("refresh", 13.5) : UiIcons.Label("refresh", "刷新", 13);
            addButton.Content = UiIcons.Label("plus", nextCompact ? "添加" : "添加窗格", 13);
            UpdateThemeButtonVisual();
            UpdateLayoutModeButton();
            UpdatePolicyButton();
        }

        private void UpdateThemeButtonVisual()
        {
            if (themeButton == null || state == null) return;
            string themeIcon = state.Theme == ThemeChoice.System ? "monitor" : state.Theme == ThemeChoice.Light ? "sun" : "moon";
            string themeName = state.Theme == ThemeChoice.System ? "系统" : state.Theme == ThemeChoice.Light ? "浅色" : "深色";
            themeButton.Content = compactTopBar
                ? UiIcons.Icon(themeIcon, 14)
                : UiIcons.Label(themeIcon, themeName, 13, null, true);
            themeButton.ToolTip = "外观主题：" + themeName + "（点击切换）";
        }

        private void UpdateGlobalStatusIndicator(bool isError = false)
        {
            if (globalStatusDot == null) return;
            bool running = liveTurns.Count > 0 || pendingConnections.Count > 0 || connectionRun != null;
            bool sleeping = !running && MainIsWaiting;
            string brushKey = isError ? "ErrorBrush"
                : running ? "TransferBrush"
                : sleeping ? "AttentionBrush"
                : "CompleteBrush";
            globalStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);
            bool shouldPulse = running || sleeping;
            if (shouldPulse != globalDotPulsing)
            {
                globalDotPulsing = shouldPulse;
                if (shouldPulse)
                {
                    var pulse = new DoubleAnimation(1.0, 0.25, new Duration(TimeSpan.FromMilliseconds(900)))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    Timeline.SetDesiredFrameRate(pulse, 24);
                    globalStatusDot.BeginAnimation(UIElement.OpacityProperty, pulse);
                }
                else
                {
                    globalStatusDot.BeginAnimation(UIElement.OpacityProperty, null);
                    globalStatusDot.Opacity = 1.0;
                }
            }
        }

        private void ToggleExpandPane(PaneView pane)
        {
            focusedPane = focusedPane == pane.Data ? null : pane.Data;
            foreach (var pair in views) pair.Value.SetExpanded(focusedPane == pair.Key);
            RenderLayout();
            SetStatus(focusedPane == null ? "已还原工作区视图" : "已放大窗格：" + pane.Name + "（按 Esc 或再次点击还原）");
        }

        private PaneView CreatePane(ChatPane data)
        {
            var pane = new PaneView(data, SendLive, StopLive, () => Persist(), store.ImageDirectory, RetryLive, EditLatestMessage,
                store.AttachmentDirectory, error => { SetStatus(error); ShowToast(error, "warn"); });
            pane.EditCancelled += () =>
            {
                Persist();
                SyncVisibleAgents();
                SetStatus("已取消编辑。");
            };
            if (data.IsMain)
            {
                PopulateWelcomeChoices(pane);
                PopulateWelcomeRecentProjects(pane);
            }
            pane.Options.Click += (sender, args) => ShowPaneMenu(pane);
            pane.CloseButton.Click += (sender, args) => ClosePane(pane.Data);
            pane.ExpandButton.Click += (sender, args) => ToggleExpandPane(pane);
            pane.RuntimeButton.Click += (sender, args) => ShowRuntimeMenu(pane);
            pane.WorktreeButton.Click += (sender, args) => HandleWorktreeButton(pane);
            pane.SettingsButton.Click += (sender, args) => ShowAgentSettings(pane);
            pane.ApprovalButton.Click += (sender, args) => ShowApprovalMenu(pane);
            pane.QuotaButton.Click += (sender, args) => RefreshTelemetry(pane.PaneId);
            pane.OnRenameRequested = RenamePane;
            if (data.IsMain)
            {
                pane.MentionCandidatesProvider = BuildMentionCandidates;
                pane.OnDispatchMessageClicked = HandleDispatchMessageClicked;
            }
            pane.Composer.GotKeyboardFocus += (sender, args) => SetActivePaneFocus(data);
            pane.Container.PreviewMouseDown += (sender, args) => SetActivePaneFocus(data);
            return pane;
        }

        private void HandleDispatchMessageClicked(ChatMessage msg)
        {
            if (msg == null) return;
            PaneView targetView = null;
            if (!string.IsNullOrWhiteSpace(msg.TargetPaneId))
                targetView = FindPaneById(msg.TargetPaneId);
            if (targetView == null && !string.IsNullOrWhiteSpace(msg.Speaker))
            {
                int arrow = msg.Speaker.IndexOf(" → ", StringComparison.Ordinal);
                if (arrow >= 0 && arrow + 3 < msg.Speaker.Length)
                {
                    string targetTitle = msg.Speaker.Substring(arrow + 3).Trim();
                    ChatPane matched = visiblePanes.FirstOrDefault(p => !p.IsMain && string.Equals(PaneView.PaneTitle(p), targetTitle, StringComparison.OrdinalIgnoreCase));
                    if (matched != null) targetView = FindPaneById(matched.Id);
                }
            }
            if (targetView == null)
            {
                ShowToast("对应的副 Agent 窗格当前已关闭，可在右上角「添加窗格」中恢复。", "info");
                return;
            }
            if (focusedPane != null && focusedPane != targetView.Data)
            {
                focusedPane = null;
                foreach (var pair in views) pair.Value.SetExpanded(false);
                RenderLayout();
            }
            SetActivePaneFocus(targetView.Data);
            if (IsCanvasMode() && nodeCanvas != null)
                nodeCanvas.FocusPeerNodeAndFly(targetView);
            bool found = targetView.FocusAndHighlightMessage(msg.DispatchId, msg.Text);
            SetStatus(found
                ? "已在 " + targetView.Name + " 中高亮定位该条派发消息"
                : "已聚焦到 " + targetView.Name + " 窗格");
        }

        private void PopulateWelcomeChoices(PaneView pane)
        {
            if (pane == null || pane.AgentChoices == null) return;
            pane.AgentChoices.Children.Clear();
            OrchestratorPolicy policy = EffectivePolicy();
            foreach (AgentKind agent in Agents)
            {
                AgentKind captured = agent;
                AgentRolePreference role = policy.RoleFor(agent);
                var choice = new Button
                {
                    Content = BuildWelcomeAgentCard(agent, role),
                    Style = (Style)view.Resources["ChipButton"],
                    MinHeight = 76,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(11, 9, 11, 9),
                    Margin = new Thickness(5)
                };
                AutomationProperties.SetName(choice, PaneView.AgentName(agent));
                choice.Click += (sender, args) => SelectMainAgent(captured);
                pane.AgentChoices.Children.Add(choice);
            }
        }

        private static FrameworkElement BuildWelcomeAgentCard(AgentKind agent, AgentRolePreference role)
        {
            var stack = new StackPanel();
            var topRow = new DockPanel { LastChildFill = true };

            if (role != null)
            {
                var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var pBadge = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 1, 5, 1),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(4, 0, 0, 0)
                };
                pBadge.SetResourceReference(Border.BackgroundProperty, role.Priority == 1 ? "ActivePillBgBrush" : "InputBrush");
                pBadge.SetResourceReference(Border.BorderBrushProperty, role.Priority == 1 ? "ActivePillBorderBrush" : "LineBrush");
                pBadge.Child = SurfaceMenus.Text("P" + role.Priority, role.Priority == 1 ? "TransferBrush" : "MutedBrush", 10, true);
                badges.Children.Add(pBadge);

                if (!role.AllowAutoSpawn)
                {
                    var gateBadge = new Border
                    {
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(5, 1, 5, 1),
                        BorderThickness = new Thickness(1),
                        Margin = new Thickness(4, 0, 0, 0)
                    };
                    gateBadge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
                    gateBadge.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                    gateBadge.Child = SurfaceMenus.Text("仅点名", "AttentionBrush", 9.8, true);
                    badges.Children.Add(gateBadge);
                }
                DockPanel.SetDock(badges, Dock.Right);
                topRow.Children.Add(badges);
            }

            FrameworkElement icon = SurfaceMenus.AgentIcon(agent, 28);
            icon.Margin = new Thickness(0, 0, 9, 0);
            DockPanel.SetDock(icon, Dock.Left);
            topRow.Children.Add(icon);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameText = SurfaceMenus.Text(PaneView.AgentName(agent), "TextBrush", 13.5, true);
            nameText.TextTrimming = TextTrimming.CharacterEllipsis;
            titleStack.Children.Add(nameText);

            AgentCatalog.Entry agentMeta = AgentCatalog.Get(agent);
            string agentFullName = agentMeta != null ? agentMeta.FullName : "";
            string modelHint = role != null && !string.IsNullOrWhiteSpace(role.DefaultModel)
                ? role.DefaultModel
                : agentFullName;
            var modelText = SurfaceMenus.Text(modelHint, "MutedBrush", 10.8);
            modelText.TextTrimming = TextTrimming.CharacterEllipsis;
            modelText.Margin = new Thickness(0, 1, 0, 0);
            titleStack.Children.Add(modelText);

            topRow.Children.Add(titleStack);
            stack.Children.Add(topRow);

            string desc = role != null && !string.IsNullOrWhiteSpace(role.Description)
                ? role.Description.Trim()
                : agentFullName;
            if (desc.Length > 42) desc = desc.Substring(0, 41) + "…";
            var descText = SurfaceMenus.Text(desc, "MutedBrush", 11);
            descText.TextTrimming = TextTrimming.CharacterEllipsis;
            descText.Margin = new Thickness(0, 7, 0, 0);
            descText.Opacity = 0.88;
            stack.Children.Add(descText);

            return stack;
        }

        private void PopulateWelcomeRecentProjects(PaneView pane)
        {
            if (pane == null || pane.RecentProjectsHost == null || pane.RecentProjectPills == null) return;
            pane.RecentProjectPills.Children.Clear();
            var recent = AllKnownProjects().Take(4).ToList();
            if (recent.Count == 0)
            {
                pane.RecentProjectsHost.Visibility = Visibility.Collapsed;
                return;
            }
            pane.RecentProjectsHost.Visibility = Visibility.Visible;
            foreach (KnownProject proj in recent)
            {
                KnownProject captured = proj;
                bool active = (!captured.UseSsh && string.Equals(workspace.ProjectDirectory, captured.Path, StringComparison.OrdinalIgnoreCase))
                    || (captured.UseSsh && workspace.Ssh != null && string.Equals(workspace.Ssh.Directory, captured.Path, StringComparison.Ordinal));
                var pill = new Button
                {
                    Content = UiIcons.Label(captured.UseSsh ? "globe" : "folder", captured.Name, 12, active ? "TransferBrush" : "MutedBrush"),
                    Style = (Style)view.Resources["ToggleChipButton"],
                    Tag = active ? "active" : null,
                    Margin = new Thickness(3),
                    Padding = new Thickness(9, 4, 9, 4),
                    ToolTip = (captured.UseSsh ? "SSH (" + captured.SshHost + "): " : "本机: ") + captured.Path + "\n点击绑定为当前对话项目"
                };
                pill.Click += (sender, args) =>
                {
                    ApplyKnownProject(captured);
                    PopulateWelcomeRecentProjects(pane);
                };
                pane.RecentProjectPills.Children.Add(pill);
            }
        }

        private IList<MentionCandidate> BuildMentionCandidates()
        {
            var list = new List<MentionCandidate>();
            if (visiblePanes == null) return list;
            foreach (ChatPane p in visiblePanes)
            {
                if (p.IsMain || p.Agent == AgentKind.None) continue;
                bool isBusy = liveTurns.ContainsKey(p.Id) || pendingFollowups.Contains(p.Id);
                string st = isBusy ? "运行中" : p.WorktreeParked ? "待合并" : "空闲";
                list.Add(new MentionCandidate
                {
                    PaneId = p.Id,
                    Name = PaneView.PaneTitle(p),
                    Agent = p.Agent,
                    Status = st,
                    Busy = isBusy,
                    WorktreeBranch = p.HasWorktree ? p.WorktreeBranch : null
                });
            }
            return list;
        }

        private void SetActivePaneFocus(ChatPane data)
        {
            activePane = data;
            foreach (var pair in views) pair.Value.SetActiveFocus(pair.Key == data);
        }

        private void ShowMainAgentMenu(Button target)
        {
            var menu = CreateMenu(target);
            foreach (AgentKind agent in Agents)
                AddMenuItem(menu, PaneView.AgentName(agent), () => SelectMainAgent(agent), MainPane.Agent == agent);
            menu.IsOpen = true;
        }

        private void SelectMainAgent(AgentKind agent)
        {
            ChatPane main = MainPane;
            if (liveTurns.Count != 0 || pendingAgentSettings.Count != 0 || connectionRun != null || !Agents.Contains(agent) ||
                main.Agent == agent || workspace.Panes.Any(pane => !string.IsNullOrEmpty(pane.SessionId))) return;
            main.Agent = agent;
            main.DisplayName = PaneView.AgentName(agent);
            main.Id = NextPaneId(agent);
            main.Preferences = null;
            main.SettingsCaption = null;
            if (!main.Messages.Any(message => message.FromUser)) workspace.Title = main.DisplayName + " 对话";
            RememberWorkspace();
            UpdatePanes();
            SelectPane(main);
            ScheduleAutoConnect(new[] { main.Id });
        }

        private void ShowAddMenu()
        {
            if (!addButton.IsEnabled) return;
            var menu = CreateMenu(addButton);
            menu.Width = 296;
            menu.Tag = SurfaceMenus.Heading("添加并发窗格", string.Format("已打开 {0} / {1}", visiblePanes.Count, PaneLimit));
            foreach (AgentKind agent in Agents)
            {
                int count = visiblePanes.Count(pane => pane.Agent == agent);
                string tag = count == 0 ? "＋ 添加" : string.Format("已开 {0} · ＋ 再开", count);
                var item = new MenuItem { Header = SurfaceMenus.AgentRow(agent, tag, true), IsEnabled = true, Padding = new Thickness(8, 6, 8, 6) };
                AutomationProperties.SetName(item, PaneView.AgentName(agent) + " · " + tag);
                AgentKind targetAgent = agent;
                item.Click += (sender, args) => AddAgent(targetAgent);
                menu.Items.Add(item);
            }
            var closed = workspace.Panes.Where(p => !p.IsMain && p.IsClosed).ToList();
            if (closed.Count > 0)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(SurfaceMenus.SectionMenuItem("恢复已关闭的窗格"));
                foreach (ChatPane hidden in closed)
                {
                    ChatPane restoreTarget = hidden;
                    AddMenuItem(menu, "恢复 " + PaneView.PaneTitle(restoreTarget), () => RestoreClosedPane(restoreTarget));
                }
            }
            menu.IsOpen = true;
        }

        private void AddAgent(AgentKind agent)
        {
            if (MainPane.Agent == AgentKind.None || visiblePanes.Count >= PaneLimit || connectionRun != null || !Agents.Contains(agent)) return;
            var ssh = EffectiveSsh();
            AgentRolePreference role = EffectivePolicy().RoleFor(agent);
            var prefs = new Dictionary<string, string>();
            if (role != null)
            {
                prefs["approval"] = PaneView.NormalizeApprovalMode(role.DefaultApproval);
                if (!string.IsNullOrWhiteSpace(role.DefaultModel)) prefs["modelHint"] = role.DefaultModel.Trim();
                if (!string.IsNullOrWhiteSpace(role.DefaultEffort)) prefs["effortHint"] = role.DefaultEffort.Trim();
            }
            var pane = new ChatPane
            {
                Id = NextPaneId(agent),
                Agent = agent,
                DisplayName = NextDisplayName(agent),
                UseSsh = ssh != null && ssh.IsConfigured && ssh.DefaultForNewPanes,
                Preferences = prefs.Count == 0 ? null : prefs
            };
            workspace.Panes.Add(pane);
            RecordRosterChange(pane, true);
            UpdatePanes();
            SelectPane(pane);
            ScheduleAutoConnect(new[] { pane.Id });
            SetStatus("已添加窗格：" + pane.DisplayName);
        }

        private void RestoreClosedPane(ChatPane pane)
        {
            if (pane == null || workspace == null || !workspace.Panes.Contains(pane) || visiblePanes.Count >= PaneLimit || !pane.IsClosed) return;
            pane.IsClosed = false;
            RecordRosterChange(pane, true);
            UpdatePanes();
            SelectPane(pane);
            ScheduleAutoConnect(new[] { pane.Id });
        }

        private void ClosePane(ChatPane pane)
        {
            string busyReason;
            if (!CanClosePane(pane, out busyReason)) { if (!string.IsNullOrEmpty(busyReason)) SetStatus(busyReason); return; }
            string title = PaneView.PaneTitle(pane);
            if (pane.HasWorktree)
            {
                if (!SurfaceDialog.Confirm(this, "关闭带 Worktree 的窗格？",
                    "窗格「" + title + "」关联了独立 Git Worktree (" + pane.WorktreeBranch + ")。关闭窗格不会删除 Worktree，你可以随时恢复窗格或清理它。",
                    pane.WorktreePath, "确认关闭", "取消")) return;
            }
            else
            {
                bool running = liveTurns.ContainsKey(pane.Id) || pendingFollowups.Contains(pane.Id);
                string body = running
                    ? "窗格「" + title + "」当前正在运行任务，关闭后会先停止当前任务并从工作区隐藏（可随时在「添加窗格」中恢复）。"
                    : "确认关闭窗格「" + title + "」吗？关闭后可随时在右上角「添加窗格」中恢复。";
                if (!SurfaceDialog.Confirm(this, "关闭窗格？", body, null, "确认关闭", "取消")) return;
            }
            if (!CanClosePane(pane, out busyReason) || workspace == null || !workspace.Panes.Contains(pane))
            {
                if (!string.IsNullOrEmpty(busyReason)) SetStatus(busyReason);
                return;
            }
            if (liveTurns.ContainsKey(pane.Id) || pendingFollowups.Contains(pane.Id)) StopLive(FindPaneById(pane.Id));
            pane.IsClosed = true;
            PaneView closedView;
            if (views.TryGetValue(pane, out closedView))
            {
                closedView.Dispose();
                views.Remove(pane);
            }
            recoveryInputs.Remove(pane.Id);
            if (focusedPane == pane) focusedPane = null;
            RecordRosterChange(pane, false);
            UpdatePanes();
            SelectPane(activePane == pane ? MainPane : activePane);
        }

        private void SelectPane(ChatPane pane)
        {
            if (!visiblePanes.Contains(pane)) return;
            activePane = pane;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
            {
                if (activePane == pane) FocusActivePane();
            }));
        }

        private void FocusActivePane()
        {
            PaneView pane;
            if (activePane == null || !views.TryGetValue(activePane, out pane)) return;
            if (pane.Data.Agent == AgentKind.None)
            {
                if (pane.AgentChoices.Children.Count > 0) ((Button)pane.AgentChoices.Children[0]).Focus();
            }
            else pane.Composer.Focus();
        }

        private void HandleWindowKey(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape)
            {
                if (!historyLayer.IsVisible && views.Values.Any(p => p.Composer.IsKeyboardFocusWithin && p.Data.EditDraft != null))
                    return; // Let the composer close a mention popup or cancel its edit first.
                if (focusedPane != null)
                {
                    focusedPane = null;
                    foreach (PaneView p in views.Values) p.SetExpanded(false);
                    RenderLayout();
                    args.Handled = true;
                }
                else if (historyLayer.IsVisible) { CloseHistory(); args.Handled = true; }
                return;
            }

            if (historyLayer.IsVisible)
            {
                if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.H) { CloseHistory(); args.Handled = true; }
                return;
            }

            if (IsCanvasMode() && nodeCanvas != null && focusedPane == null)
            {
                nodeCanvas.HandleKeyDown(args);
                if (args.Handled) return;
            }

            ModifierKeys modifiers = Keyboard.Modifiers;
            if (focusedPane == null && args.Key == Key.Tab && (modifiers == ModifierKeys.Control || modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) && visiblePanes.Count > 1)
            {
                int step = modifiers == ModifierKeys.Control ? 1 : -1;
                int index = visiblePanes.IndexOf(activePane);
                SelectPane(visiblePanes[(index + step + visiblePanes.Count) % visiblePanes.Count]);
                args.Handled = true;
            }
            else if (modifiers == ModifierKeys.Control && args.Key == Key.N)
            {
                OpenWorkspace(null);
                args.Handled = true;
            }
            else if (modifiers == ModifierKeys.Control && args.Key == Key.H)
            {
                ShowHistory();
                args.Handled = true;
            }
        }

        private void RememberMessage(PaneView pane)
        {
            if (pane.Data.IsMain && pane.Data.Messages.Count(message => message.FromUser) == 1 &&
                (string.IsNullOrWhiteSpace(workspace.Title) || workspace.Title == "新对话" || workspace.Title.EndsWith(" 对话", StringComparison.Ordinal)))
            {
                string raw = pane.Data.Messages.First(message => message.FromUser).Text ?? "";
                string text = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var title = new StringInfo(text.Trim());
                    workspace.Title = title.LengthInTextElements > 28 ? title.SubstringByTextElements(0, 28) + "…" : title.String;
                    UpdateConversationTitle();
                }
            }
            RememberWorkspace();
        }

        private void RememberWorkspace()
        {
            if (MainPane.Agent != AgentKind.None)
            {
                state.ActiveConversationId = workspace.Id;
                workspace.UpdatedAt = DateTime.UtcNow;
                if (!state.Conversations.Contains(workspace)) state.Conversations.Add(workspace);
            }
            Persist();
        }

        private void PersistViewportOnly()
        {
            if (MainPane.Agent != AgentKind.None)
            {
                state.ActiveConversationId = workspace.Id;
                if (!state.Conversations.Contains(workspace)) state.Conversations.Add(workspace);
            }
            Persist(false);
        }

        private void ShowHistory()
        {
            if (historySearchBox != null) historySearchBox.Text = "";
            RenderHistory();
            historyLayer.Visibility = Visibility.Visible;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (historyBackdrop != null)
            {
                historyBackdrop.Opacity = 0;
                historyBackdrop.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(160))) { EasingFunction = ease });
            }
            if (historySlide != null)
            {
                historySlide.X = -28;
                historySlide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-28, 0, new Duration(TimeSpan.FromMilliseconds(180))) { EasingFunction = ease });
            }
            if (historySearchBox != null) historySearchBox.Focus();
            else Element<Button>("CloseHistoryButton").Focus();
        }

        private void RenderHistory()
        {
            int recentCount = state.Conversations.Count(item => !item.ArchivedAt.HasValue);
            int archivedCount = state.Conversations.Count(item => item.ArchivedAt.HasValue);
            var recentBtn = Element<Button>("RecentHistoryButton");
            var archivedBtn = Element<Button>("ArchivedHistoryButton");
            recentBtn.Content = "最近 (" + recentCount + ")";
            archivedBtn.Content = "已归档 (" + archivedCount + ")";
            recentBtn.Tag = showArchivedHistory ? null : "active";
            archivedBtn.Tag = showArchivedHistory ? "active" : null;

            string query = historySearchBox == null ? "" : (historySearchBox.Text ?? "").Trim();
            historyList.Children.Clear();
            var entries = state.Conversations
                .Where(item => item.ArchivedAt.HasValue == showArchivedHistory)
                .Where(item => string.IsNullOrEmpty(query)
                    || (item.Title != null && item.Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (item.ProjectDirectory != null && item.ProjectDirectory.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (item.Ssh != null && item.Ssh.Directory != null && item.Ssh.Directory.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderByDescending(item => item.UpdatedAt)
                .ToList();

            if (entries.Count == 0)
            {
                string emptyText = !string.IsNullOrEmpty(query)
                    ? "没有匹配“" + query + "”的历史对话。"
                    : (showArchivedHistory ? "还没有归档的对话。" : "还没有保存的对话。");
                var empty = new TextBlock { Text = emptyText, Margin = new Thickness(7, 14, 0, 0), FontSize = 12 };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                historyList.Children.Add(empty);
                return;
            }

            DateTime today = DateTime.Now.Date;
            DateTime weekAgo = today.AddDays(-7);
            string lastGroup = null;

            foreach (Conversation item in entries)
            {
                DateTime localTime = item.UpdatedAt.ToLocalTime();
                string group = localTime.Date == today ? "今天" : localTime.Date >= weekAgo ? "最近 7 天" : "更早";
                if (group != lastGroup)
                {
                    lastGroup = group;
                    var groupLabel = SurfaceMenus.Text(group, "MutedBrush", 10.8, true);
                    groupLabel.Margin = new Thickness(6, historyList.Children.Count == 0 ? 2 : 10, 0, 5);
                    groupLabel.Opacity = 0.85;
                    historyList.Children.Add(groupLabel);
                }

                ChatPane main = item.Panes == null ? null : item.Panes.FirstOrDefault(pane => pane.IsMain);
                AgentKind agent = main == null ? AgentKind.None : main.Agent;
                int openPanes = item.Panes == null ? 0 : item.Panes.Count(p => !p.IsClosed && p.Agent != AgentKind.None);
                bool hasWt = item.Panes != null && item.Panes.Any(p => !p.IsClosed && p.HasWorktree);
                string projName = !string.IsNullOrWhiteSpace(item.ProjectDirectory)
                    ? ProjectFolderName(item.ProjectDirectory)
                    : (item.Ssh != null && item.Ssh.IsConfigured ? ProjectFolderName(item.Ssh.Directory) : null);

                var title = SurfaceMenus.Text(item.Title, "TextBrush", 12.8, true);
                title.TextTrimming = TextTrimming.CharacterEllipsis;

                var metaParts = new List<string>();
                if (agent != AgentKind.None) metaParts.Add(PaneView.PaneTitle(main));
                if (!string.IsNullOrWhiteSpace(projName)) metaParts.Add(projName);
                if (openPanes > 1) metaParts.Add(openPanes + " 窗格");
                metaParts.Add(localTime.Date == today ? localTime.ToString("HH:mm") : localTime.ToString("M月d日"));

                var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
                if (hasWt)
                {
                    var wtDot = new System.Windows.Shapes.Ellipse
                    {
                        Width = 6,
                        Height = 6,
                        Margin = new Thickness(0, 0, 5, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "包含 Git Worktree 隔离分支"
                    };
                    wtDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "CompleteBrush");
                    metaRow.Children.Add(wtDot);
                }
                var date = SurfaceMenus.Text(string.Join(" · ", metaParts), "MutedBrush", 10.8);
                date.TextTrimming = TextTrimming.CharacterEllipsis;
                metaRow.Children.Add(date);

                var label = new StackPanel();
                label.Children.Add(title);
                label.Children.Add(metaRow);

                var row = new DockPanel();
                if (item == workspace)
                {
                    var indicator = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(-2, 2, 7, 2) };
                    indicator.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                    DockPanel.SetDock(indicator, Dock.Left);
                    row.Children.Add(indicator);
                }
                FrameworkElement icon = SurfaceMenus.AgentIcon(agent, 26);
                icon.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);
                row.Children.Add(label);

                Conversation capturedItem = item;
                var button = new Button
                {
                    Content = row,
                    Margin = new Thickness(0, 0, 0, 3),
                    Style = (Style)view.Resources["QuietButton"],
                    Padding = new Thickness(8, 6.5, 6, 6.5),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                AutomationProperties.SetName(button, capturedItem.Title);
                if (capturedItem == workspace) button.SetResourceReference(Button.BackgroundProperty, "MenuHoverBrush");
                button.Click += (sender, args) => { if (capturedItem == workspace) CloseHistory(); else OpenWorkspace(capturedItem); };

                var actions = new Button
                {
                    Content = UiIcons.Icon("more", 13, "MutedBrush", 1.9),
                    Style = (Style)view.Resources["QuietButton"],
                    MinWidth = 26,
                    MinHeight = 26,
                    Padding = new Thickness(4),
                    Margin = new Thickness(2, 0, 0, 3),
                    VerticalAlignment = VerticalAlignment.Center
                };
                AutomationProperties.SetName(actions, capturedItem.Title + " 的历史操作");
                actions.Click += (sender, args) => ShowHistoryActions(actions, capturedItem);

                var entry = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(actions, Dock.Right);
                entry.Children.Add(actions);
                entry.Children.Add(button);
                historyList.Children.Add(entry);
            }
        }

        private void ShowHistoryActions(Button anchor, Conversation item)
        {
            var menu = CreateMenu(anchor);
            AddMenuItem(menu, "重命名…", () => RenameHistory(item));
            AddMenuItem(menu, item.ArchivedAt.HasValue ? "取消归档" : "归档", () => ToggleArchive(item));
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "删除记录…", () => AskDeleteHistory(item));
            menu.IsOpen = true;
        }

        private void RenameHistory(Conversation item)
        {
            if (item == null) return;
            string renamed = SurfaceDialog.PromptText(this, "重命名历史记录",
                "请输入新的对话名称：", item.Title ?? "", "保存", "取消");
            if (string.IsNullOrWhiteSpace(renamed)) return;
            string previous = item.Title;
            item.Title = renamed.Trim();
            if (!Persist(true)) item.Title = previous;
            else SetStatus("对话已重命名为：" + item.Title);
            if (item == workspace) UpdateConversationTitle();
            RenderHistory();
        }

        private void ToggleArchive(Conversation item)
        {
            DateTime? previous = item.ArchivedAt;
            item.ArchivedAt = item.ArchivedAt.HasValue ? (DateTime?)null : DateTime.UtcNow;
            if (!Persist(true)) item.ArchivedAt = previous;
            else SetStatus(item.ArchivedAt.HasValue ? "对话已归档" : "对话已恢复到最近记录");
            RenderHistory();
        }

        private void AskDeleteHistory(Conversation item)
        {
            string busyReason;
            if (item == workspace && !CanSwitchWorkspace(out busyReason))
            {
                SetStatus(busyReason);
                return;
            }
            if (SurfaceDialog.Confirm(this, "删除这条记录？", "只删除协作聊天中的历史记录。各 Agent 自己的原生会话会保留。", item.Title,
                "删除记录", "取消", true)) DeleteHistory(item);
        }

        private void DeleteHistory(Conversation item)
        {
            string busyReason;
            int position = state.Conversations.IndexOf(item);
            if (position < 0 || (item == workspace && !CanSwitchWorkspace(out busyReason))) return;
            state.Conversations.RemoveAt(position);
            if (!Persist(true)) state.Conversations.Insert(position, item);
            else
            {
                if (item == workspace) OpenWorkspace(null);
                SetStatus("已删除这条本地历史记录");
            }
            RenderHistory();
        }

        private void CloseHistory()
        {
            historyLayer.Visibility = Visibility.Collapsed;
            if (IsLoaded) FocusActivePane();
        }

        private bool Persist(bool immediate = false)
        {
            if (stateLoadBlocked)
            {
                if (!stateWarnedBlocked)
                {
                    stateWarnedBlocked = true;
                    status.Text = "历史未保存（只读保护）";
                    ShowToast("启动时读取 history.json 失败，为防覆盖已有记录已暂停写入磁盘。", "error");
                }
                return false;
            }

            if (!immediate)
            {
                persistDirty = true;
                persistTimer.Stop();
                persistTimer.Start();
                return true;
            }

            persistDirty = false;
            persistTimer.Stop();
            try
            {
                byte[] snapshot = store.Serialize(state);
                lock (persistQueueLock)
                {
                    persistQueue = persistQueue.ContinueWith(_ => WriteSnapshotSafely(snapshot),
                        CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                }
                return true;
            }
            catch (Exception error)
            {
                if (error is IOException || error is UnauthorizedAccessException || error is System.Runtime.Serialization.SerializationException)
                {
                    status.Text = "历史未保存";
                    status.ToolTip = error.Message;
                    ShowToast("本地历史未能保存：" + error.Message, "error");
                    return false;
                }
                throw;
            }
        }

        private void FlushPersistenceSync()
        {
            if (stateLoadBlocked) return;
            persistTimer.Stop();
            Task pending;
            if (persistDirty)
            {
                persistDirty = false;
                try
                {
                    byte[] snapshot = store.Serialize(state);
                    lock (persistQueueLock)
                    {
                        persistQueue = persistQueue.ContinueWith(_ => WriteSnapshotSafely(snapshot),
                            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                        pending = persistQueue;
                    }
                    pending.Wait(4000);
                }
                catch { }
            }
            else
            {
                lock (persistQueueLock) pending = persistQueue;
                try { pending.Wait(4000); } catch { }
            }
        }

        private void WriteSnapshotSafely(byte[] snapshot)
        {
            try
            {
                store.WriteAtomically(snapshot);
            }
            catch (Exception error)
            {
                if (error is IOException || error is UnauthorizedAccessException)
                {
                    if (!Dispatcher.HasShutdownStarted)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            status.Text = "历史未保存";
                            status.ToolTip = error.Message;
                            ShowToast("本地历史未能保存：" + error.Message, "error");
                        }));
                    }
                    return;
                }
            }
        }

        internal void ShowToast(string message, string level = "info")
        {
            if (toastHost == null || string.IsNullOrWhiteSpace(message)) return;
            while (toastHost.Children.Count >= 3) toastHost.Children.RemoveAt(0);
            string accent = level == "error" ? "ErrorBrush"
                : level == "warn" ? "AttentionBrush"
                : level == "success" ? "CompleteBrush"
                : "TransferBrush";
            string iconName = level == "error" || level == "warn" ? "alert"
                : level == "success" ? "check"
                : "info";

            var slide = new TranslateTransform(24, 0);
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 8),
                ClipToBounds = true,
                Opacity = 0,
                RenderTransform = slide,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.28, Color = Colors.Black }
            };
            card.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "MenuLineBrush");

            var outer = new DockPanel { LastChildFill = true };
            var bar = new Border { Width = 3.5 };
            bar.SetResourceReference(Border.BackgroundProperty, accent);
            DockPanel.SetDock(bar, Dock.Left);
            outer.Children.Add(bar);

            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(11, 9, 8, 9) };
            Action dismiss = () =>
            {
                if (!toastHost.Children.Contains(card)) return;
                var fadeOut = new DoubleAnimation(card.Opacity, 0.0, new Duration(TimeSpan.FromMilliseconds(150)));
                fadeOut.Completed += (s2, e2) => { if (toastHost.Children.Contains(card)) toastHost.Children.Remove(card); };
                card.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            };
            var closeBtn = new Button
            {
                Content = UiIcons.Icon("close", 11.5, "MutedBrush", 1.9),
                Style = (Style)view.Resources["QuietButton"],
                MinWidth = 22,
                MinHeight = 22,
                Padding = new Thickness(3),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            closeBtn.Click += (s, e) => dismiss();
            DockPanel.SetDock(closeBtn, Dock.Right);
            row.Children.Add(closeBtn);

            FrameworkElement glyph = UiIcons.Icon(iconName, 14, accent, 1.9);
            glyph.Margin = new Thickness(0, 2, 8, 0);
            glyph.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(glyph, Dock.Left);
            row.Children.Add(glyph);

            var textBlock = new TextBlock
            {
                Text = message,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            textBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            row.Children.Add(textBlock);
            outer.Children.Add(row);
            card.Child = outer;
            toastHost.Children.Add(card);

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(24, 0, new Duration(TimeSpan.FromMilliseconds(190))) { EasingFunction = ease });
            card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(180))) { EasingFunction = ease });

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(level == "error" ? 6500 : 4200) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                dismiss();
            };
            timer.Start();
        }

        private void ShowThemeMenu()
        {
            var menu = CreateMenu(themeButton);
            menu.Tag = SurfaceMenus.Heading("外观主题");
            AddMenuItem(menu, "跟随系统", () => SetTheme(ThemeChoice.System), state.Theme == ThemeChoice.System);
            AddMenuItem(menu, "浅色 (Cloud)", () => SetTheme(ThemeChoice.Light), state.Theme == ThemeChoice.Light);
            AddMenuItem(menu, "深色 (Obsidian)", () => SetTheme(ThemeChoice.Dark), state.Theme == ThemeChoice.Dark);
            menu.IsOpen = true;
        }

        private ContextMenu CreateMenu(Button target)
        {
            var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom, FontSize = 13, FontFamily = FontFamily };
            menu.Background = (Brush)Resources["PanelBrush"];
            menu.Foreground = (Brush)Resources["TextBrush"];
            menu.BorderBrush = (Brush)Resources["LineBrush"];
            if (target == themeButton || target == addButton)
            {
                menu.Placement = PlacementMode.Custom;
                menu.CustomPopupPlacementCallback = (popup, anchor, offset) => new[] {
                    new CustomPopupPlacement(new Point(anchor.Width - popup.Width, anchor.Height + 5), PopupPrimaryAxis.Horizontal),
                    new CustomPopupPlacement(new Point(anchor.Width - popup.Width, -popup.Height - 5), PopupPrimaryAxis.Horizontal)
                };
            }
            else menu.VerticalOffset = 5;
            target.ContextMenu = menu;
            menu.Closed += (sender, args) => { if (target.ContextMenu == menu) target.ContextMenu = null; };
            SurfaceMenus.Apply(menu, target);
            return menu;
        }

        private static MenuItem AddMenuItem(ContextMenu menu, string text, Action action, bool selected = false)
        {
            var item = new MenuItem { Header = text, IsCheckable = selected, IsChecked = selected, Foreground = menu.Foreground };
            item.Click += (sender, args) => action();
            menu.Items.Add(item);
            return item;
        }

        private void SetTheme(ThemeChoice theme)
        {
            if (state.Theme == theme) return;
            state.Theme = theme;
            ApplyTheme();
            Persist();
        }

        private void FollowSystemTheme(object sender, UserPreferenceChangedEventArgs args)
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke((Action)(() => { if (state.Theme == ThemeChoice.System) ApplyTheme(); }));
        }

        private void ApplyTheme()
        {
            object windowsLightMode = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            darkTheme = state.Theme == ThemeChoice.Dark || (state.Theme == ThemeChoice.System && 0.Equals(windowsLightMode));
            // Refined Linear / Cursor-inspired palette (Cloud Light vs Obsidian Dark)
            SetBrush("StageBrush", "#F3F5F9", "#090C11");
            SetBrush("PanelBrush", "#FFFFFF", "#10141D");
            SetBrush("SubHeaderBrush", "#F9FAFC", "#131824");
            SetBrush("ChipBrush", "#EFF2F7", "#181F2E");
            SetBrush("SegmentTrackBrush", "#EDF1F7", "#0D111A");
            SetBrush("LineBrush", "#E4E9F1", "#222B3C");
            SetBrush("SubtleLineBrush", "#EDF1F7", "#1B2230");
            SetBrush("MainOutlineBrush", "#60A5FA", "#3B6FD8");
            SetBrush("MainHeaderBrush", "#FAFBFD", "#131926");
            SetBrush("TextBrush", "#0F172A", "#ECF1F8");
            SetBrush("MutedBrush", "#64748B", "#8D9DB5");
            SetBrush("HoverBrush", "#E7ECF3", "#1F283A");
            SetBrush("InputBrush", "#F8FAFC", "#141A26");
            SetBrush("BubbleBrush", "#E4EEFF", "#1B2C49");
            SetBrush("FinalReplyBrush", "#F0FDF7", "#0F241D");
            SetBrush("FinalReplyBorderBrush", "#10B981", "#22916C");
            SetBrush("FinalReplyTextBrush", "#064E3B", "#E6FBF2");
            SetBrush("FinalReplyButtonBrush", "#DCFCE7", "#183C30");
            SetBrush("EventBgBrush", "#F4F6FA", "#141A26");
            SetBrush("EventBorderBrush", "#E2E8F0", "#222B3D");
            SetBrush("ProgressBgBrush", "#F8FAFC", "#121722");
            SetBrush("ProgressBorderBrush", "#CBD5E1", "#28334A");
            SetBrush("CodeHeaderBrush", "#E8EDF5", "#161D2B");
            SetBrush("ActivePillBgBrush", "#EBF3FF", "#162642");
            SetBrush("ActivePillBorderBrush", "#93C5FD", "#2E5699");
            SetBrush("AccentBrush", "#2563EB", "#3B82F6");
            SetBrush("AccentHoverBrush", "#1D4ED8", "#2563EB");
            SetBrush("AccentSubtleBrush", "#EFF6FF", "#162440");
            SetBrush("HintBrush", "#182563EB", "#303B82F6");
            SetBrush("ScrimBrush", "#440F172A", "#A804060A");
            SetBrush("CompleteBrush", "#059669", "#34D399");
            SetBrush("TransferBrush", "#2563EB", "#60A5FA");
            SetBrush("AttentionBrush", "#D97706", "#FBBF24");
            SetBrush("ErrorBrush", "#DC2626", "#F87171");
            SetBrush("DangerBgBrush", "#FEF2F2", "#2A1519");
            SetBrush("DangerBorderBrush", "#FCA5A5", "#692730");
            SetBrush("DiffAddTextBrush", "#166534", "#4ADE80");
            SetBrush("DiffAddBgBrush", "#DCFCE7", "#2022C55E");
            SetBrush("DiffDelTextBrush", "#991B1B", "#F87171");
            SetBrush("DiffDelBgBrush", "#FEE2E2", "#20EF4444");
            SetBrush("DiffHunkBrush", "#1D4ED8", "#60A5FA");
            SetBrush("GridDotBrush", "#CBD5E1", "#222C40");
            SetBrush("ScrollThumbBrush", "#CBD5E1", "#334155");
            SetBrush("MarkdownLinkBrush", "#2563EB", "#60A5FA");
            SetBrush("MarkdownCodeBrush", "#F4F7FB", "#0C1018");
            SetBrush("MarkdownHeaderBrush", "#EAF0F7", "#1A2232");
            SetBrush("MarkdownRuleBrush", "#CBD5E1", "#2D384F");
            SetBrush("SelectionBrush", "#BFDBFE", "#2B4C7E");
            SetBrush("MenuBrush", "#FFFFFF", "#161C29");
            SetBrush("MenuLineBrush", "#E2E8F0", "#293449");
            SetBrush("MenuHoverBrush", "#EFF5FF", "#202A3F");
            UpdateThemeButtonVisual();
            SetCaptionTheme();
            RefreshCanvasEdges();
        }

        private void HandleWindowKeyUp(object sender, KeyEventArgs args)
        {
            if (IsCanvasMode() && nodeCanvas != null) nodeCanvas.HandleKeyUp(args);
        }

        private void SetBrush(string name, string light, string dark)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(darkTheme ? dark : light));
            brush.Freeze();
            Resources[name] = brush;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        private void SetCaptionTheme()
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            int enabled = darkTheme ? 1 : 0;
            if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
            Color panelColor = darkTheme ? Color.FromRgb(0x10, 0x14, 0x1D) : Color.FromRgb(0xFF, 0xFF, 0xFF);
            int colorRef = panelColor.R | (panelColor.G << 8) | (panelColor.B << 16);
            DwmSetWindowAttribute(handle, 35, ref colorRef, sizeof(int));
        }

        private bool CanChangeMainAgent()
        {
            return MainPane.Agent != AgentKind.None && !MainPane.Messages.Any(message => message.FromUser)
                && workspace.Panes.All(pane => string.IsNullOrEmpty(pane.SessionId));
        }

        private void ShowPaneMenu(PaneView pane)
        {
            var menu = CreateMenu(pane.Options);
            menu.Tag = SurfaceMenus.Heading(pane.Name, pane.Data.IsMain ? "主控窗格" : "辅助并发窗格");
            AddMenuItem(menu, "重命名窗格…", () => RenamePane(pane));
            AddMenuItem(menu, focusedPane == pane.Data ? "还原分屏视图" : "放大占满工作区", () => ToggleExpandPane(pane));
            if (pane.Data.IsMain && pane.Data.Agent != AgentKind.None)
            {
                var waitItem = AddMenuItem(menu, mainManualWaiting ? "取消手动等待" : "等待副 Agent 完成", ToggleMainWaiting);
                waitItem.ToolTip = "副 Agent 空闲时立即唤醒主控审阅已有对话。有任务在运行或排队时，等全部结束后再审阅。";
            }
            if (!IsCanvasMode() && !pane.Data.IsMain)
            {
                var visiblePeers = visiblePanes.Where(p => !p.IsMain).ToList();
                int peerIdx = visiblePeers.IndexOf(pane.Data);
                if (peerIdx > 0)
                    AddMenuItem(menu, "向前移动位置", () => MovePaneOrder(pane.Data, -1));
                if (peerIdx >= 0 && peerIdx < visiblePeers.Count - 1)
                    AddMenuItem(menu, "向后移动位置", () => MovePaneOrder(pane.Data, 1));
            }
            if (pane.Data.IsMain && CanChangeMainAgent())
            {
                menu.Items.Add(new Separator());
                AddMenuItem(menu, "更换主控 Agent", () => Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)(() => ShowMainAgentMenu(pane.Options))));
            }
            menu.IsOpen = true;
        }

        private void RenamePane(PaneView pane)
        {
            string renamed = SurfaceDialog.PromptText(this, "重命名窗格", null, pane.Name, "保存", "取消");
            if (string.IsNullOrWhiteSpace(renamed)) return;
            string clean = renamed.Trim();
            if (workspace.Panes.Any(p => p != pane.Data && !p.IsClosed && string.Equals(PaneView.PaneTitle(p), clean, StringComparison.OrdinalIgnoreCase)))
            {
                SetStatus("已有同名窗格「" + clean + "」，请使用其他名称。");
                ShowToast("已有同名窗格「" + clean + "」，请换一个名称以避免 @派发歧义。", "warn");
                return;
            }
            pane.Data.DisplayName = clean;
            pane.Refresh();
            RememberWorkspace();
            SyncVisibleAgents();
            SetStatus("窗格已重命名为：" + pane.Name);
        }

        private void MovePaneOrder(ChatPane pane, int delta)
        {
            if (pane == null || pane.IsMain) return;
            var visiblePeers = visiblePanes.Where(p => !p.IsMain).ToList();
            int peerIdx = visiblePeers.IndexOf(pane);
            int targetPeerIdx = peerIdx + delta;
            if (peerIdx < 0 || targetPeerIdx < 0 || targetPeerIdx >= visiblePeers.Count) return;
            ChatPane neighbor = visiblePeers[targetPeerIdx];
            long expectedEpoch = workspaceEpoch;

            RunWithTransitionOverlay("正在调整窗格位置…", () =>
            {
                if (workspaceEpoch != expectedEpoch || workspace == null) return;
                int index = workspace.Panes.IndexOf(pane);
                int target = workspace.Panes.IndexOf(neighbor);
                if (index < 0 || target < 0) return;
                workspace.Panes[index] = neighbor;
                workspace.Panes[target] = pane;
                RememberWorkspace();
                UpdatePanes();
                SetStatus(delta < 0 ? "已将窗格「" + PaneView.PaneTitle(pane) + "」向前移动" : "已将窗格「" + PaneView.PaneTitle(pane) + "」向后移动");
            });
        }
    }
}
