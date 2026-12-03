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
    internal sealed class SshConfigDialog
    {
        private readonly Window window;
        private readonly Button presetSelectButton;
        private readonly TextBlock presetSelectLabel;
        private readonly TextBlock presetDetailText;
        private readonly TextBox hostBox;
        private readonly TextBox portBox;
        private readonly TextBox dirBox;
        private readonly CheckBox defaultCheck;
        private readonly Border statusBanner;
        private readonly ContentControl statusIconHost;
        private readonly TextBlock statusText;
        private readonly Button testButton;
        private readonly Button saveButton;
        private readonly Button applyAllButton;
        private readonly Action<SshConfig, Action<bool, string, string>> onTest;
        private readonly Action<SshConfig, bool> onSave;
        private List<DiscoveredSshHost> discoveredHosts = new List<DiscoveredSshHost>();
        private DiscoveredSshHost selectedDiscovered;
        private bool syncingHostText;
        private bool testing;

        public SshConfigDialog(Window owner, SshConfig current, bool canApplyAll,
            Action<SshConfig, Action<bool, string, string>> onTest, Action<SshConfig, bool> onSave,
            string preselectHost = null, Action onClosed = null)
        {
            this.onTest = onTest;
            this.onSave = onSave;
            window = SurfaceDialog.NewWindow(owner, "SSH / WSL 远程环境配置", 540);
            if (onClosed != null) window.Closed += (sender, args) => onClosed();
            Border frame = SurfaceDialog.Frame();
            var content = new DockPanel { LastChildFill = true };

            var header = SurfaceDialog.Header(window, "SSH / WSL 远程环境",
                "自动识别本机 ~/.ssh/config 中的 SSH 主机配置，同时也完整保留手动自定义 Host 与端口。建议提前在 ~/.ssh/config 配置好密钥免密登录。");
            DockPanel.SetDock(header, Dock.Top);
            content.Children.Add(header);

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

            fields.Children.Add(Label("自动识别本机 SSH Config（~/.ssh/config）"));
            var presetRow = new DockPanel { LastChildFill = true };
            var refreshBtn = Button("刷新");
            refreshBtn.Margin = new Thickness(6, 0, 0, 0);
            refreshBtn.ToolTip = "重新扫描 ~/.ssh/config 与系统 ssh_config";
            refreshBtn.Click += (sender, args) => ReloadDiscoveredHosts(false);
            DockPanel.SetDock(refreshBtn, Dock.Right);
            presetRow.Children.Add(refreshBtn);

            presetSelectLabel = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            presetSelectLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var chevron = new Path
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

            var selectDock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(chevron, Dock.Right);
            selectDock.Children.Add(chevron);
            selectDock.Children.Add(presetSelectLabel);

            presetSelectButton = new Button
            {
                Content = selectDock,
                Style = (Style)window.FindResource("SurfaceSelectButton"),
                MinHeight = 32
            };
            AutomationProperties.SetName(presetSelectButton, "选择已识别的 SSH Config 主机");
            presetSelectButton.Click += (sender, args) => OpenDiscoveredMenu();
            presetRow.Children.Add(presetSelectButton);
            fields.Children.Add(presetRow);

            presetDetailText = SurfaceMenus.Text("", "MutedBrush", 11);
            presetDetailText.TextWrapping = TextWrapping.Wrap;
            presetDetailText.Margin = new Thickness(0, 4, 0, 0);
            fields.Children.Add(presetDetailText);

            var hostPortGrid = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            hostPortGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3.2, GridUnitType.Star) });
            hostPortGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            hostPortGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            var hostCol = new StackPanel();
            hostCol.Children.Add(Label("SSH Host（预设别名或 user@host）"));
            hostBox = InputBox("SSH Host", current == null ? "" : current.Host);
            hostBox.TextChanged += (sender, args) => OnHostTextChanged();
            hostCol.Children.Add(hostBox);
            Grid.SetColumn(hostCol, 0);
            hostPortGrid.Children.Add(hostCol);

            var portCol = new StackPanel();
            portCol.Children.Add(Label("端口（选填）"));
            portBox = InputBox("SSH 端口", current == null ? "" : current.Port);
            portBox.ToolTip = "留空默认沿用 ~/.ssh/config 或 22";
            portCol.Children.Add(portBox);
            Grid.SetColumn(portCol, 2);
            hostPortGrid.Children.Add(portCol);
            fields.Children.Add(hostPortGrid);

            fields.Children.Add(Label("远端 / WSL 项目绝对路径（以 / 开头；留空点“测试连接”可自动探测 $HOME）", 9));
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

            statusBanner = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 10, 0, 0)
            };
            statusBanner.SetResourceReference(Border.BackgroundProperty, "EventBgBrush");
            statusBanner.SetResourceReference(Border.BorderBrushProperty, "EventBorderBrush");
            var statusDock = new DockPanel { LastChildFill = true };
            statusIconHost = new ContentControl
            {
                Content = UiIcons.Icon("info", 13.5, "MutedBrush", 1.85),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1.5, 7, 0),
                IsHitTestVisible = false
            };
            DockPanel.SetDock(statusIconHost, Dock.Left);
            statusDock.Children.Add(statusIconHost);
            statusText = SurfaceMenus.Text("选好主机后可点“测试连接”，验证免密登录、自动探测远端目录与已安装的 Harness。", "MutedBrush", 11.5);
            statusText.TextWrapping = TextWrapping.Wrap;
            statusDock.Children.Add(statusText);
            statusBanner.Child = statusDock;
            fields.Children.Add(statusBanner);

            content.Children.Add(fields);
            frame.Child = content;
            window.Content = frame;

            ReloadDiscoveredHosts(true, preselectHost);
            window.Loaded += (sender, args) =>
            {
                if (string.IsNullOrWhiteSpace(hostBox.Text)) hostBox.Focus();
                else if (string.IsNullOrWhiteSpace(dirBox.Text)) dirBox.Focus();
                else hostBox.Focus();
            };
        }

        public void Show() { window.ShowDialog(); }

        private void ReloadDiscoveredHosts(bool initialLoad, string preselectHost = null)
        {
            discoveredHosts = SshConfigDiscovery.DiscoverFromEnvironment();

            string currentHost = (hostBox.Text ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(preselectHost))
            {
                DiscoveredSshHost target = FindDiscovered(preselectHost);
                if (target != null)
                {
                    ApplyDiscoveredHost(target, false);
                    SetStatus("已选中 ~/.ssh/config 中的主机「" + target.Alias + "」，请确认远端目录或直接点击“测试连接”。", "TransferBrush");
                    return;
                }
            }

            if (initialLoad && string.IsNullOrEmpty(currentHost) && discoveredHosts.Count > 0)
            {
                ApplyDiscoveredHost(discoveredHosts[0], false);
                SetStatus("已自动识别到 " + discoveredHosts.Count + " 个 ~/.ssh/config 主机，已默认预选「" + discoveredHosts[0].Alias + "」（可切换或手动输入自定义配置）。", "TransferBrush");
                return;
            }

            selectedDiscovered = FindDiscovered(currentHost);
            UpdatePresetSummary();
            if (!initialLoad)
            {
                SetStatus(discoveredHosts.Count > 0
                    ? "已刷新 ~/.ssh/config，共识别到 " + discoveredHosts.Count + " 个主机配置。"
                    : "未在 ~/.ssh/config 中发现可用 Host 配置，你可以直接在下方手动填写自定义配置。", "MutedBrush");
            }
        }

        private DiscoveredSshHost FindDiscovered(string alias)
        {
            if (string.IsNullOrWhiteSpace(alias)) return null;
            return discoveredHosts.FirstOrDefault(h => string.Equals(h.Alias, alias.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private void ApplyDiscoveredHost(DiscoveredSshHost host, bool clearPortOverride)
        {
            selectedDiscovered = host;
            syncingHostText = true;
            try
            {
                hostBox.Text = host == null ? "" : host.Alias;
                if (clearPortOverride) portBox.Text = "";
            }
            finally
            {
                syncingHostText = false;
            }
            UpdatePresetSummary();
        }

        private void OnHostTextChanged()
        {
            if (syncingHostText) return;
            selectedDiscovered = FindDiscovered(hostBox.Text);
            UpdatePresetSummary();
        }

        private void UpdatePresetSummary()
        {
            if (selectedDiscovered != null)
            {
                presetSelectLabel.Text = selectedDiscovered.DisplayLabel();
                presetSelectButton.ToolTip = "来源：" + selectedDiscovered.ShortSource() + "\n目标：" + selectedDiscovered.EndpointSummary();
                string portHint = string.IsNullOrWhiteSpace(selectedDiscovered.Port)
                    ? "端口留空将使用默认端口（22），如需临时覆盖可在下方填写"
                    : "config 已指定端口 " + selectedDiscovered.Port + "（下方端口留空即自动沿用，填写则覆盖）";
                presetDetailText.Text = "来源 " + selectedDiscovered.ShortSource() + " · " + selectedDiscovered.EndpointSummary() + " · " + portHint;
                presetDetailText.SetResourceReference(TextBlock.ForegroundProperty, "TransferBrush");
            }
            else if (discoveredHosts.Count > 0)
            {
                bool hasCustom = !string.IsNullOrWhiteSpace(hostBox.Text);
                presetSelectLabel.Text = hasCustom
                    ? "自定义配置（手动输入）"
                    : "已识别 " + discoveredHosts.Count + " 个 ~/.ssh/config 主机 — 点击选择";
                presetSelectButton.ToolTip = "点击从本机 ~/.ssh/config 选择主机，或继续使用手动自定义配置";
                presetDetailText.Text = hasCustom
                    ? "当前使用手动自定义 SSH 配置；仍可随时从上方下拉切回 ~/.ssh/config 中的 " + discoveredHosts.Count + " 个已识别主机。"
                    : "点击上方下拉即可一键选用 ~/.ssh/config 中的主机，或直接在下方手动填写。";
                presetDetailText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            }
            else
            {
                presetSelectLabel.Text = "未检测到 ~/.ssh/config 主机（使用自定义配置）";
                presetSelectButton.ToolTip = "未在 ~/.ssh/config 或系统 ssh_config 中检测到具名 Host 条目";
                presetDetailText.Text = "未在 ~/.ssh/config 中检测到具名 Host 条目，请直接在下方填写自定义 Host / 端口。";
                presetDetailText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            }
        }

        private void OpenDiscoveredMenu()
        {
            var menu = new ContextMenu
            {
                PlacementTarget = presetSelectButton,
                Placement = PlacementMode.Bottom,
                VerticalOffset = 4,
                MinWidth = Math.Max(320, presetSelectButton.ActualWidth),
                FontSize = 12.5
            };
            SurfaceMenus.Apply(menu, presetSelectButton);
            menu.Tag = SurfaceMenus.Heading("自动识别的 SSH Config",
                discoveredHosts.Count > 0
                    ? "共发现 " + discoveredHosts.Count + " 个主机（自动解析 ~/.ssh/config 与 Include）"
                    : "未在 ~/.ssh/config 发现具名 Host");

            foreach (DiscoveredSshHost host in discoveredHosts)
            {
                DiscoveredSshHost captured = host;
                bool selected = selectedDiscovered != null && string.Equals(selectedDiscovered.Alias, captured.Alias, StringComparison.OrdinalIgnoreCase);
                var item = new MenuItem
                {
                    Header = captured.DisplayLabel(),
                    InputGestureText = captured.ShortSource(),
                    IsCheckable = selected,
                    IsChecked = selected
                };
                item.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                item.Click += (sender, args) =>
                {
                    ApplyDiscoveredHost(captured, true);
                    SetStatus("已选用 ~/.ssh/config 主机「" + captured.Alias + "」（" + captured.EndpointSummary() + "）。", "TransferBrush");
                };
                menu.Items.Add(item);
            }

            if (discoveredHosts.Count > 0)
                menu.Items.Add(new Separator { Style = (Style)window.FindResource("SurfaceSeparator") });

            bool isCustom = selectedDiscovered == null;
            var customItem = new MenuItem
            {
                Header = "自定义 SSH 配置（手动输入 Host / 端口）",
                IsCheckable = isCustom,
                IsChecked = isCustom
            };
            customItem.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            customItem.Click += (sender, args) =>
            {
                selectedDiscovered = null;
                UpdatePresetSummary();
                hostBox.Focus();
                hostBox.SelectAll();
            };
            menu.Items.Add(customItem);

            presetSelectButton.ContextMenu = menu;
            menu.IsOpen = true;
        }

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

        private bool ValidateDraft(SshConfig draft, bool allowEmpty, bool allowEmptyDirectoryForTest = false)
        {
            if (allowEmpty && string.IsNullOrEmpty(draft.Host) && string.IsNullOrEmpty(draft.Directory) && string.IsNullOrEmpty(draft.Port))
                return true;
            if (string.IsNullOrEmpty(draft.Host))
            {
                SetStatus("请填写或选择 SSH Host（如 ~/.ssh/config 别名或 user@127.0.0.1）。", "AttentionBrush");
                return false;
            }
            if (draft.Host.StartsWith("-", StringComparison.Ordinal) || draft.Host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                SetStatus("SSH Host 不能以 - 开头，且不能包含空格或控制字符。", "AttentionBrush");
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
            if (string.IsNullOrEmpty(draft.Directory))
            {
                if (allowEmptyDirectoryForTest) return true;
                SetStatus("远端项目目录必须是以 / 开头的 Linux 绝对路径（也可先留空并点击“测试连接”自动探测远端 $HOME）。", "AttentionBrush");
                return false;
            }
            if (draft.Directory.Any(char.IsControl) || !draft.Directory.StartsWith("/", StringComparison.Ordinal))
            {
                SetStatus("远端项目目录必须是以 / 开头的有效 Linux 绝对路径，且不能包含控制字符。", "AttentionBrush");
                return false;
            }
            return true;
        }

        private void SetStatus(string text, string brush)
        {
            statusText.Text = text;
            statusText.SetResourceReference(TextBlock.ForegroundProperty, brush);
            string iconName = brush == "CompleteBrush" ? "check"
                : brush == "AttentionBrush" || brush == "ErrorBrush" ? "alert"
                : "info";
            if (statusIconHost != null)
                statusIconHost.Content = UiIcons.Icon(iconName, 13.5, brush, 1.85);
        }

        private void RunTest()
        {
            if (testing) return;
            SshConfig draft = Draft();
            if (!ValidateDraft(draft, false, true)) return;
            testing = true;
            testButton.IsEnabled = false;
            SetStatus("正在通过 ssh.exe 测试连接并检查远端目录和 Harness…", "TransferBrush");
            onTest(draft, (ok, message, detectedDirectory) =>
            {
                if (!window.IsLoaded) return;
                testing = false;
                testButton.IsEnabled = true;
                if (ok && string.IsNullOrWhiteSpace(dirBox.Text) && !string.IsNullOrWhiteSpace(detectedDirectory) && detectedDirectory.StartsWith("/", StringComparison.Ordinal))
                    dirBox.Text = detectedDirectory.Trim();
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
