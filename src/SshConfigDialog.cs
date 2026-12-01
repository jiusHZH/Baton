using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CollaborationChatPreview
{
    internal sealed class SshConfigDialog
    {
        private readonly Window window;
        private readonly TextBox hostBox;
        private readonly TextBox portBox;
        private readonly TextBox dirBox;
        private readonly CheckBox defaultCheck;
        private readonly TextBlock statusText;
        private readonly Button testButton;
        private readonly Button saveButton;
        private readonly Button applyAllButton;
        private readonly Action<SshConfig, Action<bool, string>> onTest;
        private readonly Action<SshConfig, bool> onSave;
        private bool testing;

        public SshConfigDialog(Window owner, SshConfig current, bool canApplyAll,
            Action<SshConfig, Action<bool, string>> onTest, Action<SshConfig, bool> onSave)
        {
            this.onTest = onTest;
            this.onSave = onSave;
            window = SurfaceDialog.NewWindow(owner, "SSH / WSL 远程环境配置", 500);
            Border frame = SurfaceDialog.Frame();
            var content = new DockPanel { LastChildFill = true };

            var title = SurfaceMenus.Text("SSH / WSL 远程环境", "TextBrush", 18, true);
            title.Margin = new Thickness(0, 0, 0, 5);
            DockPanel.SetDock(title, Dock.Top);
            content.Children.Add(title);

            var hint = SurfaceMenus.Text("通过 OpenSSH 运行 WSL2 或远程 Linux 中的 Codex / Antigravity / DSH / WorkBuddy。\n可直接填写 ~/.ssh/config 中的 Host 别名（建议提前配置好密钥免密登录）。", "MutedBrush", 11.5);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(hint, Dock.Top);
            content.Children.Add(hint);

            var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            testButton = Button("测试连接");
            testButton.Click += (sender, args) => RunTest();
            DockPanel.SetDock(testButton, Dock.Left);
            buttons.Children.Add(testButton);

            saveButton = Button("保存", true);
            saveButton.Click += (sender, args) => Commit(false);
            DockPanel.SetDock(saveButton, Dock.Right);
            buttons.Children.Add(saveButton);

            applyAllButton = Button("保存并应用到全部窗格");
            applyAllButton.Margin = new Thickness(0, 0, 5, 0);
            applyAllButton.IsEnabled = canApplyAll;
            applyAllButton.ToolTip = canApplyAll ? "保存配置并将当前对话所有窗格切为 SSH / WSL" : "当前有会话正在运行或已绑定，新对话或空闲窗格可单独切换";
            applyAllButton.Click += (sender, args) => Commit(true);
            DockPanel.SetDock(applyAllButton, Dock.Right);
            buttons.Children.Add(applyAllButton);

            var close = Button("关闭");
            close.IsCancel = true;
            close.Margin = new Thickness(0, 0, 5, 0);
            DockPanel.SetDock(close, Dock.Right);
            buttons.Children.Add(close);

            DockPanel.SetDock(buttons, Dock.Bottom);
            content.Children.Add(buttons);

            var fields = new StackPanel();
            fields.Children.Add(Label("SSH Host（地址或 ~/.ssh/config 别名）"));
            hostBox = InputBox("SSH Host", current == null ? "" : current.Host);
            fields.Children.Add(hostBox);

            fields.Children.Add(Label("SSH 端口（选填，留空默认）", 8));
            portBox = InputBox("SSH 端口", current == null ? "" : current.Port);
            fields.Children.Add(portBox);

            fields.Children.Add(Label("远端 / WSL 项目绝对路径（以 / 开头）", 8));
            dirBox = InputBox("远端项目目录", current == null ? "" : current.Directory);
            fields.Children.Add(dirBox);

            defaultCheck = new CheckBox
            {
                Content = "新建窗格默认使用 SSH / WSL 运行",
                IsChecked = current != null && current.DefaultForNewPanes,
                Style = (Style)window.FindResource("SurfaceCheckBox"),
                Margin = new Thickness(0, 10, 0, 0)
            };
            fields.Children.Add(defaultCheck);

            statusText = SurfaceMenus.Text("填好后可先点“测试连接”，验证免密登录和远端已安装的 Harness。", "MutedBrush", 11.5);
            statusText.TextWrapping = TextWrapping.Wrap;
            statusText.Margin = new Thickness(0, 10, 0, 0);
            fields.Children.Add(statusText);

            content.Children.Add(fields);
            frame.Child = content;
            window.Content = frame;
            window.Loaded += (sender, args) => hostBox.Focus();
        }

        public void Show() { window.ShowDialog(); }

        private TextBlock Label(string text, double top = 0)
        {
            var label = SurfaceMenus.Text(text, "TextBrush", 12, true);
            label.Margin = new Thickness(0, top, 0, 4);
            return label;
        }

        private static TextBox InputBox(string name, string initial)
        {
            var box = new TextBox { Text = initial ?? "", FontSize = 13, Padding = new Thickness(8, 6, 8, 6), BorderThickness = new Thickness(1), MinHeight = 32 };
            box.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            box.SetResourceReference(Control.BackgroundProperty, "InputBrush");
            box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            AutomationProperties.SetName(box, name);
            SurfaceMenus.AddEditorMenu(box);
            return box;
        }

        private Button Button(string label, bool primary = false)
        {
            return new Button { Content = label, Style = (Style)window.FindResource(primary ? "AccentButton" : "QuietButton"), Padding = new Thickness(8, 5, 8, 5) };
        }

        private SshConfig Draft()
        {
            return new SshConfig
            {
                Host = (hostBox.Text ?? "").Trim(),
                Port = (portBox.Text ?? "").Trim(),
                Directory = (dirBox.Text ?? "").Trim(),
                DefaultForNewPanes = defaultCheck.IsChecked == true
            };
        }

        private bool ValidateDraft(SshConfig draft, bool allowEmpty)
        {
            if (allowEmpty && string.IsNullOrEmpty(draft.Host) && string.IsNullOrEmpty(draft.Directory) && string.IsNullOrEmpty(draft.Port))
                return true;
            if (string.IsNullOrEmpty(draft.Host))
            {
                SetStatus("请填写 SSH Host（如 wsl 或 user@127.0.0.1）。", "AttentionBrush");
                return false;
            }
            if (!string.IsNullOrEmpty(draft.Port))
            {
                int port;
                if (!int.TryParse(draft.Port, out port) || port < 1 || port > 65535)
                {
                    SetStatus("端口必须是 1 到 65535 之间的数字。", "AttentionBrush");
                    return false;
                }
            }
            if (string.IsNullOrEmpty(draft.Directory) || !draft.Directory.StartsWith("/", StringComparison.Ordinal))
            {
                SetStatus("远端项目目录必须是以 / 开头的 Linux 绝对路径（例如 /home/zihenghe/project）。", "AttentionBrush");
                return false;
            }
            return true;
        }

        private void SetStatus(string text, string brush)
        {
            statusText.Text = text;
            statusText.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }

        private void RunTest()
        {
            if (testing) return;
            SshConfig draft = Draft();
            if (!ValidateDraft(draft, false)) return;
            testing = true;
            testButton.IsEnabled = false;
            SetStatus("正在通过 ssh.exe 测试连接并检查远端目录和 Harness…", "TransferBrush");
            onTest(draft, (ok, message) =>
            {
                if (!window.IsLoaded) return;
                testing = false;
                testButton.IsEnabled = true;
                SetStatus(message ?? (ok ? "连接成功。" : "连接失败。"), ok ? "CompleteBrush" : "AttentionBrush");
            });
        }

        private void Commit(bool applyAll)
        {
            SshConfig draft = Draft();
            if (!ValidateDraft(draft, !applyAll)) return;
            onSave(draft, applyAll);
            window.DialogResult = true;
        }
    }
}
