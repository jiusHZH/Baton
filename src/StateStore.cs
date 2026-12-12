using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CollaborationChatPreview
{
    internal enum ThemeChoice { System, Light, Dark }
    internal enum AgentKind { None, Codex, Antigravity, Dsh, WorkBuddy }
    internal enum PanePlacement { Auto, Left, Right, Top, Bottom }

    [DataContract]
    internal sealed class SshConfig
    {
        [DataMember(EmitDefaultValue = false)] public string Host;
        [DataMember(EmitDefaultValue = false)] public string Port;
        [DataMember(EmitDefaultValue = false)] public string Directory;
        [DataMember(EmitDefaultValue = false)] public bool DefaultForNewPanes;

        public bool IsConfigured
        {
            get { return !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Directory); }
        }

        public SshConfig Clone()
        {
            return new SshConfig
            {
                Host = Host,
                Port = Port,
                Directory = Directory,
                DefaultForNewPanes = DefaultForNewPanes
            };
        }
    }

    [DataContract]
    internal sealed class SessionBinding
    {
        [DataMember] public string Host;
        [DataMember(EmitDefaultValue = false)] public string Port;
        [DataMember] public string Directory;
    }

    [DataContract]
    internal sealed class KnownProject
    {
        [DataMember] public string Name;
        [DataMember] public string Path;
        [DataMember(EmitDefaultValue = false)] public bool UseSsh;
        [DataMember(EmitDefaultValue = false)] public string SshHost;
        [DataMember(EmitDefaultValue = false)] public string Source;
        [DataMember(EmitDefaultValue = false)] public long UpdatedAt;
    }

    [DataContract]
    internal sealed class AgentRolePreference
    {
        [DataMember] public AgentKind Agent;
        [DataMember] public bool AllowAutoSpawn;
        [DataMember] public int Priority;
        [DataMember(EmitDefaultValue = false)] public string DefaultModel;
        [DataMember(EmitDefaultValue = false)] public string DefaultEffort;
        [DataMember(EmitDefaultValue = false)] public string DefaultApproval;
        [DataMember(EmitDefaultValue = false)] public string Description;

        public AgentRolePreference Clone()
        {
            return new AgentRolePreference
            {
                Agent = Agent,
                AllowAutoSpawn = AllowAutoSpawn,
                Priority = Priority,
                DefaultModel = DefaultModel,
                DefaultEffort = DefaultEffort,
                DefaultApproval = DefaultApproval,
                Description = Description
            };
        }
    }

    [DataContract]
    internal sealed class OrchestratorPolicy
    {
        [DataMember] public bool AutoSpawnEnabled = true;
        [DataMember] public bool ConfirmBeforeSpawn;
        [DataMember] public bool AutoWorktreeForPeers = true;
        [DataMember] public int MaxAutoPeers = 5;
        [DataMember(EmitDefaultValue = false)] public string GlobalGuidance;
        [DataMember(EmitDefaultValue = false)] public List<AgentRolePreference> Roles;

        public static OrchestratorPolicy CreateDefault()
        {
            return new OrchestratorPolicy
            {
                AutoSpawnEnabled = true,
                ConfirmBeforeSpawn = false,
                AutoWorktreeForPeers = true,
                MaxAutoPeers = 5,
                GlobalGuidance =
                    "根据任务复杂度、专业化与并行收益自主决定独自处理或委派副 Agent；每次委派均消耗对应配额并受槽位限制，优先按模型特长与优先级选用。" +
                    "重型或并行子任务优先通过 dispatch_agent 异步派发，短平快交互可用 ask_agent。" +
                    "同线续作或返工修改可复用原窗格；需要独立审稿、盲测核验或对抗性复核时，应新开干净窗格以隔离上下文。" +
                    "严禁主动选用或拉起标记为“禁止主动选择/仅用户明确点名”的模型。",
                Roles = new List<AgentRolePreference>
                {
                    new AgentRolePreference
                    {
                        Agent = AgentKind.Codex,
                        AllowAutoSpawn = true,
                        Priority = 1,
                        DefaultModel = "GPT 6.2 sol",
                        DefaultEffort = "high",
                        DefaultApproval = "manual",
                        Description = "适合进行技术探索、后端工程实践等需要高超技术能力的活。默认选用 GPT 6.2 sol 模型，推理程度按需调到高或者极高，选择优先度最高。"
                    },
                    new AgentRolePreference
                    {
                        Agent = AgentKind.Antigravity,
                        AllowAutoSpawn = true,
                        Priority = 2,
                        DefaultModel = "hydrogen",
                        DefaultEffort = "high",
                        DefaultApproval = "manual",
                        Description = "默认选用 hydrogen 模型，推理程度调为高，定位位于 Workbuddy 与 Codex 之间。"
                    },
                    new AgentRolePreference
                    {
                        Agent = AgentKind.WorkBuddy,
                        AllowAutoSpawn = true,
                        Priority = 3,
                        DefaultModel = "GLM 5.3 flash",
                        DefaultEffort = "high",
                        DefaultApproval = "manual",
                        Description = "默认使用 GLM 5.3 flash 模型，推理程度为高。一般适用于脏活累活，不需要很强的推理能力，但是需要跑掉较多配额的那种重活。"
                    },
                    new AgentRolePreference
                    {
                        Agent = AgentKind.Dsh,
                        AllowAutoSpawn = false,
                        Priority = 4,
                        DefaultModel = "DeepSeek-V4.1 flash",
                        DefaultEffort = "high",
                        DefaultApproval = "manual",
                        Description = "默认选择 DeepSeek-V4.1 flash 模型，思考程度调为高。这是最不优先选择的模型，不要主动选择它，除非用户明确指出，因为它用的是 API 计价。"
                    }
                }
            };
        }

        public OrchestratorPolicy Clone()
        {
            var copy = new OrchestratorPolicy
            {
                AutoSpawnEnabled = AutoSpawnEnabled,
                ConfirmBeforeSpawn = ConfirmBeforeSpawn,
                AutoWorktreeForPeers = AutoWorktreeForPeers,
                MaxAutoPeers = MaxAutoPeers,
                GlobalGuidance = GlobalGuidance,
                Roles = Roles == null ? new List<AgentRolePreference>() : Roles.Select(r => r.Clone()).ToList()
            };
            copy.EnsureNormalized();
            return copy;
        }

        public AgentRolePreference RoleFor(AgentKind agent)
        {
            EnsureNormalized();
            return Roles.FirstOrDefault(r => r.Agent == agent);
        }

        public void EnsureNormalized()
        {
            var defaults = CreateDefault();
            if (MaxAutoPeers < 1) MaxAutoPeers = 1;
            if (MaxAutoPeers > 8) MaxAutoPeers = 8;
            if (GlobalGuidance == null) GlobalGuidance = defaults.GlobalGuidance;
            // Update stored copies of the old default while preserving user-authored guidance.
            else if (GlobalGuidance.Replace("兵种", "模型") == defaults.GlobalGuidance) GlobalGuidance = defaults.GlobalGuidance;
            if (Roles == null) Roles = new List<AgentRolePreference>();
            else Roles.RemoveAll(role => role == null);
            foreach (AgentRolePreference fallback in defaults.Roles)
            {
                AgentRolePreference existing = Roles.FirstOrDefault(r => r.Agent == fallback.Agent);
                if (existing == null)
                {
                    Roles.Add(fallback.Clone());
                }
                else
                {
                    if (existing.Priority < 1 || existing.Priority > 4) existing.Priority = fallback.Priority;
                    if (string.IsNullOrWhiteSpace(existing.DefaultApproval)) existing.DefaultApproval = fallback.DefaultApproval;
                    if (existing.Description == null) existing.Description = fallback.Description;
                }
            }
            Roles = Roles.Where(r => r.Agent != AgentKind.None)
                .GroupBy(r => r.Agent)
                .Select(g => g.First())
                .OrderBy(r => r.Priority)
                .ThenBy(r => (int)r.Agent)
                .ToList();
        }
    }

    [DataContract]
    internal sealed class ChatState
    {
        [DataMember] public ThemeChoice Theme;
        [DataMember] public List<Conversation> Conversations = new List<Conversation>();
        [DataMember(EmitDefaultValue = false)] public string ActiveConversationId;
        [DataMember(EmitDefaultValue = false)] public List<AgentLaunchSettings> Launchers;
        [DataMember(EmitDefaultValue = false)] public SshConfig DefaultSsh;
        [DataMember(EmitDefaultValue = false)] public List<KnownProject> DiscoveredProjects;
        [DataMember(EmitDefaultValue = false)] public OrchestratorPolicy Orchestrator;
    }

    [DataContract]
    internal sealed class Conversation
    {
        [DataMember] public string Id;
        [DataMember] public string Title;
        [DataMember] public DateTime UpdatedAt;
        [DataMember(EmitDefaultValue = false)] public List<ChatMessage> Messages;
        [DataMember(EmitDefaultValue = false)] public List<ChatPane> Panes;
        [DataMember(EmitDefaultValue = false)] public string ProjectDirectory;
        [DataMember(EmitDefaultValue = false)] public SshConfig Ssh;
        [DataMember(EmitDefaultValue = false)] public string LayoutMode;
        [DataMember(EmitDefaultValue = false)] public CanvasViewportState CanvasViewport;
        [DataMember(EmitDefaultValue = false)] public string RosterNotice;
        [DataMember(EmitDefaultValue = false)] public DateTime? ArchivedAt;
        [DataMember(EmitDefaultValue = false)] public List<CollaborationExchange> Exchanges;
    }

    [DataContract]
    internal sealed class CanvasViewportState
    {
        [DataMember(EmitDefaultValue = false)] public double Zoom;
        [DataMember(EmitDefaultValue = false)] public double OffsetX;
        [DataMember(EmitDefaultValue = false)] public double OffsetY;
        [DataMember(EmitDefaultValue = false)] public bool HideGrid;
        [DataMember(EmitDefaultValue = false)] public bool ShowMinimap;
    }

    [DataContract]
    internal sealed class CanvasNodeState
    {
        [DataMember] public double X;
        [DataMember] public double Y;
        [DataMember] public double Width;
        [DataMember] public double Height;
        [DataMember(EmitDefaultValue = false)] public int ZIndex;
        [DataMember(EmitDefaultValue = false)] public string ViewMode;
    }

    [DataContract]
    internal sealed class AgentLaunchSettings
    {
        [DataMember] public AgentKind Agent;
        [DataMember] public string Path;
        [DataMember(EmitDefaultValue = false)] public string Distribution;
    }

    [DataContract]
    internal sealed class ChatPane
    {
        [DataMember(EmitDefaultValue = false)] public string Id;
        [DataMember(EmitDefaultValue = false)] public string DisplayName;
        [DataMember] public AgentKind Agent;
        [DataMember] public bool IsMain;
        [DataMember] public bool IsClosed;
        [DataMember(EmitDefaultValue = false)] public PanePlacement Placement;
        [DataMember(EmitDefaultValue = false)] public bool UseSsh;
        [DataMember(EmitDefaultValue = false)] public string WorkingDirectory;
        [DataMember(EmitDefaultValue = false)] public string WorktreePath;
        [DataMember(EmitDefaultValue = false)] public string WorktreeBranch;
        [DataMember(EmitDefaultValue = false)] public string WorktreeBaseDir;
        [DataMember(EmitDefaultValue = false)] public bool WorktreeParked;
        [DataMember(EmitDefaultValue = false)] public CanvasNodeState CanvasNode;
        [DataMember(EmitDefaultValue = false)] public string PendingContextHandoff;
        [DataMember(EmitDefaultValue = false)] public ChatMessage EditDraft;
        public int EditIndex
        {
            get
            {
                if (EditDraft == null) return -1;
                // After a restart the serialized draft is a copy of the original message.
                return Messages.FindLastIndex(m => m == EditDraft || (m.CanEdit && m.CreatedAt == EditDraft.CreatedAt && m.Text == EditDraft.Text));
            }
        }
        [DataMember(EmitDefaultValue = false)] public string SessionId;
        [DataMember(EmitDefaultValue = false)] public SessionBinding SessionBinding;
        [DataMember(EmitDefaultValue = false)] public string MainCapabilityVersion;
        [DataMember(EmitDefaultValue = false)] public Dictionary<string, string> Preferences;
        [DataMember(EmitDefaultValue = false)] public string SettingsCaption;
        [DataMember(EmitDefaultValue = false)] public string LastQuotaSummary;
        [DataMember(EmitDefaultValue = false)] public string LastQuotaDetail;
        [DataMember(EmitDefaultValue = false)] public string LastQuotaLevel;
        [DataMember] public List<ChatMessage> Messages = new List<ChatMessage>();

        public bool HasWorktree
        {
            get { return !string.IsNullOrWhiteSpace(WorktreePath) && !string.IsNullOrWhiteSpace(WorktreeBranch); }
        }
    }

    [DataContract]
    internal sealed class ChatMessage
    {
        [DataMember] public bool FromUser;
        [DataMember] public string Text;
        [DataMember] public DateTime CreatedAt;
        [DataMember(EmitDefaultValue = false)] public string Speaker;
        [DataMember(EmitDefaultValue = false)] public string Kind;
        [DataMember(EmitDefaultValue = false)] public bool IsFinalReply;
        [DataMember(EmitDefaultValue = false)] public bool Acknowledged;
        [DataMember(EmitDefaultValue = false)] public string TargetPaneId;
        [DataMember(EmitDefaultValue = false)] public string DispatchId;
        [DataMember(EmitDefaultValue = false)] public string ImageId;
        [DataMember(EmitDefaultValue = false)] public string ImageAlt;
        // Null in older replies. Empty when a new reply has no prompt to resend.
        [DataMember(EmitDefaultValue = false)] public string RetryText;
        // Pending peer Q&A reuses RetryText and Text. Only accepted in-turn follow-ups need extra text.
        [DataMember(EmitDefaultValue = false)] public string PendingDialogRun;
        [DataMember(EmitDefaultValue = false)] public string[] PendingDialogSteers;
        [DataMember(EmitDefaultValue = false)] public bool PeerDialogDelivered;
        [DataMember(EmitDefaultValue = false)] public ChatAttachment[] Attachments;
        [DataMember(EmitDefaultValue = false)] public ChatAttachment[] RetryAttachments;

        public bool CanEdit
        {
            get
            {
                return FromUser && string.IsNullOrEmpty(DispatchId) && string.IsNullOrEmpty(TargetPaneId)
                    && Speaker != "你 · 未发送" && (!string.IsNullOrWhiteSpace(Text) || (Attachments != null && Attachments.Length != 0));
            }
        }

        public string EffectiveKind
        {
            get
            {
                if (!string.IsNullOrEmpty(Kind)) return Kind;
                if (FromUser) return "user";
                // Early transcripts only recorded the speaker.
                string sp = Speaker ?? "";
                if (sp == "协作工具" || sp == "协作工具 · 自动唤醒" || sp == "连接状态" || sp == "审批记录" ||
                    sp == "主 Agent 审批" || sp == "安全规则") return "system";
                if (sp.EndsWith(" · 进展", StringComparison.Ordinal)) return "progress";
                if (sp.Contains(" → ")) return "dispatch";
                return "assistant";
            }
        }

        public bool HasReplyActions
        {
            get
            {
                return !FromUser && string.IsNullOrEmpty(ImageId) && string.IsNullOrEmpty(TargetPaneId)
                    && !string.IsNullOrWhiteSpace(Text) && (IsFinalReply || EffectiveKind == "assistant" || RetryText != null);
            }
        }
    }

    [DataContract]
    internal sealed class CollaborationExchange
    {
        [DataMember] public string Id;
        [DataMember] public AgentKind Target;
        [DataMember(EmitDefaultValue = false)] public string TargetPaneId;
        [DataMember] public string Status;
    }

    internal sealed class StateStore
    {
        private readonly string directory;
        private readonly string statePath;
        private readonly string mutexName;

        public string ImageDirectory { get { return Path.Combine(directory, "images"); } }
        public string AttachmentDirectory { get { return Path.Combine(directory, "attachments"); } }

        public StateStore(string directory)
        {
            this.directory = directory;
            statePath = Path.Combine(directory, "history.json");
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(statePath).ToLowerInvariant()));
                var sb = new StringBuilder("Local\\BatonState_");
                for (int i = 0; i < 12; i++) sb.Append(hash[i].ToString("x2"));
                mutexName = sb.ToString();
            }
        }

        public ChatState Load()
        {
            string warning;
            bool blocked;
            return Load(out warning, out blocked);
        }

        public ChatState Load(out string warning, out bool loadBlocked)
        {
            warning = null;
            loadBlocked = false;

            bool primaryIoBlocked;
            bool primarySalvaged;
            ChatState primary = Read(statePath, out primaryIoBlocked, out primarySalvaged);
            if (primary != null)
            {
                if (primarySalvaged)
                {
                    QuarantineCorruptCopy(statePath);
                    warning = "检测到 history.json 中存在部分损坏的对话记录，已跳过异常条目并保留损坏备份。";
                }
                return primary;
            }

            bool bakIoBlocked;
            bool bakSalvaged;
            string bakPath = statePath + ".bak";
            ChatState backup = Read(bakPath, out bakIoBlocked, out bakSalvaged);
            if (backup != null)
            {
                if (File.Exists(statePath)) QuarantineCorruptCopy(statePath);
                warning = bakSalvaged
                    ? "主历史文件无法读取，已从备份文件恢复可用对话并隔离损坏副本。"
                    : "主历史文件无法读取，已从备份文件恢复。";
                return backup;
            }

            bool existingFile = File.Exists(statePath) || File.Exists(bakPath);
            if (primaryIoBlocked || bakIoBlocked || existingFile)
            {
                if (existingFile && !primaryIoBlocked && !bakIoBlocked)
                {
                    QuarantineCorruptCopy(statePath);
                    warning = "历史文件已损坏且无法恢复，已保留损坏备份并重置为空状态。";
                }
                else if (primaryIoBlocked || bakIoBlocked)
                {
                    loadBlocked = true;
                    warning = "无法读取本地历史文件（可能被占用或权限不足），本次运行不会覆盖磁盘文件。";
                }
            }

            return new ChatState
            {
                Orchestrator = OrchestratorPolicy.CreateDefault()
            };
        }

        private void QuarantineCorruptCopy(string sourcePath)
        {
            try
            {
                if (!File.Exists(sourcePath)) return;
                string copyPath = Path.Combine(directory, "history.corrupt." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                File.Copy(sourcePath, copyPath, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool NormalizePanes(Conversation conversation)
        {
            if (conversation.Messages != null) conversation.Messages.RemoveAll(message => message == null);
            if (conversation.Exchanges != null)
            {
                conversation.Exchanges.RemoveAll(exchange => exchange == null);
                foreach (CollaborationExchange ex in conversation.Exchanges)
                    if (string.IsNullOrWhiteSpace(ex.TargetPaneId) && ex.Target != AgentKind.None)
                        ex.TargetPaneId = ex.Target.ToString();
            }
            if (conversation.Panes == null || conversation.Panes.Count == 0) return true;
            conversation.Panes.RemoveAll(pane => pane == null);
            if (conversation.Panes.Count(pane => pane.IsMain) != 1 ||
                conversation.Panes.Any(pane => pane.IsMain && pane.IsClosed)) return false;

            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ChatPane pane in conversation.Panes)
                if (!string.IsNullOrWhiteSpace(pane.Id) && !usedIds.Add(pane.Id)) return false;
            foreach (ChatPane pane in conversation.Panes)
            {
                if (pane.Messages == null) pane.Messages = new List<ChatMessage>();
                else pane.Messages.RemoveAll(message => message == null);
                if (string.IsNullOrWhiteSpace(pane.Id))
                {
                    string baseId = pane.Agent == AgentKind.None ? "main" : pane.Agent.ToString();
                    string candidate = baseId;
                    int suffix = 2;
                    while (usedIds.Contains(candidate)) { candidate = baseId + "-" + suffix; suffix++; }
                    pane.Id = candidate;
                    usedIds.Add(candidate);
                }
            }
            return true;
        }

        private static ChatState Read(string path, out bool ioBlocked, out bool salvaged)
        {
            ioBlocked = false;
            salvaged = false;
            if (!File.Exists(path)) return null;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var state = (ChatState)new DataContractJsonSerializer(typeof(ChatState)).ReadObject(stream);
                        if (state == null || state.Conversations == null) return null;
                        int originalCount = state.Conversations.Count;
                        state.Conversations.RemoveAll(conversation => conversation == null);
                        if (state.Conversations.Count != originalCount) salvaged = true;

                        var valid = new List<Conversation>(state.Conversations.Count);
                        var conversationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (Conversation conversation in state.Conversations)
                        {
                            Guid id;
                            if (!Guid.TryParseExact(conversation.Id, "N", out id) || id.ToString("N") != conversation.Id
                                || !conversationIds.Add(conversation.Id)
                                || !NormalizePanes(conversation))
                            {
                                salvaged = true;
                                continue;
                            }
                            valid.Add(conversation);
                        }
                        if (originalCount > 0 && valid.Count == 0) return null;
                        state.Conversations = valid;
                        if (state.Launchers != null) state.Launchers.RemoveAll(launcher => launcher == null);
                        if (state.DiscoveredProjects != null) state.DiscoveredProjects.RemoveAll(project => project == null);
                        if (state.Orchestrator == null) state.Orchestrator = OrchestratorPolicy.CreateDefault();
                        else state.Orchestrator.EnsureNormalized();
                        return state;
                    }
                }
                catch (FileNotFoundException) { return null; }
                catch (DirectoryNotFoundException) { return null; }
                catch (IOException)
                {
                    if (attempt < 2) { Thread.Sleep(60); continue; }
                    ioBlocked = true;
                    return null;
                }
                catch (UnauthorizedAccessException)
                {
                    ioBlocked = true;
                    return null;
                }
                catch (SerializationException) { return null; }
                catch (System.Xml.XmlException) { return null; }
            }
            return null;
        }

        public byte[] Serialize(ChatState state)
        {
            using (var ms = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(ChatState)).WriteObject(ms, state);
                return ms.ToArray();
            }
        }

        public void WriteAtomically(byte[] serialized)
        {
            Directory.CreateDirectory(directory);
            string temporaryPath = statePath + "." + Process.GetCurrentProcess().Id + "." + Guid.NewGuid().ToString("N") + ".tmp";
            bool acquired = false;
            using (var mutex = new Mutex(false, mutexName))
            {
                try
                {
                    try { acquired = mutex.WaitOne(5000); }
                    catch (AbandonedMutexException) { acquired = true; }

                    using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(serialized, 0, serialized.Length);
                        stream.Flush(true);
                    }

                    if (File.Exists(statePath))
                        File.Replace(temporaryPath, statePath, statePath + ".bak", true);
                    else
                        File.Move(temporaryPath, statePath);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                    {
                        try { File.Delete(temporaryPath); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); }
                        catch (ApplicationException) { }
                    }
                }
            }
        }

        public void Save(ChatState state)
        {
            WriteAtomically(Serialize(state));
        }
    }
}
