# Baton

> 面向 Windows + WSL2 的原生多 Agent 协作与动态编排桌面工作台（基于 MIT 开源项目 [RelayPane](https://github.com/MillerKing0702/RelayPane) 深度二次开发）。

用一个高智商**主控 Agent**统一对话与决策，按你定好的模型偏好、优先级和额度策略，通过各家官方原生本地协议（`app-server` / `ACP`）按需拉起多个**副 Agent**并行协作、隔离修改与审阅合并。

---

## 核心特性

### 1. 聚焦 4 大原生 Harness（零反代、纯官方协议）
直接调用本机或远端已安装的官方 CLI 二进制，走官方公开的本地编辑器集成协议（stdin/stdout JSON-RPC），**不截获账号凭据、不转发网络请求**：

| Harness | 协议入口 | 典型定位（默认可改） |
| --- | --- | --- |
| **Codex** | `codex app-server` | P1 最高优先 · 高难技术探索、后端工程实践 |
| **Antigravity** | `agy acp` | P2 中坚主力 · 架构分析、评审与日常主控编排 |
| **CodeBuddy (WorkBuddy)** | `codebuddy --acp` | P3 重活苦力 · 高配额消耗的批量/重复任务 |
| **DeepSeek Harness (DSH)** | `dsh --profile acp` | P4 仅点名启用 · API 计价，默认禁止主动拉起 |

### 2. 主控动态编排与个性化模型策略（`🎯 模型策略`）
- **无需手动预开空窗格**：主控 Agent 内置本机 MCP 协作工具（`list_agents` / `spawn_agent` / `dispatch_agent` / `ask_agent` / `close_agent`），按需动态拉起副窗格，完工后自动收起空闲窗格。
- **异步派发与事件驱动唤醒**：`dispatch_agent` 立即返回任务 ID，主控回合结束后副 Agent 继续执行。Baton 按批处理完成、失败和取消事件。主控忙碌时，结果留在待投递队列。只有归属当前回合的正文、思考和工具进展会重置 30 分钟静默计时，等待审批时暂停计时。
- **长结果落盘**：唤醒消息在 100,000 字符预算内为正文和说明分配长度。超出单项预算的完整正文在原子写入成功后提供路径。SSH/WSL 写入失败时，唤醒消息会注明备份仅可从宿主读取，或者明确报告落盘失败。
- **自定义模型说明**：支持在弹窗中为每个 Harness 自定义优先级、默认模型（支持模糊匹配）、默认推理/思考强度、默认审批模式以及给主 Agent 看的自然语言定位说明。
- **委派与拉起策略**：主控根据任务复杂度、专业化和并行收益决定是否委派。关闭「允许主动拉起」的模型需要用户在本轮明确点名。可选拉起前确认，活跃副窗格上限默认 5，可设为 1～8。

### 3. 同种 Harness 并发多开 + Git Worktree 文件隔离
- **自由并发**：主副 Agent 可以使用同一类 Harness。每个工作区最多 9 个窗格（1 主 + 8 副）。
- **Git Worktree 隔离与按需单文件 Diff 审阅**：主窗格使用当前工作区。启用自动隔离后，为代码任务新拉起的副窗格默认在 `.baton-worktrees/` 使用独立分支和目录。审阅采用左右双栏 Master-Detail 视图，基于 `git diff --numstat` 展示每文件精确 `+N / -M`，点击左侧文件可按需拉取单文件 Diff。合并及清理期间，同窗格暂缓派发。
- **双轨上下文交接与 Worktree 泊车**：主动切入 Worktree 且原会话存活时，先请原 Agent 借热缓存亲笔生成结构化《交接单》；主控收起带 Worktree 的空闲副窗格时，Baton 关闭 CLI 并释放活跃槽位，保留窗格供审阅。原会话恢复失败时，用户可在确认后在原 Worktree 中新建会话，自动将完整对话无损归档为本地文件并将路径与核心摘要交给新会话承接。

### 4. Windows + WSL2 / SSH 混合协作
- **原生 SSH / WSL 支持**：通过 Windows OpenSSH（`ssh -T`）连接 WSL2 或远程 Linux 主机上的 Harness，自动识别 `~/.ssh/config`（含 `Include` 与系统级 `ssh_config`）中已配置的主机别名，同时完整保留手动自定义 Host / 端口配置；自动建立 `-R` 反向本地隧道让远端主控同样无缝调用本机 MCP 协作。
- **智能工作区继承与项目自动发现**：副窗格默认继承主窗格工作区，也支持单窗格独立切换本机目录或 WSL 路径；SSH 配置中的「浏览…」可逐级选择远端文件夹；自动从历史对话与 Codex `thread/list` 聚合常用项目清单；派活时自动区分 `chat`（日常问答）与 `project`（项目工程）路由。

### 5. 三档审批权限 + 实时状态/模型/额度观测
- **三档审批模式（零隐性模型调用）**：
  - `由我审批`：先经过本地透明安全规则（Fast Path）——无副作用只读探查命令、工作区内只读访问以及 Git Worktree 隔离目录内的文件编辑自动放行并记录审计日志；其余一切敏感或越界操作一律直接弹窗由你亲自确认，**绝不产生任何隐性主控模型调用**；
  - `自动审批`：启用各 Harness 自带的原生自动审批档位；
  - `无需审批`：全自动放行。
- **启动自动连接与实时遥测**：打开软件、切换对话或新增窗格时，后台连接非泊车窗格并保存最近一次模型与额度快照。界面展示模型、思考强度、Codex 额度、DeepSeek API 余额和工具进度。
- **现代分屏与 ComfyUI 式可缩放节点画布**：支持「节点画布 / 主副分屏」双视图一键无缝切换。在节点画布中支持点阵网格、平滑平移与 `Ctrl+滚轮` 缩放、整行顶栏拖拽移动与四角四边全向幽灵框缩放尺寸、单卡折叠摘要态、底部浮动 HUD、右下角导航小地图，以及自动按上下左右相对位置动态路由的流光贝塞尔协作连线；配备全套线性矢量图标、非阻塞 Toast 通知、现代原生目录选择与深色/浅色/跟随系统主题。

---

## 环境要求

- **操作系统**：Windows 10 / 11（64 位，内置 .NET Framework 4.8）
- **运行时**：[Node.js](https://nodejs.org/) 20 及以上（建议 22+）
- **可选组件**：
  - Git for Windows（用于 Git Worktree 隔离与 Diff 审阅）
  - Windows OpenSSH 客户端 `ssh.exe`（用于 WSL2 / SSH 远端协作，建议提前配置 `~/.ssh/config` 密钥免密登录）
- **Agent CLI**（按需安装并提前在终端完成各自一次官方登录授权）：
  - Codex CLI / Codex Desktop（`codex`）
  - Antigravity CLI（`agy`）
  - CodeBuddy CLI（`@tencent-ai/codebuddy-code`，运行 `codebuddy` 完成一次授权登录）
  - DeepSeek Harness CLI（`@deepseek-ai/dsh`）

---

## 快速构建与运行

在项目根目录打开 PowerShell：

```powershell
# 1. 运行自动化单元测试（Node.js 内置 test runner）
node --test tests/AgentBridge.test.cjs

# 2. 编译生成单文件 Windows 桌面程序 bin/Baton.exe
powershell -NoProfile -ExecutionPolicy Bypass -File Build.ps1

# 3. 启动程序
.\bin\Baton.exe
```

在 WSL2 中也可以直接通过 Windows Interop 编译到同目录下的 `bin/Baton.exe`：

```bash
./scripts/build-wsl.sh
```

> 首次编译时 `scripts/RestoreMarkdown.ps1` 会自动拉取并缓存 Markdig Markdown 渲染依赖到 `bin/markdown/`。运行数据与会话历史保存在 `%LocalAppData%\Baton\`（首次启动时若存在旧版 `%LocalAppData%\RelayPaneCustom\history.json` 会自动兼容迁移），与原版 RelayPane 完全隔离。

---

## 项目结构

```text
Baton/
├── Build.ps1                      # .NET 4.8 WPF 一键编译脚本（嵌入桥接脚本与资源）
├── assets/
│   ├── Baton.ico                  # 蓝色系多尺寸应用图标
│   └── deepseek.png               # 透明底 DeepSeek 图标资源
├── docs/
│   └── MarkdownNotices.txt        # Markdig 第三方开源声明
├── scripts/
│   ├── build-wsl.sh               # WSL2 下直连 Windows csc.exe 的一键编译脚本
│   ├── RestoreMarkdown.ps1        # Markdig 依赖拉取与 SHA-256 校验脚本
│   └── Package-Windows.ps1        # Windows 发行打包脚本
├── src/
│   ├── AgentBridge.cjs            # Node.js 协议桥接、MCP 编排服务、Worktree 与 SSH 引擎
│   ├── Preview.xaml / Preview.cs  # 主窗口布局、主题系统与全局快捷键
│   ├── Pane.xaml / PaneView.cs    # 单窗格 UI、遥测状态条与流式消息视图
│   ├── SplitWorkspace.cs          # 可拖拽分屏 / 网格布局引擎（GridSplitter）
│   ├── ChatLive.cs                # 桥接通信、自动连接、动态拉起/收起与 Worktree 联动
│   ├── OrchestratorPolicyDialog.cs# 模型策略与主控调度设置弹窗
│   ├── SshConfigDiscovery.cs      # 自动识别 ~/.ssh/config 与系统 OpenSSH 主机配置
│   ├── SshConfigDialog.cs         # SSH / WSL 远程配置与连通性测试弹窗
│   ├── WorktreeDiffDialog.cs      # Git Worktree Diff 审阅、合并与清理弹窗
│   ├── StateStore.cs              # 本地 JSON 持久化状态与策略模型
│   └── ...                        # 审批菜单、原生图标提取、Markdown 渲染等模块
└── tests/
    └── AgentBridge.test.cjs       # 桥接协议、并发、Worktree、SSH、审批与编排单测
```

---

## 安全与合规说明

- 内部 MCP HTTP Broker 仅监听 `127.0.0.1` 随机端口并使用每实例随机高熵 Bearer Token 鉴权，不对外暴露服务。
- 错误日志输出会自动脱敏隐藏形如 `Bearer ...`、`sk-...`、`eyJ...` 的凭据片段。
- 仅通过各工具公开支持的原生本地协议通信，请遵守各服务商的使用条款并合理控制同账号并发频率。

---

## 致谢与开源协议

本项目基于 [MillerKing0702/RelayPane](https://github.com/MillerKing0702/RelayPane) 二次开发，沿用 [MIT License](./LICENSE)。
