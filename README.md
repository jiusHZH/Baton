# Baton

> 面向 Windows + WSL2 的原生多 Agent 协作与动态编排桌面工作台（基于 MIT 开源项目 [RelayPane](https://github.com/MillerKing0702/RelayPane) 深度二次开发）。

用一个高智商**主控 Agent**统一对话与决策，按你定好的兵种偏好、优先级和额度策略，通过各家官方原生本地协议（`app-server` / `ACP`）按需拉起多个**副 Agent**并行协作、隔离修改与审阅合并。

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

### 2. 主控动态编排与个性化兵种策略（`🎯 兵种策略`）
- **无需手动预开空窗格**：主控 Agent 内置本机 MCP 协作工具（`list_agents` / `spawn_agent` / `dispatch_agent` / `ask_agent` / `close_agent`），按需动态拉起副窗格，完工后自动收起空闲窗格。
- **异步并发派活 + 零空耗事件驱动唤醒**：长任务或多窗格并发任务可通过 `dispatch_agent` 毫秒级异步派发，主控派完即休眠（等待期 **0 额度消耗**，彻底免疫 MCP 工具超时，且主控回合结束不再连坐终止后台副 Agent）；副 Agent 全部完工、出错或触发宿主侧兜底看门狗（默认 15 分钟）时，Baton 宿主自动汇总结果并精准唤醒主控继续审阅。
- **用户自定义兵种说明书**：支持在弹窗中为每个 Harness 自定义优先级、默认模型（支持模糊匹配）、默认推理/思考强度、默认审批模式以及给主 Agent 看的自然语言定位说明。
- **反凑数与防偷跑硬门禁**：
  - 提示词明确禁止主控“为了让空闲副窗格有活干”而强行拆任务；
  - 取消勾选「允许主动拉起」的兵种（默认如 DeepSeek API）在后端有代码级硬拦截——除非你在本轮对话明确点名，否则主控无法擅自拉起；
  - 可选开启「拉起前弹窗确认」与最大并发副窗格数上限（1–5）。

### 3. 同种 Harness 并发多开 + Git Worktree 文件隔离
- **自由并发**：支持主副 Agent 选择同一类 Harness（例如 1 个主 Antigravity + 多个副 Antigravity / Codex，最多 6 个并发窗格）。
- **Git Worktree 隔离与 Diff 审阅**：可一键（或由主控在代码任务时自动）为并发副窗格在 `.baton-worktrees/` 创建独立 Git 分支与工作目录，彻底避免多个 Agent 修改同一文件打架；内置红绿 Diff 审阅、一键合并与分支清理弹窗，未合并的 Worktree 窗格不会被主控误关。

### 4. Windows + WSL2 / SSH 混合协作
- **原生 SSH / WSL 支持**：通过 Windows OpenSSH（`ssh -T`）连接 WSL2 或远程 Linux 主机上的 Harness，自动识别 `~/.ssh/config`（含 `Include` 与系统级 `ssh_config`）中已配置的主机别名，同时完整保留手动自定义 Host / 端口配置；自动建立 `-R` 反向本地隧道让远端主控同样无缝调用本机 MCP 协作。
- **智能工作区继承与项目自动发现**：副窗格默认继承主窗格工作区，也支持单窗格独立切换本机目录或 WSL 路径；自动从历史对话与 Codex `thread/list` 聚合常用项目清单；派活时自动区分 `chat`（日常问答）与 `project`（项目工程）路由。

### 5. 三档审批权限 + 实时状态/模型/额度观测
- **三档审批模式**：
  - `由我审批`：主控敏感操作弹窗由你确认；副 Agent 敏感操作转交主控独立只读审阅（超时/异常自动降级弹窗兜底）；
  - `自动审批`：启用各 Harness 自带的原生自动审批档位；
  - `无需审批`：全自动放行。
- **启动自动连接与实时遥测**：打开软件、切对话或新增窗格时自动在后台静默连接并持久化最近一次模型与额度快照；实时展示当前模型、思考强度、Codex 5h/7d 窗口余量、DeepSeek API 余额（配置 `DEEPSEEK_API_KEY` 时）、工具调用步数与计时器。
- **现代分屏与 ComfyUI 式可缩放节点画布**：支持「节点画布 / 主副分屏 / 均分网格」三视图一键无缝切换。在节点画布中支持点阵网格、平滑平移与 `Ctrl+滚轮` 缩放、主/副卡片自由拖拽与幽灵框缩放尺寸、单卡折叠摘要态、底部浮动 HUD、右下角导航小地图，以及实时反映运行/异步/审批/回传/Worktree 状态的动态流光贝塞尔连线；配备全套线性矢量图标、非阻塞 Toast 通知、现代原生目录选择与深色/浅色/跟随系统主题。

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
│   ├── OrchestratorPolicyDialog.cs# 个性化兵种偏好与动态调度策略弹窗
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
