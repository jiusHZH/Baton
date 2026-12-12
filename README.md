# Baton

简体中文 · [English](./README.en.md)

**面向 Windows 的多 Agent 编程工作台。**

在一个对话里交给主控 Agent 一项任务，由它按你的模型策略分工、并行派发并汇总结果。副 Agent 可以使用独立的 Git Worktree，你可以逐个查看差异，再决定如何合并。

[下载 Windows 版](https://github.com/jiusHZH/Baton/releases/latest) · [快速开始](#快速开始) · [常用操作](#常用操作) · [开发与贡献](#开发与贡献)

## 工作区预览

### 分屏对话

![Baton 分屏工作区，左侧是主控会话，右侧是分别负责实现和测试的副 Agent](./docs/images/baton-workspace.png)

*示例会话中，主控把 CSV 导出的实现和测试交给两个副 Agent，并保留各自的 Worktree 供审阅。*

### 节点画布

![Baton 节点画布，主控 Antigravity 通过任务连线连接两个副窗格，右下角显示小地图](./docs/images/baton-node-canvas.png)

*节点画布支持自由摆放和缩放窗格。连线显示任务状态，小地图可以用来定位窗格。*

## 功能

- **并行协作** — 主控可以按需启动副 Agent，异步派发任务并在结果就绪后继续处理。也可以添加窗格后，在输入框用 `@` 直接派发。
- **模型策略** — 为每种 Harness 设置默认模型、推理强度、审批模式与调度优先级，并决定主控是否可以主动拉起它。
- **独立修改与审阅** — 为副 Agent 创建 Git Worktree，逐文件查看差异，再合并或清理。待合并的窗格可释放后台进程并保留审阅入口。
- **本机与远端混用** — 在同一个对话中使用 Windows 本机、WSL2 或远端 Linux 上的 Agent。通过 SSH 浏览并选择项目目录。
- **分屏与节点画布** — 在主副分屏和可缩放画布之间切换，查看各窗格的会话、状态和任务进展。

## 快速开始

从 [GitHub Releases](https://github.com/jiusHZH/Baton/releases/latest) 下载 Windows ZIP，解压后双击 `Baton.exe`。

### 环境要求

- Windows 10 或 11（64 位），安装 .NET Framework 4.8 和 [Node.js](https://nodejs.org/) 20 或更新版本。
- 在 Agent 实际运行的环境中安装并登录对应的 CLI。本机启动时，CLI 应能从 `PATH` 或 Baton 支持的安装位置找到。
- 在需要创建 Worktree 的环境中安装 Git。使用 SSH 时，在 Windows 安装 OpenSSH 客户端，在远端准备 Bash 和 Agent CLI。远端 Agent 使用协作工具时，还需要能运行 `node`，并允许 SSH 反向端口转发。

| 支持的 Harness | Baton 使用的入口 |
| --- | --- |
| [OpenAI Codex](https://github.com/openai/codex) | `codex app-server` |
| [Google Antigravity](https://antigravity.google/docs/ide/extensions/acp/) | `agy acp` |
| [CodeBuddy CLI (WorkBuddy)](https://www.codebuddy.ai/docs/zh/cli/installation) | `codebuddy --acp` |
| [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) | `dsh --profile acp` |

### 从源码构建

克隆仓库或下载并解压源码，然后在仓库根目录打开 Windows PowerShell。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
.\bin\Baton.exe
```

也可以在启用了 Windows Interop 的 WSL2 中运行 `bash ./scripts/build-wsl.sh`，然后在 Windows 启动 `bin/Baton.exe`。首次构建会下载并缓存 Markdown 渲染依赖。

### 发起第一个任务

1. 新建对话，选择一个主控 Agent。
2. 在顶部的**项目**菜单选择本机项目目录。日常问答可以直接开始。
3. 输入一个便于拆分的任务，例如「实现报表 CSV 导出，让两个副 Agent 分别负责实现和测试，保留 Worktree 等我审阅」。
4. 在主控会话查看汇总。点击派发卡片可以定位到接收任务的窗格。

## 常用操作

### 让主控接续你和副 Agent 的讨论

和副 Agent 聊完后，打开主控窗格菜单，选择**等待副 Agent 完成**。如果副 Agent 都已空闲，主控会立即收到尚未同步的问答。还有任务在运行或排队时，主控会等它们结束后一起审阅。后台任务自动唤醒主控时，也会带上待同步的问答。仅切换窗格或向主控发消息不会触发同步。

同步范围是当前对话中打开的副窗格，包括直接输入和通过 `@` 发送的用户提问，以及对应的最终回复。已送达的问答会跳过。思考、进展、工具调用和附件内容都不随问答发送。超长对话沿用任务汇总的长度限制，Baton 会尝试保存完整文本并附上路径。

### 配置模型策略

点击顶部的**模型策略**，设置主控是否可以自动拉起副 Agent，以及并发上限。选中一个 Harness，可分别设置它的调度优先级、默认模型和审批模式。

![Baton 模型策略窗口，展示自动拉起规则、并发上限和单个 Harness 的模型与审批配置](./docs/images/baton-model-policy.png)

### 选择 SSH 项目目录

1. 打开 **SSH / WSL**，从 SSH 配置预设中选主机，也可以输入 `user@host`。使用可在批处理模式下登录的 SSH 配置。
2. 点击**浏览…**，逐级进入目录，再点击**选择当前文件夹**。路径留空时，浏览器从远端主目录开始。
3. **测试连接**并保存。通过窗格的运行环境菜单切换到 SSH / WSL，也可以在新对话中选择**保存并应用到全部窗格**。

![Baton 的远端文件夹选择器，展示当前路径、子文件夹列表和确认按钮](./docs/images/baton-ssh-folders.png)

### 审阅并合并 Worktree

在**模型策略**中启用副 Agent 代码任务自动创建 Git Worktree，或通过副窗格的**隔离**按钮手动创建。任务完成后点击副窗格工具栏上的分支名，选择文件查看 Diff，再选择**仅合并**或**合并并清理**。

![Baton Worktree 审阅窗口，左侧列出变更文件，右侧显示选中文件的 Diff，下方是合并和清理操作](./docs/images/baton-worktree-review.png)

## 审批与本地数据

| 审批模式 | 行为 |
| --- | --- |
| **由我审批** | 本地规则放行符合条件的只读操作和隔离 Worktree 内的编辑。其他审批请求由你确认。 |
| **自动审批** | 使用 Harness 提供的自动审批模式。没有原生档位时沿用工具默认规则。 |
| **无需审批** | 放行 Agent 发给 Baton 的审批请求。 |

会话历史和应用设置保存在 `%LocalAppData%\Baton\`。Baton 通过各 Harness 的 `app-server` 或 ACP 协议连接 Agent。协作的 MCP 服务在本机回环地址监听并使用令牌鉴权，SSH 会话可通过反向转发访问它。

## 开发与贡献

使用 Node.js 运行桥接测试。

```powershell
node --test tests/AgentBridge.test.cjs
```

Windows 桌面界面和桥接代码位于 [src](./src)，构建和打包脚本位于 [scripts](./scripts)。报告问题时，请附上 Windows 版本、使用的 Harness、运行环境和复现步骤。

## 致谢与许可证

Baton 的设计灵感来自于 [MillerKing0702/RelayPane](https://github.com/MillerKing0702/RelayPane)。本项目沿用 [MIT License](./LICENSE)。
