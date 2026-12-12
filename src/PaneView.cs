using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CollaborationChatPreview
{
    internal sealed class MentionCandidate
    {
        public string PaneId;
        public string Name;
        public AgentKind Agent;
        public string Status;
        public bool Busy;
        public string WorktreeBranch;
    }

    internal sealed class PaneView
    {
        private const double SinglePaneContentWidth = 860;
        private const string ComposerPlaceholder = "写消息…";
        private const string MainComposerPlaceholder = "写消息…  ·  输入 @ 唤起副窗格派发";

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
        public readonly StackPanel RecentProjectsHost;
        public readonly WrapPanel RecentProjectPills;
        public readonly MessageComposer Composer;

        public Action<PaneView> OnRenameRequested;
        public Action<PaneView> OnFoldToggled;
        public Action<ChatMessage> OnDispatchMessageClicked;
        public Func<IList<MentionCandidate>> MentionCandidatesProvider;

        private readonly Border topAccentBar;
        private readonly ScrollViewer scroll;
        private readonly StackPanel messages;
        private readonly StackPanel conversationContent;
        private readonly StackPanel agentQuestions;
        private readonly Button scrollToBottomButton;
        private readonly Border collapsedSummary;
        private readonly Ellipse collapsedStatusDot;
        private readonly TextBlock collapsedStatusLine;
        private readonly TextBlock collapsedPreviewLine;
        private readonly TextBlock collapsedMetaLine;
        private readonly Border collapsedWorktreeTag;
        private readonly TextBlock collapsedWorktreeText;
        private readonly TextBlock placeholder;
        private readonly TextBlock charCounter;
        private readonly StackPanel sendActions;
        private readonly Button steerButton;
        private readonly Button sendButton;
        private readonly DockPanel editBanner;
        private readonly Button cancelEditButton;
        private ChatInput draftBeforeEdit;
        public event Action EditCancelled;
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
        private readonly Ellipse runStatusDot;
        private readonly TextBlock runTimerText;
        private readonly Border activityBadge;
        private readonly TextBlock activity;
        private string currentSettingsCaption;
        private bool settingsAvailable = true;
        private readonly Func<bool> onRead;
        private readonly Action<PaneView, ChatInput> onRetry;
        private readonly Action<PaneView, ChatMessage> onEdit;
        private MessageBubble editableBubble;
        private readonly string imageDirectory;
        private readonly ComposerAttachments attachmentDraft;
        private readonly RowDefinition headerRow;
        private readonly RowDefinition composerSpacer;
        private readonly TextBlock emptyConversation;
        private readonly Border inputArea;
        private bool compact;
        private bool busy;
        private bool isCollapsed;
        private bool showFoldButton;
        private bool isActiveFocus;
        private bool singlePaneMode;
        private bool onlyPane;
        private bool centeredComposer;
        private bool consumeWheelInCanvas;
        private bool autoFollow = true;
        private bool hasUnreadWhileScrolledUp;
        private AgentKind shownIcon;
        private ChatMessage streaming;
        private MessageBubble streamingBubble;
        private ChatInput replyInput;
        private readonly ReplyStream previewReply = new ReplyStream();
        private readonly ReplyStream progressReply = new ReplyStream();
        private readonly ReplyStream finalReply = new ReplyStream();
        private readonly DispatcherTimer streamRefresh;
        private readonly DispatcherTimer runClock;
        private readonly DispatcherTimer resizeDebounce;
        private readonly Stopwatch runWatch = new Stopwatch();
        private int lastToolCount;
        private string currentRunStatus = "就绪";
        private string currentRunDetail = "当前空闲，等待任务。";
        private string currentActivityText = "";
        private string currentActivityBrush = "MutedBrush";
        private string currentActivityDetail;
        private string currentRunBrush = "CompleteBrush";

        // @ mention popup state (main pane only)
        private Popup mentionPopup;
        private StackPanel mentionList;
        private readonly List<MentionCandidate> filteredMentions = new List<MentionCandidate>();
        private readonly List<Border> mentionRows = new List<Border>();
        private int mentionSelectedIndex = -1;
        private bool suppressMentionRefresh;

        public bool IsCollapsed { get { return isCollapsed; } }
        public bool IsBusy { get { return busy; } }
        public int LastToolCount { get { return lastToolCount; } }
        public TimeSpan RunElapsed { get { return runWatch.Elapsed; } }
        public string CurrentRunStatus { get { return currentRunStatus; } }

        public PaneView(ChatPane pane, Action<PaneView, ChatInput> onMessage, Action<PaneView> onStop, Func<bool> onRead,
            string imageDirectory, Action<PaneView, ChatInput> onRetry, Action<PaneView, ChatMessage> onEdit,
            string attachmentDirectory, Action<string> onAttachmentError)
        {
            Data = pane;
            this.onRead = onRead;
            this.onRetry = onRetry;
            this.onEdit = onEdit;
            this.imageDirectory = imageDirectory;
            using (Stream layout = typeof(PaneView).Assembly.GetManifestResourceStream("Pane.xaml"))
                Container = (Border)XamlReader.Load(layout);
            Header = Element<Border>("PaneHeader");
            topAccentBar = Element<Border>("TopAccentBar");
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
            runStatusDot = Element<Ellipse>("RunStatusDot");
            runTimerText = Element<TextBlock>("RunTimerText");
            activityBadge = Element<Border>("ActivityBadge");
            activity = Element<TextBlock>("Activity");
            currentSettingsCaption = pane.SettingsCaption;
            AgentChoices = Element<UniformGrid>("AgentChoices");
            RecentProjectsHost = Element<StackPanel>("RecentProjectsHost");
            RecentProjectPills = Element<WrapPanel>("RecentProjectPills");
            Composer = new MessageComposer();
            Element<Border>("ComposerHost").Child = Composer;
            sendActions = Element<StackPanel>("SendActions");
            steerButton = Element<Button>("SteerButton");
            sendButton = Element<Button>("SendButton");
            editBanner = Element<DockPanel>("EditBanner");
            cancelEditButton = Element<Button>("CancelEditButton");
            cancelEditButton.Click += (sender, args) => CancelEdit();
            stopButton = Element<Button>("StopButton");
            scroll = Element<ScrollViewer>("MessageScroll");
            messages = Element<StackPanel>("Messages");
            conversationContent = Element<StackPanel>("ConversationContent");
            agentQuestions = Element<StackPanel>("AgentQuestions");
            scrollToBottomButton = Element<Button>("ScrollToBottomButton");
            collapsedSummary = Element<Border>("CollapsedSummary");
            collapsedStatusDot = Element<Ellipse>("CollapsedStatusDot");
            collapsedStatusLine = Element<TextBlock>("CollapsedStatusLine");
            collapsedPreviewLine = Element<TextBlock>("CollapsedPreviewLine");
            collapsedMetaLine = Element<TextBlock>("CollapsedMetaLine");
            collapsedWorktreeTag = Element<Border>("CollapsedWorktreeTag");
            collapsedWorktreeText = Element<TextBlock>("CollapsedWorktreeText");
            placeholder = Element<TextBlock>("Placeholder");
            charCounter = Element<TextBlock>("CharCounter");
            if (Data.IsMain) placeholder.Text = MainComposerPlaceholder;
            headerRow = (RowDefinition)Container.FindName("HeaderRow");
            composerSpacer = (RowDefinition)Container.FindName("ComposerSpacer");
            emptyConversation = Element<TextBlock>("EmptyConversation");
            inputArea = Element<Border>("InputArea");

            Options.Content = UiIcons.Icon("more", 14, null, 2.0);
            CloseButton.Content = UiIcons.Icon("close", 12.5, null, 1.9);
            ExpandButton.Content = UiIcons.Icon("expand", 13, null, 1.8);
            FoldButton.Content = UiIcons.Icon("chevron-up", 13, null, 1.9);
            runtimeIconHost.Content = UiIcons.Icon("monitor", 11.5, null, 1.8);
            worktreeIconHost.Content = UiIcons.Icon("branch", 11.5, null, 1.8);
            settingsIconHost.Content = UiIcons.Icon("cpu", 11.5, null, 1.8);
            approvalIconHost.Content = UiIcons.Icon("shield", 11.5, null, 1.8);
            quotaIconHost.Content = UiIcons.Icon("gauge", 11.5, null, 1.8);
            scrollToBottomButton.Content = UiIcons.Icon("arrow-down", 14, "TextBrush", 1.9);
            scrollToBottomButton.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");

            scrollToBottomButton.Click += (sender, args) =>
            {
                autoFollow = true;
                hasUnreadWhileScrolledUp = false;
                ScrollToEnd();
                UpdateScrollToBottomButton();
            };
            scroll.ScrollChanged += (sender, args) =>
            {
                if (args.ExtentHeightChange == 0)
                {
                    autoFollow = scroll.ScrollableHeight - scroll.VerticalOffset <= 12;
                    if (autoFollow) hasUnreadWhileScrolledUp = false;
                }
                UpdateScrollToBottomButton();
            };

            collapsedSummary.MouseLeftButtonDown += (sender, args) =>
            {
                if (args.ClickCount == 2 && isCollapsed && OnFoldToggled != null)
                {
                    args.Handled = true;
                    OnFoldToggled(this);
                }
            };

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
                if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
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

            streamRefresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(320) };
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

            Container.Unloaded += (sender, args) =>
            {
                streamRefresh.Stop();
                runClock.Stop();
                resizeDebounce.Stop();
                SetDotPulse(false);
                SetTopAccentBar(false, "TransferBrush", false);
                CloseMentionPopup();
            };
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

            attachmentDraft = new ComposerAttachments(Composer, inputArea, Element<ScrollViewer>("AttachmentTray"),
                Element<WrapPanel>("AttachmentChips"), Element<Button>("AttachButton"), attachmentDirectory,
                RefreshSendButton, onAttachmentError);
            Composer.TextChanged += (sender, args) =>
            {
                UpdatePlaceholderVisibility();
                RefreshSendButton();
                UpdateCharCounter();
                if (Data.IsMain && !suppressMentionRefresh) RefreshMentionPopup();
            };
            Composer.GotKeyboardFocus += (sender, args) =>
            {
                UpdatePlaceholderVisibility();
                inputArea.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                SetActiveFocus(true);
            };
            Composer.LostKeyboardFocus += (sender, args) =>
            {
                UpdatePlaceholderVisibility();
                inputArea.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                Container.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() =>
                {
                    if (!Composer.IsKeyboardFocusWithin && (mentionPopup == null || !mentionPopup.IsMouseOver))
                        CloseMentionPopup();
                }));
            };
            DataObject.AddPastingHandler(Composer, ChatClipboard.PasteOriginal);
            SurfaceMenus.AddEditorMenu(Composer);
            Composer.PreviewKeyDown += (sender, args) =>
            {
                if (mentionPopup != null && mentionPopup.IsOpen && filteredMentions.Count > 0)
                {
                    if (args.Key == Key.Down)
                    {
                        MoveMentionSelection(1);
                        args.Handled = true;
                        return;
                    }
                    if (args.Key == Key.Up)
                    {
                        MoveMentionSelection(-1);
                        args.Handled = true;
                        return;
                    }
                    if (args.Key == Key.Tab || (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None))
                    {
                        ApplyMentionSelection();
                        args.Handled = true;
                        return;
                    }
                    if (args.Key == Key.Escape)
                    {
                        CloseMentionPopup();
                        args.Handled = true;
                        return;
                    }
                }
                if (args.Key == Key.Escape && CancelEdit()) { args.Handled = true; return; }
                if (args.Key != Key.Enter) return;
                bool steer = busy && Keyboard.Modifiers == ModifierKeys.Control;
                if (!steer && Keyboard.Modifiers != ModifierKeys.None) return;
                args.Handled = true;
                Send(onMessage, steer);
            };
            sendButton.Click += (sender, args) => Send(onMessage);
            steerButton.Click += (sender, args) => Send(onMessage, true);
            stopButton.Click += (sender, args) => onStop(this);
            Container.SizeChanged += (sender, args) => ResizePane(args.NewSize.Height);

            string legacyPrompt = null;
            bool legacyOrderUncertain = false;
            foreach (ChatMessage message in Data.Messages)
            {
                messages.Children.Add(BuildMessageBubble(message, legacyOrderUncertain ? null : legacyPrompt));
                if (message.FromUser && string.IsNullOrEmpty(message.TargetPaneId) && message.Speaker != "你 · 未发送")
                {
                    // Older transcripts recorded queued inputs before their turn started.
                    if (legacyPrompt != null) legacyOrderUncertain = true;
                    legacyPrompt = message.Text;
                }
                else if (message.HasReplyActions || message.Speaker == "协作工具 · 自动唤醒")
                    legacyPrompt = null;
            }
            RefreshEditState();
            if (Data.EditDraft != null) SetDraft(new ChatInput(Data.EditDraft.Text, Data.EditDraft.Attachments));
            Refresh();
            ScrollToEnd();
        }

        private void UpdatePlaceholderVisibility()
        {
            if (placeholder == null) return;
            placeholder.Visibility = (Composer.Text.Length == 0 && (centeredComposer || !Composer.IsKeyboardFocused))
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void HandleDispatchClicked(ChatMessage msg)
        {
            if (OnDispatchMessageClicked != null) OnDispatchMessageClicked(msg);
        }

        public bool FocusAndHighlightMessage(string dispatchId, string fallbackText)
        {
            MessageBubble match = null;
            string trimmedFallback = (fallbackText ?? "").Trim();
            for (int i = messages.Children.Count - 1; i >= 0; i--)
            {
                var bubble = messages.Children[i] as MessageBubble;
                if (bubble == null || bubble.Message == null) continue;
                if (!string.IsNullOrEmpty(dispatchId) && string.Equals(bubble.Message.DispatchId, dispatchId, StringComparison.Ordinal))
                {
                    match = bubble;
                    break;
                }
            }
            if (match == null && !string.IsNullOrEmpty(trimmedFallback))
            {
                for (int i = messages.Children.Count - 1; i >= 0; i--)
                {
                    var bubble = messages.Children[i] as MessageBubble;
                    if (bubble == null || bubble.Message == null || !bubble.Message.FromUser) continue;
                    string candidate = (bubble.Message.Text ?? "").Trim();
                    if (string.Equals(candidate, trimmedFallback, StringComparison.Ordinal))
                    {
                        match = bubble;
                        break;
                    }
                }
            }
            if (match == null) return false;
            autoFollow = false;
            Container.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
            {
                match.BringIntoView();
                match.FlashHighlight();
            }));
            return true;
        }

        private void UpdateCharCounter()
        {
            if (charCounter == null) return;
            int len = Composer.Text == null ? 0 : Composer.Text.Length;
            if (len < 8000)
            {
                charCounter.Visibility = Visibility.Collapsed;
                return;
            }
            int limit = Data.IsMain && Composer.Text.StartsWith("@", StringComparison.Ordinal) ? 10000 : 12000;
            charCounter.Text = string.Format("{0:0.0}k/{1}k", len / 1000.0, limit / 1000);
            charCounter.SetResourceReference(TextBlock.ForegroundProperty, len > limit ? "ErrorBrush" : "AttentionBrush");
            charCounter.Visibility = Visibility.Visible;
        }

        private void EnsureMentionPopup()
        {
            if (mentionPopup != null) return;
            mentionList = new StackPanel();
            var scroller = new ScrollViewer
            {
                Content = mentionList,
                MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var title = SurfaceMenus.Text("直接派发给副窗格", "MutedBrush", 10.5, true);
            title.Margin = new Thickness(8, 5, 8, 5);
            var dock = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(title, Dock.Top);
            dock.Children.Add(title);
            dock.Children.Add(scroller);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                MinWidth = 256,
                MaxWidth = 360,
                Child = dock,
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.28, Color = Colors.Black }
            };
            card.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "MenuLineBrush");

            mentionPopup = new Popup
            {
                PlacementTarget = inputArea,
                Placement = PlacementMode.Top,
                VerticalOffset = -4,
                AllowsTransparency = true,
                StaysOpen = true,
                Focusable = false,
                Child = card
            };
        }

        private void RefreshMentionPopup()
        {
            if (!Data.IsMain || MentionCandidatesProvider == null || Data.Agent == AgentKind.None)
            {
                CloseMentionPopup();
                return;
            }
            string text = Composer.Text ?? "";
            int caret = Composer.CaretIndex;
            if (!text.StartsWith("@", StringComparison.Ordinal) || caret <= 0)
            {
                CloseMentionPopup();
                return;
            }
            string prefix = text.Substring(1, Math.Min(caret - 1, text.Length - 1));
            if (prefix.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0)
            {
                CloseMentionPopup();
                return;
            }

            IList<MentionCandidate> all = MentionCandidatesProvider();
            if (all == null || all.Count == 0)
            {
                CloseMentionPopup();
                return;
            }

            filteredMentions.Clear();
            foreach (MentionCandidate c in all)
            {
                if (string.IsNullOrEmpty(prefix)
                    || (c.Name != null && c.Name.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (c.PaneId != null && c.PaneId.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0)
                    || AgentName(c.Agent).IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    filteredMentions.Add(c);
                }
            }

            if (filteredMentions.Count == 0)
            {
                CloseMentionPopup();
                return;
            }

            EnsureMentionPopup();
            SyncPopupResources();
            mentionList.Children.Clear();
            mentionRows.Clear();
            for (int i = 0; i < filteredMentions.Count; i++)
            {
                MentionCandidate candidate = filteredMentions[i];
                int capturedIndex = i;
                var rowDock = new DockPanel { LastChildFill = true };

                if (!string.IsNullOrWhiteSpace(candidate.Status))
                {
                    var st = SurfaceMenus.Text(candidate.Status, candidate.Busy ? "AttentionBrush" : "MutedBrush", 10.5, candidate.Busy);
                    st.VerticalAlignment = VerticalAlignment.Center;
                    st.Margin = new Thickness(8, 0, 0, 0);
                    DockPanel.SetDock(st, Dock.Right);
                    rowDock.Children.Add(st);
                }

                FrameworkElement icon = SurfaceMenus.AgentIcon(candidate.Agent, 22);
                icon.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(icon, Dock.Left);
                rowDock.Children.Add(icon);

                var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var nameText = SurfaceMenus.Text(candidate.Name, "TextBrush", 12.2, true);
                nameText.TextTrimming = TextTrimming.CharacterEllipsis;
                labelStack.Children.Add(nameText);
                if (!string.IsNullOrWhiteSpace(candidate.WorktreeBranch))
                {
                    var wtText = SurfaceMenus.Text(candidate.WorktreeBranch, "CompleteBrush", 10.2);
                    wtText.TextTrimming = TextTrimming.CharacterEllipsis;
                    labelStack.Children.Add(wtText);
                }
                rowDock.Children.Add(labelStack);

                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(0, 1, 0, 1),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand,
                    Child = rowDock
                };
                rowBorder.MouseEnter += (s, e) => HighlightMentionRow(capturedIndex);
                rowBorder.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    mentionSelectedIndex = capturedIndex;
                    ApplyMentionSelection();
                };
                mentionRows.Add(rowBorder);
                mentionList.Children.Add(rowBorder);
            }

            HighlightMentionRow(0);
            mentionPopup.IsOpen = true;
        }

        private void SyncPopupResources()
        {
            if (mentionPopup == null) return;
            var card = mentionPopup.Child as FrameworkElement;
            if (card == null) return;
            foreach (string key in new[] { "MenuBrush", "MenuLineBrush", "MenuHoverBrush", "TextBrush", "MutedBrush", "CompleteBrush", "AttentionBrush", "TransferBrush", "InputBrush" })
            {
                object val = Container.TryFindResource(key);
                if (val != null) card.Resources[key] = val;
            }
        }

        private void HighlightMentionRow(int index)
        {
            if (mentionRows.Count == 0) { mentionSelectedIndex = -1; return; }
            mentionSelectedIndex = Math.Max(0, Math.Min(index, mentionRows.Count - 1));
            for (int i = 0; i < mentionRows.Count; i++)
            {
                if (i == mentionSelectedIndex)
                    mentionRows[i].SetResourceReference(Border.BackgroundProperty, "MenuHoverBrush");
                else
                    mentionRows[i].Background = Brushes.Transparent;
            }
        }

        private void MoveMentionSelection(int delta)
        {
            if (mentionRows.Count == 0) return;
            int next = (mentionSelectedIndex + delta + mentionRows.Count) % mentionRows.Count;
            HighlightMentionRow(next);
        }

        private void ApplyMentionSelection()
        {
            if (mentionSelectedIndex < 0 || mentionSelectedIndex >= filteredMentions.Count) return;
            MentionCandidate chosen = filteredMentions[mentionSelectedIndex];
            string text = Composer.Text ?? "";
            int caret = Composer.CaretIndex;
            string rest = caret < text.Length ? text.Substring(caret) : "";
            string insert = "@" + chosen.Name + (rest.StartsWith(" ", StringComparison.Ordinal) ? "" : " ");
            suppressMentionRefresh = true;
            try
            {
                Composer.ReplaceMention(caret, insert);
            }
            finally
            {
                suppressMentionRefresh = false;
            }
            CloseMentionPopup();
            Composer.Focus();
        }

        internal void CloseMentionPopup()
        {
            if (mentionPopup != null) mentionPopup.IsOpen = false;
            filteredMentions.Clear();
            mentionRows.Clear();
            mentionSelectedIndex = -1;
        }

        public void Dispose()
        {
            streamRefresh.Stop();
            runClock.Stop();
            resizeDebounce.Stop();
            SetDotPulse(false);
            SetTopAccentBar(false, "TransferBrush", false);
            CloseMentionPopup();
        }

        private void UpdateScrollToBottomButton()
        {
            if (scrollToBottomButton == null || isCollapsed) return;
            bool scrolledUp = scroll.ScrollableHeight > 60 && (scroll.ScrollableHeight - scroll.VerticalOffset) > 72;
            if (!scrolledUp) hasUnreadWhileScrolledUp = false;
            scrollToBottomButton.Visibility = scrolledUp ? Visibility.Visible : Visibility.Collapsed;
            scrollToBottomButton.SetResourceReference(Control.BorderBrushProperty, hasUnreadWhileScrolledUp ? "AccentBrush" : "MenuLineBrush");
        }

        public void SetSinglePaneMode(bool single)
        {
            if (singlePaneMode == single) return;
            singlePaneMode = single;
            conversationContent.MaxWidth = single ? SinglePaneContentWidth : double.PositiveInfinity;
            conversationContent.HorizontalAlignment = single ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            UpdateComposerWidth();
            ResizeMessages();
        }

        public void SetOnlyPane(bool only)
        {
            if (onlyPane == only) return;
            onlyPane = only;
            UpdateEmptyConversation();
        }

        private void UpdateComposerWidth()
        {
            inputArea.MaxWidth = singlePaneMode || centeredComposer ? SinglePaneContentWidth : double.PositiveInfinity;
        }

        private void UpdateEmptyConversation()
        {
            bool empty = Data.Agent != AgentKind.None && !isCollapsed && messages.Children.Count == 0
                && agentQuestions.Children.Count == 0 && streaming == null;
            emptyConversation.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            bool centered = onlyPane && Data.IsMain && empty;
            if (centeredComposer == centered) return;

            centeredComposer = centered;
            Grid.SetRow(emptyConversation, centered ? 3 : 2);
            composerSpacer.Height = centered ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            emptyConversation.FontSize = centered ? 24 : 14;
            emptyConversation.Margin = centered ? new Thickness(16, 0, 16, 16) : new Thickness(16);
            placeholder.Text = centered ? ComposerPlaceholder : MainComposerPlaceholder;
            UpdatePlaceholderVisibility();
            UpdateComposerWidth();
            ResizePane(Container.ActualHeight);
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
            if (!collapsed)
            {
                ResizeMessages();
                if (streamingBubble != null) RefreshStream();
            }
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
            if (agent == AgentKind.None) return "主对话";
            AgentCatalog.Entry meta = AgentCatalog.Get(agent);
            return meta != null ? meta.Name : "Agent";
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
                icon.Content = selected ? SurfaceMenus.AgentIcon(Data.Agent, 22) : null;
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
            UpdateEmptyConversation();
            inputArea.Visibility = selected && !isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            scroll.Visibility = selected && !isCollapsed ? Visibility.Visible : Visibility.Collapsed;
            if (isCollapsed || !selected) scrollToBottomButton.Visibility = Visibility.Collapsed;
            if (selected && isCollapsed) UpdateCollapsedSummary();
        }

        public void UpdateCollapsedSummary()
        {
            if (!isCollapsed) return;
            bool hasQuestions = agentQuestions.Children.Count != 0;
            string statusLine = hasQuestions ? "等待你回答" : string.IsNullOrWhiteSpace(currentRunStatus) ? "就绪" : currentRunStatus;
            if (!string.IsNullOrWhiteSpace(runTimerText.Text)) statusLine += " · " + runTimerText.Text;
            collapsedStatusLine.Text = statusLine;
            collapsedStatusDot.SetResourceReference(Shape.FillProperty, hasQuestions ? "AttentionBrush" : busy ? "TransferBrush" : currentRunBrush);

            if (Data.HasWorktree)
            {
                collapsedWorktreeText.Text = worktreeCaption.Text;
                collapsedWorktreeTag.Visibility = Visibility.Visible;
            }
            else
            {
                collapsedWorktreeTag.Visibility = Visibility.Collapsed;
            }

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
            WorktreeButton.Visibility = Data.HasWorktree || !Data.IsMain ? Visibility.Visible : Visibility.Collapsed;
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
            runtimeIconHost.Content = UiIcons.Icon(Data.UseSsh ? "globe" : "monitor", 11.5, null, 1.8);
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
            return name.Length > 14 ? name.Substring(0, 13) + "…" : name;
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
                approvalCaption.Text = "由我审";
                ApprovalButton.SetResourceReference(Control.ForegroundProperty, "TransferBrush");
                ApprovalButton.ToolTip = "审批模式：由我审批（本地安全规则放行只读探查与 Worktree 隔离目录内编辑，其余操作一律由你亲自确认 · 零隐性模型调用）\n点击切换";
            }
        }

        public bool HasDraft
        {
            get { return attachmentDraft.Any || !string.IsNullOrWhiteSpace(Composer.Text); }
        }

        public void SetDraft(ChatInput input)
        {
            Composer.Text = input == null ? "" : input.Text;
            attachmentDraft.Replace(input == null ? null : input.Attachments);
        }

        private void RefreshSendButton()
        {
            sendButton.IsEnabled = Data.Agent != AgentKind.None && HasDraft;
            steerButton.Visibility = CanSteer ? Visibility.Visible : Visibility.Collapsed;
            steerButton.IsEnabled = CanSteer && HasDraft;
        }

        private bool CanSteer
        {
            get { return busy && Data.Agent == AgentKind.Codex && !attachmentDraft.Any; }
        }

        private void Send(Action<PaneView, ChatInput> onMessage, bool steer = false)
        {
            if (Data.Agent == AgentKind.None || !HasDraft) return;
            CloseMentionPopup();
            onMessage(this, new ChatInput(Composer.Text, attachmentDraft.Snapshot(), steer && CanSteer));
        }

        private MessageBubble BuildMessageBubble(ChatMessage message, string legacyPrompt = null)
        {
            Action retry = null;
            if (message.HasReplyActions && onRetry != null)
            {
                var input = new ChatInput(message.RetryText ?? legacyPrompt, message.RetryAttachments);
                // Wake reports and some older replies have no replayable user prompt.
                // Identify the answer in the current session without replaying a dispatch.
                if (!input.HasContent)
                    input = new ChatInput("请根据已有对话重新生成下面这条回答。只更新回答，不要重复执行任务或派发操作。原回答开头：\n"
                        + LiveBridge.SafeSubstring(message.Text, 240));
                retry = () => onRetry(this, input);
            }
            Action edit = message.CanEdit ? (Action)(() => onEdit(this, message)) : null;
            var bubble = new MessageBubble(message, Data.IsMain, onRead, HandleDispatchClicked, imageDirectory, retry, edit);
            bubble.SetRetryEnabled(!busy && Data.EditDraft == null);
            return bubble;
        }

        public void AddMessage(ChatMessage message)
        {
            if (message.FromUser) autoFollow = true;
            bool follow = message.FromUser || autoFollow || AtEnd();
            Data.Messages.Add(message);
            var bubble = BuildMessageBubble(message);
            messages.Children.Add(bubble);
            if (message.CanEdit) UpdateEditAction();
            Refresh();
            if (!isCollapsed) bubble.Configure(AvailableMessageWidth(), compact);
            if (follow) ScrollToEnd();
            else
            {
                hasUnreadWhileScrolledUp = true;
                UpdateScrollToBottomButton();
            }
        }

        public void SetBusy(bool value)
        {
            if (busy != value)
                foreach (MessageBubble bubble in messages.Children.OfType<MessageBubble>())
                    bubble.SetRetryEnabled(!value && Data.EditDraft == null);
            busy = value;
            cancelEditButton.IsEnabled = !busy;
            if (editableBubble != null) editableBubble.SetEditState(Data.EditDraft == null, !busy);
            sendButton.Content = busy ? "排队" : Data.EditDraft != null ? "发送修改" : "发送";
            RefreshSendButton();
            sendButton.ToolTip = busy ? "排队发送 (Enter) · 换行 (Shift+Enter)" : "发送 (Enter) · 换行 (Shift+Enter)";
            stopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            SettingsButton.IsEnabled = !busy;
            ApprovalButton.IsEnabled = !busy;
            RuntimeButton.IsEnabled = !busy;
            WorktreeButton.IsEnabled = !busy;
            RefreshSettingsCaption();
            SyncHeaderStatusVisual();
        }

        private void UpdateEditAction()
        {
            if (editableBubble != null) editableBubble.SetEditState(false, false);
            editableBubble = messages.Children.OfType<MessageBubble>().LastOrDefault(bubble => bubble.Message.CanEdit);
            if (editableBubble != null) editableBubble.SetEditState(Data.EditDraft == null, !busy);
        }

        private void RefreshEditState()
        {
            bool editing = Data.EditDraft != null;
            editBanner.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
            sendButton.Content = busy ? "排队" : editing ? "发送修改" : "发送";
            foreach (MessageBubble bubble in messages.Children.OfType<MessageBubble>())
                bubble.SetRetryEnabled(!busy && !editing);
            UpdateEditAction();
        }

        public void BeginEdit(ChatMessage message)
        {
            if (busy || Data.EditDraft != null || !Data.Messages.Contains(message)) return;
            draftBeforeEdit = new ChatInput(Composer.Text, attachmentDraft.Snapshot());
            Data.EditDraft = message;
            RefreshEditState();
            SetDraft(new ChatInput(message.Text, message.Attachments));
            Composer.Focus();
            Composer.MoveToEnd();
        }

        public bool CancelEdit()
        {
            if (Data.EditDraft == null || busy) return false;
            // Older versions already removed the original before saving the draft.
            if (Data.EditIndex < 0) AddMessage(Data.EditDraft);
            EndEdit();
            if (EditCancelled != null) EditCancelled();
            return true;
        }

        public void CommitEdit()
        {
            int index = Data.EditIndex;
            if (index >= 0)
            {
                var removed = new HashSet<ChatMessage>(Data.Messages.Skip(index));
                foreach (MessageBubble bubble in messages.Children.OfType<MessageBubble>().Where(bubble => removed.Contains(bubble.Message)).ToList())
                    messages.Children.Remove(bubble);
                Data.Messages.RemoveRange(index, Data.Messages.Count - index);
            }
            Data.SessionId = null;
            Data.SessionBinding = null;
            EndEdit();
        }

        private void EndEdit()
        {
            Data.EditDraft = null;
            SetDraft(draftBeforeEdit);
            draftBeforeEdit = null;
            RefreshEditState();
            Composer.Focus();
            Composer.MoveToEnd();
        }

        public void ShowAgentQuestion(AgentQuestionCard card)
        {
            if (FindAgentQuestion(card.RunId, card.RequestId) != null) return;
            bool follow = autoFollow || AtEnd();
            card.Width = Math.Min(AgentQuestionCard.PreferredWidth, AvailableMessageWidth());
            agentQuestions.Children.Add(card);
            UpdateAgentQuestionStatus();
            if (follow) ScrollToEnd();
            else
            {
                hasUnreadWhileScrolledUp = true;
                UpdateScrollToBottomButton();
            }
        }

        public AgentQuestionCard FindAgentQuestion(string run, string requestId)
        {
            return agentQuestions.Children.OfType<AgentQuestionCard>()
                .FirstOrDefault(card => card.RunId == run && card.RequestId == requestId);
        }

        public void ClearAgentQuestions(string run = null, string requestId = null)
        {
            var expired = agentQuestions.Children.OfType<AgentQuestionCard>().Where(card =>
                (run == null || card.RunId == run) && (requestId == null || card.RequestId == requestId)).ToList();
            if (expired.Count == 0) return;
            foreach (AgentQuestionCard card in expired) agentQuestions.Children.Remove(card);
            UpdateAgentQuestionStatus();
        }

        private void UpdateAgentQuestionStatus()
        {
            UpdateEmptyConversation();
            SyncHeaderStatusVisual();
            if (isCollapsed) UpdateCollapsedSummary();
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
            quotaCaption.Text = string.IsNullOrWhiteSpace(summary) ? "待连接" : summary;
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

        private void SetTopAccentBar(bool visible, string brushKey, bool pulsing)
        {
            if (topAccentBar == null) return;
            if (!visible)
            {
                topAccentBar.BeginAnimation(UIElement.OpacityProperty, null);
                topAccentBar.Opacity = 1.0;
                topAccentBar.Visibility = Visibility.Collapsed;
                return;
            }
            topAccentBar.SetResourceReference(Border.BackgroundProperty, brushKey);
            topAccentBar.Visibility = Visibility.Visible;
            if (pulsing)
            {
                var anim = new DoubleAnimation(1.0, 0.35, new Duration(TimeSpan.FromMilliseconds(1050)))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                Timeline.SetDesiredFrameRate(anim, 24);
                topAccentBar.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            else
            {
                topAccentBar.BeginAnimation(UIElement.OpacityProperty, null);
                topAccentBar.Opacity = 0.9;
            }
        }

        private void SyncHeaderStatusVisual()
        {
            string display;
            string brush;
            string tip;
            bool showTimer = !string.IsNullOrWhiteSpace(runTimerText.Text);

            if (agentQuestions.Children.Count != 0)
            {
                display = "等待你回答";
                brush = "AttentionBrush";
                tip = "在当前窗格提交答案或跳过。";
                SetTopAccentBar(true, brush, false);
            }
            else if (busy || runWatch.IsRunning)
            {
                display = !string.IsNullOrWhiteSpace(currentRunStatus) && currentRunStatus != "就绪"
                    ? currentRunStatus
                    : (string.IsNullOrWhiteSpace(currentActivityText) ? "运行中" : currentActivityText);
                brush = currentRunBrush == "AttentionBrush" ? "AttentionBrush" : "TransferBrush";
                tip = string.IsNullOrWhiteSpace(currentRunDetail) ? display : currentRunDetail;
                bool isApprovalWait = display.IndexOf("审批", StringComparison.Ordinal) >= 0;
                SetTopAccentBar(true, isApprovalWait ? "AttentionBrush" : "TransferBrush", true);
            }
            else if (!string.IsNullOrWhiteSpace(currentActivityText))
            {
                display = currentActivityText;
                brush = string.IsNullOrWhiteSpace(currentActivityBrush) ? "MutedBrush" : currentActivityBrush;
                tip = !string.IsNullOrWhiteSpace(currentActivityDetail) ? currentActivityDetail
                    : (!string.IsNullOrWhiteSpace(currentRunDetail) ? currentRunDetail : display);
                bool showBar = brush == "ErrorBrush" || display == "待合并" || display.StartsWith("休眠", StringComparison.Ordinal);
                SetTopAccentBar(showBar, brush, display.StartsWith("休眠", StringComparison.Ordinal));
            }
            else if (!string.IsNullOrWhiteSpace(currentRunStatus) && currentRunStatus != "就绪")
            {
                display = currentRunStatus;
                brush = currentRunBrush;
                tip = currentRunDetail;
                SetTopAccentBar(brush == "ErrorBrush", brush, false);
            }
            else
            {
                display = "";
                brush = "CompleteBrush";
                tip = currentRunDetail;
                SetTopAccentBar(false, "TransferBrush", false);
            }

            activity.Text = display;
            activityBadge.Visibility = string.IsNullOrEmpty(display) ? Visibility.Collapsed : Visibility.Visible;
            activity.SetResourceReference(TextBlock.ForegroundProperty, brush);
            runStatusDot.SetResourceReference(Shape.FillProperty, brush);
            runTimerText.Visibility = showTimer && !string.IsNullOrEmpty(display) ? Visibility.Visible : Visibility.Collapsed;
            activityBadge.ToolTip = tip;
        }

        public void ResetRunStatus()
        {
            runClock.Stop();
            runWatch.Reset();
            SetDotPulse(false);
            lastToolCount = 0;
            currentRunStatus = "就绪";
            currentRunDetail = "当前空闲，等待任务。";
            currentRunBrush = "CompleteBrush";
            runTimerText.Text = "";
            SyncHeaderStatusVisual();
            if (isCollapsed) UpdateCollapsedSummary();
        }

        public void StartRunStatus(string label = "连接并准备中…")
        {
            lastToolCount = 0;
            runWatch.Restart();
            runClock.Start();
            SetDotPulse(true);
            currentRunStatus = label;
            currentRunDetail = label;
            currentRunBrush = "TransferBrush";
            UpdateRunTimerText();
            SyncHeaderStatusVisual();
        }

        public void UpdateLiveStatus(string label, int toolCount, string detail)
        {
            if (toolCount > lastToolCount) lastToolCount = toolCount;
            if (!string.IsNullOrWhiteSpace(label)) currentRunStatus = label;
            if (!string.IsNullOrWhiteSpace(detail)) currentRunDetail = detail;
            currentRunBrush = (!string.IsNullOrWhiteSpace(currentRunStatus) && currentRunStatus.IndexOf("审批", StringComparison.Ordinal) >= 0)
                ? "AttentionBrush"
                : "TransferBrush";
            UpdateRunTimerText();
            SyncHeaderStatusVisual();
        }

        public void FinishRunStatus(bool success, bool cancelled, string errorDetail = null)
        {
            runClock.Stop();
            runWatch.Stop();
            SetDotPulse(false);
            string elapsed = FormatElapsed(runWatch.Elapsed);
            string steps = lastToolCount > 0 ? string.Format(" · {0}步", lastToolCount) : "";
            if (success)
            {
                currentRunStatus = "本轮完成" + steps;
                currentRunDetail = "本轮已完成（耗时 " + elapsed + (lastToolCount > 0 ? "，执行 " + lastToolCount + " 次工具" : "") + "）";
                currentRunBrush = "CompleteBrush";
            }
            else if (cancelled)
            {
                currentRunStatus = "已停止" + steps;
                currentRunDetail = "本轮已停止（耗时 " + elapsed + "）";
                currentRunBrush = "MutedBrush";
            }
            else
            {
                bool isTimeout = !string.IsNullOrWhiteSpace(errorDetail) && errorDetail.IndexOf("超时", StringComparison.Ordinal) >= 0;
                currentRunStatus = (isTimeout ? "运行超时" : "运行失败") + steps;
                currentRunDetail = string.IsNullOrWhiteSpace(errorDetail) ? currentRunStatus : errorDetail;
                currentRunBrush = "ErrorBrush";
            }
            runTimerText.Text = elapsed;
            SyncHeaderStatusVisual();
            if (isCollapsed) UpdateCollapsedSummary();
        }

        private void UpdateRunTimerText()
        {
            if (!runWatch.IsRunning) return;
            string elapsed = FormatElapsed(runWatch.Elapsed);
            runTimerText.Text = lastToolCount > 0 ? string.Format("{0} · {1}步", elapsed, lastToolCount) : elapsed;
            runTimerText.Visibility = Visibility.Visible;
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
            settingsCaption.Text = string.IsNullOrEmpty(currentSettingsCaption) ? "默认模型" : currentSettingsCaption;
            SettingsButton.ToolTip = busy ? "本轮结束后可以调整模型与权限设置" :
                string.IsNullOrEmpty(currentSettingsCaption) ? "点击选择模型、思考强度、模式与权限" : currentSettingsCaption + "\n(点击切换)";
        }

        public void SetActivity(string text, string brush, string detail = null)
        {
            currentActivityText = text ?? "";
            currentActivityBrush = string.IsNullOrWhiteSpace(brush) ? "MutedBrush" : brush;
            currentActivityDetail = detail;
            SyncHeaderStatusVisual();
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

        public void BeginReplyStream(ChatInput input)
        {
            if (streamingBubble != null) FinishStream(false);
            else ClearReplyStreams();
            replyInput = input;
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
                bool follow = autoFollow || AtEnd();
                streaming = new ChatMessage { Speaker = Name + " · 进展", Kind = "progress", Text = delta, CreatedAt = DateTime.UtcNow };
                streamingBubble = new MessageBubble(streaming, Data.IsMain, onRead);
                messages.Children.Add(streamingBubble);
                Refresh();
                if (!isCollapsed) streamingBubble.Configure(AvailableMessageWidth(), compact);
                if (follow) ScrollToEnd();
                else
                {
                    hasUnreadWhileScrolledUp = true;
                    UpdateScrollToBottomButton();
                }
            }
            if (!streamRefresh.IsEnabled)
            {
                streamRefresh.Interval = TimeSpan.FromMilliseconds(previewReply.Text.Length >= 4096 ? 160 : 350);
                streamRefresh.Start();
            }
            return true;
        }

        public ChatInput FinishStream(bool success, string pendingDialogRun = null, string[] pendingDialogSteers = null)
        {
            DateTime started = streaming == null ? DateTime.UtcNow : streaming.CreatedAt;
            if (streamingBubble != null)
            {
                streamRefresh.Stop();
                if (success) messages.Children.Remove(streamingBubble);
                else
                {
                    streaming.Text = previewReply.Text.ToString();
                    if (!isCollapsed) streamingBubble.Render(true, false);
                    Data.Messages.Add(streaming);
                }
                streaming = null;
                streamingBubble = null;
            }
            else if (!success && (progressReply.Text.Length != 0 || finalReply.Text.Length != 0))
            {
                string partial = progressReply.Text.Length != 0 ? progressReply.Text.ToString() : finalReply.Text.ToString();
                AddMessage(new ChatMessage { Speaker = Name + " · 进展", Kind = "progress", Text = partial, CreatedAt = started });
            }
            if (!success && streaming == null && finalReply.Text.Length != 0 && previewReply.Text.Length == 0)
            {
                AddMessage(new ChatMessage { Speaker = Name, Kind = "partial", Text = finalReply.Text.ToString(), CreatedAt = DateTime.UtcNow });
            }
            if (success)
            {
                string progress = progressReply.Text.ToString();
                if (!string.IsNullOrWhiteSpace(progress))
                    AddMessage(new ChatMessage { Speaker = Name + " · 进展", Kind = "progress", Text = progress, CreatedAt = started });
                if (finalReply.Text.Length != 0)
                    AddMessage(new ChatMessage
                    {
                        Speaker = Name, Kind = "assistant", Text = finalReply.Text.ToString(),
                        CreatedAt = DateTime.UtcNow, IsFinalReply = Data.IsMain,
                        PendingDialogRun = pendingDialogRun, PendingDialogSteers = pendingDialogSteers,
                        RetryText = replyInput == null ? "" : replyInput.Text,
                        RetryAttachments = replyInput == null || replyInput.Attachments.Length == 0 ? null : replyInput.Attachments
                    });
                else
                    Refresh();
            }
            ClearReplyStreams();
            ChatInput input = replyInput;
            replyInput = null;
            return input;
        }

        private void ClearReplyStreams()
        {
            previewReply.Clear();
            progressReply.Clear();
            finalReply.Clear();
        }

        private void RefreshStream()
        {
            if (streamingBubble == null) return;
            streaming.Text = previewReply.Text.ToString();
            if (isCollapsed)
            {
                UpdateCollapsedSummary();
                return;
            }
            bool follow = autoFollow || AtEnd();
            bool plainMode = streaming.Text.Length >= 4096;
            streamingBubble.Render(false, plainMode);
            if (follow) ScrollToEnd();
            else
            {
                hasUnreadWhileScrolledUp = true;
                UpdateScrollToBottomButton();
            }
        }

        private bool AtEnd()
        {
            return scroll.ScrollableHeight - scroll.VerticalOffset <= 6;
        }

        internal void ScrollToEnd()
        {
            Container.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => scroll.ScrollToEnd()));
        }

        private void ResizePane(double height)
        {
            bool useCompactLayout = height > 0 && height < 230;
            if (compact != useCompactLayout)
            {
                compact = useCompactLayout;
                headerRow.Height = new GridLength(compact ? 34 : 40);
                conversationContent.Margin = compact ? new Thickness(8, 6, 8, 2) : new Thickness(16, 12, 16, 8);
                ScrollToEnd();
            }
            bool roomy = centeredComposer && !compact;
            inputArea.Margin = compact ? new Thickness(6, 3, 6, 6) : roomy ? new Thickness(24, 0, 24, 0) : new Thickness(12, 4, 12, 11);
            inputArea.CornerRadius = new CornerRadius(roomy ? 16 : 10);
            inputArea.Padding = new Thickness(compact ? 2 : roomy ? 6 : 4);
            Composer.MinHeight = compact ? 28 : roomy ? 44 : 36;
            Composer.FontSize = placeholder.FontSize = roomy ? 15 : 13;
            Thickness editorPadding = compact ? new Thickness(6, 5, 3, 5) : roomy ? new Thickness(13, 11, 6, 10) : new Thickness(9, 8, 4, 8);
            Composer.Padding = editorPadding;
            placeholder.Margin = new Thickness(editorPadding.Left + 2, editorPadding.Top, editorPadding.Right, editorPadding.Bottom);
            sendButton.MinWidth = roomy ? 64 : 54;
            sendButton.MinHeight = compact ? 26 : roomy ? 36 : 30;
            sendActions.Orientation = Container.ActualWidth < 340 ? Orientation.Vertical : Orientation.Horizontal;
            steerButton.MinHeight = sendButton.MinHeight;
            bool narrow = Container.ActualWidth > 0 && Container.ActualWidth < 240;
            stopButton.Content = narrow ? (object)UiIcons.Icon("stop", 11, null, 2.0) : "停止";
            stopButton.MinWidth = narrow ? 28 : 46;
            stopButton.MinHeight = sendButton.MinHeight;
            double heightLimit = compact ? 56 : 116;
            Composer.MaxHeight = Math.Max(Composer.MinHeight, Math.Min(heightLimit, height > 0 ? height * 0.34 : heightLimit));
            if (!resizeDebounce.IsEnabled) resizeDebounce.Start();
            else { resizeDebounce.Stop(); resizeDebounce.Start(); }
        }

        private double AvailableMessageWidth()
        {
            double hostWidth = Container.ActualWidth > 0 ? Container.ActualWidth : (double.IsNaN(Container.Width) ? 500 : Container.Width);
            double effectiveWidth = singlePaneMode ? Math.Min(hostWidth, SinglePaneContentWidth) : hostWidth;
            return Math.Max(120, effectiveWidth - (compact ? 24 : 38));
        }

        internal void ResizeMessages()
        {
            if (isCollapsed) return;
            double available = AvailableMessageWidth();
            foreach (MessageBubble group in messages.Children) group.Configure(available, compact);
            foreach (AgentQuestionCard card in agentQuestions.Children)
                card.Width = Math.Min(AgentQuestionCard.PreferredWidth, available);
        }
    }
}
