using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace CollaborationChatPreview
{
    internal sealed partial class ChatWindow
    {
        private readonly Dictionary<string, string> pendingAgentSettings = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Queue<IDictionary<string, object>> approvalRequests = new Queue<IDictionary<string, object>>();
        private bool approvalOpen;

        private void ShowAgentSettings(PaneView pane)
        {
            if (pane.Data.Agent == AgentKind.None) return;
            if (pane.Data.WorktreeParked) { SetStatus("发送消息恢复泊车会话后可读取原生设置。"); return; }
            if (pendingAgentSettings.ContainsKey(pane.PaneId)) return;
            if (liveTurns.ContainsKey(pane.PaneId) || pendingFollowups.Contains(pane.PaneId) || connectionRun != null)
            {
                SetStatus("请在该窗格空闲时更改设置。");
                return;
            }
            var menu = CreateMenu(pane.SettingsButton);
            menu.Width = 296;
            menu.Placement = PlacementMode.Custom;
            menu.VerticalOffset = 0;
            menu.CustomPopupPlacementCallback = (popup, anchor, offset) => new[]
            {
                new CustomPopupPlacement(new Point(0, anchor.Height + 4), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(0, -popup.Height - 4), PopupPrimaryAxis.Horizontal)
            };
            if (RequestAgentSettings(pane, menu, null, null)) menu.IsOpen = true;
        }

        private static void ResetAgentSettingsMenu(ContextMenu menu, FrameworkElement heading)
        {
            // Replacing the focused row can make WPF leave menu mode and dismiss the popup.
            if (menu.IsOpen && menu.IsKeyboardFocusWithin) menu.Focus();
            menu.Items.Clear();
            menu.Tag = heading;
        }

        private bool RequestAgentSettings(PaneView pane, ContextMenu menu, string key, string value)
        {
            string paneId = pane.PaneId;
            if (pendingAgentSettings.ContainsKey(paneId)) return false;
            if (liveTurns.ContainsKey(paneId) || pendingFollowups.Contains(paneId) || connectionRun != null)
            {
                SetStatus("请在该窗格空闲时更改设置。");
                return false;
            }
            ResetAgentSettingsMenu(menu, SurfaceMenus.Heading(pane.Name + " 设置", "当前窗格会话"));
            menu.Items.Add(new MenuItem { Header = key == null ? "正在读取原生选项…" : "正在应用选择…", IsEnabled = false });
            string id = Guid.NewGuid().ToString("N");
            long expectedEpoch = workspaceEpoch;
            pendingAgentSettings[paneId] = id;
            UpdateConnectButton();
            StartRequestTimeout("settings:" + paneId + ":" + id, 30000, () =>
            {
                string currentId;
                if (workspaceEpoch == expectedEpoch && pendingAgentSettings.TryGetValue(paneId, out currentId) && currentId == id)
                {
                    pendingAgentSettings.Remove(paneId);
                    UpdateConnectButton();
                    SetStatus("读取或应用 Agent 设置超时（30s）。");
                    var openMenu = pane.SettingsButton.ContextMenu;
                    if (openMenu != null && openMenu.IsOpen)
                        FillAgentSettingsMenu(pane, openMenu, new List<IDictionary<string, object>>(), "请求超时，请重试。");
                }
            });
            try
            {
                bridge.Send(new { type = "agentSettings", id, workspace = BridgeSettings(), pane = paneId, agent = paneId,
                    change = key == null ? null : new { id = key, value } });
                return true;
            }
            catch (Exception error)
            {
                CancelRequestTimeout("settings:" + paneId + ":" + id);
                if (!IsBridgeError(error)) throw;
                pendingAgentSettings.Remove(paneId);
                UpdateConnectButton();
                FillAgentSettingsMenu(pane, menu, new List<IDictionary<string, object>>(), error.Message);
                SetStatus(error.Message);
                return true;
            }
        }

        private void ReceiveAgentSettings(PaneView pane, IDictionary<string, object> packet)
        {
            string request;
            if (!pendingAgentSettings.TryGetValue(pane.PaneId, out request) || request != Read(packet, "run")) return;
            CancelRequestTimeout("settings:" + pane.PaneId + ":" + request);
            pendingAgentSettings.Remove(pane.PaneId);
            UpdateConnectButton();
            var fields = Objects(packet, "fields").ToList();
            bool ok = ReadFlag(packet, "ok");
            string error = ok ? null : Read(packet, "text");
            if (ok) pane.SetSettingsAvailability(fields.Count > 0);
            string caption = SettingsSummary(fields);
            if (fields.Count > 0) pane.SetSettingsCaption(caption);
            object values;
            if (ok && packet.TryGetValue("preferences", out values) && values is IDictionary<string, object>)
            {
                pane.Data.Preferences = ((IDictionary<string, object>)values)
                    .Where(entry => entry.Value is string).ToDictionary(entry => entry.Key, entry => (string)entry.Value);
                pane.Data.SettingsCaption = pane.Data.Preferences.Count == 0 ? null : caption;
                pane.RefreshApprovalCaption();
                if (Persist()) SetStatus(pane.Name + " 设置已保存");
            }
            if (!ok) SetStatus(error ?? "无法读取 Agent 设置。");
            var menu = pane.SettingsButton.ContextMenu;
            if (menu != null && menu.IsOpen)
            {
                if (ok && fields.Count == 0) menu.IsOpen = false;
                else FillAgentSettingsMenu(pane, menu, fields, error);
            }
        }

        private static IEnumerable<IDictionary<string, object>> Objects(IDictionary<string, object> bag, string key)
        {
            object value;
            return bag.TryGetValue(key, out value) && value is IEnumerable
                ? ((IEnumerable)value).OfType<IDictionary<string, object>>()
                : Enumerable.Empty<IDictionary<string, object>>();
        }

        private static IDictionary<string, object> CurrentChoice(IDictionary<string, object> field)
        {
            string current = Read(field, "current");
            return Objects(field, "choices").FirstOrDefault(choice => Read(choice, "value") == current);
        }

        private static string SettingsSummary(IEnumerable<IDictionary<string, object>> fields)
        {
            return string.Join(" · ", fields.Where(field => Read(field, "id") == "model" || Read(field, "id") == "effort" || Read(field, "id") == "access" ||
                (Read(field, "id") == "mode" && Read(field, "current") != "default"))
                .Select(field => Read(CurrentChoice(field), "label")).Where(label => !string.IsNullOrEmpty(label)));
        }

        private void FillAgentSettingsMenu(PaneView pane, ContextMenu menu, List<IDictionary<string, object>> fields, string error = null)
        {
            ResetAgentSettingsMenu(menu, SurfaceMenus.Heading(pane.Name + " 设置", error ?? "当前窗格会话"));
            foreach (var field in fields)
            {
                var choice = CurrentChoice(field);
                var row = new MenuItem { Header = Read(field, "label"), InputGestureText = Read(choice, "label") ?? "选择",
                    ToolTip = Read(choice, "tooltip"),
                    StaysOpenOnClick = true };
                row.Click += (sender, args) => ShowAgentChoices(pane, menu, fields, field);
                menu.Items.Add(row);
            }
            if (fields.Count == 0)
            {
                var retry = new MenuItem { Header = "重新读取", StaysOpenOnClick = true };
                retry.Click += (sender, args) => RequestAgentSettings(pane, menu, null, null);
                menu.Items.Add(retry);
            }
            if (pane.Data.Preferences != null && pane.Data.Preferences.Count > 0)
            {
                menu.Items.Add(new Separator());
                var clear = new MenuItem { Header = "清除本应用保存的选择", StaysOpenOnClick = true };
                clear.Click += (sender, args) => RequestAgentSettings(pane, menu, "clear", null);
                menu.Items.Add(clear);
            }
        }

        private void ShowAgentChoices(PaneView pane, ContextMenu menu, List<IDictionary<string, object>> fields, IDictionary<string, object> field)
        {
            string current = Read(field, "current");
            string key = Read(field, "id");
            ResetAgentSettingsMenu(menu, SurfaceMenus.Heading(Read(field, "label"), pane.Name));
            var back = new MenuItem { Header = "‹ 返回设置", StaysOpenOnClick = true };
            back.Click += (sender, args) => FillAgentSettingsMenu(pane, menu, fields);
            menu.Items.Add(back);
            menu.Items.Add(new Separator());
            foreach (var choice in Objects(field, "choices"))
            {
                string value = Read(choice, "value");
                string label = Read(choice, "label");
                var item = new MenuItem { Header = label, IsCheckable = value == current, IsChecked = value == current, ToolTip = Read(choice, "tooltip"),
                    StaysOpenOnClick = true };
                item.Click += (sender, args) =>
                {
                    if (value == current) FillAgentSettingsMenu(pane, menu, fields);
                    else RequestAgentSettings(pane, menu, key, value);
                };
                menu.Items.Add(item);
            }
        }

        private void QueueAgentApproval(IDictionary<string, object> packet)
        {
            approvalRequests.Enqueue(packet);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)ShowNextApproval);
        }

        private void ShowNextApproval()
        {
            if (approvalOpen || approvalRequests.Count == 0) return;
            var packet = approvalRequests.Dequeue();
            string paneId = Read(packet, "pane") ?? Read(packet, "agent");
            string run;
            if (Read(packet, "workspace") == workspace.Id && !string.IsNullOrEmpty(paneId) &&
                liveTurns.TryGetValue(paneId, out run) && run == Read(packet, "run"))
            {
                PaneView pane = FindPaneById(paneId);
                string title = (pane == null ? paneId : pane.Name) + " 请求确认";
                approvalOpen = true;
                try
                {
                    bool allow = SurfaceDialog.Confirm(this, title,
                        Read(packet, "text"), Read(packet, "detail"), "允许一次", "拒绝");
                    BridgeNotify(new { type = "approvalDecision", id = Read(packet, "id"), allow });
                }
                finally { approvalOpen = false; }
            }
            else BridgeNotify(new { type = "approvalDecision", id = Read(packet, "id"), allow = false });
            if (approvalRequests.Count > 0)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)ShowNextApproval);
        }
    }
}
