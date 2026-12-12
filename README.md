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

### 在 Agent 回复时发送消息

在当前窗格按 **Enter** 或点击**排队**，消息会在本轮结束后按顺序发送。**Shift+Enter** 换行。每个窗格最多排队 12 条，点击**停止**也会取消排队中的消息。

Codex 正在回复时，可以点击**立即插话**或按 **Ctrl+Enter**，把这条纯文字消息送入当前回合。先前排队的消息保持原顺序。带附件的消息和其他 CLI 窗格只支持排队。如果当前回合拒绝插话，消息会自动排队。如果连接异常导致无法确认是否送达，Baton 会提示你核对，避免重复发送。

### 编辑消息和重新生成回答

点击窗格中最近一条可编辑消息下方的铅笔，原对话会保留在屏幕上。点击**取消编辑**或在输入框按 **Esc** 可退出，恢复编辑前的草稿。点击**发送修改**后，Baton 会用修改后的消息替换原消息及后文，在新会话中接续此前的对话。如果会移除多条回答，Baton 会先请你确认。编辑不会撤销已经执行的操作。

点击回答下方**复制**右侧的转圈图标可重新生成回答。普通回答会重发原提问和附件。对于自动唤醒和找不到原提问的旧回答，Baton 会让 Agent 根据已有对话重写该回答。原回答会保留。

### 让主控接续你和副 Agent 的讨论

打开主控窗格菜单，选择**等待副 Agent 完成**。如果副 Agent 都已空闲，主控会立即开始一次审阅。主控优先接收新结果和待同步的问答。没有新内容时，它会回顾打开的副窗格中的近期问答。如果没有副窗格或可读取的问答，它会根据主控已有的对话继续处理。

还有任务在运行或排队时，主控会等它们结束后一起审阅。后台任务自动唤醒主控时只会附带尚未同步的问答。仅切换窗格或向主控发消息不会触发同步。

同步内容包括直接输入和通过 `@` 发送的用户提问，以及对应的最终回复。思考、进展、工具调用和附件内容都不随问答发送。超长的新问答沿用任务汇总的长度限制，Baton 会尝试保存完整文本并附上路径。手动回顾历史时优先保留最近的问答。

你也可以让主控「查看我和测试窗格前几轮的讨论」。主控可以用 `read_agent_history` 按名称或 ID 查阅当前对话中已打开的副窗格，默认读取最近 10 组问答，可向前翻页。读取不会启动副 Agent，也不会改变待同步状态。

升级到 1.2 后，恢复的主控会话会在下次发言或被唤醒时收到工具说明，成功后不再重复。旧聊天只读取能对应到用户提问的最终回复。早期版本中无法区分来源的派发消息和无法配对的排队消息会跳过。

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
