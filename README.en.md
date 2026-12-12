# Baton

[简体中文](./README.md) · English

**A multi-agent coding workspace for Windows.**

Give one task to a lead agent. It delegates work according to your model policy, runs peers in parallel, and brings their results back into the conversation. Peer agents can work in separate Git worktrees so you can review each diff and decide what to merge.

[Download for Windows](https://github.com/jiusHZH/Baton/releases/latest) · [Quick start](#quick-start) · [Common workflows](#common-workflows) · [Development and contributing](#development-and-contributing)

## Workspace views

### Split view

![Baton split workspace with the lead conversation on the left and implementation and testing peers on the right](./docs/images/baton-workspace.png)

*Example conversation in the Chinese UI. The lead assigns CSV export implementation and testing to two peers and retains their worktrees for review.*

### Node canvas

![Baton node canvas with the Antigravity lead linked to two peer panes and a minimap in the lower-right corner](./docs/images/baton-node-canvas.png)

*Arrange and zoom panes on the canvas. Connections show task status, and the minimap helps you locate panes.*

## Features

- **Parallel collaboration** — The lead can start peer agents as needed, dispatch tasks asynchronously, and pick up their results when they arrive. You can also add a pane and use `@` in the composer to send a task directly.
- **Model policy** — Configure the default model, reasoning effort, approval mode, and priority for each harness. Choose which agents the lead can start on its own.
- **Isolated edits and review** — Create Git worktrees for peers, review per-file diffs, then merge or clean up. Panes awaiting merge can release their agent process while remaining available for review.
- **Local and remote agents** — Use agents on Windows, WSL2, and remote Linux in one conversation. Browse and select remote project folders over SSH.
- **Split and canvas views** — Switch between a lead-and-peer split view and a zoomable canvas to follow conversations, pane status, and task progress.

## Quick start

Download the Windows ZIP from [GitHub Releases](https://github.com/jiusHZH/Baton/releases/latest), extract it, and open `Baton.exe`.

### Requirements

- 64-bit Windows 10 or 11 with .NET Framework 4.8 and [Node.js](https://nodejs.org/) 20 or later.
- Install and authenticate each agent CLI in the environment where it will run. For local sessions, make the CLI available on `PATH` or in a supported installation location.
- Install Git where you will create worktrees. For SSH, install the OpenSSH client on Windows and provide Bash and the agent CLI on the remote host. Remote collaboration tools also need `node` on the remote host and SSH reverse forwarding.

| Supported harness | Entry point used by Baton |
| --- | --- |
| [OpenAI Codex](https://github.com/openai/codex) | `codex app-server` |
| [Google Antigravity](https://antigravity.google/docs/ide/extensions/acp/) | `agy acp` |
| [CodeBuddy CLI (WorkBuddy)](https://www.codebuddy.ai/docs/cli/README) | `codebuddy --acp` |
| [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) | `dsh --profile acp` |

### Build from source

Clone the repository or download and extract the source archive. From the repository root, run the following in Windows PowerShell.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
.\bin\Baton.exe
```

With Windows interop enabled in WSL2, you can also run `bash ./scripts/build-wsl.sh` and then open `bin/Baton.exe` in Windows. The first build downloads and caches the Markdown rendering dependencies.

### Start your first task

1. Create a conversation and pick a lead agent.
2. Choose a local project directory from the **Project** (`项目`) menu. For a general chat, you can start right away.
3. Enter a task that can be split up. For example, “Implement CSV export for reports. Assign implementation and testing to separate peers, and keep their worktrees for review.”
4. Read the lead’s summary in the main conversation. Click a dispatch card to jump to the pane that received the task.

## Common workflows

### Send a message while an agent is replying

Press **Enter** or click **Queue** (`排队`) in the current pane to send messages in order after the active turn. **Shift+Enter** adds a newline. Each pane holds up to 12 queued messages. **Stop** also cancels queued messages.

While Codex is replying, click **Steer now** (`立即插话`) or press **Ctrl+Enter** to send a text message into the active turn. Earlier queued messages keep their order. Attachments and other CLI panes use the queue. If the turn rejects the message, Baton queues it. If a connection error leaves delivery uncertain, Baton asks you to check before resending.

### Edit a message or regenerate a reply

Click the pencil under your latest editable message. The conversation stays visible. Click **Cancel edit** (`取消编辑`) or press **Esc** in the composer to restore your previous draft. **Send changes** (`发送修改`) replaces the message and everything after it in that pane, starting a fresh session with the preceding conversation. Baton asks for confirmation if this would remove multiple replies. Editing leaves previously executed actions in place.

Click the circular arrow to the right of **Copy** to regenerate a reply. Baton resends the original question and attachments when available. For wake reports and older replies without a matching question, it asks the agent to rewrite the answer using the existing conversation. The original reply stays visible.

### Bring the lead up to date on a peer discussion

Open the lead pane menu and choose **Wait for peers to finish** (`等待副 Agent 完成`). If all peers are idle, the lead starts a review immediately. It uses new results and pending exchanges first. If nothing is pending, it revisits recent exchanges in open peer panes. If there are no peers or available exchanges, it continues from its own conversation.

If tasks are running or queued, the lead waits for them to finish. Automatic background wakes include only pending exchanges. Switching panes or sending a normal message to the lead does not trigger a sync.

The lead receives your questions and the corresponding final replies, including messages sent using `@`. Baton skips reasoning, progress updates, tool calls, and attachment contents. New exchanges share the task report’s size limits. When possible, Baton saves the full text and includes a path to it. Manual history reviews prioritize recent exchanges.

You can also ask the lead to review your earlier discussion with a peer. The lead can call `read_agent_history` with the name or ID of an open peer pane in this conversation. It reads the latest 10 exchanges by default and can page back. Reading leaves the peer idle and preserves pending syncs.

After upgrading to 1.2, a resumed lead session gets the tool instructions on its next turn or wake. A successful turn acknowledges the update. Older chats include only final replies that can be matched to user questions. Baton skips ambiguous dispatches and queued messages it cannot pair.

### Configure the model policy

Open **Model Policy** (`模型策略`) in the toolbar to set whether the lead can start peers automatically and how many can run at once. Select a harness to configure its priority, preferred model, and approval mode.

![Baton Model Policy dialog showing automatic peer settings, the concurrency limit, and model and approval preferences for one harness](./docs/images/baton-model-policy.png)

### Choose a project folder over SSH

1. Open **SSH / WSL** and pick a host from your SSH configuration or enter `user@host`. Use an SSH configuration that supports batch-mode login.
2. Click **Browse…** (`浏览…`), navigate to a folder, and click **Select current folder** (`选择当前文件夹`). When the path is empty, the picker starts in the remote home directory.
3. Test the connection and save. Switch a pane to SSH / WSL from its runtime menu. In a new conversation, you can also choose **Save and apply to all panes** (`保存并应用到全部窗格`).

![Baton remote folder picker with the current path, child directories, and the button for selecting the current folder](./docs/images/baton-ssh-folders.png)

### Review and merge a worktree

Enable automatic worktrees for peer coding tasks in **Model Policy**, or create one with the **Isolate** (`隔离`) button on a peer pane. When the task is finished, click the branch name on the peer’s toolbar. Select a file to inspect its diff, then choose **Merge only** (`仅合并`) or **Merge and clean up** (`合并并清理`).

![Baton Worktree review window with changed files on the left, a selected file diff on the right, and merge and cleanup controls below](./docs/images/baton-worktree-review.png)

## Approvals and local data

| Approval mode | Behavior |
| --- | --- |
| **Ask me** (`由我审批`) | Local rules allow eligible read-only operations and edits inside an isolated worktree. You confirm the remaining approval requests. |
| **Auto approve** (`自动审批`) | Uses the harness’s native auto-approval mode when available. Otherwise, the harness’s default policy applies. |
| **No approval** (`无需审批`) | Grants approval requests that the agent sends to Baton. |

Conversation history and preferences are stored in `%LocalAppData%\Baton\`. Baton connects to agents through their `app-server` or ACP interfaces. The collaboration MCP service listens on the local loopback address and requires a token. SSH sessions can reach it through a reverse tunnel.

## Development and contributing

Use Node.js to run the bridge tests.

```powershell
node --test tests/AgentBridge.test.cjs
```

The Windows UI and bridge are in [src](./src). Build and packaging scripts are in [scripts](./scripts). When reporting an issue, include your Windows version, the harness and runtime environment, and steps to reproduce it.

## Acknowledgments and license

Baton was inspired by [MillerKing0702/RelayPane](https://github.com/MillerKing0702/RelayPane). It is licensed under the [MIT License](./LICENSE).
