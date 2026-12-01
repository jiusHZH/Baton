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
        private readonly StackPanel rolesHost;
        private readonly List<RoleEditor> editors = new List<RoleEditor>();
        private readonly Action<OrchestratorPolicy> onSave;

        private sealed class RoleEditor
        {
            public AgentKind Agent;
            public ThemedSelect<int> PrioritySelect;
            public CheckBox AllowAutoCheck;
            public TextBox ModelBox;
            public ThemedSelect<string> EffortSelect;
            public ThemedSelect<string> ApprovalSelect;
            public TextBox DescriptionBox;
        }

        private sealed class ThemedSelect<T>
        {
            public readonly Button Button;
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

                if (options.Count > 0) Select(options[0].Item1);
            }

            public void Select(T target)
            {
                Tuple<T, string> match = options.FirstOrDefault(item => EqualityComparer<T>.Default.Equals(item.Item1, target))
                    ?? options.FirstOrDefault();
                if (match == null) return;
                Value = match.Item1;
                labelText.Text = match.Item2;
                Button.ToolTip = match.Item2;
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
                foreach (Tuple<T, string> option in options)
                {
                    Tuple<T, string> captured = option;
                    bool selected = EqualityComparer<T>.Default.Equals(Value, captured.Item1);
                    var item = new MenuItem
                    {
                        Header = captured.Item2,
                        IsCheckable = selected,
                        IsChecked = selected
                    };
                    item.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                    item.Click += (sender, args) => Select(captured.Item1);
                    menu.Items.Add(item);
                }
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
            Tuple.Create("manual", "由我审批（主控代审）"),
            Tuple.Create("auto", "自动审批（Harness 原生）"),
            Tuple.Create("bypass", "无需审批（全自动放行）")
        };

        public OrchestratorPolicyDialog(Window owner, OrchestratorPolicy current, Action<OrchestratorPolicy> onSave)
        {
            this.onSave = onSave;
            OrchestratorPolicy initial = current == null ? OrchestratorPolicy.CreateDefault() : current.Clone();
            window = SurfaceDialog.NewWindow(owner, "主控编排与兵种偏好策略", 730, 680);
            Border frame = SurfaceDialog.Frame();
            var content = new DockPanel { LastChildFill = true };

            var title = SurfaceMenus.Text("主控编排与兵种偏好策略", "TextBrush", 18, true);
            title.Margin = new Thickness(0, 0, 0, 4);
            DockPanel.SetDock(title, Dock.Top);
            content.Children.Add(title);

            var hint = SurfaceMenus.Text("主 Agent 会直接读取你在下方编写的兵种说明、优先级与默认模型偏好，按需自主拉起副 Agent（spawn_agent）并合理分工，不会盲目给空闲窗格派活。", "MutedBrush", 11.5);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(hint, Dock.Top);
            content.Children.Add(hint);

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

            var body = new StackPanel();

            var globalCard = Card();
            var globalStack = new StackPanel();
            var globalHeader = SurfaceMenus.Text("全局调度边界（防偷跑额度与文件冲突）", "TextBrush", 13, true);
            globalHeader.Margin = new Thickness(0, 0, 0, 9);
            globalStack.Children.Add(globalHeader);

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

            autoWorktreeCheck = StyledCheckBox("代码任务自动为副 Agent 建 Git Worktree");
            autoWorktreeCheck.Margin = new Thickness(0, 8, 8, 0);
            Grid.SetRow(autoWorktreeCheck, 1); Grid.SetColumn(autoWorktreeCheck, 0);
            switchGrid.Children.Add(autoWorktreeCheck);

            var maxPeersRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            var maxLabel = SurfaceMenus.Text("最大自动副窗格数：", "MutedBrush", 12);
            maxLabel.VerticalAlignment = VerticalAlignment.Center;
            maxPeersSelect = new ThemedSelect<int>(window, "最大自动副窗格数", MaxPeerChoices, 84);
            maxPeersRow.Children.Add(maxLabel);
            maxPeersRow.Children.Add(maxPeersSelect.Button);
            Grid.SetRow(maxPeersRow, 1); Grid.SetColumn(maxPeersRow, 1);
            switchGrid.Children.Add(maxPeersRow);
            globalStack.Children.Add(switchGrid);

            var guideLabel = SurfaceMenus.Text("全局调度原则（主 Agent 每次都会遵循）", "MutedBrush", 11.5);
            guideLabel.Margin = new Thickness(0, 10, 0, 4);
            globalStack.Children.Add(guideLabel);
            globalGuidanceBox = MultilineBox("全局调度原则", 58);
            globalStack.Children.Add(globalGuidanceBox);

            globalCard.Child = globalStack;
            body.Children.Add(globalCard);

            var rolesTitle = SurfaceMenus.Text("各兵种个性化说明与默认参数（主 Agent 选型依据）", "TextBrush", 13, true);
            rolesTitle.Margin = new Thickness(2, 12, 0, 6);
            body.Children.Add(rolesTitle);

            rolesHost = new StackPanel();
            body.Children.Add(rolesHost);

            var scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = body,
                Padding = new Thickness(0, 0, 4, 0)
            };
            content.Children.Add(scroller);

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

            rolesHost.Children.Clear();
            editors.Clear();
            foreach (AgentRolePreference role in policy.Roles)
            {
                rolesHost.Children.Add(BuildRoleCard(role));
            }
        }

        private Border BuildRoleCard(AgentRolePreference role)
        {
            var card = Card();
            card.Margin = new Thickness(0, 0, 0, 9);
            var stack = new StackPanel();

            var header = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 9) };
            FrameworkElement icon = SurfaceMenus.AgentIcon(role.Agent, 26);
            icon.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);

            var nameText = SurfaceMenus.Text(PaneView.AgentName(role.Agent), "TextBrush", 13.5, true);
            nameText.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(nameText, Dock.Left);
            header.Children.Add(nameText);

            var allowCheck = StyledCheckBox("允许主动拉起");
            allowCheck.IsChecked = role.AllowAutoSpawn;
            allowCheck.VerticalAlignment = VerticalAlignment.Center;
            allowCheck.ToolTip = "取消勾选后，主 Agent 禁止主动拉起此兵种，除非你在对话中明确点名要求它";
            DockPanel.SetDock(allowCheck, Dock.Right);
            header.Children.Add(allowCheck);

            var prioritySelect = new ThemedSelect<int>(window, PaneView.AgentName(role.Agent) + " 优先级", PriorityChoices, 128);
            prioritySelect.Select(role.Priority);
            prioritySelect.Button.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(prioritySelect.Button, Dock.Right);
            header.Children.Add(prioritySelect.Button);

            stack.Children.Add(header);

            var paramsGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            paramsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            paramsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            paramsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });
            paramsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            paramsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });

            var modelWrap = new StackPanel();
            modelWrap.Children.Add(SmallCaption("默认推荐模型（支持模糊匹配）"));
            var modelBox = SingleLineBox(PaneView.AgentName(role.Agent) + " 默认模型", role.DefaultModel);
            modelWrap.Children.Add(modelBox);
            Grid.SetColumn(modelWrap, 0);
            paramsGrid.Children.Add(modelWrap);

            var effortWrap = new StackPanel();
            effortWrap.Children.Add(SmallCaption("默认推理/思考强度"));
            var effortSelect = new ThemedSelect<string>(window, PaneView.AgentName(role.Agent) + " 推理强度", EffortChoices);
            effortSelect.Select(role.DefaultEffort ?? "");
            effortWrap.Children.Add(effortSelect.Button);
            Grid.SetColumn(effortWrap, 2);
            paramsGrid.Children.Add(effortWrap);

            var approvalWrap = new StackPanel();
            approvalWrap.Children.Add(SmallCaption("被拉起后的默认审批"));
            var approvalSelect = new ThemedSelect<string>(window, PaneView.AgentName(role.Agent) + " 默认审批", ApprovalChoices);
            approvalSelect.Select(PaneView.NormalizeApprovalMode(role.DefaultApproval));
            approvalWrap.Children.Add(approvalSelect.Button);
            Grid.SetColumn(approvalWrap, 4);
            paramsGrid.Children.Add(approvalWrap);

            stack.Children.Add(paramsGrid);

            stack.Children.Add(SmallCaption("兵种定位说明（主 Agent 将据此判断是否选用）"));
            var descBox = MultilineBox(PaneView.AgentName(role.Agent) + " 说明", 52);
            descBox.Text = role.Description ?? "";
            stack.Children.Add(descBox);

            editors.Add(new RoleEditor
            {
                Agent = role.Agent,
                PrioritySelect = prioritySelect,
                AllowAutoCheck = allowCheck,
                ModelBox = modelBox,
                EffortSelect = effortSelect,
                ApprovalSelect = approvalSelect,
                DescriptionBox = descBox
            });

            card.Child = stack;
            return card;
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
                Roles = editors.Select(ed => new AgentRolePreference
                {
                    Agent = ed.Agent,
                    AllowAutoSpawn = ed.AllowAutoCheck.IsChecked == true,
                    Priority = ed.PrioritySelect.Value,
                    DefaultModel = (ed.ModelBox.Text ?? "").Trim(),
                    DefaultEffort = ed.EffortSelect.Value ?? "",
                    DefaultApproval = ed.ApprovalSelect.Value ?? "manual",
                    Description = (ed.DescriptionBox.Text ?? "").Trim()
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
            var box = new TextBox { Text = initial ?? "", FontSize = 12.5, Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(1), MinHeight = 30 };
            box.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            box.SetResourceReference(Control.BackgroundProperty, "InputBrush");
            box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            AutomationProperties.SetName(box, name);
            SurfaceMenus.AddEditorMenu(box);
            return box;
        }

        private static TextBox MultilineBox(string name, double minHeight)
        {
            var box = new TextBox
            {
                FontSize = 12,
                Padding = new Thickness(8, 6, 8, 6),
                BorderThickness = new Thickness(1),
                MinHeight = minHeight,
                MaxHeight = 110,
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
