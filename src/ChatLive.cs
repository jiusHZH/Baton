using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace CollaborationChatPreview
{
    internal sealed partial class ChatWindow
    {
        private readonly Dictionary<string, string> liveTurns = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> pendingFollowups = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> restoredPeerDialogs = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> pendingConnections = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> paneConnectionRuns = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, ConnectionResult> connectionResults = new Dictionary<string, ConnectionResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> paneLivePhases = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, IDictionary<string, object>> asyncJobByPane = new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Action<IDictionary<string, object>>> sshCallbacks = new Dictionary<string, Action<IDictionary<string, object>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Action<bool, IDictionary<string, object>>> worktreeCallbacks = new Dictionary<string, Action<bool, IDictionary<string, object>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Action<bool, string, bool>> handoffCallbacks = new Dictionary<string, Action<bool, string, bool>>(StringComparer.Ordinal);
        private readonly HashSet<string> handoffPendingPanes = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> worktreeMutations = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, ChatInput> recoveryInputs = new Dictionary<string, ChatInput>(StringComparer.Ordinal);
        private readonly Queue<IDictionary<string, object>> spawnRequests = new Queue<IDictionary<string, object>>();
        private readonly Dictionary<string, System.Windows.Threading.DispatcherTimer> requestTimers = new Dictionary<string, System.Windows.Threading.DispatcherTimer>(StringComparer.Ordinal);
        private long workspaceEpoch;
        private bool spawnConfirmOpen;
        private LiveBridge bridge;
        private Button connectButton;
        private Button refreshQuotaButton;
        private Button projectButton;
        private Button sshButton;
        private Button policyButton;
        private string connectionRun;
        private int activeAsyncJobsCount;
        private bool mainManualWaiting;
        private bool manualWaitPaused;
        private int waitingPeerCount;

        private bool MainIsWaiting
        {
            get { return mainManualWaiting || activeAsyncJobsCount > 0; }
        }

        private sealed class ConnectionResult
        {
            public bool Success;
            public bool Missing;
            public string Details;
        }

        private void InitializeLive()
        {
            bridge = new LiveBridge(Dispatcher, BridgeEvent);
            projectButton = Element<Button>("ProjectButton");
            projectButton.Click += (sender, args) => ShowProjectMenu();
            sshButton = Element<Button>("SshButton");
            sshButton.Click += (sender, args) => OpenSshConfigDialog();
            policyButton = Element<Button>("PolicyButton");
            policyButton.Click += (sender, args) => OpenOrchestratorPolicyDialog();
            connectButton = Element<Button>("ConnectButton");
            connectButton.Click += (sender, args) => ConnectAgents();
            refreshQuotaButton = Element<Button>("RefreshQuotaButton");
            refreshQuotaButton.Click += (sender, args) => RefreshTelemetry(null);
            Element<Button>("AgentInventoryButton").Click += (sender, args) => ShowAgentInventory();
            UpdatePolicyButton();
            Closing += ConfirmClose;
            Closed += (sender, args) =>
            {
                CancelAllRequestTimeouts();
                FlushPersistenceSync();
                bridge.Dispose();
            };
        }

        private void StartRequestTimeout(string key, int milliseconds, Action onTimeout)
        {
            CancelRequestTimeout(key);
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            timer.Tick += (sender, args) =>
            {
                timer.Stop();
                requestTimers.Remove(key);
                onTimeout();
            };
            requestTimers[key] = timer;
            timer.Start();
        }

        private void CancelRequestTimeout(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            System.Windows.Threading.DispatcherTimer timer;
            if (requestTimers.TryGetValue(key, out timer))
            {
                timer.Stop();
                requestTimers.Remove(key);
            }
        }

        private void CancelAllRequestTimeouts()
        {
            foreach (var timer in requestTimers.Values.ToArray()) timer.Stop();
            requestTimers.Clear();
        }

        private OrchestratorPolicy EffectivePolicy()
        {
            if (state.Orchestrator == null) state.Orchestrator = OrchestratorPolicy.CreateDefault();
            else state.Orchestrator.EnsureNormalized();
            return state.Orchestrator;
        }

        private void UpdateProjectButton()
        {
            if (projectButton == null || workspace == null) return;
            string name = null;
            string pathTip = null;
            if (!string.IsNullOrWhiteSpace(workspace.ProjectDirectory))
            {
                name = ProjectFolderName(workspace.ProjectDirectory);
                pathTip = "当前本机项目：" + workspace.ProjectDirectory;
            }
            else if (workspace.Ssh != null && workspace.Ssh.IsConfigured && !string.IsNullOrWhiteSpace(workspace.Ssh.Directory))
            {
                name = ProjectFolderName(workspace.Ssh.Directory);
                pathTip = "当前远端项目：" + workspace.Ssh.Host + ":" + workspace.Ssh.Directory;
            }
            if (!string.IsNullOrWhiteSpace(name) && name.Length > 16) name = LiveBridge.SafeSubstring(name, 15) + "…";
            projectButton.Content = UiIcons.Label("folder", string.IsNullOrWhiteSpace(name) ? "项目" : name, 13,
                string.IsNullOrWhiteSpace(name) ? null : "TransferBrush", true);
            projectButton.ToolTip = (pathTip ?? "尚未指定项目目录（默认使用临时对话空间）") + "\n点击切换本机目录或自动发现的常用项目";
        }

        private void UpdatePolicyButton()
        {
            if (policyButton == null) return;
            OrchestratorPolicy policy = EffectivePolicy();
            string label = "模型策略";
            if (!compactTopBar) label += policy.AutoSpawnEnabled ? " · 自动" : " · 手动";
            policyButton.Content = UiIcons.Label("sliders", label, 13,
                policy.AutoSpawnEnabled ? "TransferBrush" : null);
            var lines = new List<string>
            {
                policy.AutoSpawnEnabled
                    ? string.Format("主 Agent 动态拉起：已开启（上限 {0} 个副窗格{1}）", policy.MaxAutoPeers, policy.ConfirmBeforeSpawn ? " · 拉起前弹窗确认" : "")
                    : "主 Agent 动态拉起：已关闭（仅使用手动打开的窗格）",
                ""
            };
            foreach (AgentRolePreference role in policy.Roles)
            {
                string gate = role.AllowAutoSpawn ? "可主动拉起" : "仅点名拉起";
                string model = string.IsNullOrWhiteSpace(role.DefaultModel) ? "默认模型" : role.DefaultModel;
                lines.Add(string.Format("P{0} {1}（{2} · {3}）", role.Priority, PaneView.AgentName(role.Agent), model, gate));
            }
            lines.Add("");
            lines.Add("点击编辑模型定位、默认模型与推理强度偏好");
            policyButton.ToolTip = string.Join("\n", lines);
        }

        private void OpenOrchestratorPolicyDialog()
        {
            var dialog = new OrchestratorPolicyDialog(this, EffectivePolicy(), saved =>
            {
                state.Orchestrator = saved.Clone();
                Persist();
                UpdatePolicyButton();
                PaneView mainView = FindPaneById(MainPane.Id);
                if (mainView != null && MainPane.Agent == AgentKind.None) PopulateWelcomeChoices(mainView);
                SyncVisibleAgents();
                SetStatus("已保存模型策略并同步给主 Agent（下次工具调用或发言立即生效）");
            });
            dialog.Show();
        }

        private SshConfig EffectiveSsh()
        {
            if (workspace != null && workspace.Ssh != null && workspace.Ssh.IsConfigured) return workspace.Ssh;
            if (state != null && state.DefaultSsh != null && state.DefaultSsh.IsConfigured) return state.DefaultSsh;
            return workspace != null ? workspace.Ssh : state == null ? null : state.DefaultSsh;
        }

        private void UpdateSshButton()
        {
            if (sshButton == null) return;
            SshConfig ssh = EffectiveSsh();
            if (ssh != null && ssh.IsConfigured)
            {
                sshButton.Content = UiIcons.Label("globe", "SSH · " + ssh.Host, 13, "TransferBrush");
                sshButton.ToolTip = "SSH / WSL 目标：" + ssh.Host +
                    (string.IsNullOrEmpty(ssh.Port) ? "" : ":" + ssh.Port) +
                    "\n远端目录：" + ssh.Directory + "\n点击修改、切换 ~/.ssh/config 主机或测试连接";
            }
            else
            {
                List<DiscoveredSshHost> discovered = SshConfigDiscovery.DiscoverFromEnvironment();
                if (discovered.Count > 0)
                {
                    string preview = string.Join("、", discovered.Take(3).Select(h => h.Alias));
                    if (discovered.Count > 3) preview += " 等";
                    sshButton.Content = UiIcons.Label("globe", "SSH / WSL (" + discovered.Count + ")", 13);
                    sshButton.ToolTip = "已自动识别本机 ~/.ssh/config 中的 " + discovered.Count + " 个主机：" + preview + "\n点击一键选用或自定义 SSH / WSL 配置";
                }
                else
                {
                    sshButton.Content = UiIcons.Label("globe", "SSH / WSL", 13);
                    sshButton.ToolTip = "配置 SSH / WSL 远程主机与项目路径";
                }
            }
        }

        private void OpenSshConfigDialog()
        {
            OpenSshConfigDialog(null);
        }

        private void OpenSshConfigDialog(string preselectHost)
        {
            bool busy = liveTurns.Count != 0 || pendingAgentSettings.Count != 0 || connectionRun != null;
            bool canApplyAll = !busy && workspace.Panes.All(pane => string.IsNullOrEmpty(pane.SessionId));
            SshConfig current = EffectiveSsh();
            var dialogRequests = new HashSet<string>(StringComparer.Ordinal);
            var dialog = new SshConfigDialog(
                this,
                current,
                canApplyAll,
                (draft, callback) => RequestSsh("testSsh", draft, dialogRequests, packet =>
                    callback(ReadFlag(packet, "ok"), Read(packet, "text"), Read(packet, "detectedDirectory"))),
                (draft, callback) => ListSshDirectories(draft, dialogRequests, callback),
                (saved, applyAll) =>
                {
                    SshConfig stored = saved.IsConfigured ? saved.Clone() : null;
                    if (applyAll || (state.DefaultSsh == null && stored != null))
                        state.DefaultSsh = stored == null ? null : stored.Clone();
                    workspace.Ssh = stored == null ? null : stored.Clone();
                    if (applyAll && stored != null)
                    {
                        foreach (ChatPane pane in workspace.Panes)
                            if (string.IsNullOrEmpty(pane.SessionId)) pane.UseSsh = true;
                    }
                    else if (stored == null)
                    {
                        foreach (ChatPane pane in workspace.Panes)
                            if (string.IsNullOrEmpty(pane.SessionId)) pane.UseSsh = false;
                    }
                    connectionResults.Clear();
                    RefreshAllRuntimeCaptions();
                    foreach (ChatPane pane in visiblePanes) UpdateActivity(pane.Id);
                    UpdateSshButton();
                    UpdateConnectButton();
                    RememberWorkspace();
                    SyncVisibleAgents();
                    SetStatus(stored == null ? "已清除 SSH / WSL 配置" : "SSH / WSL 已保存 · " + stored.Host + ":" + stored.Directory);
                    ScheduleAutoConnect();
                },
                preselectHost,
                () => CancelSshRequests(dialogRequests));
            dialog.Show();
        }

        private void ListSshDirectories(SshConfig draft, HashSet<string> dialogRequests, Action<string, string[], string> callback,
            bool directoryOnly = false)
        {
            RequestSsh("listSshDirectories", draft, dialogRequests, packet =>
            {
                object value;
                string directory = Read(packet, "directory");
                if (ReadFlag(packet, "ok") && !string.IsNullOrEmpty(directory) && packet.TryGetValue("folders", out value) && value is System.Collections.IEnumerable)
                    callback(directory, ((System.Collections.IEnumerable)value).OfType<string>().ToArray(), null);
                else callback(null, null, Read(packet, "text") ?? "无法读取远端目录。");
            }, directoryOnly);
        }

        private void CancelSshRequests(HashSet<string> dialogRequests)
        {
            foreach (string runId in dialogRequests)
            {
                CancelRequestTimeout("ssh:" + runId);
                sshCallbacks.Remove(runId);
            }
            dialogRequests.Clear();
        }

        private void RequestSsh(string type, SshConfig draft, HashSet<string> dialogRequests, Action<IDictionary<string, object>> callback,
            bool directoryOnly = false)
        {
            string runId = Guid.NewGuid().ToString("N");
            string timerKey = "ssh:" + runId;
            dialogRequests.Add(runId);
            sshCallbacks[runId] = packet =>
            {
                CancelRequestTimeout(timerKey);
                dialogRequests.Remove(runId);
                callback(packet);
            };
            StartRequestTimeout(timerKey, 20000, () => CompleteSshRequest(runId,
                new Dictionary<string, object> { { "text", "SSH 请求超时（20s）。" } }));
            try
            {
                bridge.Send(new { type, id = runId, ssh = new { host = draft.Host, port = draft.Port, directory = draft.Directory }, directoryOnly });
            }
            catch (Exception error)
            {
                if (!IsBridgeError(error)) throw;
                CompleteSshRequest(runId, new Dictionary<string, object> { { "text", error.Message } });
            }
        }

        private void CompleteSshRequest(string runId, IDictionary<string, object> packet)
        {
            Action<IDictionary<string, object>> callback;
            if (runId != null && sshCallbacks.TryGetValue(runId, out callback))
            {
                sshCallbacks.Remove(runId);
                callback(packet);
            }
        }

        private string EffectiveDirectoryForPane(ChatPane pane)
        {
            if (pane == null) return null;
            if (pane.HasWorktree) return pane.WorktreePath;
            if (!string.IsNullOrWhiteSpace(pane.WorkingDirectory)) return pane.WorkingDirectory;
            SshConfig ssh = EffectiveSsh();
            if (pane.UseSsh)
            {
                if (!pane.IsMain && MainPane.UseSsh && !string.IsNullOrWhiteSpace(MainPane.WorkingDirectory))
                    return MainPane.WorkingDirectory;
                return ssh == null ? null : ssh.Directory;
            }
            if (!pane.IsMain && !MainPane.UseSsh && !string.IsNullOrWhiteSpace(MainPane.WorkingDirectory))
                return MainPane.WorkingDirectory;
            return workspace.ProjectDirectory;
        }

        private void RefreshAllRuntimeCaptions()
        {
            SshConfig ssh = EffectiveSsh();
            string sshHost = ssh == null ? null : ssh.Host;
            foreach (ChatPane pane in visiblePanes)
            {
                if (pane.Agent == AgentKind.None) continue;
                PaneView view = FindPaneById(pane.Id);
                if (view != null)
                {
                    view.RefreshRuntimeCaption(sshHost, EffectiveDirectoryForPane(pane), !string.IsNullOrWhiteSpace(pane.WorkingDirectory));
                    view.RefreshWorktreeCaption();
                }
            }
        }

        private static string SaveFullHistoryForHandoff(ChatPane pane)
        {
            if (pane == null || pane.Messages == null || pane.Messages.Count == 0) return null;
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baton", "handoffs");
                Directory.CreateDirectory(dir);
                string safeId = string.IsNullOrWhiteSpace(pane.Id) ? "pane" : System.Text.RegularExpressions.Regex.Replace(pane.Id, @"[^a-zA-Z0-9_-]", "_");
                string fileName = string.Format("handoff-{0}-{1}.md", safeId, DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff"));
                string fullPath = Path.Combine(dir, fileName);
                string tempPath = fullPath + ".tmp";

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("# Baton 完整对话历史交接归档");
                sb.AppendLine();
                sb.AppendLine("- 窗格：" + PaneView.PaneTitle(pane));
                sb.AppendLine("- 归档时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine();
                foreach (ChatMessage msg in pane.Messages)
                {
                    if (msg == null || string.IsNullOrWhiteSpace(msg.Text)) continue;
                    if (msg.Speaker == "连接状态" || msg.Speaker == "安全规则" || msg.Speaker == "审批记录") continue;
                    string role = msg.FromUser ? "用户" : (string.IsNullOrWhiteSpace(msg.Speaker) ? PaneView.PaneTitle(pane) : msg.Speaker);
                    sb.AppendLine("## " + role + " (" + msg.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") + ")");
                    sb.AppendLine();
                    sb.AppendLine(msg.Text.Trim());
                    sb.AppendLine();
                }
                File.WriteAllText(tempPath, sb.ToString(), new System.Text.UTF8Encoding(false));
                if (File.Exists(fullPath)) File.Delete(fullPath);
                File.Move(tempPath, fullPath);
                try
                {
                    var oldFiles = Directory.GetFiles(dir, "handoff-*.md")
                        .Select(p => new FileInfo(p))
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .Skip(50)
                        .ToList();
                    foreach (FileInfo old in oldFiles) old.Delete();
                }
                catch { }
                return fullPath;
            }
            catch { return null; }
        }

        private static string BuildWorktreeContextHandoff(ChatPane pane, string headline, string targetDir, string branch, string agentSummary = null)
        {
            string historyFile = SaveFullHistoryForHandoff(pane);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("[系统上下文交接 · Git Worktree 目录切换]");
            sb.AppendLine(headline);
            if (!string.IsNullOrWhiteSpace(targetDir)) sb.AppendLine("当前最新工作目录：" + targetDir);
            if (!string.IsNullOrWhiteSpace(branch)) sb.AppendLine("当前隔离分支：" + branch);
            if (!string.IsNullOrWhiteSpace(historyFile))
            {
                sb.AppendLine(pane != null && pane.UseSsh
                    ? "宿主机完整历史备份路径（仅 Windows 宿主可读）：" + historyFile
                    : "完整历史对话归档文件（如需查阅任意早期细节请直接读取）：" + historyFile);
            }

            if (!string.IsNullOrWhiteSpace(agentSummary))
            {
                sb.AppendLine();
                sb.AppendLine("以下是由原会话 Agent 基于完整记忆亲自生成的结构化《上下文交接单》，请无缝承接（不要重复已完成工作）：");
                sb.AppendLine();
                sb.AppendLine(agentSummary.Trim());
                return sb.ToString().Trim();
            }

            sb.AppendLine("说明：由于原会话已不可复用，本窗格已在新目录下建立新会话。下方为初始目标与近期核心结论，完整无截断历史已归档至上方文件（按需查阅）：");

            var relevant = (pane == null || pane.Messages == null ? new List<ChatMessage>() : pane.Messages)
                .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Text)
                    && m.Speaker != "协作工具" && m.Speaker != "协作工具 · 自动唤醒"
                    && m.Speaker != "连接状态" && m.Speaker != "审批记录" && m.Speaker != "主 Agent 审批" && m.Speaker != "安全规则")
                .ToList();
            if (relevant.Count > 0)
            {
                ChatMessage firstUser = relevant.FirstOrDefault(m => m.FromUser);
                if (firstUser != null)
                {
                    string goal = firstUser.Text.Trim();
                    if (goal.Length > 800) goal = LiveBridge.SafeSubstring(goal, 800) + "…（完整内容见归档文件）";
                    sb.AppendLine("- 初始任务目标：" + goal);
                }
                int tailStart = Math.Max(0, relevant.Count - 4);
                int budget = 2400;
                for (int i = tailStart; i < relevant.Count && budget > 120; i++)
                {
                    ChatMessage msg = relevant[i];
                    if (msg == firstUser) continue;
                    string role = msg.FromUser ? "用户" : (string.IsNullOrWhiteSpace(msg.Speaker) ? PaneView.PaneTitle(pane) : msg.Speaker);
                    string body = msg.Text.Trim();
                    int maxEach = msg.FromUser ? 500 : 800;
                    if (body.Length > maxEach) body = LiveBridge.SafeSubstring(body, maxEach) + "…（完整内容见归档文件）";
                    if (body.Length > budget) body = LiveBridge.SafeSubstring(body, budget) + "…";
                    sb.AppendLine("- 近期对话（" + role + "）：" + body);
                    budget -= body.Length;
                }
            }
            return sb.ToString().Trim();
        }

        private void RequestAgentHandoff(PaneView pane, string reason, string targetDir, string branch, Action<string> onReady)
        {
            if (pane == null || string.IsNullOrEmpty(pane.Data.SessionId) || pane.Data.WorktreeParked)
            {
                onReady(null);
                return;
            }
            string runId = Guid.NewGuid().ToString("N");
            long expectedEpoch = workspaceEpoch;
            string expectedWorkspaceId = workspace == null ? null : workspace.Id;
            handoffPendingPanes.Add(pane.PaneId);
            handoffCallbacks[runId] = (ok, summary, aborted) =>
            {
                CancelRequestTimeout("handoff:" + runId);
                handoffPendingPanes.Remove(pane.PaneId);
                if (aborted || workspaceEpoch != expectedEpoch || workspace == null || workspace.Id != expectedWorkspaceId || pane.Data.IsClosed)
                {
                    if (aborted) SetStatus("桥接连接已中断，已取消 Worktree 创建。");
                    return;
                }
                onReady(ok && !string.IsNullOrWhiteSpace(summary) ? summary : null);
            };
            StartRequestTimeout("handoff:" + runId, 60000, () =>
            {
                Action<bool, string, bool> pending;
                if (handoffCallbacks.TryGetValue(runId, out pending))
                {
                    handoffCallbacks.Remove(runId);
                    pending(false, null, false);
                }
            });
            SetStatus("正在请原会话 " + pane.Name + " 生成结构化上下文交接单（复用热缓存）…");
            try
            {
                bridge.Send(new
                {
                    type = "generateHandoff",
                    id = runId,
                    workspace = BridgeSettings(),
                    pane = pane.PaneId,
                    agent = pane.PaneId,
                    reason,
                    targetDir = targetDir ?? "",
                    branch = branch ?? ""
                });
            }
            catch (Exception error)
            {
                CancelRequestTimeout("handoff:" + runId);
                handoffCallbacks.Remove(runId);
                handoffPendingPanes.Remove(pane.PaneId);
                if (!IsBridgeError(error)) throw;
                if (error is BridgeFrameTooLargeException)
                {
                    SetStatus(error.Message);
                    onReady(null);
                    return;
                }
                bridge.Dispose();
                BridgeOffline(error.Message);
            }
        }

        private void HandleWorktreeButton(PaneView pane)
        {
            if (WorktreeBusy(pane.PaneId))
            {
                SetStatus("请在该窗格空闲时管理 Git Worktree。");
                return;
            }
            if (pane.Data.HasWorktree)
            {
                OpenWorktreeDiff(pane);
                return;
            }
            if (pane.Data.IsMain) return;
            string baseDir = EffectiveDirectoryForPane(pane.Data);
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                SetStatus("请先在顶部「项目 ▾」或窗格目录里选择一个 Git 仓库目录，再启用 Worktree 隔离。");
                return;
            }
            bool hadSession = !string.IsNullOrEmpty(pane.Data.SessionId);
            string body = hadSession
                ? "将在仓库同级的 .baton-worktrees 目录切出独立分支，彻底避免多个并发 Agent 修改同一文件时发生冲突。\n\n"
                    + "检测到此窗格已绑定原生会话：切入隔离目录前会先请原会话利用热缓存亲笔生成结构化《交接单》（失败时自动将完整历史无损落盘兜底），随后在新目录无缝续聊。"
                : "将在仓库同级的 .baton-worktrees 目录切出独立分支，彻底避免多个并发 Agent 修改同一个文件时发生冲突。";
            if (!SurfaceDialog.Confirm(this, "为 " + pane.Name + " 创建独立 Git Worktree？",
                body,
                "基准仓库：" + baseDir + (pane.Data.UseSsh ? " (SSH/WSL)" : " (本机 Windows)"),
                hadSession ? "生成交接单并创建" : "创建隔离分支", "取消")) return;

            Action<string> proceedCreate = agentSummary =>
            {
                SetStatus("正在为 " + pane.Name + " 创建 Git Worktree…");
                SendWorktreeRequest(pane, "create", baseDir, null, null, (ok, payload) =>
                {
                    if (!ok)
                    {
                        string err = "创建 Worktree 失败 · " + (Read(payload, "text") ?? "未知错误");
                        SetStatus(err);
                        ShowToast(err, "error");
                        return;
                    }
                    pane.Data.WorktreeBaseDir = Read(payload, "baseDir") ?? baseDir;
                    pane.Data.WorktreePath = Read(payload, "worktreePath");
                    pane.Data.WorktreeBranch = Read(payload, "branch");
                    if (!string.IsNullOrEmpty(pane.Data.SessionId))
                    {
                        pane.Data.PendingContextHandoff = BuildWorktreeContextHandoff(
                            pane.Data,
                            "已从原仓库切入独立 Git Worktree 隔离目录。",
                            pane.Data.WorktreePath,
                            pane.Data.WorktreeBranch,
                            agentSummary);
                        pane.Data.SessionId = null;
                        pane.Data.SessionBinding = null;
                        string modeDesc = string.IsNullOrWhiteSpace(agentSummary)
                            ? "已将完整对话归档并切入隔离分支 " + pane.Data.WorktreeBranch + "，下一次发送消息将自动承接上下文。"
                            : "原会话已生成结构化《交接单》并切入隔离分支 " + pane.Data.WorktreeBranch + "，下一次发送消息将无缝续聊。";
                        Append(pane, modeDesc, "协作工具", false);
                    }
                    connectionResults.Remove(pane.PaneId);
                    RefreshAllRuntimeCaptions();
                    UpdateActivity(pane.PaneId);
                    RememberWorkspace();
                    SyncVisibleAgents();
                    SetStatus("已为 " + pane.Name + " 创建隔离 Worktree 分支：" + pane.Data.WorktreeBranch);
                    ScheduleAutoConnect(new[] { pane.PaneId });
                });
            };

            if (hadSession)
                RequestAgentHandoff(pane, "即将从主仓库切入独立 Git Worktree 隔离分支", baseDir, null, proceedCreate);
            else
                proceedCreate(null);
        }

        private void OpenWorktreeDiff(PaneView pane)
        {
            if (WorktreeBusy(pane.PaneId))
            {
                SetStatus("请在该窗格空闲时管理 Git Worktree。");
                return;
            }
            var dialog = new WorktreeDiffDialog(
                this,
                pane.Name,
                pane.Data.WorktreeBranch,
                pane.Data.WorktreePath,
                pane.Data.WorktreeBaseDir,
                (action, filePath, callback) => SendWorktreeRequest(pane, action, pane.Data.WorktreeBaseDir, pane.Data.WorktreePath, pane.Data.WorktreeBranch, callback, null, filePath),
                () =>
                {
                    string removedBranch = pane.Data.WorktreeBranch;
                    string restoredDir = pane.Data.WorktreeBaseDir ?? EffectiveDirectoryForPane(pane.Data);
                    pane.Data.WorktreePath = null;
                    pane.Data.WorktreeBranch = null;
                    pane.Data.WorktreeBaseDir = null;
                    pane.Data.WorktreeParked = false;
                    if (!string.IsNullOrEmpty(pane.Data.SessionId))
                    {
                        pane.Data.PendingContextHandoff = BuildWorktreeContextHandoff(
                            pane.Data,
                            "独立 Git Worktree（" + (removedBranch ?? "") + "）已清理，已切回主工作区。",
                            restoredDir,
                            null,
                            null);
                        pane.Data.SessionId = null;
                        pane.Data.SessionBinding = null;
                        Append(pane, "已清理 Worktree 分支 " + (removedBranch ?? "") + " 并切回主工作区（完整历史已无损归档），下一次对话将自动承接上下文。", "协作工具", false);
                    }
                    connectionResults.Remove(pane.PaneId);
                    RefreshAllRuntimeCaptions();
                    UpdateActivity(pane.PaneId);
                    RememberWorkspace();
                    SyncVisibleAgents();
                    SetStatus("已清理 " + pane.Name + " 的 Worktree 分支。");
                    ScheduleAutoConnect(new[] { pane.PaneId });
                });
            dialog.Show();
        }

        private bool WorktreeBusy(string paneId)
        {
            return liveTurns.ContainsKey(paneId) || pendingFollowups.Contains(paneId) || pendingConnections.Contains(paneId)
                || pendingAgentSettings.ContainsKey(paneId) || worktreeMutations.Contains(paneId) || handoffPendingPanes.Contains(paneId);
        }

        private void SendWorktreeRequest(PaneView pane, string action, string baseDir, string wtPath, string branch,
            Action<bool, IDictionary<string, object>> callback, string spawnRequestId = null, string filePath = null)
        {
            bool mutating = action != "status" && action != "fileDiff";
            if (mutating && WorktreeBusy(pane.PaneId))
            {
                callback(false, new Dictionary<string, object> { { "text", "请在该窗格空闲时变更 Git Worktree。" } });
                return;
            }
            long expectedEpoch = workspaceEpoch;
            string expectedWorkspaceId = workspace == null ? null : workspace.Id;
            if (mutating) worktreeMutations.Add(pane.PaneId);
            string runId = Guid.NewGuid().ToString("N");
            Action<bool, IDictionary<string, object>> complete = (ok, payload) =>
            {
                CancelRequestTimeout("wt:" + runId);
                if (mutating) worktreeMutations.Remove(pane.PaneId);
                if (workspaceEpoch != expectedEpoch || workspace == null || workspace.Id != expectedWorkspaceId) return;
                callback(ok, payload);
            };
            worktreeCallbacks[runId] = complete;
            StartRequestTimeout("wt:" + runId, mutating ? 120000 : 45000, () =>
            {
                Action<bool, IDictionary<string, object>> pending;
                if (worktreeCallbacks.TryGetValue(runId, out pending))
                {
                    worktreeCallbacks.Remove(runId);
                    pending(false, new Dictionary<string, object> { { "text", "Git Worktree 请求超时。" } });
                }
            });
            try
            {
                bridge.Send(new
                {
                    type = "worktree",
                    id = runId,
                    action,
                    workspace = workspace.Id,
                    settings = BridgeSettings(),
                    spawnRequestId,
                    pane = pane.PaneId,
                    baseDir,
                    worktreePath = wtPath,
                    branch,
                    filePath
                });
            }
            catch (Exception error)
            {
                CancelRequestTimeout("wt:" + runId);
                worktreeCallbacks.Remove(runId);
                if (!IsBridgeError(error)) throw;
                complete(false, new Dictionary<string, object> { { "text", error.Message } });
            }
        }

        private static string ProjectFolderName(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) return "";
            string trimmed = directory.TrimEnd('\\', '/');
            int slash = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
            return slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
        }

        private static long UnixNowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private List<KnownProject> AllKnownProjects()
        {
            var merged = new Dictionary<string, KnownProject>(StringComparer.Ordinal);
            Action<string, bool, string, string, long> add = (dir, useSsh, sshHost, source, ts) =>
            {
                if (string.IsNullOrWhiteSpace(dir)) return;
                string cleaned = dir.Trim();
                if (cleaned.IndexOf("Baton\\workspaces\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleaned.IndexOf("RelayPaneCustom\\workspaces\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleaned.IndexOf("CollaborationChatPreview\\workspaces\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleaned.IndexOf(".baton-worktrees", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cleaned.IndexOf(".relaypane-worktrees", StringComparison.OrdinalIgnoreCase) >= 0) return;
                string host = useSsh ? (sshHost ?? "") : "";
                string key = useSsh ? "ssh:" + host + ":" + cleaned : "local:" + cleaned.ToLowerInvariant();
                KnownProject existing;
                if (!merged.TryGetValue(key, out existing) || ts > existing.UpdatedAt)
                {
                    merged[key] = new KnownProject
                    {
                        Name = ProjectFolderName(cleaned),
                        Path = cleaned,
                        UseSsh = useSsh,
                        SshHost = host,
                        Source = source,
                        UpdatedAt = ts
                    };
                }
            };

            if (state.DiscoveredProjects != null)
                foreach (KnownProject item in state.DiscoveredProjects)
                    add(item.Path, item.UseSsh, item.SshHost, item.Source ?? "codex", item.UpdatedAt);

            foreach (Conversation conv in state.Conversations)
            {
                long ts = (long)(conv.UpdatedAt.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                if (!string.IsNullOrWhiteSpace(conv.ProjectDirectory))
                    add(conv.ProjectDirectory, false, null, "history", ts);
                if (conv.Ssh != null && conv.Ssh.IsConfigured)
                    add(conv.Ssh.Directory, true, conv.Ssh.Host, "history", ts);
                if (conv.Panes != null)
                    foreach (ChatPane p in conv.Panes)
                        if (!string.IsNullOrWhiteSpace(p.WorkingDirectory))
                            add(p.WorkingDirectory, p.UseSsh, conv.Ssh == null ? null : conv.Ssh.Host, "history", ts);
            }
            return merged.Values.OrderByDescending(item => item.UpdatedAt).Take(20).ToList();
        }

        private void MergeDiscoveredProjects(IEnumerable<IDictionary<string, object>> incoming)
        {
            if (state.DiscoveredProjects == null) state.DiscoveredProjects = new List<KnownProject>();
            bool changed = false;
            foreach (var raw in incoming)
            {
                string dir = Read(raw, "path");
                if (string.IsNullOrWhiteSpace(dir)) continue;
                bool remote = ReadFlag(raw, "remote");
                string host = Read(raw, "sshHost") ?? "";
                string name = Read(raw, "name") ?? ProjectFolderName(dir);
                long ts = ReadLong(raw, "updatedAt");
                if (ts <= 0) ts = UnixNowMs();
                KnownProject existing = state.DiscoveredProjects.FirstOrDefault(p =>
                    p.UseSsh == remote && string.Equals(p.SshHost ?? "", host, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(p.Path, dir, remote ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    state.DiscoveredProjects.Add(new KnownProject
                    {
                        Name = name, Path = dir, UseSsh = remote, SshHost = host, Source = Read(raw, "source") ?? "codex", UpdatedAt = ts
                    });
                    changed = true;
                }
                else if (ts > existing.UpdatedAt)
                {
                    existing.UpdatedAt = ts;
                    existing.Name = name;
                    changed = true;
                }
            }
            if (changed)
            {
                state.DiscoveredProjects = state.DiscoveredProjects.OrderByDescending(p => p.UpdatedAt).Take(30).ToList();
                Persist();
                RefreshCanvasEdges();
            }
        }

        private static long ReadLong(IDictionary<string, object> packet, string field)
        {
            object value;
            if (!packet.TryGetValue(field, out value) || value == null) return 0;
            long parsed;
            return long.TryParse(value.ToString(), out parsed) ? parsed : 0;
        }

        private void ShowRuntimeMenu(PaneView pane)
        {
            if (liveTurns.ContainsKey(pane.PaneId) || pendingAgentSettings.ContainsKey(pane.PaneId) || connectionRun != null)
            {
                SetStatus("请在该窗格空闲时切换运行环境或工作区。");
                return;
            }
            bool bound = !string.IsNullOrEmpty(pane.Data.SessionId);
            SshConfig ssh = EffectiveSsh();
            string effectiveDir = EffectiveDirectoryForPane(pane.Data);
            var menu = CreateMenu(pane.RuntimeButton);
            menu.Width = 320;
            menu.Tag = SurfaceMenus.Heading(pane.Name + " 运行环境与工作区",
                bound ? "会话已绑定（" + (effectiveDir ?? "默认") + "）" : (effectiveDir ?? "默认跟随主 Agent / 无指定目录"));
            if (!bound && !pane.Data.HasWorktree)
            {
                AddMenuItem(menu, "本机 (Windows)", () => SetPaneRuntime(pane, false), !pane.Data.UseSsh);
                string sshLabel = ssh != null && ssh.IsConfigured ? "SSH / WSL (" + ssh.Host + ")" : "SSH / WSL（先配置…）";
                AddMenuItem(menu, sshLabel, () =>
                {
                    SshConfig latest = EffectiveSsh();
                    if (latest == null || !latest.IsConfigured)
                    {
                        OpenSshConfigDialog();
                        latest = EffectiveSsh();
                        if (latest == null || !latest.IsConfigured) return;
                    }
                    SetPaneRuntime(pane, true);
                }, pane.Data.UseSsh);
                menu.Items.Add(new Separator());
                AddMenuItem(menu, pane.Data.UseSsh ? "浏览远端工作区…" : "浏览本机工作区…",
                    () => ChoosePaneDirectory(pane));
                if (pane.Data.UseSsh)
                    AddMenuItem(menu, "输入远端路径…", () => EnterPaneSshDirectory(pane));
                if (!string.IsNullOrWhiteSpace(pane.Data.WorkingDirectory))
                    AddMenuItem(menu, pane.Data.IsMain ? "恢复使用对话默认目录" : "恢复跟随主 Agent 工作区",
                        () => SetPaneDirectory(pane, null));

                var candidates = AllKnownProjects().Where(p => p.UseSsh == pane.Data.UseSsh &&
                    (!p.UseSsh || (ssh != null && (string.IsNullOrEmpty(p.SshHost) ||
                        string.Equals(p.SshHost, ssh.Host, StringComparison.OrdinalIgnoreCase))))).Take(10).ToList();
                AddKnownProjectItems(menu, candidates, project => SetPaneDirectory(pane, project.Path), true,
                    project => string.Equals(effectiveDir, project.Path, project.UseSsh ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
                List<DiscoveredSshHost> discoveredHosts = SshConfigDiscovery.DiscoverFromEnvironment();
                if (discoveredHosts.Count > 0)
                {
                    menu.Items.Add(new Separator());
                    menu.Items.Add(SurfaceMenus.SectionMenuItem("自动识别的 ~/.ssh/config 主机"));
                    foreach (DiscoveredSshHost host in discoveredHosts.Take(6))
                    {
                        DiscoveredSshHost targetHost = host;
                        bool selectedHost = pane.Data.UseSsh && ssh != null && string.Equals(ssh.Host, targetHost.Alias, StringComparison.OrdinalIgnoreCase);
                        AddMenuItem(menu, targetHost.DisplayLabel(), () =>
                        {
                            SshConfig latest = EffectiveSsh();
                            if (latest != null && latest.IsConfigured && string.Equals(latest.Host, targetHost.Alias, StringComparison.OrdinalIgnoreCase))
                            {
                                SetPaneRuntime(pane, true);
                                return;
                            }
                            OpenSshConfigDialog(targetHost.Alias);
                            latest = EffectiveSsh();
                            if (latest != null && latest.IsConfigured) SetPaneRuntime(pane, true);
                        }, selectedHost);
                    }
                }
                menu.Items.Add(new Separator());
            }
            if (pane.Data.HasWorktree || !pane.Data.IsMain)
                AddMenuItem(menu, pane.Data.HasWorktree ? "打开 Worktree Diff 审阅面板…" : "创建独立 Git Worktree 隔离…", () => HandleWorktreeButton(pane));
            AddMenuItem(menu, "配置 / 测试 SSH & WSL…", OpenSshConfigDialog);
            menu.IsOpen = true;
        }

        private void ChoosePaneDirectory(PaneView pane)
        {
            string current = EffectiveDirectoryForPane(pane.Data);
            if (!pane.Data.UseSsh)
            {
                string local = NativeFolderPicker.PickFolder(this, "选择 " + pane.Name + " 使用的本机工作区目录", current);
                if (local != null) SetPaneDirectory(pane, local);
                return;
            }

            SshConfig ssh = EffectiveSsh();
            if (ssh == null || string.IsNullOrWhiteSpace(ssh.Host))
            {
                SetStatus("请先配置此对话的 SSH / WSL 主机。");
                return;
            }
            SshConfig draft = ssh.Clone();
            draft.Directory = current ?? "";
            var dialogRequests = new HashSet<string>(StringComparer.Ordinal);
            string selected;
            try
            {
                selected = SshConfigDialog.PickFolder(this, draft,
                    (target, callback) => ListSshDirectories(target, dialogRequests, callback));
            }
            finally { CancelSshRequests(dialogRequests); }
            if (selected != null) SetPaneDirectory(pane, selected);
        }

        private void EnterPaneSshDirectory(PaneView pane)
        {
            string entered = SurfaceDialog.PromptText(this, "指定 " + pane.Name + " 的 SSH / WSL 目录",
                "填写该窗格使用的 Linux 绝对路径。", EffectiveDirectoryForPane(pane.Data), "保存", "取消");
            if (entered == null) return;
            if (!entered.StartsWith("/", StringComparison.Ordinal) || entered.Any(char.IsControl))
            {
                SetStatus("远端路径必须是以 / 开头的 Linux 绝对路径。");
                ShowToast("远端路径必须是以 / 开头的 Linux 绝对路径。", "warn");
                return;
            }
            SetPaneDirectory(pane, entered);
        }

        private void SetPaneDirectory(PaneView pane, string directory)
        {
            if (FindPaneById(pane.PaneId) != pane || pane.Data.HasWorktree || !string.IsNullOrEmpty(pane.Data.SessionId) ||
                connectionRun != null || WorktreeBusy(pane.PaneId))
            {
                SetStatus("当前窗格正在运行或已绑定会话，无法更改工作区。");
                return;
            }
            if (!pane.Data.UseSsh && !string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            {
                SetStatus("目录不存在：" + directory);
                ShowToast("目录不存在：" + directory, "warn");
                return;
            }
            pane.Data.WorkingDirectory = string.IsNullOrWhiteSpace(directory) ? null : directory.Trim();
            connectionResults.Remove(pane.PaneId);
            RefreshAllRuntimeCaptions();
            UpdateActivity(pane.PaneId);
            UpdateConnectButton();
            RememberWorkspace();
            SyncVisibleAgents();
            SetStatus(string.IsNullOrWhiteSpace(pane.Data.WorkingDirectory)
                ? pane.Name + " 已恢复跟随主工作区"
                : pane.Name + " 工作区已设为 · " + pane.Data.WorkingDirectory);
            ScheduleAutoConnect(new[] { pane.PaneId });
        }

        private void SetPaneRuntime(PaneView pane, bool useSsh)
        {
            if (pane.Data.UseSsh == useSsh) return;
            pane.Data.UseSsh = useSsh;
            if (!string.IsNullOrWhiteSpace(pane.Data.WorkingDirectory))
            {
                bool looksLinux = pane.Data.WorkingDirectory.StartsWith("/", StringComparison.Ordinal);
                if (useSsh != looksLinux) pane.Data.WorkingDirectory = null;
            }
            connectionResults.Remove(pane.PaneId);
            SshConfig ssh = EffectiveSsh();
            RefreshAllRuntimeCaptions();
            UpdateActivity(pane.PaneId);
            UpdateConnectButton();
            RememberWorkspace();
            SyncVisibleAgents();
            SetStatus(pane.Name + " 已切换为 " + (useSsh ? "SSH / WSL (" + (ssh == null ? "" : ssh.Host) + ")" : "本机 Windows"));
            ScheduleAutoConnect(new[] { pane.PaneId });
        }

        private void ShowApprovalMenu(PaneView pane)
        {
            if (liveTurns.ContainsKey(pane.PaneId) || pendingFollowups.Contains(pane.PaneId))
            {
                SetStatus("请在该窗格空闲时切换审批模式。");
                return;
            }
            string current = pane.CurrentApprovalMode();
            bool supportsNativeAuto = pane.Data.Agent == AgentKind.Codex || pane.Data.Agent == AgentKind.Antigravity || pane.Data.Agent == AgentKind.WorkBuddy;
            var menu = CreateMenu(pane.ApprovalButton);
            menu.Width = 316;
            menu.Tag = SurfaceMenus.Heading(pane.Name + " 审批权限");
            AddMenuItem(menu, "由我审批", () => SetPaneApproval(pane, "manual"), current == "manual");
            var autoApproval = AddMenuItem(menu, "自动审批", () => SetPaneApproval(pane, "auto"), current == "auto");
            if (!supportsNativeAuto) autoApproval.ToolTip = "此工具使用默认审批规则。";
            AddMenuItem(menu, "无需审批", () => SetPaneApproval(pane, "bypass"), current == "bypass");
            menu.IsOpen = true;
        }

        private void SetPaneApproval(PaneView pane, string mode)
        {
            if (pane.Data.Preferences == null) pane.Data.Preferences = new Dictionary<string, string>();
            pane.Data.Preferences["approval"] = mode;
            pane.RefreshApprovalCaption();
            RememberWorkspace();
            SyncVisibleAgents();
            string label = mode == "bypass" ? "无需审批" : mode == "auto" ? "自动审批" : "由我审批";
            SetStatus(pane.Name + " 审批模式已设为：" + label);
        }

        private void ConfirmClose(object sender, CancelEventArgs args)
        {
            if ((liveTurns.Count != 0 || pendingFollowups.Count != 0) && !SurfaceDialog.Confirm(this, "退出协作聊天？", "退出会停止正在运行的请求。", null,
                "停止并退出", "继续使用", true)) args.Cancel = true;
        }

        private void SetStatus(string text)
        {
            status.Text = text;
            status.ToolTip = text;
            UpdateGlobalStatusIndicator();
        }

        private void RestoreConnections()
        {
            restoredPeerDialogs.Clear();
            CancelAllRequestTimeouts();
            connectionResults.Clear();
            pendingConnections.Clear();
            paneConnectionRuns.Clear();
            connectionRun = null;
            activeAsyncJobsCount = 0;
            mainManualWaiting = false;
            waitingPeerCount = 0;
            asyncJobByPane.Clear();
            paneLivePhases.Clear();
            handoffPendingPanes.Clear();
            handoffCallbacks.Clear();
            worktreeCallbacks.Clear();
            pendingAgentSettings.Clear();
            sshCallbacks.Clear();
            approvalRequests.Clear();
            spawnRequests.Clear();
            if (workspace.Exchanges == null) workspace.Exchanges = new List<CollaborationExchange>();
            foreach (CollaborationExchange item in workspace.Exchanges)
            {
                if (item.Status == "returning") item.Status = "completed";
                if (item.Status == "sending" || item.Status == "running") item.Status = "cancelled";
            }
            UpdateSshButton();
            SetStatus(workspace.ProjectDirectory == null ? "就绪" : "项目 · " + workspace.ProjectDirectory);
        }

        private CollaborationExchange LastExchange(string paneId)
        {
            return workspace.Exchanges.LastOrDefault(item => string.Equals(item.TargetPaneId, paneId, StringComparison.Ordinal));
        }

        private void UpdateActivity(string paneId)
        {
            PaneView pane = FindPaneById(paneId);
            if (pane == null) return;
            CollaborationExchange recent = LastExchange(paneId);
            string state = recent == null ? null : recent.Status;
            if (liveTurns.ContainsKey(paneId) || state == "sending" || state == "running") pane.SetActivity("运行中", "AttentionBrush");
            else if (pane.Data.IsMain && MainIsWaiting) SetMainWaitingActivity(pane);
            else if (pendingConnections.Contains(paneId)) pane.SetActivity("检测中", "AttentionBrush");
            else if (pane.Data.WorktreeParked && pane.Data.HasWorktree)
                pane.SetActivity("待合并", "AttentionBrush",
                    "此窗格已转入待合并保留状态并释放后台进程，不占用活跃副窗格槽位。点击顶部 Worktree 按钮可审阅 Diff / 合并，发送消息将自动恢复会话。");
            else if (connectionResults.ContainsKey(paneId))
            {
                ConnectionResult result = connectionResults[paneId];
                pane.SetActivity(result.Success ? "已连接" : result.Missing ? "未安装" : "连接失败",
                    result.Success ? "CompleteBrush" : result.Missing ? "AttentionBrush" : "ErrorBrush", result.Details);
            }
            else if (state == "completed") pane.SetActivity("已完成", "CompleteBrush");
            else if (state == "failed" || state == "cancelled") pane.SetActivity(state == "failed" ? "失败" : "已停止", state == "failed" ? "ErrorBrush" : "AttentionBrush");
            else if (state == "returning") pane.SetActivity("回信中", "TransferBrush");
            else pane.SetActivity(null, "MutedBrush");
            RefreshCanvasEdges();
        }

        private IDictionary<string, EdgeTelemetryState> BuildCanvasEdgeStates()
        {
            var result = new Dictionary<string, EdgeTelemetryState>(StringComparer.Ordinal);
            if (workspace == null || visiblePanes == null) return result;
            foreach (ChatPane data in visiblePanes)
            {
                if (data.IsMain || data.Agent == AgentKind.None) continue;
                PaneView paneView = FindPaneById(data.Id);
                CollaborationExchange recent = LastExchange(data.Id);
                string exStatus = recent == null ? null : recent.Status;
                string phase;
                paneLivePhases.TryGetValue(data.Id, out phase);
                IDictionary<string, object> asyncJob;
                asyncJobByPane.TryGetValue(data.Id, out asyncJob);
                bool asyncRunning = asyncJob != null && Read(asyncJob, "status") == "running";
                bool isRunning = liveTurns.ContainsKey(data.Id) || asyncRunning;

                string status = "idle";
                string label = null;
                string detail = null;

                if (phase == "approval")
                {
                    status = "approval";
                    label = "等待审批";
                    detail = paneView != null ? paneView.CurrentRunStatus : "等待主控或用户审批";
                }
                else if (isRunning)
                {
                    status = exStatus == "sending" ? "sending" : "running";
                    string elapsed = paneView != null && paneView.RunElapsed.TotalSeconds >= 1
                        ? FormatShortDuration((int)paneView.RunElapsed.TotalSeconds)
                        : (asyncJob != null ? FormatShortDuration(ReadInt(asyncJob, "elapsedSeconds")) : "");
                    string prefix = asyncRunning ? "异步" : (exStatus == "sending" ? "派发" : "运行中");
                    label = string.IsNullOrEmpty(elapsed) ? prefix : prefix + " · " + elapsed;
                    detail = paneView != null ? paneView.CurrentRunStatus : "任务运行中";
                }
                else if (data.WorktreeParked && data.HasWorktree)
                {
                    status = "completed";
                    label = "待合并";
                    detail = "已释放活跃槽位，保留窗格供用户审阅并合并 Git Worktree (" + data.WorktreeBranch + ")";
                }
                else if (exStatus == "returning")
                {
                    status = "returning";
                    label = "回传结果";
                    detail = "正在将结果回传主控 Agent";
                }
                else if (exStatus == "failed")
                {
                    status = "failed";
                    label = "失败";
                    detail = "最近一次任务执行失败，点击定位查看详情";
                }
                else if (exStatus == "cancelled")
                {
                    status = "cancelled";
                    label = "已停止";
                    detail = "最近一次任务已手动停止";
                }
                else if (exStatus == "completed")
                {
                    status = "completed";
                    label = "已完成";
                    detail = "任务已完成";
                }
                else if (connectionResults.ContainsKey(data.Id))
                {
                    ConnectionResult conn = connectionResults[data.Id];
                    status = conn.Success ? "connected" : "offline";
                    if (!conn.Success) label = conn.Missing ? "未安装" : "未连接";
                    detail = conn.Details;
                }

                if (data.HasWorktree)
                {
                    detail = (string.IsNullOrWhiteSpace(detail) ? "" : detail + "\n")
                        + "Worktree 分支：" + data.WorktreeBranch + "\n点击胶囊直接打开 Diff 审阅 / 合并";
                }

                result[data.Id] = new EdgeTelemetryState
                {
                    Status = status,
                    IsAsync = asyncRunning,
                    Label = label,
                    Detail = detail,
                    WorktreeBranch = data.HasWorktree ? data.WorktreeBranch : null
                };
            }
            return result;
        }

        private static string FormatShortDuration(int seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return seconds + "s";
            return (seconds / 60) + "m" + (seconds % 60).ToString("00") + "s";
        }

        private void RefreshCanvasEdges()
        {
            if (IsCanvasMode() && nodeCanvas != null)
                nodeCanvas.UpdateEdges(BuildCanvasEdgeStates());
        }

        private PaneView FindPaneById(string paneId)
        {
            if (string.IsNullOrEmpty(paneId)) return null;
            ChatPane data = workspace.Panes.FirstOrDefault(pane => string.Equals(pane.Id, paneId, StringComparison.Ordinal));
            PaneView view;
            return data != null && views.TryGetValue(data, out view) ? view : null;
        }

        private void UpdateConnectButton()
        {
            var readyPanes = visiblePanes.Where(p => p.Agent != AgentKind.None).ToList();
            bool anyConnecting = pendingConnections.Count > 0 || connectionRun != null;
            int connectedCount = readyPanes.Count(p => connectionResults.ContainsKey(p.Id) && connectionResults[p.Id].Success);
            bool allConnected = readyPanes.Count > 0 && connectedCount == readyPanes.Count && !anyConnecting;
            connectButton.IsEnabled = MainPane.Agent != AgentKind.None && !anyConnecting && liveTurns.Count == 0
                && pendingFollowups.Count == 0 && pendingAgentSettings.Count == 0;
            connectButton.Content = anyConnecting
                ? UiIcons.Label("zap", "连接中…", 13, "TransferBrush")
                : allConnected
                    ? UiIcons.Label("check", "已连接", 13, "CompleteBrush")
                    : UiIcons.Label("zap", connectionResults.Count == 0 ? "一键连接" : "重新连接", 13);
            connectButton.ToolTip = MainPane.Agent == AgentKind.None ? "先选择主控 Agent" :
                connectionResults.Count == 0 ? "打开对话或新增窗格时会自动后台连接；点击可手动重新检测全部窗格（不发消息）" : ConnectionSummary() + "\n\n点击重新检测连接";
            if (refreshQuotaButton != null)
                refreshQuotaButton.IsEnabled = MainPane.Agent != AgentKind.None && connectionRun == null;
        }

        private string ConnectionSummary()
        {
            return string.Join("\n", connectionResults.Select(item =>
            {
                PaneView p = FindPaneById(item.Key);
                return (p == null ? item.Key : p.Name) + " · " + item.Value.Details;
            }));
        }

        private void ScheduleAutoConnect(IEnumerable<string> specificPaneIds = null)
        {
            string expectedWorkspaceId = workspace == null ? null : workspace.Id;
            string[] requestedIds = specificPaneIds == null ? null : specificPaneIds.Distinct(StringComparer.Ordinal).ToArray();
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)(() =>
            {
                if (workspace == null || workspace.Id != expectedWorkspaceId) return;
                if (MainPane.Agent == AgentKind.None) return;
                ConnectPanes(requestedIds, true);
            }));
        }

        private void ConnectAgents()
        {
            if (!connectButton.IsEnabled) return;
            ConnectPanes(null, false);
        }

        private void ConnectPanes(IEnumerable<string> specificPaneIds, bool silent)
        {
            if (MainPane.Agent == AgentKind.None) return;
            var filter = specificPaneIds == null ? null : new HashSet<string>(specificPaneIds, StringComparer.Ordinal);
            var targets = visiblePanes
                .Where(p => p.Agent != AgentKind.None && !p.WorktreeParked && !worktreeMutations.Contains(p.Id))
                .Where(p => filter == null || filter.Contains(p.Id))
                .Where(p => !liveTurns.ContainsKey(p.Id) && !pendingAgentSettings.ContainsKey(p.Id) && !pendingConnections.Contains(p.Id))
                .ToList();
            if (targets.Count == 0) return;

            string runId = Guid.NewGuid().ToString("N");
            if (!silent)
            {
                connectionRun = runId;
                addButton.IsEnabled = false;
            }
            foreach (ChatPane p in targets)
            {
                connectionResults.Remove(p.Id);
                pendingConnections.Add(p.Id);
                paneConnectionRuns[p.Id] = runId;
                UpdateActivity(p.Id);
                PaneView view = FindPaneById(p.Id);
                if (view != null && string.IsNullOrWhiteSpace(p.LastQuotaSummary))
                    view.SetQuota("连接中…", "正在自动连接并拉取模型与余额信息", "muted", false);
            }
            UpdateConnectButton();
            StartRequestTimeout("connect:" + runId, 45000, () => FailPendingConnectionChecks("连接检测超时（45s），请重试。", runId));
            SetStatus(silent
                ? (targets.Count == 1 ? "正在自动连接 " + PaneView.PaneTitle(targets[0]) + "…" : "正在后台自动连接全部窗格并同步模型/额度…")
                : "正在检测全部窗格并读取模型/额度 · 不发送消息");
            try
            {
                bridge.Send(new
                {
                    type = "connect",
                    id = runId,
                    panes = targets.Select(p => p.Id).ToArray(),
                    workspace = BridgeSettings()
                });
            }
            catch (Exception error)
            {
                CancelRequestTimeout("connect:" + runId);
                if (!IsBridgeError(error)) throw;
                FailPendingConnectionChecks(error.Message, runId);
            }
        }

        private void RefreshTelemetry(string targetPaneId)
        {
            if (MainPane.Agent == AgentKind.None || connectionRun != null) return;
            PaneView targetView = FindPaneById(targetPaneId);
            if (targetView != null && targetView.Data.WorktreeParked)
            {
                SetStatus("发送消息恢复泊车会话后可刷新额度。");
                return;
            }
            foreach (ChatPane data in visiblePanes)
            {
                if (data.Agent == AgentKind.None || data.WorktreeParked || worktreeMutations.Contains(data.Id)) continue;
                if (!string.IsNullOrEmpty(targetPaneId) && !string.Equals(data.Id, targetPaneId, StringComparison.Ordinal)) continue;
                PaneView pane = FindPaneById(data.Id);
                if (pane != null) pane.SetQuota("刷新中…", "正在查询最新模型配置与余额/额度", "muted", false);
            }
            SetStatus(targetView == null ? "正在刷新全部窗格的模型与额度…" : "正在刷新 " + targetView.Name + " 的模型与额度…");
            try
            {
                bridge.Send(new { type = "refreshTelemetry", workspace = BridgeSettings(), pane = targetPaneId, agent = targetPaneId });
            }
            catch (Exception error)
            {
                if (!IsBridgeError(error)) throw;
                SetStatus(error.Message);
            }
        }

        private void SaveConnectionResult(string paneId, bool success, string details, bool missing = false)
        {
            if (!pendingConnections.Remove(paneId)) return;
            paneConnectionRuns.Remove(paneId);
            connectionResults[paneId] = new ConnectionResult { Success = success, Details = details, Missing = missing };
            UpdateActivity(paneId);
            if (!success)
            {
                PaneView pane = FindPaneById(paneId);
                if (pane != null) pane.SetQuota(missing ? "未安装" : "未连接", details, "warn", false);
            }
            if (pendingConnections.Count != 0)
            {
                UpdateConnectButton();
                return;
            }

            CancelRequestTimeout("connect:" + connectionRun);
            connectionRun = null;
            addButton.IsEnabled = MainPane.Agent != AgentKind.None && visiblePanes.Count < PaneLimit;
            UpdateConnectButton();
            int total = visiblePanes.Count(p => p.Agent != AgentKind.None);
            int okCount = visiblePanes.Count(p => p.Agent != AgentKind.None && connectionResults.ContainsKey(p.Id) && connectionResults[p.Id].Success);
            SetStatus(string.Format("已自动连接 · {0}/{1} 就绪", okCount, total));
            status.ToolTip = ConnectionSummary();
        }

        private void FailPendingConnectionChecks(string error, string onlyRunId = null)
        {
            foreach (string paneId in pendingConnections.ToArray())
            {
                string runId;
                if (onlyRunId != null && (!paneConnectionRuns.TryGetValue(paneId, out runId) || runId != onlyRunId)) continue;
                SaveConnectionResult(paneId, false, error);
            }
        }

        private void ShowProjectMenu()
        {
            var anchor = Element<Button>("ProjectButton");
            var menu = CreateMenu(anchor);
            menu.Width = 330;
            menu.Tag = SurfaceMenus.Heading("主工作区与常用项目", workspace.ProjectDirectory ?? "未指定项目目录");
            bool changeable = liveTurns.Count == 0 && pendingAgentSettings.Count == 0 && connectionRun == null && workspace.Panes.All(pane => string.IsNullOrEmpty(pane.SessionId));
            if (changeable)
            {
                AddMenuItem(menu, "选择本机项目目录…", ChooseProjectDirectory);
                if (workspace.ProjectDirectory != null) AddMenuItem(menu, "清除项目目录", () => SetProjectDirectory(null));
            }
            else menu.Items.Add(new MenuItem { Header = "新建对话后可更改主工作区目录", IsEnabled = false });
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "配置 SSH / WSL 远程目录…", OpenSshConfigDialog);

            AddKnownProjectItems(menu, AllKnownProjects().Take(10).ToList(), ApplyKnownProject, changeable);
            menu.IsOpen = true;
        }

        private static void AddKnownProjectItems(ContextMenu menu, List<KnownProject> projects,
            Action<KnownProject> apply, bool enabled, Func<KnownProject, bool> isSelected = null)
        {
            if (projects.Count == 0) return;
            menu.Items.Add(new Separator());
            menu.Items.Add(SurfaceMenus.SectionMenuItem("常用项目"));
            foreach (KnownProject project in projects)
            {
                bool selected = isSelected != null && isSelected(project);
                var item = new MenuItem
                {
                    Header = project.Name,
                    InputGestureText = project.UseSsh ? ("SSH" + (string.IsNullOrEmpty(project.SshHost) ? "" : "·" + project.SshHost)) : "本机",
                    ToolTip = project.Path + (project.Source == "codex" ? "\n(自动发现自 Codex)" : "\n(最近使用)"),
                    IsCheckable = selected,
                    IsChecked = selected,
                    IsEnabled = enabled,
                    Foreground = menu.Foreground
                };
                item.Click += (sender, args) => apply(project);
                menu.Items.Add(item);
            }
        }

        private void ApplyKnownProject(KnownProject project)
        {
            if (project.UseSsh)
            {
                SshConfig baseSsh = EffectiveSsh();
                var next = baseSsh == null ? new SshConfig() : baseSsh.Clone();
                if (!string.IsNullOrWhiteSpace(project.SshHost)) next.Host = project.SshHost;
                next.Directory = project.Path;
                workspace.Ssh = next;
                if (next.IsConfigured) state.DefaultSsh = next.Clone();
                foreach (ChatPane pane in workspace.Panes)
                {
                    if (string.IsNullOrEmpty(pane.SessionId) && !pane.HasWorktree)
                    {
                        pane.UseSsh = true;
                        pane.WorkingDirectory = null;
                    }
                }
                connectionResults.Clear();
                RefreshAllRuntimeCaptions();
                foreach (ChatPane pane in visiblePanes) UpdateActivity(pane.Id);
                UpdateSshButton();
                UpdateConnectButton();
                RememberWorkspace();
                SyncVisibleAgents();
                SetStatus("已切换到 SSH 项目 · " + project.Name + " (" + project.Path + ")");
                ScheduleAutoConnect();
            }
            else
            {
                if (!Directory.Exists(project.Path))
                {
                    SetStatus("目录不存在：" + project.Path);
                    ShowToast("目录不存在：" + project.Path, "warn");
                    return;
                }
                foreach (ChatPane pane in workspace.Panes)
                    if (string.IsNullOrEmpty(pane.SessionId) && !pane.UseSsh && !pane.HasWorktree) pane.WorkingDirectory = null;
                SetProjectDirectory(project.Path);
            }
        }

        private void ChooseProjectDirectory()
        {
            string picked = NativeFolderPicker.PickFolder(this, "选择这次对话使用的本机项目目录", workspace.ProjectDirectory);
            if (!string.IsNullOrWhiteSpace(picked)) SetProjectDirectory(picked);
        }

        private void SetProjectDirectory(string directory)
        {
            workspace.ProjectDirectory = directory;
            connectionResults.Clear();
            RefreshAllRuntimeCaptions();
            foreach (ChatPane pane in visiblePanes) UpdateActivity(pane.Id);
            UpdateProjectButton();
            UpdateConnectButton();
            SetStatus(directory == null ? "本机连接" : "项目 · " + directory);
            RememberWorkspace();
            SyncVisibleAgents();
            ScheduleAutoConnect();
        }

        private string DirectoryForTurn()
        {
            if (workspace.ProjectDirectory != null) return workspace.ProjectDirectory;
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Baton", "workspaces", workspace.Id);
            Directory.CreateDirectory(directory);
            return directory;
        }

        private ChatPane MatchMentionedPane(string text, ChatPane senderPane, out int end)
        {
            ChatPane best = null;
            end = 0;
            var candidates = visiblePanes.Where(p => p != senderPane && p.Agent != AgentKind.None).ToList();
            foreach (ChatPane p in candidates)
            {
                var names = new List<string> { PaneView.PaneTitle(p), PaneView.PaneTitle(p).Replace(" ", ""), p.Id };
                if (candidates.Count(other => other.Agent == p.Agent) == 1)
                {
                    AgentCatalog.Entry entry = AgentCatalog.Get(p.Agent);
                    names.Add(entry.Name);
                    names.AddRange(entry.Aliases);
                }
                foreach (string name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
                {
                    int length = name.Length + 1;
                    if (length <= end || text.Length < length || !text.StartsWith("@" + name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (text.Length > length && !char.IsWhiteSpace(text[length])) continue;
                    end = length;
                    best = p;
                }
            }
            return best;
        }

        private void SendLive(PaneView pane, ChatInput input)
        {
            SendLive(pane, input, false);
        }

        private void RetryLive(PaneView pane, ChatInput input)
        {
            SendLive(pane, input, false, retry: true);
        }

        private void EditLatestMessage(PaneView pane, ChatMessage message)
        {
            if (pane.Data.EditDraft != null || pane.Data.Messages.LastOrDefault(item => item.CanEdit) != message) return;
            if (WorktreeBusy(pane.PaneId) || pane.Data.WorktreeParked || connectionRun != null)
            {
                SetStatus("请在此窗格空闲并恢复连接后编辑消息。");
                return;
            }
            string run = Guid.NewGuid().ToString("N");
            string timer = "edit:" + run;
            handoffPendingPanes.Add(pane.PaneId);
            handoffCallbacks[run] = (ok, detail, aborted) =>
            {
                CancelRequestTimeout(timer);
                handoffPendingPanes.Remove(pane.PaneId);
                if (aborted) return;
                if (!ok)
                {
                    SetStatus(detail);
                    ShowToast(detail, "warn");
                    SyncVisibleAgents();
                    return;
                }

                pane.BeginEdit(message);
                SyncVisibleAgents();
                SetStatus("正在编辑消息，按 Esc 可取消。发送修改后会替换原消息及后文。");
            };
            StartRequestTimeout(timer, 12000, () => CompleteEditRequest(run, false, "编辑请求超时，请重试。"));
            try { bridge.Send(new { type = "prepareMessageEdit", id = run, workspace = BridgeSettings(), pane = pane.PaneId }); }
            catch (Exception error)
            {
                if (!IsBridgeError(error)) throw;
                CompleteEditRequest(run, false, error.Message);
            }
        }

        private void CompleteEditRequest(string run, bool ok, string detail)
        {
            Action<bool, string, bool> callback;
            if (!handoffCallbacks.TryGetValue(run, out callback)) return;
            handoffCallbacks.Remove(run);
            callback(ok, detail, false);
        }

        private static string BuildEditContext(List<ChatMessage> messages, int end)
        {
            const string heading = "[消息编辑 · 回退后的对话]\n下方为保留的对话记录，请以本次发送的新消息为准。";
            int remaining = 24000 - heading.Length;
            var entries = new List<string>();
            for (int i = end - 1; i >= 0 && remaining > 40; --i)
            {
                ChatMessage item = messages[i];
                if (string.IsNullOrWhiteSpace(item.Text) || !string.IsNullOrEmpty(item.TargetPaneId) ||
                    item.EffectiveKind == "system" || item.EffectiveKind == "progress" || item.Kind == "partial" || item.Speaker == "你 · 未发送") continue;
                string role = item.FromUser ? "用户" : "助手";
                int maxText = remaining - role.Length - 8;
                string body = item.Text.Trim();
                if (body.Length > maxText) body = LiveBridge.SafeSubstring(body, maxText) + "…";
                string entry = "\n\n" + role + "\n" + body;
                entries.Add(entry);
                remaining -= entry.Length;
            }
            entries.Reverse();
            return heading + string.Concat(entries);
        }

        private void SendLive(PaneView pane, ChatInput input, bool restartParked, bool retry = false)
        {
            if (!input.HasContent) return;
            if (connectionRun != null) { SetStatus("连接检测正在进行，请稍等。"); return; }
            bool editing = pane.Data.EditDraft != null;
            if (editing && retry) { SetStatus("请先发送修改或取消编辑。"); return; }
            ChatPane targetPane = null;
            string original = input.Text;
            string text = original;
            if (!retry && pane.Data.IsMain && original.StartsWith("@", StringComparison.Ordinal))
            {
                int end;
                targetPane = MatchMentionedPane(original, pane.Data, out end);
                if (targetPane != null)
                {
                    int payload = end + 1;
                    if (end < original.Length && original[end] == '\r' && payload < original.Length && original[payload] == '\n') payload++;
                    text = end >= original.Length ? "" : original.Substring(payload);
                    if (string.IsNullOrWhiteSpace(text) && input.Attachments.Length == 0)
                    { SetStatus("请在 @窗格名称 后面输入要派发的内容。"); return; }
                }
            }
            string receiverId = targetPane == null ? pane.PaneId : targetPane.Id;
            if (editing && targetPane != null) { SetStatus("请在当前窗格发送修改后的消息。"); return; }
            PaneView receiverView = FindPaneById(receiverId);
            if (receiverView == null) { SetStatus("找不到目标窗格。"); return; }
            if (worktreeMutations.Contains(receiverId) || handoffPendingPanes.Contains(receiverId) || handoffPendingPanes.Contains(pane.PaneId))
            { SetStatus("正在处理窗格的会话或 Git Worktree，请稍等。"); return; }
            if (targetPane != null && targetPane.EditDraft != null) { SetStatus("目标窗格正在编辑消息。"); return; }
            if (pendingAgentSettings.ContainsKey(receiverId)) { SetStatus("正在切换这个窗格的设置，请稍等。"); return; }
            bool followingUp = liveTurns.ContainsKey(receiverId) || pendingFollowups.Contains(receiverId);
            if (editing && followingUp) { SetStatus("正在提交修改，请稍等。"); return; }
            if (retry && followingUp) { SetStatus(receiverView.Name + " 正在回复，请等本轮结束后重试。"); return; }
            if (followingUp && targetPane != null) { SetStatus(receiverView.Name + " 正在回复。可在它的窗格里接着发。"); return; }
            if (targetPane != null && text.Length > 10000) { SetStatus("直接派发的内容最多 10000 个字符。"); return; }
            if (targetPane == null && text.Length > 12000) { SetStatus("每次发送最多 12000 个字符，长文还在输入框里。"); return; }
            if (editing && pane.Data.EditIndex >= 0)
            {
                int replies = pane.Data.Messages.Skip(pane.Data.EditIndex + 1)
                    .Count(m => m.EffectiveKind == "assistant" && string.IsNullOrEmpty(m.TargetPaneId));
                if (replies > 1 && !SurfaceDialog.Confirm(this, "替换原消息和后续回复？",
                    "发送修改会移除此窗格中原消息之后的 " + replies + " 条回答及相关记录。其他窗格的记录会保留。",
                    null, "替换并发送", "继续编辑", true)) return;
            }

            string id = Guid.NewGuid().ToString("N");
            bool addedFollowup = false;
            if (!followingUp)
            {
                liveTurns[receiverId] = id;
                connectionResults.Remove(receiverId);
                UpdateConnectButton();
                receiverView.SetBusy(true);
                receiverView.SetActivity("连接中", "TransferBrush");
                receiverView.StartRunStatus("连接中…");
            }
            else if (pendingFollowups.Add(receiverId))
            {
                addedFollowup = true;
            }
            ChatPane restartTarget = receiverView.Data;
            string previousHandoff = restartTarget.PendingContextHandoff;
            string steerRun = null;
            bool steer = followingUp && input.Steer && targetPane == null && liveTurns.TryGetValue(receiverId, out steerRun);
            if (restartParked)
                restartTarget.PendingContextHandoff = BuildWorktreeContextHandoff(restartTarget,
                    "原会话无法恢复。用户已确认在同一个 Git Worktree 新建会话。", restartTarget.WorktreePath, restartTarget.WorktreeBranch);
            try
            {
                bridge.Send(new {
                    type = "send", id, workspace = BridgeSettings(editing ? pane.Data : null),
                    pane = pane.PaneId, agent = pane.PaneId,
                    targetPane = targetPane == null ? null : targetPane.Id,
                    target = targetPane == null ? null : targetPane.Id,
                    steer, steerRun,
                    restartParked,
                    text,
                    attachments = input.Attachments.Select(file => new { name = file.Name, path = file.Path }).ToArray(),
                    draftText = targetPane == null ? null : original
                });
                if (!restartParked && !retry && !editing) pane.SetDraft(null);
                SetStatus((steer ? "正在提交插话给 " : followingUp ? "正在排队发送给 " : "正在连接 ") + receiverView.Name);
            }
            catch (Exception error)
            {
                if (restartParked) restartTarget.PendingContextHandoff = previousHandoff;
                if (addedFollowup) pendingFollowups.Remove(receiverId);
                if (!IsBridgeError(error)) throw;
                if (!followingUp)
                {
                    liveTurns.Remove(receiverId);
                    UpdateConnectButton();
                    receiverView.SetBusy(false);
                    receiverView.SetActivity("连接失败", "AttentionBrush");
                    receiverView.FinishRunStatus(false, false, error.Message);
                }
                SetStatus(error.Message);
            }
        }

        private void OfferParkedRecovery(PaneView pane, ChatInput input, string reason, bool canRestart)
        {
            string expectedWorkspace = workspace.Id;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)(() =>
            {
                if (workspace.Id != expectedWorkspace || pane.Data.IsClosed || !pane.Data.WorktreeParked
                    || WorktreeBusy(pane.PaneId)) return;
                if (!canRestart)
                {
                    SurfaceDialog.Alert(this, pane.Name + " · 无法恢复泊车会话", reason);
                    return;
                }
                bool approved = SurfaceDialog.Confirm(this, pane.Name + " · 无法恢复原会话",
                    "可以在原 Git Worktree 中新建会话，附带近期对话摘要并重新发送这条消息。原聊天记录会保留。",
                    reason, "新建会话并续聊", "取消并保留泊车");
                if (approved && workspace.Id == expectedWorkspace && !pane.Data.IsClosed && pane.Data.WorktreeParked
                    && !WorktreeBusy(pane.PaneId))
                    SendLive(pane, input, true);
            }));
        }

        private static object[] PendingPeerDialog(ChatPane pane)
        {
            return PendingDialogEntries(pane.Messages);
        }

        private static object[] PendingDialogEntries(IEnumerable<ChatMessage> messages)
        {
            return messages.Where(m => m.Kind == "assistant" && !string.IsNullOrEmpty(m.PendingDialogRun))
                .Select(m => (object)new {
                    run = m.PendingDialogRun,
                    questions = new[] { m.RetryText ?? "" }.Concat(m.PendingDialogSteers ?? new string[0]).ToArray(),
                    answer = m.Text
                }).ToArray();
        }

        private object BridgeSettings(ChatPane editedPane = null)
        {
            SshConfig ssh = EffectiveSsh();
            var prefs = new Dictionary<string, Dictionary<string, string>>();
            var sessionIds = new Dictionary<string, string>();
            var sessionBindings = new Dictionary<string, object>();
            var contextHandoffs = new Dictionary<string, string>();
            var missingBindings = new List<string>();
            var panesPayload = new List<object>();
            if (!bridge.IsRunning) restoredPeerDialogs.Clear();

            foreach (ChatPane item in visiblePanes.Where(p => p.Agent != AgentKind.None))
            {
                var copy = item.Preferences == null ? new Dictionary<string, string>() : new Dictionary<string, string>(item.Preferences);
                string savedApproval;
                copy.TryGetValue("approval", out savedApproval);
                copy["approval"] = PaneView.NormalizeApprovalMode(savedApproval);
                prefs[item.Id] = copy;
                int editIndex = item == editedPane ? item.EditIndex : -1;
                if (editIndex >= 0)
                    contextHandoffs[item.Id] = BuildEditContext(item.Messages, editIndex);
                else if (!string.IsNullOrWhiteSpace(item.PendingContextHandoff))
                    contextHandoffs[item.Id] = item.PendingContextHandoff;
                if (item != editedPane && !string.IsNullOrEmpty(item.SessionId)) sessionIds[item.Id] = item.SessionId;
                else if (item != editedPane && string.IsNullOrWhiteSpace(item.PendingContextHandoff) &&
                    item.Messages.Any(m => !m.FromUser && (m.Speaker == PaneView.PaneTitle(item) || m.Speaker == PaneView.PaneTitle(item) + " · 进展")))
                    missingBindings.Add(item.Id);
                if (item != editedPane && !string.IsNullOrEmpty(item.SessionId) && item.SessionBinding != null)
                    sessionBindings[item.Id] = new { host = item.SessionBinding.Host, port = item.SessionBinding.Port, directory = item.SessionBinding.Directory };

                panesPayload.Add(new
                {
                    id = item.Id,
                    agent = item.Agent.ToString(),
                    name = PaneView.PaneTitle(item),
                    isMain = item.IsMain,
                    useSsh = item.UseSsh,
                    directory = item.WorkingDirectory ?? "",
                    worktreePath = item.WorktreePath ?? "",
                    worktreeBranch = item.WorktreeBranch ?? "",
                    worktreeBaseDir = item.WorktreeBaseDir ?? "",
                    worktreeParked = item.WorktreeParked && item.HasWorktree,
                    editingMessage = item.EditDraft != null,
                    pendingDialog = !item.IsMain && (restoredPeerDialogs.Add(item.Id) || item == editedPane)
                        ? (editIndex >= 0 ? PendingDialogEntries(item.Messages.Take(editIndex)) : PendingPeerDialog(item)) : null
                });
            }

            var known = AllKnownProjects().Take(15).Select(p => new
            {
                name = p.Name, path = p.Path, runtime = p.UseSsh ? "ssh" : "local", sshHost = p.SshHost
            }).ToArray();

            OrchestratorPolicy policy = EffectivePolicy();
            var orchestratorPayload = new
            {
                autoSpawnEnabled = policy.AutoSpawnEnabled,
                confirmBeforeSpawn = policy.ConfirmBeforeSpawn,
                autoWorktreeForPeers = policy.AutoWorktreeForPeers,
                maxAutoPeers = policy.MaxAutoPeers,
                globalGuidance = policy.GlobalGuidance ?? "",
                roles = policy.Roles.Select(r => new
                {
                    agent = r.Agent.ToString(),
                    allowAutoSpawn = r.AllowAutoSpawn,
                    priority = r.Priority,
                    defaultModel = r.DefaultModel ?? "",
                    defaultEffort = r.DefaultEffort ?? "",
                    defaultApproval = PaneView.NormalizeApprovalMode(r.DefaultApproval),
                    description = r.Description ?? ""
                }).ToArray()
            };

            return new
            {
                id = workspace.Id,
                main = MainPane.Id,
                appVersion = typeof(ChatWindow).Assembly.GetName().Version.ToString(),
                mainCapabilityVersion = MainPane.MainCapabilityVersion,
                directory = DirectoryForTurn(),
                ssh = ssh != null && ssh.IsConfigured ? new { host = ssh.Host, port = ssh.Port, directory = ssh.Directory } : null,
                panes = panesPayload.ToArray(),
                knownProjects = known,
                orchestrator = orchestratorPayload,
                rosterNotice = workspace.RosterNotice,
                confirmBinding = true,
                missingBindings = missingBindings.ToArray(),
                contextHandoffs,
                preferences = prefs,
                sessionIds,
                sessionBindings
            };
        }

        private void RecordRosterChange(ChatPane changed, bool added)
        {
            if (liveTurns.Count == 0 && !HasConversationMessages())
            {
                RememberWorkspace();
                return;
            }
            DateTimeOffset time = DateTimeOffset.Now;
            string[] names = workspace.Panes.Where(pane => !pane.IsMain && !pane.IsClosed)
                .Select(pane => PaneView.PaneTitle(pane)).ToArray();
            string update = "用户已" + (added ? "添加 " : "移除 ") + PaneView.PaneTitle(changed)
                + "。当前辅助窗格：" + (names.Length == 0 ? "无" : string.Join("、", names)) + "。";
            workspace.RosterNotice = time.ToString("yyyy-MM-dd HH:mm:ss zzz") + "　" + update
                + "\n\n此消息由协作工具根据用户操作自动生成，无需向用户回复。请以最新名单为准。";
            Append(FindPaneById(MainPane.Id), update, "协作工具", false);
        }

        private void SyncVisibleAgents()
        {
            if (!bridge.IsRunning || MainPane.Agent == AgentKind.None) return;
            try { BridgeNotify(new { type = "sync", workspace = BridgeSettings() }); }
            catch (Exception error) { if (!IsBridgeError(error)) throw; SetStatus(error.Message); }
        }

        private sealed class PeerExchange
        {
            public string Question;
            public ChatMessage Reply;

            public override string ToString()
            {
                string question = string.IsNullOrWhiteSpace(Question) ? "（仅附件）" : Question;
                if (Reply.PendingDialogSteers != null)
                    question += "\n用户：" + string.Join("\n用户：", Reply.PendingDialogSteers);
                return "用户：" + question + "\n最终回复：" + Reply.Text;
            }
        }

        private static List<PeerExchange> PeerExchanges(ChatPane pane)
        {
            var inputs = new List<ChatMessage>();
            var replies = new List<PeerExchange>();
            for (int i = 0; i < pane.Messages.Count; i++)
            {
                ChatMessage message = pane.Messages[i];
                if (message.FromUser)
                {
                    if (message.Speaker != "你 · 未发送") inputs.Add(message);
                    continue;
                }
                if (message.Kind != "assistant" || string.IsNullOrWhiteSpace(message.Text) ||
                    !string.IsNullOrEmpty(message.TargetPaneId) || !string.IsNullOrEmpty(message.ImageId)) continue;
                // v1 did not save RetryText. Avoid guessing when multiple inputs were queued
                // or the old client persisted a partial reply before a connection error.
                bool legacy = message.RetryText == null;
                int index = legacy ? (inputs.Count == 1 ? 0 : -1) : inputs.FindIndex(m => m.Text == message.RetryText);
                bool direct = index >= 0 && string.IsNullOrEmpty(inputs[index].DispatchId)
                    && string.IsNullOrEmpty(inputs[index].TargetPaneId);
                string question = legacy && direct ? inputs[index].Text : message.RetryText;
                if (index >= 0) inputs.RemoveRange(0, index + 1);
                if (legacy && i + 1 < pane.Messages.Count && pane.Messages[i + 1].Speaker == "连接状态") continue;
                if (direct || message.PeerDialogDelivered || !string.IsNullOrEmpty(message.PendingDialogRun))
                    replies.Add(new PeerExchange { Question = question, Reply = message });
            }
            return replies;
        }

        private static string RecentPeerDialog(ChatPane pane, int limit)
        {
            var replies = PeerExchanges(pane);
            if (replies.Count == 0) return "";

            string title = "### " + PaneView.PaneTitle(pane);
            int remaining = limit - title.Length;
            var entries = new List<string>();
            for (int i = replies.Count - 1; i >= 0 && remaining > 80; i--)
            {
                string entry = "\n\n" + replies[i];
                if (entry.Length > remaining)
                {
                    if (entries.Count > 0) break;
                    int head = remaining / 3;
                    const string gap = "\n[中间内容已省略]\n";
                    int start = entry.Length - (remaining - head - gap.Length);
                    if (char.IsLowSurrogate(entry[start])) start++;
                    entry = LiveBridge.SafeSubstring(entry, head) + gap + entry.Substring(start);
                }
                entries.Add(entry);
                remaining -= entry.Length;
            }
            entries.Reverse();
            return title + string.Concat(entries);
        }

        private sealed class PeerHistoryPage
        {
            public string Text;
            public string NextCursor;
        }

        private static PeerHistoryPage ReadPeerHistoryPage(ChatPane pane, int limit, string cursor)
        {
            var replies = PeerExchanges(pane);
            // Count from the oldest exchange so newly appended replies do not shift a page.
            int end = replies.Count, offset = 0;
            if (cursor != null)
            {
                string[] parts = cursor.Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out end) || end < 1 || end > replies.Count ||
                    !int.TryParse(parts[1], out offset) || offset < 0)
                    throw new ArgumentException("历史位置已失效，请从最新一页重新读取。");
            }
            var entries = new List<string>();
            int remaining = 48000;
            while (end > 0 && entries.Count < limit)
            {
                string entry = replies[end - 1].ToString();
                if (offset > entry.Length || (offset > 0 && offset < entry.Length && char.IsLowSurrogate(entry[offset])))
                    throw new ArgumentException("历史位置已失效，请从最新一页重新读取。");
                if (offset > 0) entry = entry.Substring(0, offset);
                if (entry.Length > remaining)
                {
                    if (entries.Count > 0) break;
                    offset = entry.Length - remaining;
                    if (char.IsLowSurrogate(entry[offset])) offset++;
                    entries.Add(entry.Substring(offset));
                    break;
                }
                entries.Add(entry);
                remaining -= entry.Length + 2;
                end--;
                offset = 0;
            }
            entries.Reverse();
            return new PeerHistoryPage { Text = string.Join("\n\n", entries), NextCursor = end > 0 ? end + ":" + offset : null };
        }

        private void HandlePeerHistoryRequest(IDictionary<string, object> packet)
        {
            string id = Read(packet, "id"), room = Read(packet, "workspace"), source = Read(packet, "source");
            string pane = Read(packet, "pane"), run = Read(packet, "run"), active;
            int limit = ReadInt(packet, "limit");
            PeerHistoryPage page = null;
            string error = "只能在当前主控回合中读取同一对话内已打开的副窗格。";
            if (room == workspace.Id && MainPane != null && source == MainPane.Id &&
                liveTurns.TryGetValue(source, out active) && active == run && limit >= 1 && limit <= 50)
            {
                ChatPane peer = visiblePanes.FirstOrDefault(p => !p.IsMain && !p.IsClosed && p.Id == pane);
                if (peer != null && peer.EditDraft == null)
                {
                    try { page = ReadPeerHistoryPage(peer, limit, Read(packet, "cursor")); }
                    catch (ArgumentException exception) { error = exception.Message; }
                }
                else if (peer != null) error = "副窗格正在编辑消息，请稍后再读。";
            }
            BridgeNotify(new { type = "peerHistoryResult", id, workspace = room, pane, run, ok = page != null,
                text = page == null ? error : page.Text, nextCursor = page == null ? null : page.NextCursor });
        }

        private string IdleReviewContext()
        {
            var peers = visiblePanes.Where(p => !p.IsMain && p.EditDraft == null && p.Messages.Count > 0).ToList();
            if (peers.Count == 0) return "";
            return string.Join("\n\n", peers.Select(p => RecentPeerDialog(p, 96000 / peers.Count)).Where(s => s.Length > 0));
        }

        private void ToggleMainWaiting()
        {
            try
            {
                bool idle = !MainIsWaiting && !liveTurns.Keys.Any(id => id != MainPane.Id)
                    && !pendingFollowups.Any(id => id != MainPane.Id);
                BridgeNotify(new { type = "setMainWaiting", workspace = BridgeSettings(), pane = MainPane.Id,
                    enabled = !mainManualWaiting, idleContext = idle ? IdleReviewContext() : null },
                    startIfNeeded: true);
            }
            catch (Exception error)
            {
                if (!IsBridgeError(error)) throw;
                SetStatus(error.Message);
                ShowToast(error.Message, "error");
            }
        }

        private string MainWaitingStatus()
        {
            if (!mainManualWaiting)
                return "主控休眠中 · " + activeAsyncJobsCount + " 个后台副 Agent 正在运行";
            if (manualWaitPaused)
                return "已停止副 Agent 任务，主控暂停审阅，等待下一次任务完成";
            return waitingPeerCount > 0
                ? "主控等待 " + waitingPeerCount + " 个副 Agent 完工后自动审阅"
                : "副 Agent 均已空闲，主控准备审阅已有对话";
        }

        private void SetMainWaitingActivity(PaneView pane)
        {
            int count = mainManualWaiting ? waitingPeerCount : activeAsyncJobsCount;
            string caption = count > 0 ? "等待 " + count + " 副" : "准备审阅";
            pane.SetActivity(mainManualWaiting && manualWaitPaused ? "暂停审阅" : caption, "AttentionBrush", MainWaitingStatus());
        }

        private static bool IsBridgeError(Exception error)
        {
            return error is IOException || error is InvalidOperationException || error is System.ComponentModel.Win32Exception || error is UnauthorizedAccessException;
        }

        private void StopLive(PaneView pane)
        {
            if (pane == null) return;
            if (!liveTurns.ContainsKey(pane.PaneId) && !pendingFollowups.Contains(pane.PaneId)) return;
            pane.ClearAgentQuestions();
            pane.SetActivity("正在停止", "AttentionBrush");
            pane.UpdateLiveStatus("正在停止…", 0, null);
            BridgeNotify(new { type = "stop", workspace = workspace.Id, pane = pane.PaneId, agent = pane.PaneId });
        }

        private void BridgeNotify(object packet, bool startIfNeeded = false)
        {
            try { if (startIfNeeded || bridge.IsRunning) bridge.Send(packet); }
            catch (BridgeFrameTooLargeException error)
            {
                SetStatus(error.Message);
                ShowToast(error.Message, "error");
            }
            catch (Exception error)
            {
                if (!IsBridgeError(error)) throw;
                bridge.Dispose();
                BridgeOffline(error.Message);
            }
        }

        private static string Read(IDictionary<string, object> packet, string field)
        {
            if (packet == null) return null;
            object value;
            return packet.TryGetValue(field, out value) ? value as string : null;
        }

        private static bool ReadFlag(IDictionary<string, object> packet, string field)
        {
            if (packet == null) return false;
            object value;
            return packet.TryGetValue(field, out value) && Equals(value, true);
        }

        private static string[] ReadStrings(IDictionary<string, object> packet, string field)
        {
            object value;
            return packet.TryGetValue(field, out value) && value is System.Collections.IEnumerable
                ? ((System.Collections.IEnumerable)value).OfType<string>().ToArray() : new string[0];
        }

        private static int ReadInt(IDictionary<string, object> packet, string field)
        {
            if (packet == null) return 0;
            object value;
            if (!packet.TryGetValue(field, out value) || value == null) return 0;
            if (value is int) return (int)value;
            int parsed;
            return int.TryParse(value.ToString(), out parsed) ? parsed : 0;
        }

        private void ReceiveTelemetry(PaneView pane, IDictionary<string, object> packet)
        {
            bool changed = false;
            var fields = Objects(packet, "fields").ToList();
            if (fields.Count > 0)
            {
                string summary = SettingsSummary(fields);
                pane.SetSettingsAvailability(true);
                pane.SetSettingsCaption(summary);
                if (!string.IsNullOrWhiteSpace(summary) && pane.Data.SettingsCaption != summary)
                {
                    pane.Data.SettingsCaption = summary;
                    changed = true;
                }
            }
            object quotaObj;
            if (packet.TryGetValue("quota", out quotaObj) && quotaObj is IDictionary<string, object>)
            {
                var quota = (IDictionary<string, object>)quotaObj;
                string qSummary = Read(quota, "summary");
                string qDetail = Read(quota, "detail");
                string qLevel = Read(quota, "level");
                if (pane.Data.LastQuotaSummary != qSummary) changed = true;
                pane.SetQuota(qSummary, qDetail, qLevel);
            }
            if (changed) Persist();
        }

        private void ReceiveAgentQuestion(PaneView pane, string run, IDictionary<string, object> packet)
        {
            string id = Read(packet, "id");
            if (string.IsNullOrWhiteSpace(id) || pane.FindAgentQuestion(run, id) != null) return;
            string roomId = workspace.Id;
            string paneId = pane.PaneId;
            var fields = Objects(packet, "fields").Where(field => !string.IsNullOrWhiteSpace(Read(field, "id")));
            var card = new AgentQuestionCard(id, run, Read(packet, "text"), fields, (action, answers) =>
            {
                string active;
                if (workspace.Id != roomId || !liveTurns.TryGetValue(paneId, out active) || active != run)
                {
                    pane.ClearAgentQuestions(run, id);
                    return;
                }
                BridgeNotify(new { type = "questionDecision", workspace = roomId, pane = paneId, run, id, action, answers });
            });
            pane.ShowAgentQuestion(card);
            SetStatus(pane.Name + " 等待你回答");
        }

        private void BridgeEvent(IDictionary<string, object> packet)
        {
            string type = Read(packet, "type");
            if (type == "offline")
            {
                bridge.Dispose();
                BridgeOffline(Read(packet, "detail"));
                return;
            }
            if (type == "ipcFrameError" || type == "protocolError") { ReceiveProtocolError(packet); return; }
            if (type == "installationResult") { ReceiveInstallations(packet); return; }
            if (type == "sshTestResult" || type == "sshDirectoriesResult")
            {
                CompleteSshRequest(Read(packet, "run"), packet);
                return;
            }
            if (type == "worktreeResult")
            {
                string runId = Read(packet, "run");
                Action<bool, IDictionary<string, object>> callback;
                if (runId != null && worktreeCallbacks.TryGetValue(runId, out callback))
                {
                    worktreeCallbacks.Remove(runId);
                    callback(ReadFlag(packet, "ok"), packet);
                }
                return;
            }
            if (type == "handoffResult")
            {
                string runId = Read(packet, "run");
                Action<bool, string, bool> callback;
                if (runId != null && handoffCallbacks.TryGetValue(runId, out callback))
                {
                    handoffCallbacks.Remove(runId);
                    callback(ReadFlag(packet, "ok"), Read(packet, "summary"), false);
                }
                return;
            }
            if (type == "messageEditReady")
            {
                CompleteEditRequest(Read(packet, "run") ?? "", ReadFlag(packet, "ok"), Read(packet, "text"));
                return;
            }
            if (type == "spawnRequest") { HandleSpawnRequest(packet); return; }
            if (type == "peerHistoryRequest") { HandlePeerHistoryRequest(packet); return; }
            if (type == "closePaneRequest") { HandleClosePaneRequest(packet); return; }
            string paneId = Read(packet, "pane") ?? Read(packet, "agent");
            if (Read(packet, "workspace") != workspace.Id || string.IsNullOrEmpty(paneId)) return;
            if (type == "peerDialogDelivered")
            {
                ChatPane peer = workspace.Panes.FirstOrDefault(p => !p.IsMain && p.Id == paneId);
                if (peer == null) return;
                var runs = new HashSet<string>(ReadStrings(packet, "runs"), StringComparer.Ordinal);
                foreach (ChatMessage message in peer.Messages.Where(m => m.PendingDialogRun != null && runs.Contains(m.PendingDialogRun)))
                {
                    message.PendingDialogRun = null;
                    message.PeerDialogDelivered = true;
                }
                Persist();
                return;
            }
            PaneView pane = FindPaneById(paneId);
            if (pane == null) return;
            string run = Read(packet, "run");
            string text = Read(packet, "text");
            string source = Read(packet, "source");
            if (type == "wakeError")
            {
                Append(pane, text, "协作工具 · 自动唤醒", false);
                SetStatus(text);
                ShowToast(text, "error");
                return;
            }
            if (type == "telemetry") { ReceiveTelemetry(pane, packet); return; }
            if (type == "projectsDiscovered") { MergeDiscoveredProjects(Objects(packet, "projects")); return; }
            if (type == "approvalLog")
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    string logSpeaker = ReadFlag(packet, "fastPath") ? "安全规则" : "审批记录";
                    Append(pane, text, logSpeaker, false);
                    SetStatus(text);
                }
                return;
            }
            if (type == "agentSettings") { ReceiveAgentSettings(pane, packet); return; }
            if (type == "approval") { QueueAgentApproval(packet); return; }
            if (type == "questionClosed")
            {
                string requestId = Read(packet, "id");
                if (!string.IsNullOrWhiteSpace(requestId) && !string.IsNullOrWhiteSpace(run))
                    pane.ClearAgentQuestions(run, requestId);
                return;
            }
            if (type == "connectionResult")
            {
                string expectedRun;
                if (paneConnectionRuns.TryGetValue(paneId, out expectedRun) && expectedRun == run)
                    SaveConnectionResult(paneId, ReadFlag(packet, "ok"), text, ReadFlag(packet, "notInstalled"));
                return;
            }
            if (type == "link") { ReceiveLink(paneId, run, Read(packet, "phase"), text, ReadAttachments(packet)); return; }
            if (type == "paneParkState")
            {
                bool parked = ReadFlag(packet, "parked");
                pane.Data.WorktreeParked = parked && pane.Data.HasWorktree;
                if (pane.Data.WorktreeParked) connectionResults.Remove(pane.PaneId);
                RememberWorkspace();
                UpdateActivity(pane.PaneId);
                if (pane.Data.WorktreeParked)
                {
                    string reason = (Read(packet, "reason") ?? "").Trim();
                    string msg = "主 Agent 已将未合并 Worktree 窗格「" + PaneView.PaneTitle(pane.Data) + "」转入待合并保留状态（已释放活跃槽位与后台进程）"
                        + (string.IsNullOrEmpty(reason) ? "。" : "（" + reason + "）。");
                    Append(FindPaneById(MainPane.Id), msg, "协作工具", false);
                    SetStatus(msg);
                }
                return;
            }
            if (type == "asyncJobs")
            {
                bool wasManuallyWaiting = mainManualWaiting;
                bool wasWaiting = MainIsWaiting;
                activeAsyncJobsCount = ReadInt(packet, "runningCount");
                mainManualWaiting = ReadFlag(packet, "manualWaiting");
                manualWaitPaused = ReadFlag(packet, "manualWaitPaused");
                waitingPeerCount = ReadInt(packet, "waitingPeerCount");
                asyncJobByPane.Clear();
                foreach (IDictionary<string, object> job in Objects(packet, "jobs"))
                {
                    string jPane = Read(job, "paneId");
                    if (!string.IsNullOrEmpty(jPane)) asyncJobByPane[jPane] = job;
                }
                if (MainPane != null && !liveTurns.ContainsKey(MainPane.Id))
                {
                    UpdateActivity(MainPane.Id);
                    if (MainIsWaiting) SetStatus(MainWaitingStatus());
                    else if (wasManuallyWaiting) SetStatus("主控手动等待已关闭");
                    else if (wasWaiting) SetStatus(liveTurns.Count > 0 ? "Agent 正在并发处理请求" : "就绪");
                }
                UpdateGlobalStatusIndicator();
                RefreshCanvasEdges();
                return;
            }
            object remaining;
            if (packet.TryGetValue("remaining", out remaining) && remaining is int)
            {
                if ((int)remaining > 0) pendingFollowups.Add(paneId);
                else pendingFollowups.Remove(paneId);
                if (!liveTurns.ContainsKey(paneId)) pane.SetBusy(pendingFollowups.Contains(paneId));
                UpdateConnectButton();
            }
            if (type == "queued")
            {
                ChatAttachment[] attachments = ReadAttachments(packet);
                Append(pane, text, null, true, attachments: attachments);
                SetStatus(ReadFlag(packet, "steer") ? "正在尝试插入当前回合…" : "消息已排队，将按顺序自动发送。");
                return;
            }
            if (type == "steerQueued")
            {
                SetStatus("当前回合未接受插话，消息已保留在队列中。");
                return;
            }
            if (type == "steered")
            {
                if (!liveTurns.ContainsKey(paneId) && !pendingFollowups.Contains(paneId)) pane.SetActivity("已回复", "CompleteBrush");
                SetStatus("插话已进入 " + pane.Name + " 的当前轮。");
                return;
            }
            if (type == "queueCleared" || type == "submissionError")
            {
                string notice = type == "queueCleared" ? "已取消等待发送的追加消息。" : text;
                if (type == "queueCleared" && !liveTurns.ContainsKey(paneId)) pane.SetActivity("已停止", "AttentionBrush");
                RestoreUnsentDraft(pane, new ChatInput(Read(packet, "draft"), ReadAttachments(packet, "draftAttachments")));
                Append(pane, notice, "连接状态", false);
                SetStatus(notice);
                return;
            }
            if (type == "start")
            {
                bool isSystemWake = ReadFlag(packet, "systemWake");
                if (!isSystemWake && source == null && pane.Data.EditDraft != null)
                {
                    int index = pane.Data.EditIndex;
                    if (index >= 0) pane.Data.PendingContextHandoff = BuildEditContext(pane.Data.Messages, index);
                    pane.CommitEdit();
                    SyncVisibleAgents();
                }
                ChatAttachment[] attachments = ReadAttachments(packet);
                var input = new ChatInput(text, attachments);
                pane.ClearAgentQuestions();
                pane.BeginReplyStream(isSystemWake ? null : input);
                liveTurns[paneId] = run;
                connectionResults.Remove(paneId);
                UpdateConnectButton();
                pane.SetBusy(true);
                bool isReplacement = ReadFlag(packet, "restartParked");
                if (ReadFlag(packet, "manual") && !isReplacement && pane.Data.WorktreeParked && input.HasContent)
                    recoveryInputs[paneId] = input;
                else recoveryInputs.Remove(paneId);
                pane.SetActivity(isSystemWake ? "自动唤醒" : "连接中", "TransferBrush");
                pane.StartRunStatus(isSystemWake
                    ? "正在唤醒主控审阅对话…"
                    : (source == null ? "连接并准备中…" : "收到主控派发，准备中…"));
                if (!ReadFlag(packet, "queued"))
                {
                    if (isSystemWake)
                    {
                        string wakeNotice = Read(packet, "displaySummary") ?? "后台异步副 Agent 任务已完成，已自动唤醒主控继续审阅。";
                        Append(pane, wakeNotice, "协作工具 · 自动唤醒", false);
                        SetStatus(wakeNotice);
                    }
                    else if (!isReplacement)
                    {
                        PaneView mainView = FindPaneById(MainPane.Id);
                        string speaker = source == null ? null : (mainView == null ? "主控" : mainView.Name) + " → " + pane.Name;
                        Append(pane, text, speaker, true, null, source == null ? null : run, attachments: attachments);
                    }
                }
                return;
            }
            string active;
            if (!liveTurns.TryGetValue(paneId, out active) || active != run) return;
            if (type == "question")
            {
                ReceiveAgentQuestion(pane, run, packet);
                return;
            }
            if (type == "questionError")
            {
                AgentQuestionCard card = pane.FindAgentQuestion(run, Read(packet, "id"));
                if (card != null) card.ShowError(text);
                return;
            }
            if (type == "settingsPreview")
            {
                var fields = Objects(packet, "fields").ToList();
                pane.SetSettingsAvailability(fields.Count != 0);
                pane.SetSettingsCaption(SettingsSummary(fields));
            }
            if (type == "session")
            {
                string sessionId = Read(packet, "sessionId");
                string replaced = Read(packet, "replacesSessionId");
                bool ok = false;
                if (!string.IsNullOrEmpty(sessionId) && (string.IsNullOrEmpty(pane.Data.SessionId)
                    || pane.Data.SessionId == sessionId || pane.Data.SessionId == replaced))
                {
                    string previous = pane.Data.SessionId;
                    SessionBinding previousBinding = pane.Data.SessionBinding;
                    pane.Data.SessionId = sessionId;
                    object rawBinding;
                    if (packet.TryGetValue("binding", out rawBinding))
                    {
                        var binding = rawBinding as IDictionary<string, object>;
                        string host = Read(binding, "host");
                        string directory = Read(binding, "directory");
                        object port;
                        pane.Data.SessionBinding = string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(directory)
                            ? null : new SessionBinding
                            {
                                Host = host,
                                Directory = directory,
                                Port = binding.TryGetValue("port", out port) ? Convert.ToString(port, System.Globalization.CultureInfo.InvariantCulture) : null
                            };
                    }
                    ok = Persist();
                    if (!ok)
                    {
                        pane.Data.SessionId = previous;
                        pane.Data.SessionBinding = previousBinding;
                    }
                }
                if (ReadFlag(packet, "confirm")) BridgeNotify(new { type = "sessionBound", workspace = workspace.Id,
                    pane = paneId, agent = paneId, run, sessionId, ok });
            }
            if (type == "running")
            {
                pane.SetActivity("运行中", "TransferBrush");
                pane.UpdateLiveStatus("思考 / 规划中…", 0, null);
                if (source != null)
                {
                    CollaborationExchange item = LastExchange(paneId);
                    if (item != null && item.Id == run) item.Status = "running";
                }
                SetStatus(pane.Name + " 正在回复");
            }
            if (type == "liveStatus")
            {
                string phase = Read(packet, "phase");
                if (!string.IsNullOrEmpty(phase)) paneLivePhases[paneId] = phase;
                pane.UpdateLiveStatus(Read(packet, "label"), ReadInt(packet, "toolCount"), Read(packet, "detail"));
                RefreshCanvasEdges();
                return;
            }
            if (type == "agentImage") { ReceiveAgentImage(pane, packet); return; }
            if (type == "reply")
            {
                object sequence;
                if (!packet.TryGetValue("sequence", out sequence) || !(sequence is int)
                    || !pane.AppendReplyDelta(Read(packet, "channel"), (int)sequence, Read(packet, "delta")))
                    FailProtocolTurn(pane, run, "桥接流式消息缺少有效的增量或顺序编号。");
                return;
            }
            if (type == "finish" || type == "error")
            {
                bool success = ReadFlag(packet, "ok");
                bool cancelled = ReadFlag(packet, "cancelled");
                ChatInput recoveryInput;
                recoveryInputs.TryGetValue(paneId, out recoveryInput);
                recoveryInputs.Remove(paneId);
                if (success && ReadFlag(packet, "handoffConsumed"))
                    pane.Data.PendingContextHandoff = null;
                string capabilityVersion = Read(packet, "mainCapabilityVersion");
                if (success && pane.Data.IsMain && !string.IsNullOrEmpty(capabilityVersion))
                    pane.Data.MainCapabilityVersion = capabilityVersion;
                paneLivePhases.Remove(paneId);
                liveTurns.Remove(paneId);
                pane.ClearAgentQuestions(run);
                UpdateConnectButton();
                bool pendingDialog = success && !pane.Data.IsMain && ReadFlag(packet, "peerDialog");
                string[] steers = pendingDialog ? ReadStrings(packet, "steers") : null;
                ChatInput retryInput = pane.FinishStream(success, pendingDialog ? run : null,
                    steers != null && steers.Length > 0 ? steers : null);
                pane.SetBusy(pendingFollowups.Contains(paneId));
                pane.FinishRunStatus(success, cancelled, success ? null : text);
                if (success)
                {
                    if (pane.Data.IsMain && MainIsWaiting && !pendingFollowups.Contains(paneId))
                        SetMainWaitingActivity(pane);
                    else
                        pane.SetActivity(pendingFollowups.Contains(paneId) ? "等待续发" : "已回复",
                            pendingFollowups.Contains(paneId) ? "TransferBrush" : "CompleteBrush");
                }
                else
                {
                    pane.SetActivity(cancelled ? "已停止" : "失败", cancelled ? "AttentionBrush" : "ErrorBrush");
                    Append(pane, text, "连接状态", false, retry: cancelled ? null : retryInput);
                    ChatAttachment[] draftAttachments = ReadAttachments(packet, "draftAttachments");
                    if (draftAttachments != null)
                        RestoreUnsentDraft(FindPaneById(Read(packet, "draftPane")) ?? pane, new ChatInput(Read(packet, "draft"), draftAttachments));
                    if (!cancelled && !string.IsNullOrWhiteSpace(text))
                        ShowToast(pane.Name + "：" + text, "error");
                }
                SetStatus(MainIsWaiting && !liveTurns.ContainsKey(MainPane.Id) ? MainWaitingStatus()
                    : liveTurns.Count != 0 ? "Agent 正在并发处理请求"
                    : pendingFollowups.Count != 0 ? "追加消息等待续发" : success ? "回复已完成" : text);
                Persist();
                RefreshCanvasEdges();
                if (!success && !cancelled && pane.Data.WorktreeParked)
                {
                    UpdateActivity(paneId);
                    if (ReadFlag(packet, "recoveryRequired") && recoveryInput != null)
                        OfferParkedRecovery(pane, recoveryInput, text, ReadFlag(packet, "canRestart"));
                }
            }
        }

        private void ReceiveProtocolError(IDictionary<string, object> packet)
        {
            string roomId = Read(packet, "workspace");
            if (!string.IsNullOrEmpty(roomId) && roomId != workspace.Id) return;
            string text = Read(packet, "text") ?? "Baton 桥接协议错误。";
            string run = Read(packet, "run");
            string paneId = Read(packet, "pane") ?? Read(packet, "agent");
            string requestType = Read(packet, "requestType");
            switch (requestType)
            {
                case "prepareMessageEdit":
                    if (!string.IsNullOrEmpty(run)) CompleteEditRequest(run, false, text);
                    return;
                case "detectAgents":
                case "installationResult":
                    var installFail = new Dictionary<string, object>(packet);
                    installFail["type"] = "installationResult";
                    BridgeEvent(installFail);
                    return;
                case "testSsh":
                case "sshTestResult":
                case "listSshDirectories":
                case "sshDirectoriesResult":
                    CompleteSshRequest(run, packet);
                    return;
                case "worktree":
                case "worktreeResult":
                case "generateHandoff":
                case "handoffResult":
                case "agentSettings":
                    var failure = new Dictionary<string, object>(packet);
                    failure["ok"] = false;
                    failure["type"] = requestType == "worktree" ? "worktreeResult" :
                        requestType == "generateHandoff" ? "handoffResult" : requestType;
                    if (requestType == "agentSettings" && string.IsNullOrEmpty(paneId) && !string.IsNullOrEmpty(run))
                    {
                        foreach (var kv in pendingAgentSettings.ToArray())
                        {
                            if (kv.Value == run)
                            {
                                PaneView p = FindPaneById(kv.Key);
                                if (p != null) ReceiveAgentSettings(p, failure);
                                else pendingAgentSettings.Remove(kv.Key);
                            }
                        }
                        UpdateConnectButton();
                        return;
                    }
                    BridgeEvent(failure);
                    return;
                case "connect":
                case "connectionResult":
                    FailPendingConnectionChecks(text, string.IsNullOrEmpty(run) ? null : run);
                    return;
            }
            PaneView pane = FindPaneById(paneId);
            string current;
            if (pane != null && !string.IsNullOrEmpty(run) && liveTurns.TryGetValue(paneId, out current) && current == run)
            {
                FailProtocolTurn(pane, run, text);
                return;
            }
            if (Read(packet, "type") == "ipcFrameError" && (pane == null || string.IsNullOrEmpty(run)))
            {
                bridge.Dispose();
                BridgeOffline(text);
            }
            else if (pane != null)
            {
                Append(pane, text, "连接状态", false);
                SetStatus(text);
                ShowToast(text, "error");
            }
            else
            {
                SetStatus(text);
                ShowToast(text, "error");
            }
        }

        private void FailProtocolTurn(PaneView pane, string run, string reason)
        {
            string paneId = pane.PaneId;
            liveTurns.Remove(paneId);
            pendingFollowups.Remove(paneId);
            recoveryInputs.Remove(paneId);
            paneLivePhases.Remove(paneId);
            pane.ClearAgentQuestions(run);
            ChatInput retryInput = pane.FinishStream(false);
            pane.SetBusy(false);
            pane.SetActivity("协议错误", "ErrorBrush");
            pane.FinishRunStatus(false, false, reason);
            CollaborationExchange item = LastExchange(paneId);
            if (item != null && item.Id == run) item.Status = "failed";
            UpdateConnectButton();
            Append(pane, reason, "连接状态", false, retry: retryInput);
            SetStatus(reason);
            ShowToast(reason, "error");
            BridgeNotify(new { type = "stop", workspace = workspace.Id, pane = paneId, run });
        }

        private void ReceiveLink(string targetPaneId, string id, string phase, string text, ChatAttachment[] attachments)
        {
            PaneView main = FindPaneById(MainPane.Id);
            PaneView target = FindPaneById(targetPaneId);
            if (phase == "sending")
            {
                workspace.Exchanges.RemoveAll(old => string.Equals(old.TargetPaneId, targetPaneId, StringComparison.Ordinal));
                workspace.Exchanges.Add(new CollaborationExchange { Id = id, TargetPaneId = targetPaneId, Target = target == null ? AgentKind.None : target.Data.Agent, Status = phase });
                if (main != null) Append(main, text, main.Name + " → " + (target == null ? targetPaneId : target.Name), false, targetPaneId, id, attachments: attachments);
                if (IsCanvasMode() && nodeCanvas != null) nodeCanvas.PlayEdgeFlight(targetPaneId, false);
            }
            else
            {
                CollaborationExchange item = LastExchange(targetPaneId);
                if (item == null || item.Id != id) return;
                item.Status = phase;
                if (phase == "returning" && IsCanvasMode() && nodeCanvas != null)
                    nodeCanvas.PlayEdgeFlight(targetPaneId, true);
            }
            UpdateActivity(targetPaneId);
            Persist();
        }

        private void HandleSpawnRequest(IDictionary<string, object> packet)
        {
            spawnRequests.Enqueue(packet);
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)ProcessNextSpawnRequest);
        }

        private void ProcessNextSpawnRequest()
        {
            if (spawnConfirmOpen || spawnRequests.Count == 0) return;
            var packet = spawnRequests.Dequeue();
            ProcessSingleSpawnRequest(packet);
            if (spawnRequests.Count > 0)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)ProcessNextSpawnRequest);
        }

        private void ProcessSingleSpawnRequest(IDictionary<string, object> packet)
        {
            string id = Read(packet, "id");
            if (string.IsNullOrEmpty(id)) return;
            string workspaceId = Read(packet, "workspace");
            Action<bool, object, Dictionary<string, string>, string, string> reply = (ok, paneObj, prefsObj, text, note) =>
            {
                BridgeNotify(new
                {
                    type = "spawnResult",
                    id,
                    workspace = workspaceId,
                    ok,
                    pane = paneObj,
                    preferences = prefsObj,
                    text,
                    note
                });
            };

            string rejection = SpawnRejection(packet);
            if (rejection != null)
            {
                reply(false, null, null, rejection, null);
                return;
            }
            AgentKind agent;
            if (!Enum.TryParse(Read(packet, "agent") ?? "", true, out agent) || agent == AgentKind.None || !Agents.Contains(agent))
            {
                reply(false, null, null, "不支持的模型配置。", null);
                return;
            }

            string roleTitle = (Read(packet, "role") ?? "").Trim();
            string reason = (Read(packet, "reason") ?? "").Trim();
            string runtime = (Read(packet, "runtime") ?? "inherit").Trim().ToLowerInvariant();
            string requestedDirectory = Read(packet, "workspaceDirectory");
            bool wantWorktree = ReadFlag(packet, "useWorktree");
            string modelHint = (Read(packet, "modelHint") ?? "").Trim();
            string effortHint = (Read(packet, "effortHint") ?? "").Trim();
            string approval = PaneView.NormalizeApprovalMode(Read(packet, "approval"));
            bool requireConfirm = ReadFlag(packet, "requireConfirm");

            Func<bool?> resolveUseSsh = () =>
            {
                SshConfig curSsh = EffectiveSsh();
                bool curSshReady = curSsh != null && curSsh.IsConfigured;
                if (runtime == "ssh") return curSshReady ? (bool?)true : null;
                if (runtime == "local") return false;
                return MainPane.UseSsh ? curSshReady : (curSshReady && curSsh.DefaultForNewPanes);
            };

            bool? initialSsh = resolveUseSsh();
            if (!initialSsh.HasValue)
            {
                reply(false, null, null, "用户尚未配置 SSH / WSL 远程主机，无法在 SSH 环境下拉起副 Agent。", null);
                return;
            }
            bool useSsh = initialSsh.Value;
            SshConfig ssh = EffectiveSsh();

            string displayName = string.IsNullOrWhiteSpace(roleTitle) ? NextDisplayName(agent) : UniquePaneName(roleTitle);
            if (requireConfirm)
            {
                string detail = "模型配置：" + PaneView.AgentName(agent) +
                    "\n运行环境：" + (useSsh ? "SSH / WSL (" + ssh.Host + ")" : "本机 Windows") +
                    (string.IsNullOrEmpty(requestedDirectory) ? "" : "\n工作区 · " + requestedDirectory) +
                    (string.IsNullOrEmpty(modelHint) ? "" : "\n推荐模型：" + modelHint) +
                    (string.IsNullOrEmpty(effortHint) ? "" : "\n推理强度：" + effortHint) +
                    (wantWorktree ? "\n隔离策略：尝试自动创建独立 Git Worktree" : "");
                spawnConfirmOpen = true;
                bool allowed;
                try
                {
                    allowed = SurfaceDialog.Confirm(
                        this,
                        "主 Agent 申请拉起「" + displayName + "」",
                        string.IsNullOrEmpty(reason) ? "主 Agent 申请按需新增一个并发副窗格协助完成当前任务。" : "分工说明：" + reason,
                        detail,
                        "允许拉起",
                        "拒绝");
                }
                finally { spawnConfirmOpen = false; }
                if (!allowed)
                {
                    Append(FindPaneById(MainPane.Id), "已拒绝主 Agent 拉起 " + displayName + "。", "协作工具", false);
                    SetStatus("已拒绝主 Agent 拉起 " + displayName);
                    reply(false, null, null, "用户拒绝了本次拉起副 Agent 的申请。", null);
                    return;
                }
                rejection = SpawnRejection(packet);
                if (rejection != null)
                {
                    reply(false, null, null, rejection, null);
                    return;
                }
                bool? postSsh = resolveUseSsh();
                if (!postSsh.HasValue)
                {
                    reply(false, null, null, "用户尚未配置 SSH / WSL 远程主机，无法在 SSH 环境下拉起副 Agent。", null);
                    return;
                }
                useSsh = postSsh.Value;
            }

            var prefs = new Dictionary<string, string> { { "approval", approval } };
            if (!string.IsNullOrEmpty(modelHint)) prefs["modelHint"] = modelHint;
            if (!string.IsNullOrEmpty(effortHint)) prefs["effortHint"] = effortHint;

            var newPane = new ChatPane
            {
                Agent = agent,
                UseSsh = useSsh,
                Preferences = prefs
            };
            Action<string> create = selectedDirectory =>
            {
                newPane.WorkingDirectory = selectedDirectory;
                CreateSpawnedPane(id, newPane, roleTitle, reason, wantWorktree, (pane, note) =>
                    reply(true, new
                    {
                        id = pane.Id,
                        agent = pane.Agent.ToString(),
                        name = PaneView.PaneTitle(pane),
                        isMain = false,
                        useSsh = pane.UseSsh,
                        directory = pane.WorkingDirectory ?? "",
                        worktreePath = pane.WorktreePath ?? "",
                        worktreeBranch = pane.WorktreeBranch ?? "",
                        worktreeBaseDir = pane.WorktreeBaseDir ?? ""
                    }, prefs, null, note));
            };
            if (string.IsNullOrEmpty(requestedDirectory))
            {
                create(null);
                return;
            }
            if (!useSsh)
            {
                string windowsPath = requestedDirectory.Replace('/', '\\');
                bool absolute = windowsPath.StartsWith(@"\\", StringComparison.Ordinal) ||
                    (windowsPath.Length >= 3 && char.IsLetter(windowsPath[0]) && windowsPath[1] == ':' && windowsPath[2] == '\\');
                if (!absolute || !Directory.Exists(requestedDirectory))
                    reply(false, null, null, "找不到指定的 Windows 工作区，请在该运行环境中选择有效的绝对路径。", null);
                else create(requestedDirectory);
                return;
            }
            if (!requestedDirectory.StartsWith("/", StringComparison.Ordinal))
            {
                reply(false, null, null, "SSH / WSL 工作区需要以 / 开头的 Linux 绝对路径。", null);
                return;
            }
            SshConfig target = EffectiveSsh().Clone();
            target.Directory = requestedDirectory;
            ListSshDirectories(target, new HashSet<string>(StringComparer.Ordinal), (directory, folders, error) =>
            {
                string expired = SpawnRejection(packet);
                SshConfig current = EffectiveSsh();
                if (expired != null)
                    reply(false, null, null, expired, null);
                else if (current == null || !string.Equals(current.Host, target.Host, StringComparison.OrdinalIgnoreCase) || current.Port != target.Port)
                    reply(false, null, null, "SSH / WSL 连接配置已更改，请重新选择副 Agent 的工作区。", null);
                else if (error != null)
                    reply(false, null, null, error, null);
                else
                    create(char.IsWhiteSpace(directory[directory.Length - 1]) ? directory + "/" : directory);
            }, directoryOnly: true);
        }

        private void CreateSpawnedPane(string id, ChatPane newPane, string roleTitle, string reason, bool wantWorktree,
            Action<ChatPane, string> reply)
        {
            newPane.Id = NextPaneId(newPane.Agent);
            newPane.DisplayName = string.IsNullOrWhiteSpace(roleTitle) ? NextDisplayName(newPane.Agent) : UniquePaneName(roleTitle);
            workspace.Panes.Add(newPane);
            RememberWorkspace();
            UpdatePanes(false);

            PaneView createdView = FindPaneById(newPane.Id);
            string summaryLog = "主 Agent 按需拉起 " + newPane.DisplayName +
                (string.IsNullOrEmpty(reason) ? "" : " · " + reason);
            Append(FindPaneById(MainPane.Id), summaryLog, "协作工具", false);
            SetStatus(summaryLog);

            string baseDir = EffectiveDirectoryForPane(newPane);
            bool canTryWorktree = wantWorktree && createdView != null && !string.IsNullOrWhiteSpace(baseDir);
            if (canTryWorktree)
            {
                SendWorktreeRequest(createdView, "create", baseDir, null, null, (wtOk, wtPayload) =>
                {
                    string note;
                    if (wtOk)
                    {
                        newPane.WorktreeBaseDir = Read(wtPayload, "baseDir") ?? baseDir;
                        newPane.WorktreePath = Read(wtPayload, "worktreePath");
                        newPane.WorktreeBranch = Read(wtPayload, "branch");
                        RefreshAllRuntimeCaptions();
                        RememberWorkspace();
                        SyncVisibleAgents();
                        note = "已创建副窗格 " + newPane.DisplayName + "（Git Worktree: " + newPane.WorktreeBranch + "）。";
                        SetStatus("已自动创建隔离 Worktree：" + newPane.WorktreeBranch);
                    }
                    else
                    {
                        note = "已创建副窗格 " + newPane.DisplayName + "。工作区为 " + baseDir +
                            "。未创建 Git Worktree · " + (Read(wtPayload, "text") ?? "未知错误");
                    }
                    reply(newPane, note);
                    if (!wtOk) SyncVisibleAgents();
                }, id);
                return;
            }

            reply(newPane, "已创建副窗格 " + newPane.DisplayName + "。");
            SyncVisibleAgents();
        }

        private string SpawnRejection(IDictionary<string, object> packet)
        {
            if (Read(packet, "workspace") != workspace.Id || MainPane.Agent == AgentKind.None)
                return "工作区已切换，取消本次拉起。";
            string expectedRun = Read(packet, "run");
            string currentRun;
            long deadline = ReadLong(packet, "expiresAt");
            if ((deadline > 0 && deadline <= UnixNowMs()) || (!string.IsNullOrEmpty(expectedRun)
                && (!liveTurns.TryGetValue(MainPane.Id, out currentRun) || currentRun != expectedRun)))
                return "拉起请求已超时或主 Agent 回合已结束。";
            if (visiblePanes.Count < PaneLimit) return null;
            int parkedCount = visiblePanes.Count(p => !p.IsMain && p.WorktreeParked);
            string parkedNote = parkedCount > 0
                ? string.Format("（其中 {0} 个待合并泊车窗格。合并或清理 Worktree 后，仍需关闭一个窗格以腾出位置）", parkedCount)
                : "，请先关闭一个窗格";
            return string.Format("当前工作区已达最大窗格硬上限（{0}/{1}）{2}。", visiblePanes.Count, PaneLimit, parkedNote);
        }

        private string UniquePaneName(string desired)
        {
            string clean = desired.Trim();
            if (!workspace.Panes.Any(p => !p.IsClosed && string.Equals(PaneView.PaneTitle(p), clean, StringComparison.OrdinalIgnoreCase)))
                return clean;
            int idx = 2;
            string candidate = clean + " #" + idx;
            while (workspace.Panes.Any(p => !p.IsClosed && string.Equals(PaneView.PaneTitle(p), candidate, StringComparison.OrdinalIgnoreCase)))
            {
                idx++;
                candidate = clean + " #" + idx;
            }
            return candidate;
        }

        private void HandleClosePaneRequest(IDictionary<string, object> packet)
        {
            string id = Read(packet, "id");
            if (string.IsNullOrEmpty(id)) return;
            Action<bool, string> reply = (ok, text) =>
            {
                BridgeNotify(new { type = "closePaneResult", id, workspace = workspace.Id, ok, text });
            };
            if (Read(packet, "workspace") != workspace.Id) { reply(false, "工作区已切换。"); return; }
            string paneId = Read(packet, "pane");
            ChatPane target = workspace.Panes.FirstOrDefault(p => string.Equals(p.Id, paneId, StringComparison.Ordinal) && !p.IsClosed);
            if (target == null || target.IsMain) { reply(false, "找不到可关闭的辅助窗格。"); return; }
            if (target.HasWorktree) { reply(false, "该窗格存在尚未合并的 Git Worktree，已保留等待用户审阅。"); return; }
            if (worktreeMutations.Contains(target.Id)) { reply(false, "目标窗格正在变更 Git Worktree。"); return; }
            if (liveTurns.ContainsKey(target.Id) || pendingFollowups.Contains(target.Id)) { reply(false, "目标窗格仍在运行中。"); return; }
            target.IsClosed = true;
            if (focusedPane == target) focusedPane = null;
            RememberWorkspace();
            UpdatePanes();
            string reason = (Read(packet, "reason") ?? "").Trim();
            string msg = "主 Agent 已收起空闲副窗格：" + PaneView.PaneTitle(target) + (string.IsNullOrEmpty(reason) ? "" : "（" + reason + "）");
            Append(FindPaneById(MainPane.Id), msg, "协作工具", false);
            SetStatus(msg);
            reply(true, msg);
        }

        private static ChatAttachment[] ReadAttachments(IDictionary<string, object> packet, string key = "attachments")
        {
            var files = Objects(packet, key).Select(file => new ChatAttachment { Name = Read(file, "name"), Path = Read(file, "path") })
                .Where(file => !string.IsNullOrEmpty(file.Name) && !string.IsNullOrEmpty(file.Path)).ToArray();
            return files.Length == 0 ? null : files;
        }

        private void RestoreUnsentDraft(PaneView pane, ChatInput input)
        {
            if (!input.HasContent) return;
            if (!pane.HasDraft) pane.SetDraft(input);
            else Append(pane, input.Text, "你 · 未发送", true, attachments: input.Attachments);
        }

        private void Append(PaneView pane, string text, string speaker, bool outgoing, string targetPaneId = null,
            string dispatchId = null, ChatInput retry = null, ChatAttachment[] attachments = null)
        {
            if (pane == null || (string.IsNullOrEmpty(text) && (attachments == null || attachments.Length == 0))) return;
            string kind = outgoing ? "user"
                : (speaker == "协作工具" || speaker == "协作工具 · 自动唤醒" || speaker == "连接状态" ||
                   speaker == "安全规则" || speaker == "审批记录" || speaker == "主 Agent 审批") ? "system"
                : (speaker != null && speaker.EndsWith(" · 进展", StringComparison.Ordinal)) ? "progress"
                : "assistant";
            pane.AddMessage(new ChatMessage
            {
                Text = text,
                Speaker = speaker,
                Kind = kind,
                FromUser = outgoing,
                CreatedAt = DateTime.UtcNow,
                TargetPaneId = targetPaneId,
                DispatchId = dispatchId,
                Attachments = attachments,
                RetryText = retry == null ? null : retry.Text,
                RetryAttachments = retry == null || retry.Attachments.Length == 0 ? null : retry.Attachments
            });
            RememberMessage(pane);
        }

        private void BridgeOffline(string detail = null)
        {
            restoredPeerDialogs.Clear();
            workspaceEpoch++;
            CancelAllRequestTimeouts();
            string suffix = string.IsNullOrWhiteSpace(detail) ? "" : " (" + detail + ")";
            foreach (string runId in sshCallbacks.Keys.ToArray())
                CompleteSshRequest(runId, new Dictionary<string, object> { { "text", "本机桥接进程已中断" + suffix } });
            foreach (var pending in worktreeCallbacks.Values.ToArray()) pending(false, new Dictionary<string, object> { { "text", "本机桥接进程已中断" + suffix } });
            worktreeCallbacks.Clear();
            foreach (var pending in handoffCallbacks.Values.ToArray()) pending(false, null, true);
            handoffCallbacks.Clear();
            handoffPendingPanes.Clear();
            worktreeMutations.Clear();
            if (inventory != null && installationRun != null)
            {
                installationRun = null;
                inventory.Complete(Enumerable.Empty<IDictionary<string, object>>(), "本机连接中断，请重新检测。" + suffix);
            }
            if (pendingAgentSettings.Count != 0)
            {
                foreach (string paneId in pendingAgentSettings.Keys)
                {
                    var pane = FindPaneById(paneId);
                    var menu = pane == null ? null : pane.SettingsButton.ContextMenu;
                    if (menu != null) menu.IsOpen = false;
                }
                pendingAgentSettings.Clear();
                UpdateConnectButton();
                SetStatus("本机连接中断，请重新打开 Agent 设置。" + suffix);
            }
            approvalRequests.Clear();
            foreach (PaneView pane in views.Values) pane.ClearAgentQuestions();
            if (connectionRun != null || pendingConnections.Count != 0) FailPendingConnectionChecks("本机连接进程已中断。可以重新检测。" + suffix);
            paneConnectionRuns.Clear();
            recoveryInputs.Clear();
            foreach (string paneId in liveTurns.Keys.Concat(pendingFollowups).Distinct().ToArray())
            {
                PaneView pane = FindPaneById(paneId);
                if (pane != null)
                {
                    ChatInput retryInput = pane.FinishStream(false);
                    pane.SetBusy(false);
                    pane.SetActivity("连接中断", "AttentionBrush");
                    pane.FinishRunStatus(false, false, "本机连接已中断" + suffix);
                    Append(pane, "本机连接已中断。下一次发送会重新连接。" + suffix, "连接状态", false, retry: retryInput);
                }
                CollaborationExchange item = LastExchange(paneId);
                if (item != null && (item.Status == "running" || item.Status == "sending")) item.Status = "failed";
            }
            liveTurns.Clear();
            pendingFollowups.Clear();
            paneLivePhases.Clear();
            asyncJobByPane.Clear();
            activeAsyncJobsCount = 0;
            mainManualWaiting = false;
            waitingPeerCount = 0;
            UpdateConnectButton();
            SetStatus("本机 Agent 连接已中断" + suffix);
            Persist();
        }
    }
}
