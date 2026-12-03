using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Shapes;

namespace CollaborationChatPreview
{
    internal sealed class AgentInventory
    {
        private readonly Window window;
        private readonly Button detect;
        private readonly TextBlock summary;
        private readonly Dictionary<AgentKind, TextBlock> rows = new Dictionary<AgentKind, TextBlock>();
        private readonly Dictionary<AgentKind, Ellipse> dots = new Dictionary<AgentKind, Ellipse>();
        private readonly Dictionary<AgentKind, Button> guides = new Dictionary<AgentKind, Button>();

        public AgentInventory(Window owner, Action run, Action<string> status)
        {
            window = SurfaceDialog.NewWindow(owner, "Agent 安装检测", 640);
            window.MaxHeight = Math.Min(610, SystemParameters.WorkArea.Height - 26);
            var frame = SurfaceDialog.Frame();
            var layout = new DockPanel { LastChildFill = true };

            detect = Button("一键检测", true);
            detect.Click += (sender, args) => run();
            detect.VerticalAlignment = VerticalAlignment.Center;
            detect.Margin = new Thickness(0, 0, 4, 0);

            var topSection = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            topSection.Children.Add(SurfaceDialog.Header(window, "Agent 安装检测", null, detect));
            summary = SurfaceMenus.Text("检查本机官方 CLI 与 ACP / app-server 协议入口", "MutedBrush", 11.5);
            summary.Margin = new Thickness(0, -4, 0, 0);
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            topSection.Children.Add(summary);
            DockPanel.SetDock(topSection, Dock.Top);
            layout.Children.Add(topSection);

            var close = Button("关闭");
            close.IsCancel = true;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, 12, 0, 0);
            DockPanel.SetDock(close, Dock.Bottom);
            layout.Children.Add(close);

            var list = new StackPanel();
            foreach (AgentCatalog.Entry entry in AgentCatalog.All)
            {
                AgentCatalog.Entry captured = entry;
                var row = new DockPanel { LastChildFill = true };
                var guide = Button("安装教程");
                guide.ToolTip = "在浏览器打开官方安装教程";
                guide.Margin = new Thickness(8, 0, 0, 0);
                guide.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(guide, "打开 " + captured.FullName + " 官方安装教程");
                guides.Add(captured.Kind, guide);
                guide.Click += (sender, args) =>
                {
                    try
                    {
                        using (Process opened = Process.Start(new ProcessStartInfo(captured.InstallUrl) { UseShellExecute = true })) { }
                    }
                    catch (System.ComponentModel.Win32Exception) { status("无法打开默认浏览器。"); }
                };
                DockPanel.SetDock(guide, Dock.Right);
                row.Children.Add(guide);

                var icon = SurfaceMenus.AgentIcon(captured.Kind, 28);
                icon.Margin = new Thickness(0, 0, 10, 0);
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = SurfaceMenus.Text(captured.FullName, "TextBrush", 13, true);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                info.Children.Add(name);

                var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
                var dot = new Ellipse { Width = 6.5, Height = 6.5, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, "MutedBrush");
                dots.Add(captured.Kind, dot);
                statusRow.Children.Add(dot);

                var indicator = SurfaceMenus.Text("等待检测…", "MutedBrush", 11.5);
                indicator.TextTrimming = TextTrimming.CharacterEllipsis;
                rows.Add(captured.Kind, indicator);
                statusRow.Children.Add(indicator);
                info.Children.Add(statusRow);

                row.Children.Add(info);
                var card = new Border
                {
                    Child = row,
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 8, 8, 8),
                    Margin = new Thickness(0, 0, 0, 6),
                    BorderThickness = new Thickness(1)
                };
                card.SetResourceReference(Border.BackgroundProperty, "SubHeaderBrush");
                card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                list.Children.Add(card);
            }
            layout.Children.Add(new ScrollViewer
            {
                Content = list,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = 464
            });
            frame.Child = layout;
            window.Content = frame;
        }

        public void Show() { window.ShowDialog(); }

        private Button Button(string label, bool primary = false)
        {
            return new Button
            {
                Content = label,
                Style = (Style)window.FindResource(primary ? "AccentButton" : "QuietButton"),
                MinHeight = 28,
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 12
            };
        }

        public void Begin()
        {
            detect.IsEnabled = false;
            summary.Text = "正在检查本机安装…";
        }

        public void Complete(IEnumerable<IDictionary<string, object>> results, string error)
        {
            detect.IsEnabled = true;
            detect.Content = "重新检测";
            int installed = 0, missing = 0, other = 0;
            foreach (var result in results)
            {
                object value;
                AgentKind agent;
                if (!result.TryGetValue("agent", out value) || !Enum.TryParse(value as string, out agent) || !rows.ContainsKey(agent)) continue;
                string detail = result.TryGetValue("detail", out value) ? value as string : null;
                string state = result.TryGetValue("status", out value) ? value as string : null;
                var row = rows[agent];
                string statusWord = state == "installed" ? "已安装" : state == "missing" ? "未安装" : state == "adapter" ? "缺少 ACP 适配器" : "无法确认";
                row.Text = string.IsNullOrWhiteSpace(detail) ? statusWord : statusWord + " · " + detail;
                row.ToolTip = detail;
                string brush = state == "installed" ? "CompleteBrush" : state == "missing" ? "MutedBrush" : "AttentionBrush";
                row.SetResourceReference(TextBlock.ForegroundProperty, brush);
                dots[agent].SetResourceReference(Shape.FillProperty, brush);
                var guide = guides[agent];
                guide.Content = state == "adapter" ? "适配器教程 ↗" : state == "missing" ? "安装教程 ↗" : "官方文档";
                guide.SetResourceReference(Control.BackgroundProperty, state == "installed" ? "InputBrush" : "ActivePillBgBrush");
                if (state == "installed") installed++;
                else if (state == "missing") missing++;
                else other++;
            }
            summary.Text = !string.IsNullOrWhiteSpace(error) ? error :
                installed + " 已安装  ·  " + missing + " 未安装" + (other > 0 ? "  ·  " + other + " 待处理" : "");
            summary.ToolTip = summary.Text;
        }
    }

    internal sealed partial class ChatWindow
    {
        private AgentInventory inventory;
        private string installationRun;

        private void ShowAgentInventory()
        {
            inventory = new AgentInventory(this, DetectInstallations, SetStatus);
            DetectInstallations();
            try { inventory.Show(); }
            finally { inventory = null; installationRun = null; }
        }

        private void DetectInstallations()
        {
            if (inventory == null || installationRun != null) return;
            inventory.Begin();
            string runId = Guid.NewGuid().ToString("N");
            installationRun = runId;
            StartRequestTimeout("install:" + runId, 35000, () =>
            {
                if (inventory != null && installationRun == runId)
                {
                    installationRun = null;
                    inventory.Complete(Enumerable.Empty<IDictionary<string, object>>(), "安装检测超时（35s），请重试。");
                }
            });
            try { bridge.Send(new { type = "detectAgents", id = runId }); }
            catch (Exception error)
            {
                CancelRequestTimeout("install:" + runId);
                if (!IsBridgeError(error)) throw;
                installationRun = null;
                inventory.Complete(Enumerable.Empty<IDictionary<string, object>>(), error.Message);
            }
        }

        private void ReceiveInstallations(IDictionary<string, object> packet)
        {
            if (inventory == null || installationRun != Read(packet, "run")) return;
            CancelRequestTimeout("install:" + installationRun);
            installationRun = null;
            inventory.Complete(Objects(packet, "results"), Read(packet, "text"));
        }
    }
}
