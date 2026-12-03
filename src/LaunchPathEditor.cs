using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CollaborationChatPreview
{
    internal sealed class LaunchPathEditor
    {
        private readonly Window window;
        private readonly Func<AgentKind, AgentLaunchSettings> load;
        private readonly Func<AgentLaunchSettings, bool> save;
        private readonly Dictionary<AgentKind, AgentLaunchSettings> drafts = new Dictionary<AgentKind, AgentLaunchSettings>();
        private readonly Dictionary<AgentKind, Button> selectors = new Dictionary<AgentKind, Button>();
        private readonly TextBox path;
        private readonly TextBox distribution;
        private readonly StackPanel distributionGroup;
        private readonly TextBlock pathLabel;
        private readonly TextBlock status;
        private readonly Button detectButton;
        private readonly Button saveButton;
        private readonly Button defaultButton;
        private AgentKind selected;
        private bool checking;
        private bool closed;

        public LaunchPathEditor(Window owner, AgentKind[] agents, Func<AgentKind, AgentLaunchSettings> load,
            Func<AgentLaunchSettings, bool> save, AgentKind initial = AgentKind.Codex)
        {
            this.load = load;
            this.save = save;
            window = SurfaceDialog.NewWindow(owner, "Agent 启动路径", 514);
            window.Closed += (sender, args) => closed = true;
            Border frame = SurfaceDialog.Frame();
            var content = new DockPanel { LastChildFill = true };
            FrameworkElement header = SurfaceDialog.Header(window, "Agent 启动路径",
                "这些路径用于“一键打开”本机官方客户端窗口。协作聊天仍通过各 Agent 的官方本地协议连接。");
            DockPanel.SetDock(header, Dock.Top);
            content.Children.Add(header);

            var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            defaultButton = Button("恢复默认");
            defaultButton.Click += (sender, args) => ResetDraft();
            DockPanel.SetDock(defaultButton, Dock.Left);
            buttons.Children.Add(defaultButton);
            saveButton = Button("保存", true);
            saveButton.Click += (sender, args) => RunValidation(true);
            DockPanel.SetDock(saveButton, Dock.Right);
            buttons.Children.Add(saveButton);
            detectButton = Button("检测路径");
            detectButton.Margin = new Thickness(0, 0, 4, 0);
            detectButton.Click += (sender, args) => RunValidation(false);
            DockPanel.SetDock(detectButton, Dock.Right);
            buttons.Children.Add(detectButton);
            var close = Button("关闭");
            close.IsCancel = true;
            DockPanel.SetDock(close, Dock.Right);
            buttons.Children.Add(close);
            DockPanel.SetDock(buttons, Dock.Bottom);
            content.Children.Add(buttons);

            var fields = new StackPanel();
            var agentList = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 8) };
            foreach (AgentKind agent in agents)
            {
                AgentKind captured = agent;
                var item = new Button
                {
                    Content = SurfaceMenus.AgentRow(captured),
                    Style = (Style)window.FindResource("ToggleChipButton"),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(3)
                };
                AutomationProperties.SetName(item, PaneView.AgentName(captured));
                item.Click += (sender, args) => Select(captured);
                selectors.Add(captured, item);
                agentList.Children.Add(item);
            }
            fields.Children.Add(agentList);
            pathLabel = SurfaceMenus.Text("启动路径", "TextBrush", 12, true);
            pathLabel.Margin = new Thickness(0, 0, 0, 5);
            fields.Children.Add(pathLabel);
            path = PathBox("启动路径");
            fields.Children.Add(path);
            distributionGroup = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var distroLabel = SurfaceMenus.Text("WSL 发行版", "TextBrush", 12, true);
            distroLabel.Margin = new Thickness(0, 0, 0, 5);
            distributionGroup.Children.Add(distroLabel);
            distribution = PathBox("WSL 发行版");
            distributionGroup.Children.Add(distribution);
            fields.Children.Add(distributionGroup);
            status = SurfaceMenus.Text("尚未检测", "MutedBrush", 12);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(0, 9, 0, 0);
            fields.Children.Add(status);
            path.TextChanged += (sender, args) => ResetStatus();
            distribution.TextChanged += (sender, args) => ResetStatus();
            content.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            frame.Child = content;
            window.Content = frame;
            Select(initial);
            window.Loaded += (sender, args) => path.Focus();
        }

        public void Show() { window.ShowDialog(); }

        private Button Button(string label, bool primary = false)
        {
            return new Button { Content = label, Style = (Style)window.FindResource(primary ? "AccentButton" : "QuietButton"), Padding = new Thickness(8, 5, 8, 5) };
        }

        private static TextBox PathBox(string name)
        {
            var input = new TextBox { FontSize = 13, Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(1), MinHeight = 33 };
            input.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            input.SetResourceReference(Control.BackgroundProperty, "InputBrush");
            input.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            input.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            AutomationProperties.SetName(input, name);
            SurfaceMenus.AddEditorMenu(input);
            return input;
        }

        private void Select(AgentKind agent)
        {
            if (selected != AgentKind.None) drafts[selected] = Draft();
            selected = agent;
            AgentLaunchSettings draft;
            if (!drafts.TryGetValue(agent, out draft)) draft = load(agent);
            SetFields(draft);
            foreach (var item in selectors) item.Value.Tag = item.Key == agent ? "active" : null;
        }

        private void ResetDraft()
        {
            AgentLaunchSettings draft = NativeAgentPrograms.Default(selected);
            drafts[selected] = draft;
            SetFields(draft);
        }

        private void SetFields(AgentLaunchSettings entry)
        {
            pathLabel.Text = "程序或启动脚本路径";
            distributionGroup.Visibility = Visibility.Collapsed;
            path.Text = entry != null ? (entry.Path ?? "") : "";
            distribution.Text = entry != null ? (entry.Distribution ?? "") : "";
            ResetStatus();
        }

        private AgentLaunchSettings Draft()
        {
            string value = path.Text.Trim();
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"') value = value.Substring(1, value.Length - 2);
            string distro = string.IsNullOrWhiteSpace(distribution.Text) ? null : distribution.Text.Trim();
            return new AgentLaunchSettings { Agent = selected, Path = value, Distribution = distro };
        }

        private void ResetStatus()
        {
            status.Text = "尚未检测";
            status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        }

        private void Busy(bool value)
        {
            checking = value;
            detectButton.IsEnabled = saveButton.IsEnabled = defaultButton.IsEnabled = !value;
            path.IsEnabled = distribution.IsEnabled = !value;
            foreach (Button item in selectors.Values) item.IsEnabled = !value;
        }

        private async void RunValidation(bool commit)
        {
            try
            {
                await Validate(commit);
            }
            catch (Exception error)
            {
                if (!closed)
                {
                    status.Text = "检测失败：" + error.Message;
                    status.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
                }
            }
        }

        private async Task Validate(bool commit)
        {
            if (checking) return;
            AgentLaunchSettings entry = Draft();
            Busy(true);
            status.Text = "正在检测路径…";
            status.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            try
            {
                LaunchCheck report = await Task.Run(() => NativeAgentPrograms.Check(entry));
                ApplyCheck(entry, report, commit);
            }
            finally
            {
                if (!closed) Busy(false);
            }
        }

        private void ApplyCheck(AgentLaunchSettings entry, LaunchCheck report, bool commit)
        {
            if (closed) return;
            status.Text = report.Detail;
            status.SetResourceReference(TextBlock.ForegroundProperty, report.Verification == LaunchVerification.Verified ? "CompleteBrush" : "AttentionBrush");
            if (!commit || report.Verification == LaunchVerification.Invalid) return;
            if (!SurfaceDialog.Confirm(window, "保存 " + PaneView.AgentName(entry.Agent) + " 的启动路径？", report.Detail,
                entry.Path, "保存", "取消")) return;
            if (save(entry)) status.Text = "已保存 · " + report.Detail;
            else status.Text = "保存失败，请检查协作聊天的本地数据目录。";
        }
    }
}
