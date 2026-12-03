using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CollaborationChatPreview
{
    internal sealed class OrchestratorPolicyDialog
    {
        private readonly Window window;
        private readonly CheckBox autoSpawnCheck;
        private readonly CheckBox confirmSpawnCheck;
        private readonly CheckBox autoWorktreeCheck;
        private readonly ThemedSelect<int> maxPeersSelect;
        private readonly TextBox globalGuidanceBox;
        private readonly StackPanel roleNavHost;
        private readonly Border roleDetailHost;
        private readonly List<RoleDraft> drafts = new List<RoleDraft>();
        private readonly Dictionary<AgentKind, Button> navButtons = new Dictionary<AgentKind, Button>();
        private readonly Dictionary<AgentKind, TextBlock> navPriorityLabels = new Dictionary<AgentKind, TextBlock>();
        private readonly Dictionary<AgentKind, Ellipse> navGateDots = new Dictionary<AgentKind, Ellipse>();
        private readonly Dictionary<AgentKind, TextBlock> navModelLabels = new Dictionary<AgentKind, TextBlock>();
        private readonly Action<OrchestratorPolicy> onSave;
        private AgentKind selectedAgent = AgentKind.None;

        private sealed class RoleDraft
        {
            public AgentKind Agent;
            public bool AllowAutoSpawn;
            public int Priority;
            public string DefaultModel;
            public string DefaultEffort;
            public string DefaultApproval;
            public string Description;
        }

        private sealed class ThemedSelect<T>
        {
            public readonly Button Button;
            public Action<T> OnChanged;
            private readonly TextBlock labelText;
            private readonly List<Tuple<T, string>> options;
            public T Value { get; private set; }

            public ThemedSelect(Window ownerWindow, string accessibleName, IEnumerable<Tuple<T, string>> items, double minWidth = double.NaN)
            {
                options = items.ToList();
                labelText = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                labelText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

                var chevron = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 0,1 L 3.4,4.4 L 6.8,1"),
                    StrokeThickness = 1.35,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(7, 1, 0, 0),
                    SnapsToDevicePixels = false
                };
                chevron.SetResourceReference(Shape.StrokeProperty, "MutedBrush");

                var dock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(chevron, Dock.Right);
                dock.Children.Add(chevron);
                dock.Children.Add(labelText);

                Button = new Button
                {
                    Content = dock,
                    Style = (Style)ownerWindow.FindResource("SurfaceSelectButton")
                };
                if (!double.IsNaN(minWidth)) Button.MinWidth = minWidth;
                AutomationProperties.SetName(Button, accessibleName);
                Button.Click += (sender, args) => OpenMenu();

                if (options.Count > 0) Select(options[0].Item1, false);
            }

            public void Select(T target, bool notify = false)
            {
                bool isString = typeof(T) == typeof(string);
                Tuple<T, string> match = options.FirstOrDefault(item =>
                {
                    if (isString)
                        return string.Equals(item.Item1 as string, target as string, StringComparison.OrdinalIgnoreCase);
                    return EqualityComparer<T>.Default.Equals(item.Item1, target);
                });
                if (match != null)
                {
                    Value = match.Item1;
                    labelText.Text = match.Item2;
                    Button.ToolTip = match.Item2;
                }
                else
                {
                    string raw = target == null ? "" : target.ToString();
                    if (string.IsNullOrEmpty(raw) && options.Count > 0)
                    {
                        Value = options[0].Item1;
                        labelText.Text = options[0].Item2;
                        Button.ToolTip = options[0].Item2;
                    }
                    else
                    {
                        Value = target;
                        labelText.Text = raw + " (自定义)";
                        Button.ToolTip = raw;
                    }
                }
                if (notify && OnChanged != null) OnChanged(Value);
            }

            private void OpenMenu()
            {
                var menu = new ContextMenu
                {
                    PlacementTarget = Button,
                    Placement = PlacementMode.Bottom,
                    VerticalOffset = 4,
                    MinWidth = Math.Max(136, Button.ActualWidth),
                    FontSize = 12.5
                };
                SurfaceMenus.Apply(menu, Button);
                bool isString = typeof(T) == typeof(string);
                foreach (Tuple<T, string> option in options)
                {
                    Tuple<T, string> captured = option;
                    bool selected = isString
                        ? string.Equals(Value as string, captured.Item1 as string, StringComparison.OrdinalIgnoreCase)
                        : EqualityComparer<T>.Default.Equals(Value, captured.Item1);
                    var item = new MenuItem
                    {
                        Header = captured.Item2,
                        IsCheckable = selected,
                        IsChecked = selected
                    };
                    item.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                    item.Click += (sender, args) => Select(captured.Item1, true);
                    menu.Items.Add(item);
                }
                menu.Closed += (sender, args) => { if (Button.ContextMenu == menu) Button.ContextMenu = null; };
                Button.ContextMenu = menu;
                menu.IsOpen = true;
            }
        }

        private static readonly Tuple<int, string>[] MaxPeerChoices = {
            Tuple.Create(1, "1 个"),
            Tuple.Create(2, "2 个"),
            Tuple.Create(3, "3 个"),
            Tuple.Create(4, "4 个"),
            Tuple.Create(5, "5 个"),
            Tuple.Create(6, "6 个"),
            Tuple.Create(7, "7 个"),
            Tuple.Create(8, "8 个")
        };

        private static readonly Tuple<int, string>[] PriorityChoices = {
            Tuple.Create(1, "优先级 1 · 最高"),
            Tuple.Create(2, "优先级 2"),
            Tuple.Create(3, "优先级 3"),
            Tuple.Create(4, "优先级 4 · 最低")
        };

        private static readonly Tuple<string, string>[] EffortChoices = {
            Tuple.Create("", "自动 / 沿用默认"),
            Tuple.Create("low", "低 (low)"),
            Tuple.Create("medium", "中 (medium)"),
            Tuple.Create("high", "高 (high)"),
            Tuple.Create("xhigh", "极高 (xhigh)")
        };

        private static readonly Tuple<string, string>[] ApprovalChoices = {
            Tuple.Create("manual", "由我审批（安全规则 + 人工确认）"),
            Tuple.Create("auto", "自动审批（Harness 原生）"),
            Tuple.Create("bypass", "无需审批（全自动放行）")
        };

        public OrchestratorPolicyDialog(Window owner, OrchestratorPolicy current, Action<OrchestratorPolicy> onSave)
        {
            this.onSave = onSave;
            OrchestratorPolicy initial = current == null ? OrchestratorPolicy.CreateDefault() : current.Clone();
            window = SurfaceDialog.NewWindow(owner, "主控编排与兵种偏好策略", 790, 680);
            Border frame = SurfaceDialog.Frame();
            var content = new DockPanel { LastChildFill = true };

            FrameworkElement header = SurfaceDialog.Header(window, "主控编排与兵种偏好策略",
                "主 Agent 会直接读取下方编写的兵种定位、优先级与默认模型偏好，按需自主拉起副 Agent（spawn_agent）并合理分工。");
            DockPanel.SetDock(header, Dock.Top);
            content.Children.Add(header);

            var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            var resetBtn = DialogButton("恢复默认策略");
            resetBtn.Click += (sender, args) => LoadPolicy(OrchestratorPolicy.CreateDefault());
            DockPanel.SetDock(resetBtn, Dock.Left);
            buttons.Children.Add(resetBtn);

            var saveBtn = DialogButton("保存并同步给主 Agent", true);
            saveBtn.Click += (sender, args) => Commit();
            DockPanel.SetDock(saveBtn, Dock.Right);
            buttons.Children.Add(saveBtn);

            var cancelBtn = DialogButton("取消");
            cancelBtn.IsCancel = true;
            cancelBtn.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(cancelBtn, Dock.Right);
            buttons.Children.Add(cancelBtn);

            DockPanel.SetDock(buttons, Dock.Bottom);
            content.Children.Add(buttons);

            var mainLayout = new DockPanel { LastChildFill = true };

            // Compact top global policy card
            var globalCard = Card();
            globalCard.Margin = new Thickness(0, 0, 0, 10);
            var globalStack = new StackPanel();

            var switchGrid = new Grid();
            switchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            switchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            switchGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            switchGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            autoSpawnCheck = StyledCheckBox("允许主 Agent 按需自主拉起副 Agent");
            Grid.SetRow(autoSpawnCheck, 0); Grid.SetColumn(autoSpawnCheck, 0);
            switchGrid.Children.Add(autoSpawnCheck);

            confirmSpawnCheck = StyledCheckBox("拉起副 Agent 前弹窗由我确认");
            Grid.SetRow(confirmSpawnCheck, 0); Grid.SetColumn(confirmSpawnCheck, 1);
            switchGrid.Children.Add(confirmSpawnCheck);

            autoWorktreeCheck = StyledCheckBox("副 Agent 代码任务自动建 Git Worktree");
            autoWorktreeCheck.Margin = new Thickness(0, 7, 8, 0);
            Grid.SetRow(autoWorktreeCheck, 1); Grid.SetColumn(autoWorktreeCheck, 0);
            switchGrid.Children.Add(autoWorktreeCheck);

            var maxPeersRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 7, 0, 0) };
            var maxLabel = SurfaceMenus.Text("最大自动副窗格数：", "MutedBrush", 12);
            maxLabel.VerticalAlignment = VerticalAlignment.Center;
            maxPeersSelect = new ThemedSelect<int>(window, "最大自动副窗格数", MaxPeerChoices, 80);
            maxPeersRow.Children.Add(maxLabel);
            maxPeersRow.Children.Add(maxPeersSelect.Button);
            Grid.SetRow(maxPeersRow, 1); Grid.SetColumn(maxPeersRow, 1);
            switchGrid.Children.Add(maxPeersRow);
            globalStack.Children.Add(switchGrid);

            var guideLabel = SmallCaption("全局调度原则（主 Agent 每次都会遵循）");
            guideLabel.Margin = new Thickness(0, 9, 0, 4);
            globalStack.Children.Add(guideLabel);
            globalGuidanceBox = MultilineBox("全局调度原则", 50, 72);
            globalStack.Children.Add(globalGuidanceBox);

            globalCard.Child = globalStack;
            DockPanel.SetDock(globalCard, Dock.Top);
            mainLayout.Children.Add(globalCard);

            // Master-Detail split for 4 agent roles
            var rolesGrid = new Grid();
            rolesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
            rolesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            rolesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var navCard = Card();
            navCard.Padding = new Thickness(7, 8, 7, 8);
            var navDock = new DockPanel { LastChildFill = true };
            var navTitle = SurfaceMenus.Text("选择兵种进行配置", "MutedBrush", 11, true);
            navTitle.Margin = new Thickness(6, 0, 6, 7);
            DockPanel.SetDock(navTitle, Dock.Top);
            navDock.Children.Add(navTitle);

            roleNavHost = new StackPanel();
            navDock.Children.Add(roleNavHost);
            navCard.Child = navDock;
            Grid.SetColumn(navCard, 0);
            rolesGrid.Children.Add(navCard);

            roleDetailHost = Card();
            roleDetailHost.Padding = new Thickness(14, 12, 14, 12);
            Grid.SetColumn(roleDetailHost, 2);
            rolesGrid.Children.Add(roleDetailHost);

            mainLayout.Children.Add(rolesGrid);
            content.Children.Add(mainLayout);

            frame.Child = content;
            window.Content = frame;
            LoadPolicy(initial);
        }

        public void Show() { window.ShowDialog(); }

        private void LoadPolicy(OrchestratorPolicy policy)
        {
            policy.EnsureNormalized();
            autoSpawnCheck.IsChecked = policy.AutoSpawnEnabled;
            confirmSpawnCheck.IsChecked = policy.ConfirmBeforeSpawn;
            autoWorktreeCheck.IsChecked = policy.AutoWorktreeForPeers;
            maxPeersSelect.Select(policy.MaxAutoPeers);
            globalGuidanceBox.Text = policy.GlobalGuidance ?? "";

            drafts.Clear();
            navButtons.Clear();
            navPriorityLabels.Clear();
            navGateDots.Clear();
            navModelLabels.Clear();
            roleNavHost.Children.Clear();

            foreach (AgentRolePreference role in policy.Roles)
            {
                var draft = new RoleDraft
                {
                    Agent = role.Agent,
                    AllowAutoSpawn = role.AllowAutoSpawn,
                    Priority = role.Priority,
                    DefaultModel = role.DefaultModel ?? "",
                    DefaultEffort = role.DefaultEffort ?? "",
                    DefaultApproval = PaneView.NormalizeApprovalMode(role.DefaultApproval),
                    Description = role.Description ?? ""
                };
                drafts.Add(draft);
                roleNavHost.Children.Add(BuildNavItem(draft));
            }

            if (drafts.Count > 0)
                SelectRole(drafts[0].Agent);
        }

        private Button BuildNavItem(RoleDraft draft)
        {
            var dock = new DockPanel { LastChildFill = true };

            var rightStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            var prioLabel = SurfaceMenus.Text("P" + draft.Priority, "MutedBrush", 10.5, true);
            prioLabel.VerticalAlignment = VerticalAlignment.Center;
            rightStack.Children.Add(prioLabel);

            var gateDot = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = draft.AllowAutoSpawn ? "允许主 Agent 主动拉起" : "仅用户点名时拉起"
            };
            gateDot.SetResourceReference(Shape.FillProperty, draft.AllowAutoSpawn ? "CompleteBrush" : "AttentionBrush");
            rightStack.Children.Add(gateDot);
            DockPanel.SetDock(rightStack, Dock.Right);
            dock.Children.Add(rightStack);

            FrameworkElement icon = SurfaceMenus.AgentIcon(draft.Agent, 24);
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            dock.Children.Add(icon);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameText = SurfaceMenus.Text(PaneView.AgentName(draft.Agent), "TextBrush", 12.5, true);
            nameText.TextTrimming = TextTrimming.CharacterEllipsis;
            textStack.Children.Add(nameText);

            var modelText = SurfaceMenus.Text(string.IsNullOrWhiteSpace(draft.DefaultModel) ? "默认模型" : draft.DefaultModel, "MutedBrush", 10.4);
            modelText.TextTrimming = TextTrimming.CharacterEllipsis;
            textStack.Children.Add(modelText);
            dock.Children.Add(textStack);

            AgentKind target = draft.Agent;
            var btn = new Button
            {
                Content = dock,
                Style = (Style)window.FindResource("ToggleChipButton"),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(7, 6, 7, 6),
                Margin = new Thickness(0, 0, 0, 4)
            };
            btn.Click += (s, e) => SelectRole(target);

            navButtons[draft.Agent] = btn;
            navPriorityLabels[draft.Agent] = prioLabel;
            navGateDots[draft.Agent] = gateDot;
            navModelLabels[draft.Agent] = modelText;
            return btn;
        }

        private void SyncNavSummary(RoleDraft draft)
        {
            TextBlock prio;
            if (navPriorityLabels.TryGetValue(draft.Agent, out prio))
                prio.Text = "P" + draft.Priority;
            Ellipse dot;
            if (navGateDots.TryGetValue(draft.Agent, out dot))
            {
                dot.SetResourceReference(Shape.FillProperty, draft.AllowAutoSpawn ? "CompleteBrush" : "AttentionBrush");
                dot.ToolTip = draft.AllowAutoSpawn ? "允许主 Agent 主动拉起" : "仅用户点名时拉起";
            }
            TextBlock model;
            if (navModelLabels.TryGetValue(draft.Agent, out model))
                model.Text = string.IsNullOrWhiteSpace(draft.DefaultModel) ? "默认模型" : draft.DefaultModel;
        }

        private void SelectRole(AgentKind agent)
        {
            selectedAgent = agent;
            foreach (var pair in navButtons)
                pair.Value.Tag = pair.Key == agent ? "active" : null;

            RoleDraft draft = drafts.FirstOrDefault(d => d.Agent == agent);
            if (draft == null) return;

            var stack = new StackPanel();
            var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 12) };
            FrameworkElement icon = SurfaceMenus.AgentIcon(draft.Agent, 28);
            icon.Margin = new Thickness(0, 0, 9, 0);
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);

            AgentCatalog.Entry roleMeta = AgentCatalog.Get(draft.Agent);
            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(SurfaceMenus.Text(PaneView.AgentName(draft.Agent), "TextBrush", 14.5, true));
            titleStack.Children.Add(SurfaceMenus.Text(roleMeta != null ? roleMeta.FullName : "", "MutedBrush", 11));
            DockPanel.SetDock(titleStack, Dock.Left);
            header.Children.Add(titleStack);

            var allowCheck = StyledCheckBox("允许主动拉起");
            allowCheck.IsChecked = draft.AllowAutoSpawn;
            allowCheck.VerticalAlignment = VerticalAlignment.Center;
            allowCheck.ToolTip = "取消勾选后，主 Agent 禁止主动拉起此兵种，除非你在对话中明确点名要求它";
            allowCheck.Checked += (s, e) => { draft.AllowAutoSpawn = true; SyncNavSummary(draft); };
            allowCheck.Unchecked += (s, e) => { draft.AllowAutoSpawn = false; SyncNavSummary(draft); };
            DockPanel.SetDock(allowCheck, Dock.Right);
            header.Children.Add(allowCheck);
            stack.Children.Add(header);

            var row1 = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

            var prioWrap = new StackPanel();
            prioWrap.Children.Add(SmallCaption("调度优先级"));
            var prioritySelect = new ThemedSelect<int>(window, PaneView.AgentName(draft.Agent) + " 优先级", PriorityChoices);
            prioritySelect.Select(draft.Priority);
            prioritySelect.OnChanged = val => { draft.Priority = val; SyncNavSummary(draft); };
            prioWrap.Children.Add(prioritySelect.Button);
            Grid.SetColumn(prioWrap, 0);
            row1.Children.Add(prioWrap);

            var modelWrap = new StackPanel();
            modelWrap.Children.Add(SmallCaption("默认推荐模型（支持模糊匹配）"));
            var modelBox = SingleLineBox(PaneView.AgentName(draft.Agent) + " 默认模型", draft.DefaultModel);
            modelBox.TextChanged += (s, e) =>
            {
                string sanitized = (modelBox.Text ?? "").Replace("\r", "").Replace("\n", "");
                if (!string.Equals(sanitized, modelBox.Text, StringComparison.Ordinal))
                {
                    modelBox.Text = sanitized;
                    modelBox.CaretIndex = sanitized.Length;
                }
                draft.DefaultModel = sanitized.Trim();
                SyncNavSummary(draft);
            };
            modelWrap.Children.Add(modelBox);
            Grid.SetColumn(modelWrap, 2);
            row1.Children.Add(modelWrap);
            stack.Children.Add(row1);

            var row2 = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

            var effortWrap = new StackPanel();
            effortWrap.Children.Add(SmallCaption("默认推理/思考强度"));
            var effortSelect = new ThemedSelect<string>(window, PaneView.AgentName(draft.Agent) + " 推理强度", EffortChoices);
            effortSelect.Select(draft.DefaultEffort ?? "");
            effortSelect.OnChanged = val => { draft.DefaultEffort = val ?? ""; };
            effortWrap.Children.Add(effortSelect.Button);
            Grid.SetColumn(effortWrap, 0);
            row2.Children.Add(effortWrap);

            var approvalWrap = new StackPanel();
            approvalWrap.Children.Add(SmallCaption("被拉起后的默认审批"));
            var approvalSelect = new ThemedSelect<string>(window, PaneView.AgentName(draft.Agent) + " 默认审批", ApprovalChoices);
            approvalSelect.Select(PaneView.NormalizeApprovalMode(draft.DefaultApproval));
            approvalSelect.OnChanged = val => { draft.DefaultApproval = val ?? "manual"; };
            approvalWrap.Children.Add(approvalSelect.Button);
            Grid.SetColumn(approvalWrap, 2);
            row2.Children.Add(approvalWrap);
            stack.Children.Add(row2);

            stack.Children.Add(SmallCaption("兵种定位说明（主 Agent 将据此判断是否选用）"));
            var descBox = MultilineBox(PaneView.AgentName(draft.Agent) + " 说明", 86, 132);
            descBox.Text = draft.Description ?? "";
            descBox.TextChanged += (s, e) => { draft.Description = descBox.Text ?? ""; };
            stack.Children.Add(descBox);

            roleDetailHost.Child = new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        private void Commit()
        {
            var policy = new OrchestratorPolicy
            {
                AutoSpawnEnabled = autoSpawnCheck.IsChecked == true,
                ConfirmBeforeSpawn = confirmSpawnCheck.IsChecked == true,
                AutoWorktreeForPeers = autoWorktreeCheck.IsChecked == true,
                MaxAutoPeers = maxPeersSelect.Value,
                GlobalGuidance = (globalGuidanceBox.Text ?? "").Trim(),
                Roles = drafts.Select(ed => new AgentRolePreference
                {
                    Agent = ed.Agent,
                    AllowAutoSpawn = ed.AllowAutoSpawn,
                    Priority = ed.Priority,
                    DefaultModel = (ed.DefaultModel ?? "").Trim(),
                    DefaultEffort = ed.DefaultEffort ?? "",
                    DefaultApproval = ed.DefaultApproval ?? "manual",
                    Description = (ed.Description ?? "").Trim()
                }).ToList()
            };
            policy.EnsureNormalized();
            onSave(policy);
            window.DialogResult = true;
        }

        private static Border Card()
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10)
            };
            card.SetResourceReference(Border.BackgroundProperty, "SubHeaderBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return card;
        }

        private static TextBlock SmallCaption(string text)
        {
            var label = SurfaceMenus.Text(text, "MutedBrush", 11);
            label.Margin = new Thickness(0, 0, 0, 4);
            return label;
        }

        private CheckBox StyledCheckBox(string text)
        {
            return new CheckBox
            {
                Content = text,
                Style = (Style)window.FindResource("SurfaceCheckBox")
            };
        }

        private static TextBox SingleLineBox(string name, string initial)
        {
            var box = new TextBox { Text = initial ?? "", MaxLength = 128, FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(1), MinHeight = 30 };
            box.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            box.SetResourceReference(Control.BackgroundProperty, "InputBrush");
            box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            AutomationProperties.SetName(box, name);
            SurfaceMenus.AddEditorMenu(box);
            return box;
        }

        private static TextBox MultilineBox(string name, double minHeight, double maxHeight)
        {
            var box = new TextBox
            {
                FontSize = 12,
                Padding = new Thickness(8, 6, 8, 6),
                BorderThickness = new Thickness(1),
                MinHeight = minHeight,
                MaxHeight = maxHeight,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            box.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            box.SetResourceReference(Control.BackgroundProperty, "InputBrush");
            box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            AutomationProperties.SetName(box, name);
            SurfaceMenus.AddEditorMenu(box);
            return box;
        }

        private Button DialogButton(string label, bool primary = false)
        {
            return new Button { Content = label, Style = (Style)window.FindResource(primary ? "AccentButton" : "QuietButton"), Padding = new Thickness(10, 5, 10, 5) };
        }
    }
}
