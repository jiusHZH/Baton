'use strict';

const assert = require('node:assert/strict');
const { execFileSync, spawn } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const readline = require('node:readline');
const {
    AgentSession,
    Coordinator,
    RpcPeer,
    recipe,
    resolvePaneDirectory,
    resolveTargetPane,
    resolveAgentFamily,
    userExplicitlyMentionedAgent,
    matchChoiceFuzzy,
    normalizeOrchestrator,
    formatOrchestratorGuide,
    worktreeCreate,
    worktreeStatus,
    worktreeFileDiff,
    worktreeMerge,
    worktreeRemove,
    trimIncompleteUtf8,
    isSafeReadOnlyCommand,
    isInternalCollaborationTool,
    formatCodexQuota,
    formatAcpQuota,
    validateSshConfig,
    parseSshConfigText,
    discoverSshConfigHosts,
    parseReviewDecision,
    normalizeApprovalMode,
    evaluateSafeApprovalFastPath,
    spillAsyncJobOutput,
    TOOL_LIST,
    TURN_IDLE_TIMEOUT,
    TURN_MAX_TIMEOUT,
    WAKE_TOTAL_CHAR_BUDGET,
    WAKE_SINGLE_CHAR_LIMIT,
    WAKE_MIN_CHAR_LIMIT,
    PANE_HARD_LIMIT
} = require('../src/AgentBridge.cjs');

function wire(protocol, agent, main) {
    let pending;
    let permission;
    const output = value => process.stdout.write(JSON.stringify({ jsonrpc: '2.0', ...value }) + '\n');
    const sendReply = msg => {
        const session = msg.params.sessionId;
        output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'agent_thought_chunk', content: { type: 'text', text: 'PRIVATE' } } } });
        output({ method: 'session/update', params: { sessionId: 'other-session', update: { sessionUpdate: 'agent_message_chunk', content: { type: 'text', text: 'OTHER' } } } });
        output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'usage_update', used: 12000, size: 128000, cost: 0.025 } } });
        if (msg.params.prompt.at(-1).text === 'split') {
            output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'agent_message_chunk', content: { type: 'text', text: 'Progress only' } } } });
            output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'tool_call', toolCallId: 'read', kind: 'read', title: 'README.md', status: 'in_progress' } } });
            output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'tool_call_update', toolCallId: 'read', status: 'completed' } } });
        }
        output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'agent_message_chunk', messageId: 'answer',
            content: { type: 'text', text: 'OK' } } } });
        if (msg.params.prompt.at(-1).text === 'split') {
            output({ method: 'session/update', params: { sessionId: session, update: { sessionUpdate: 'agent_message_chunk', messageId: 'footer',
                content: { type: 'text', text: 'Final detail' } } } });
        }
        output({ id: msg.id, result: { stopReason: 'end_turn' } });
    };
    readline.createInterface({ input: process.stdin }).on('line', line => {
        const msg = JSON.parse(line);
        const respond = result => output({ id: msg.id, result });
        if (msg.method === 'initialize') respond({ protocolVersion: 1, agentCapabilities: { sessionCapabilities: { resume: {} } } });
        if (msg.method === 'account/read') {
            assert.equal(msg.params.refreshToken, false);
            respond({ account: { type: 'chatgpt', planType: 'plus' }, requiresOpenaiAuth: true });
        }
        if (msg.method === 'account/rateLimits/read') {
            respond({
                rateLimits: {
                    planType: 'plus',
                    primary: { usedPercent: 34, windowMinutes: 300, resetsAt: 1796000000 },
                    secondary: { usedPercent: 12, windowMinutes: 10080, resetsAt: 1796500000 }
                }
            });
        }
        if (msg.method === 'session/new') respond({ sessionId: 'opened' });
        if (msg.method === 'session/resume') respond({});
        if (msg.method === 'thread/start' || msg.method === 'thread/resume') {
            assert.equal(msg.params.sandbox, undefined);
            assert.equal(msg.params.approvalPolicy, 'on-request');
            respond({ thread: { id: 'thread' } });
        }
        if (msg.method === 'thread/inject_items') { respond({}); }
        if (['model/list', 'collaborationMode/list', 'permissionProfile/list'].includes(msg.method)) respond({ data: [] });
        if (msg.method === 'session/prompt') {
            const input = msg.params.prompt.at(-1).text;
            if (input === 'cancel') { pending = msg; return; }
            if (input === 'ask') {
                permission = msg;
                output({ id: 'permission', method: 'session/request_permission', params: { sessionId: msg.params.sessionId,
                    toolCall: { kind: 'execute', title: 'Mock tool' }, options: [{ kind: 'allow_once', optionId: 'once' }, { kind: 'reject_once', optionId: 'no' }] } });
            } else sendReply(msg);
        }
        if (msg.id === 'permission' && !msg.method) {
            assert.equal(msg.result.outcome.optionId, 'once');
            sendReply(permission);
        }
        if (msg.method === 'session/cancel' && pending) output({ id: pending.id, result: { stopReason: 'cancelled' } });
        if (msg.method === 'turn/start' && protocol === 'codex') {
            const input = msg.params.input.at(-1).text;
            respond({ turn: { id: 'turn' } });
            if (input === 'cancel') return;
            if (input === 'malformed') {
                output({ method: 'item/started', params: { threadId: 'thread', turnId: 'turn', item: { type: 'fileChange', changes: [null] } } });
                return;
            }
            if (input === 'large') {
                const full = '甲😀'.repeat(34000);
                for (let i = 0; i < full.length; i += 3000) {
                    output({ method: 'item/agentMessage/delta', params: { threadId: 'thread', turnId: 'turn', itemId: 'large', delta: full.slice(i, i + 3000) } });
                }
                output({ method: 'item/completed', params: { threadId: 'thread', turnId: 'turn', item: { type: 'agentMessage', id: 'large', phase: 'final_answer', text: full } } });
                output({ method: 'turn/completed', params: { threadId: 'thread', turn: { id: 'turn', status: 'completed' } } });
                return;
            }
            output({ method: 'item/reasoning/textDelta', params: { threadId: 'thread', delta: 'PRIVATE' } });
            output({ method: 'item/started', params: { threadId: 'thread', turnId: 'turn', item: { type: 'commandExecution', command: 'git status' } } });
            output({ method: 'thread/tokenUsage/updated', params: { threadId: 'thread', tokenUsage: { inputTokens: 4200, cachedInputTokens: 1200, outputTokens: 800, reasoningOutputTokens: 300 } } });
            if (input === 'split') {
                output({ method: 'item/completed', params: { threadId: 'thread', turnId: 'turn', item: { type: 'agentMessage', id: 'progress', phase: 'commentary', text: 'Progress only' } } });
            }
            output({ method: 'item/agentMessage/delta', params: { threadId: 'thread', turnId: 'turn', itemId: 'message', delta: 'O' } });
            output({ method: 'item/completed', params: { threadId: 'thread', turnId: 'turn', item: { type: 'agentMessage', id: 'message', phase: 'final_answer', text: 'OK' } } });
            output({ method: 'turn/completed', params: { threadId: 'thread', turn: { id: 'turn', status: 'completed' } } });
        }
        if (msg.method === 'turn/interrupt') {
            respond({});
            output({ method: 'turn/completed', params: { threadId: 'thread', turn: { id: 'turn', status: 'interrupted' } } });
        }
    });
}

if (process.argv[2] === 'wire') {
    wire(...process.argv.slice(3));
} else if (process.argv[2] === 'crash') {
    process.stderr.write('fatal: mock auth token expired sk-1234567890abcdef\n');
    process.exit(2);
} else {
    const test = require('node:test');
    const room = {
        id: '12000000000000000000000000000000',
        main: 'codex',
        directory: os.tmpdir(),
        panes: [
            { id: 'codex', agent: 'Codex', name: 'Codex', isMain: true },
            { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: false },
            { id: 'dsh', agent: 'Dsh', name: 'DSH', isMain: false },
            { id: 'workbuddy', agent: 'WorkBuddy', name: 'WorkBuddy', isMain: false }
        ],
        sessionIds: {}
    };

    for (const pane of room.panes) {
        test(`${pane.agent}: native protocol, private thought excluded, liveStatus and telemetry emitted`, async () => {
            const protocol = pane.agent === 'Codex' ? 'codex' : 'acp';
            const events = [];
            const session = new AgentSession(pane, room, (type, value) => { events.push({ type, value }); return true; }, null,
                () => ({ protocol, command: process.execPath, args: [__filename, 'wire', protocol, pane.agent, room.main], cwd: os.tmpdir() }),
                { fetchDeepSeekBalance: async () => ({ ok: true, summary: '余 ¥42.50', lines: ['DeepSeek 余额 (CNY): 总计 ¥42.50'], level: 'ok' }) });
            try {
                await session.connect(protocol === 'codex' ? 'thread' : 'saved-id');
                assert.equal(session.sessionId, protocol === 'codex' ? 'thread' : 'saved-id');
                assert.match(await session.checkConnection(), /已连接/);
                const quota = await session.readQuota();
                if (pane.agent === 'Codex') assert.match(quota.summary, /5h余66%.*7d余88%/);
                if (pane.agent === 'Dsh') assert.match(quota.summary, /余 ¥42.50/);
                assert.equal(await session.prompt(protocol === 'acp' ? 'ask' : 'prompt', undefined, null, { approvalMode: 'bypass' }), 'OK');
                assert.equal(JSON.stringify(events).includes('PRIVATE'), false);
                assert.equal(JSON.stringify(events).includes('OTHER'), false);
                assert.equal(events.some(event => event.type === 'liveStatus' && event.value.phase === 'thinking'), true);
                assert.equal(events.some(event => event.type === 'telemetry'), true);
                assert.equal(await session.prompt('split', undefined, null, { approvalMode: 'bypass' }), protocol === 'acp' ? 'OK\n\nFinal detail' : 'OK');
                assert.equal(events.some(event => event.type === 'liveStatus' && event.value.phase === 'tool' && event.value.toolCount >= 1), true);
                assert.equal(events.filter(event => event.type === 'presentation').at(-1).value.progress, 'Progress only');
                const id = session.sessionId;
                const pending = session.prompt('cancel', undefined, null, { approvalMode: 'bypass' });
                session.stop();
                await assert.rejects(pending, /已停止|未完成/);
                assert.equal(await session.prompt('follow-up', undefined, null, { approvalMode: 'bypass' }), 'OK');
                assert.equal(session.sessionId, id);
            } finally { session.close(); }
        });
    }

    test('same-family concurrent panes (Main Antigravity + Peer Antigravity #2 + Peer Antigravity #3) run in parallel cleanly', async () => {
        const ws = {
            id: '22000000000000000000000000000000',
            main: 'antigravity',
            directory: os.tmpdir(),
            panes: [
                { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                { id: 'antigravity-2', agent: 'Antigravity', name: 'Antigravity #2', isMain: false },
                { id: 'antigravity-3', agent: 'Antigravity', name: 'Antigravity #3', isMain: false }
            ],
            sessionIds: {}
        };
        const calls = [];
        let coordinator;
        coordinator = new Coordinator(() => {}, 'fixture', pane => ({
            async connect() { this.sessionId = pane.id; },
            async prompt(text) {
                calls.push([pane.id, text]);
                if (pane.id === 'antigravity') {
                    const info = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'list_agents', {}));
                    assert.deepEqual(info.agents.map(a => a.name), ['Antigravity #2', 'Antigravity #3']);
                    const [r1, r2] = await Promise.all([
                        coordinator.tool(ws.id, 'antigravity', 'ask_agent', { agent: 'Antigravity #2', message: 'task A', task_type: 'project' }),
                        coordinator.tool(ws.id, 'antigravity', 'ask_agent', { agent: 'Antigravity#3', message: 'task B', task_type: 'chat' })
                    ]);
                    assert.equal(r1, 'reply-antigravity-2');
                    assert.equal(r2, 'reply-antigravity-3');
                    return 'all concurrent done';
                }
                await new Promise(r => setTimeout(r, 15));
                return 'reply-' + pane.id;
            },
            close() {}
        }));
        await coordinator.fromUser({ workspace: ws, id: 'concurrent1', pane: 'antigravity', text: 'fan out' });
        assert.equal(calls.filter(([id]) => id === 'antigravity-2').length, 1);
        assert.equal(calls.filter(([id]) => id === 'antigravity-3').length, 1);
    });

    test('read_agent_history reads a page for the active lead without running or acknowledging the peer', async t => {
        const schema = TOOL_LIST.find(tool => tool.name === 'read_agent_history');
        assert.equal(schema?.annotations.readOnlyHint, true);
        assert.deepEqual(schema.inputSchema.required, ['agent']);
        assert.equal(isInternalCollaborationTool({ name: 'mcp__local_collaboration__read_agent_history' }, true), true);
        assert.equal(isInternalCollaborationTool({ name: 'mcp__local_collaboration__read_agent_history' }, false), false);
        const events = [];
        const coordinator = new Coordinator(e => events.push(e), 'fixture');
        t.after(() => coordinator.close());
        const current = coordinator.room(room);
        current.turns.set(room.main, { id: 'lead-turn', replies: 0 });
        current.turns.set('dsh', { id: 'peer-turn' });
        const read = args => coordinator.tool(room.id, room.main, 'read_agent_history', args);
        await assert.rejects(coordinator.tool(room.id, 'dsh', 'read_agent_history', { agent: 'workbuddy' }), /主 Agent/);
        for (const args of [{ agent: room.main }, { agent: 'absent' }, { agent: 'dsh', limit: 0 },
            { agent: 'dsh', limit: 51 }, { agent: 'dsh', cursor: '-1' }]) await assert.rejects(read(args));
        assert.equal(events.length, 0);
        const pending = read({ agent: 'DSH', limit: 2 });
        const request = events.at(-1);
        assert.equal(request.type, 'peerHistoryRequest');
        assert.equal(request.workspace, room.id);
        assert.equal(request.pane, 'dsh');
        assert.equal(request.run, 'lead-turn');
        assert.equal(request.limit, 2);
        const result = { ...request, type: 'peerHistoryResult', ok: true, text: 'WRONG' };
        coordinator.peerHistoryResult({ ...result, workspace: 'other' });
        coordinator.peerHistoryResult({ ...result, run: 'stale' });
        coordinator.peerHistoryResult({ ...result, pane: 'workbuddy' });
        coordinator.peerHistoryResult({ ...result, text: 'earlier question and conclusion', nextCursor: '4:0' });
        const page = JSON.parse(await pending);
        assert.equal(page.paneId, 'dsh');
        assert.equal(page.history, 'earlier question and conclusion');
        const earlier = read({ agent: page.paneId, cursor: page.nextCursor });
        const second = events.at(-1);
        assert.equal(second.cursor, '4:0');
        coordinator.peerHistoryResult({ ...second, ok: true, text: '' });
        assert.equal(JSON.parse(await earlier).nextCursor, null);
        assert.deepEqual(events.map(e => e.type), ['peerHistoryRequest', 'peerHistoryRequest']);
        assert.equal(current.turns.get(room.main).replies, 0);
        assert.equal(current.sessions.size, 0);
    });

    test('history requests reject ambiguous targets and stop with the main turn', async t => {
        const events = [];
        const coordinator = new Coordinator(e => events.push(e), 'fixture');
        t.after(() => coordinator.close());
        const current = coordinator.room({ ...room, panes: [...room.panes,
            { id: 'p1', name: 'Review', agent: 'Codex' }, { id: 'p2', name: 'Review', agent: 'Codex' }] });
        current.turns.set(room.main, { id: 'lead', replies: 0 });
        const read = agent => coordinator.tool(room.id, room.main, 'read_agent_history', { agent });
        await assert.rejects(read('Review'), /list_agents/);
        const result = read('p2');
        coordinator.stop({ workspace: room.id, pane: room.main });
        await assert.rejects(result, /已停止/);
        assert.equal(events.filter(e => e.type === 'peerHistoryRequest').length, 1);
    });

    test('list_agents reports each open pane’s selected model and observes native model changes', async () => {
        const ws = { ...room, main: 'antigravity' };
        const coordinator = new Coordinator(() => {}, 'fixture');
        const activeRoom = coordinator.room(ws);
        activeRoom.turns.set(ws.main, { cancelled: false });
        const list = async () => {
            const result = JSON.parse(await coordinator.tool(ws.id, ws.main, 'list_agents', {}));
            return Object.fromEntries(result.agents.map(pane => [pane.id, pane]));
        };

        const buddy = new AgentSession(room.panes[3], activeRoom, () => {}, null, () => ({ protocol: 'acp' }));
        buddy.sessionId = 'buddy-session';
        buddy.rememberAcpSettings({
            models: {
                currentModelId: 'glm-flash',
                availableModels: [{ modelId: 'glm-flash', name: 'GLM Flash' }]
            }
        });
        activeRoom.sessions.set('workbuddy', buddy);
        assert.equal((await list()).workbuddy.model, 'GLM Flash');

        buddy.event('session/update', {
            sessionId: buddy.sessionId,
            update: {
                sessionUpdate: 'config_option_update',
                configOptions: [{
                    id: 'native-model', category: 'model', type: 'select', currentValue: 'kimi-k3.1-pro',
                    options: [{ value: 'kimi-k3.1-pro', name: 'Kimi K3.1 Pro' }]
                }]
            }
        });
        const selected = (await list()).workbuddy;
        assert.equal(selected.model, 'Kimi K3.1 Pro');
        assert.equal(selected.modelId, 'kimi-k3.1-pro');
        assert.equal(selected.modelSource, 'session');

        const codex = new AgentSession(room.panes[0], activeRoom, () => {}, null, () => ({ protocol: 'codex' }));
        codex.sessionId = 'codex-session';
        codex.codexDefaults = { model: 'gpt-sol' };
        codex.catalog = { models: [{ model: 'gpt-sol', displayName: 'GPT Sol' }] };
        activeRoom.sessions.set('codex', codex);
        assert.equal((await list()).codex.model, 'GPT Sol');
    });

    test('list_agents distinguishes an offline pane’s explicit model from unresolved defaults', async () => {
        const ws = {
            ...room,
            preferences: { workbuddy: { model: 'kimi-k3.1-pro' }, dsh: { modelHint: 'DeepSeek V4.1 Flash' } }
        };
        const coordinator = new Coordinator(() => {}, 'fixture');
        const activeRoom = coordinator.room(ws);
        activeRoom.turns.set(ws.main, { cancelled: false });
        const { agents } = JSON.parse(await coordinator.tool(ws.id, ws.main, 'list_agents', {}));
        const configured = agents.find(pane => pane.id === 'workbuddy');
        assert.equal(configured.model, 'kimi-k3.1-pro');
        assert.equal(configured.modelId, 'kimi-k3.1-pro');
        assert.equal(configured.modelSource, 'configured');
        for (const id of ['dsh', 'antigravity']) {
            const unknown = agents.find(pane => pane.id === id);
            assert.equal(unknown.model, null);
            assert.equal(unknown.modelId, null);
            assert.equal(unknown.modelSource, null);
        }
        assert.equal(activeRoom.sessions.size, 0);
    });

    test('Git worktree lifecycle: create -> edit -> status/diff -> merge -> remove on real temp repo', async () => {
        const root = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-wt-e2e-'));
        const repoDir = path.join(root, 'demo-repo');
        fs.mkdirSync(repoDir, { recursive: true });
        try {
            execFileSync('git', ['init'], { cwd: repoDir, stdio: 'ignore' });
            execFileSync('git', ['config', 'user.name', 'Test'], { cwd: repoDir, stdio: 'ignore' });
            execFileSync('git', ['config', 'user.email', 'test@local'], { cwd: repoDir, stdio: 'ignore' });
            fs.writeFileSync(path.join(repoDir, 'app.txt'), 'line 1\n');
            execFileSync('git', ['add', '.'], { cwd: repoDir, stdio: 'ignore' });
            execFileSync('git', ['commit', '-m', 'init'], { cwd: repoDir, stdio: 'ignore' });

            const created = await worktreeCreate(repoDir, 'codex-2', 'Codex', null);
            assert.ok(fs.existsSync(created.worktreePath));
            assert.match(created.branch, /^baton\/codex-codex-2-/);

            // Modify file in isolated worktree; main repo remains untouched
            fs.writeFileSync(path.join(created.worktreePath, 'app.txt'), 'line 1\nline 2 from worktree\n');
            fs.writeFileSync(path.join(created.worktreePath, 'new.txt'), 'brand new\n');
            assert.equal(fs.readFileSync(path.join(repoDir, 'app.txt'), 'utf8'), 'line 1\n');

            const status = await worktreeStatus(created.worktreePath, null);
            assert.equal(status.fileCount, 2);
            assert.match(status.diff, /\+line 2 from worktree/);
            assert.match(status.diff, /new\.txt/);

            const merged = await worktreeMerge(created.baseDir, created.worktreePath, created.branch, null);
            assert.equal(merged.ok, true);
            assert.equal(fs.readFileSync(path.join(repoDir, 'app.txt'), 'utf8').replace(/\r\n/g, '\n'), 'line 1\nline 2 from worktree\n');
            assert.equal(fs.readFileSync(path.join(repoDir, 'new.txt'), 'utf8').replace(/\r\n/g, '\n'), 'brand new\n');

            const removed = await worktreeRemove(created.baseDir, created.worktreePath, created.branch, null);
            assert.equal(removed.ok, true);
            assert.equal(fs.existsSync(created.worktreePath), false);
        } finally {
            fs.rmSync(root, { recursive: true, force: true });
        }
    });

    test('SSH validation rejects injection and builds safe remote + reverse-tunnel MCP recipes', () => {
        assert.deepEqual(validateSshConfig({ host: 'wsl', port: '2222', directory: '/home/zihenghe/proj' }),
            { host: 'wsl', port: 2222, directory: '/home/zihenghe/proj' });
        assert.throws(() => validateSshConfig({ host: '-oProxyCommand=bad', directory: '/tmp' }), /主机名无效/);
        assert.throws(() => validateSshConfig({ host: 'wsl;rm -rf /', directory: '/tmp' }), /主机名无效/);
        assert.throws(() => validateSshConfig({ host: 'wsl', directory: 'C:\\proj' }), /Linux 绝对路径/);
        assert.throws(() => validateSshConfig({ host: 'wsl', port: '99999', directory: '/tmp' }), /端口/);

        const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-ssh-test-'));
        const endpoint = path.join(tmpDir, 'endpoint.json');
        fs.writeFileSync(endpoint, JSON.stringify({ port: 43210, token: 'tok123456' }));
        const prevSsh = process.env.COLLAB_SSH;
        try {
            process.env.COLLAB_SSH = process.execPath;
            const ws = {
                directory: tmpDir,
                main: 'antigravity',
                ssh: { host: 'wsl-ubuntu', port: '2222', directory: "/home/zihenghe/my'proj" },
                panes: [
                    { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true, useSsh: true },
                    { id: 'codex-2', agent: 'Codex', name: 'Codex #2', isMain: false, useSsh: true, worktreePath: '/home/zihenghe/.baton-worktrees/proj-codex-2' }
                ]
            };
            const peerCodex = recipe(ws.panes[1], ws, null);
            assert.equal(peerCodex.remote, true);
            assert.equal(peerCodex.agentDirectory, '/home/zihenghe/.baton-worktrees/proj-codex-2');
            assert.equal(peerCodex.args.includes('-R'), false);

            const mainAgy = recipe(ws.panes[0], ws, { name: 'local_collaboration', endpoint, room: room.id, source: 'antigravity' });
            assert.equal(mainAgy.remote, true);
            assert.ok(mainAgy.args.includes('ExitOnForwardFailure=yes'));
            const rIdx = mainAgy.args.indexOf('-R');
            assert.ok(rIdx >= 0);
            const tunnelSpec = mainAgy.args[rIdx + 1];
            const tunnelMatch = /^127\.0\.0\.1:(\d+):127\.0\.0\.1:43210$/.exec(tunnelSpec);
            assert.ok(tunnelMatch);
            assert.ok(mainAgy.remoteMcp && mainAgy.remoteMcp.command === 'node');
            assert.ok(Array.isArray(mainAgy.remoteMcp.env));
            const portEnv = mainAgy.remoteMcp.env.find(e => e.name === 'BATON_MCP_PORT');
            const tokenEnv = mainAgy.remoteMcp.env.find(e => e.name === 'BATON_MCP_TOKEN');
            assert.equal(portEnv?.value, tunnelMatch[1]);
            assert.equal(tokenEnv?.value, 'tok123456');
            assert.equal(mainAgy.args.at(-1).includes('tok123456'), false);
        } finally {
            if (prevSsh === undefined) delete process.env.COLLAB_SSH; else process.env.COLLAB_SSH = prevSsh;
            fs.rmSync(tmpDir, { recursive: true, force: true });
        }
    });

    test('3-mode approval: safe fast-path allows read-only & in-worktree edits transparently, escalates everything else directly to user with zero hidden AI calls', async () => {
        const events = [];
        let reviewerSpawned = false;
        let userApprovalCount = 0;
        let peerAllowedResults = [];
        const wtDir = path.join(os.tmpdir(), 'baton-fastpath-wt');

        const ws = {
            id: '33000000000000000000000000000000',
            main: 'antigravity',
            directory: os.tmpdir(),
            panes: [
                { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                { id: 'codex', agent: 'Codex', name: 'Codex', isMain: false, worktreePath: wtDir, worktreeBranch: 'baton/codex-wt' }
            ],
            preferences: { antigravity: { approval: 'manual' }, codex: { approval: 'manual' } },
            sessionIds: {}
        };

        let coordinator;
        coordinator = new Coordinator(event => {
            events.push(event);
            if (event.type === 'approval') {
                userApprovalCount++;
                coordinator.approvalDecision(event.id, event.pane === 'codex' && event.kind === 'edit');
            }
        }, 'fixture', (pane, workspace, observer, mcp, resolver, extras) => {
            if (extras?.reviewerMode) reviewerSpawned = true;
            return {
                async connect() { this.sessionId = pane.id; },
                async prepareSettings(prefs) { return { approvalMode: normalizeApprovalMode(prefs?.approval) }; },
                async prompt() {
                    if (pane.id === 'antigravity') {
                        const mainDanger = await observer('approval', { kind: 'execute', command: 'rm -rf /tmp/demo', text: 'rm -rf /tmp/demo' });
                        assert.equal(mainDanger, false);
                        await coordinator.tool(ws.id, 'antigravity', 'ask_agent', { agent: 'Codex', message: 'step1' });
                        return 'main done';
                    }
                    // 1. Safe read-only command -> fast-path allow (no user prompt)
                    peerAllowedResults.push(await observer('approval', { kind: 'execute', command: 'git status', text: 'git status' }));
                    // 2. Chained command with && -> must NOT hit fast-path -> user prompt (denied)
                    peerAllowedResults.push(await observer('approval', { kind: 'execute', command: 'git status && rm -rf src', text: 'git status && rm -rf src' }));
                    // 3. Edit strictly inside Worktree -> fast-path allow (no user prompt)
                    peerAllowedResults.push(await observer('approval', { kind: 'edit', paths: [path.join(wtDir, 'src', 'app.js')], text: 'edit src/app.js' }));
                    // 4. Edit escaping outside Worktree -> must NOT hit fast-path -> user prompt (allowed by fixture)
                    peerAllowedResults.push(await observer('approval', { kind: 'edit', paths: [path.join(wtDir, '..', 'outside.js')], text: 'edit ../outside.js' }));
                    // 5. Delete action -> must NOT hit fast-path -> user prompt (denied)
                    peerAllowedResults.push(await observer('approval', { kind: 'delete', paths: [path.join(wtDir, 'src', 'app.js')], text: 'delete src/app.js' }));
                    return 'peer done';
                },
                close() {}
            };
        });

        await coordinator.fromUser({ workspace: ws, id: 'run1', pane: 'antigravity', text: 'test approvals' });
        assert.equal(reviewerSpawned, false, 'must never spawn hidden AI reviewer session');
        assert.deepEqual(peerAllowedResults, [true, false, true, true, false]);
        // User prompted for: main rm -rf (1) + peer chained cmd (1) + peer outside edit (1) + peer delete (1) = 4
        assert.equal(userApprovalCount, 4);
        const fastLogs = events.filter(e => e.type === 'approvalLog' && e.fastPath === true);
        assert.equal(fastLogs.length, 2);
        assert.equal(fastLogs[0].allow, true);
        assert.equal(fastLogs[1].allow, true);
    });

    test('quota formatters, stderr sanitization, and Codex thread/list discovery', async () => {
        const warn = formatCodexQuota({
            rate_limits: { plan_type: 'plus', primary: { used_percent: 85, window_minutes: 300 }, secondary: { used_percent: 40, window_minutes: 10080 } }
        }, { input_tokens: 5000, output_tokens: 1500 });
        assert.equal(warn.level, 'warn');
        assert.match(warn.summary, /5h余15%.*7d余60%/);

        const dsh = formatAcpQuota('Dsh', { used: 14388, size: 65536, cost: 0.0412 }, { ok: true, summary: '余 ¥18.20', lines: ['DeepSeek 余额: ¥18.20'], level: 'ok' });
        assert.equal(dsh.level, 'ok');

        const crashSession = new AgentSession(room.panes[1], room, () => {}, null,
            () => ({ protocol: 'acp', command: process.execPath, args: [__filename, 'crash'], cwd: os.tmpdir() }));
        await assert.rejects(crashSession.connect(), error => {
            assert.match(error.message, /mock auth token expired/);
            assert.match(error.message, /\[已隐藏\]/);
            assert.equal(error.message.includes('sk-1234567890abcdef'), false);
            return true;
        });

        const codexSession = new AgentSession(room.panes[0], room, () => {}, null,
            () => ({ protocol: 'codex', remote: true, sshHost: 'wsl', agentDirectory: '/home/zihenghe/Jobin' }));
        codexSession.peer = {
            closed: false, closing: false,
            async call() {
                return {
                    data: [
                        { id: 't1', cwd: '/home/zihenghe/Jobin', updatedAt: 3000 },
                        { id: 't2', cwd: '/home/zihenghe/.baton-worktrees/Jobin-codex-a1', updatedAt: 9999 }
                    ]
                };
            }
        };
        const discovered = await codexSession.discoverProjects();
        assert.deepEqual(discovered.map(p => p.path), ['/home/zihenghe/Jobin']);
        assert.deepEqual(parseReviewDecision('{"allow": true, "reason": "ok"}'), { allow: true, reason: 'ok' });
        assert.equal(resolvePaneDirectory({ id: 'p2', agent: 'Codex', useSsh: false, worktreePath: 'D:\\wt' }, room), 'D:\\wt');
    });

    test('orchestrator policy defaults, fuzzy model matching, and dynamic spawn/ask/close lifecycle', async () => {
        const policy = normalizeOrchestrator(null);
        assert.equal(policy.autoSpawnEnabled, true);
        assert.deepEqual(policy.roles.map(r => r.agent), ['Codex', 'Antigravity', 'WorkBuddy', 'Dsh']);
        assert.equal(policy.roles.find(r => r.agent === 'Codex').defaultModel, 'GPT 6.2 sol');
        assert.equal(policy.roles.find(r => r.agent === 'WorkBuddy').defaultModel, 'GLM 5.3 flash');
        assert.equal(policy.roles.find(r => r.agent === 'Antigravity').defaultModel, 'hydrogen');
        const dshRole = policy.roles.find(r => r.agent === 'Dsh');
        assert.equal(dshRole.defaultModel, 'DeepSeek-V4.1 flash');
        assert.equal(dshRole.allowAutoSpawn, false);

        assert.equal(resolveAgentFamily('CodeBuddy'), 'WorkBuddy');
        assert.equal(resolveAgentFamily('DeepSeek'), 'Dsh');
        assert.equal(userExplicitlyMentionedAgent('请帮我重构登录模块', 'Dsh'), false);
        assert.equal(userExplicitlyMentionedAgent('请用 DeepSeek 帮我翻译这段文本', 'Dsh'), true);

        const choices = [
            { value: 'gpt-6.2-sol', label: 'GPT 6.2 Sol' },
            { value: 'glm-5.3-flash', label: 'GLM 5.3 Flash' },
            { value: 'gemini-hydrogen', label: 'Hydrogen' },
            { value: 'deepseek-v4.1-flash', label: 'DeepSeek V4.1 Flash' }
        ];
        assert.equal(matchChoiceFuzzy(choices, 'GPT 6.2 sol'), 'gpt-6.2-sol');
        assert.equal(matchChoiceFuzzy(choices, 'GLM 5.3 flash'), 'glm-5.3-flash');
        assert.equal(matchChoiceFuzzy(choices, 'hydrogen'), 'gemini-hydrogen');
        assert.equal(matchChoiceFuzzy(choices, 'DeepSeek-V4.1 flash'), 'deepseek-v4.1-flash');
        assert.equal(matchChoiceFuzzy(choices, 'non-existent-model'), undefined);

        const guide = formatOrchestratorGuide(policy, { main: 'antigravity', panes: [{ id: 'antigravity', agent: 'Antigravity' }] });
        assert.match(guide, /GPT 6\.2 sol/);
        assert.match(guide, /DO NOT auto-spawn/);

        // Dynamic spawn -> ask -> close flow starting with ZERO pre-opened peers
        const events = [];
        const ws = {
            id: '44000000000000000000000000000000',
            main: 'antigravity',
            directory: os.tmpdir(),
            panes: [{ id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true }],
            orchestrator: policy,
            preferences: { antigravity: { approval: 'manual' } },
            sessionIds: {}
        };
        let spawnedCounter = 0;
        let coordinator;
        coordinator = new Coordinator(event => {
            events.push(event);
            if (event.type === 'spawnRequest') {
                spawnedCounter++;
                const newId = `${event.agent.toLowerCase()}-auto-${spawnedCounter}`;
                coordinator.spawnResult({
                    id: event.id,
                    ok: true,
                    pane: {
                        id: newId,
                        agent: event.agent,
                        name: event.role || `${event.agent} #${spawnedCounter}`,
                        isMain: false,
                        useSsh: false,
                        directory: ''
                    }
                });
            } else if (event.type === 'closePaneRequest') {
                coordinator.closePaneResult({ id: event.id, ok: true, text: 'closed ok' });
            }
        }, 'fixture', pane => ({
            async connect() { this.sessionId = pane.id; },
            async prepareSettings(prefs) { return { prefs }; },
            async prompt(text) {
                if (pane.id === 'antigravity') {
                    if (text === '请帮我做后端性能优化') {
                        // 1. Proactively trying to spawn DeepSeek without user mention MUST fail
                        await assert.rejects(
                            coordinator.tool(ws.id, 'antigravity', 'spawn_agent', { agent: 'DeepSeek', reason: '随便试试' }),
                            /禁止主动拉起/
                        );
                        // 2. Spawning Codex (P1, allowed) succeeds with user's default model hint
                        const spawnedRaw = await coordinator.tool(ws.id, 'antigravity', 'spawn_agent', {
                            agent: 'Codex',
                            role: 'Codex · 后端探索',
                            reason: '需要高技术能力进行后端架构优化',
                            effort_hint: 'xhigh'
                        });
                        const spawned = JSON.parse(spawnedRaw);
                        assert.equal(spawned.ok, true);
                        assert.equal(spawned.pane.name, 'Codex · 后端探索');
                        assert.equal(spawned.pane.modelHint, 'GPT 6.2 sol');
                        assert.equal(spawned.pane.effortHint, 'xhigh');

                        // 3. Immediately delegate via ask_agent to the dynamically spawned pane
                        const reply = await coordinator.tool(ws.id, 'antigravity', 'ask_agent', {
                            agent: spawned.pane.name,
                            message: '分析连接池瓶颈',
                            task_type: 'project'
                        });
                        assert.equal(reply, 'codex backend ok');

                        // 4. Close the idle spawned pane cleanly
                        const closed = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'close_agent', {
                            agent: spawned.pane.name,
                            reason: '已完成'
                        }));
                        assert.equal(closed.ok, true);
                        return 'main orchestrated ok';
                    }
                    // Turn 2: User explicitly requests DeepSeek -> allowed (with requireConfirm=true)
                    const dsSpawned = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'spawn_agent', {
                        agent: 'DeepSeek',
                        role: 'DSH · 指定任务',
                        reason: '用户明确点名使用 DeepSeek'
                    }));
                    assert.equal(dsSpawned.ok, true);
                    return 'deepseek explicitly allowed';
                }
                return pane.agent === 'Codex' ? 'codex backend ok' : 'other ok';
            },
            close() {}
        }));

        await coordinator.fromUser({ workspace: ws, id: 'run-orch-1', pane: 'antigravity', text: '请帮我做后端性能优化' });
        const spawnEv1 = events.find(e => e.type === 'spawnRequest' && e.agent === 'Codex');
        assert.ok(spawnEv1);
        assert.equal(spawnEv1.modelHint, 'GPT 6.2 sol');
        assert.equal(spawnEv1.effortHint, 'xhigh');
        assert.equal(spawnEv1.requireConfirm, false);

        await coordinator.fromUser({ workspace: ws, id: 'run-orch-2', pane: 'antigravity', text: '请用 DeepSeek 帮我跑个对照分析' });
        const spawnEv2 = events.find(e => e.type === 'spawnRequest' && e.agent === 'Dsh');
        assert.ok(spawnEv2);
        assert.equal(spawnEv2.requireConfirm, true);
        assert.equal(spawnEv2.modelHint, 'DeepSeek-V4.1 flash');
    });

    test('SSH directory browser lists only child folders and can navigate names with quotes', { skip: process.platform === 'win32' }, async () => {
        const root = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-ssh-folders-'));
        const home = path.join(root, 'home');
        const project = path.join(home, "团队's project");
        fs.mkdirSync(path.join(project, 'src'), { recursive: true });
        fs.mkdirSync(path.join(home, '.hidden'));
        fs.writeFileSync(path.join(home, 'readme.txt'), 'file');
        fs.symlinkSync(project, path.join(home, 'linked folder'));
        const ssh = path.join(root, 'ssh');
        // Run the remote shell command locally against the temporary directory.
        fs.writeFileSync(ssh, '#!/bin/bash\nremote="${!#}"\nexec /bin/bash -c "${remote/#bash -lc /bash --noprofile --norc -c }"\n', { mode: 0o700 });
        const child = spawn(process.execPath, [path.join(__dirname, '../src/AgentBridge.cjs'), path.join(root, 'endpoint.json')], {
            env: { ...process.env, HOME: home, COLLAB_SSH: ssh }, stdio: ['pipe', 'pipe', 'pipe']
        });
        const replies = [];
        const request = (id, directory, directoryOnly = false) => child.stdin.write(JSON.stringify({ type: 'listSshDirectories', id,
            ssh: { host: 'fixture', port: '2222', directory }, directoryOnly }) + '\n');
        const lines = readline.createInterface({ input: child.stdout });
        lines.on('line', line => {
            const packet = JSON.parse(line);
            if (packet.type === 'ready') {
                request('home', '');
                request('project', project);
                request('missing', path.join(home, 'missing'));
                request('verify', project, true);
                request('verify-missing', path.join(home, 'missing'), true);
            } else if (packet.run) {
                replies.push(packet);
                if (replies.length === 5) child.stdin.end('{"type":"shutdown"}\n');
            }
        });
        const timeout = setTimeout(() => child.kill(), 5000);
        try {
            assert.equal(await new Promise(resolve => child.once('close', resolve)), 0);
            const [initial, nested, missing, verified, verifyMissing] =
                ['home', 'project', 'missing', 'verify', 'verify-missing'].map(id => replies.find(packet => packet.run === id));
            assert.deepEqual(initial, { type: 'sshDirectoriesResult', run: 'home', ok: true, directory: home,
                folders: ['.hidden', 'linked folder', "团队's project"] });
            assert.deepEqual(nested, { type: 'sshDirectoriesResult', run: 'project', ok: true, directory: project, folders: ['src'] });
            assert.equal(missing.type, 'sshDirectoriesResult');
            assert.equal(missing.ok, false);
            assert.ok(missing.text);
            assert.deepEqual(verified, { type: 'sshDirectoriesResult', run: 'verify', ok: true, directory: project, folders: [] });
            assert.equal(verifyMissing.ok, false);
        } finally { clearTimeout(timeout); fs.rmSync(root, { recursive: true, force: true }); }
    });

    test('SSH config discovery parses hosts, Include globs, wildcards, and Host * defaults', () => {
        const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-ssh-cfg-'));
        const sshDir = path.join(tmpRoot, '.ssh');
        const extraDir = path.join(sshDir, 'config.d');
        fs.mkdirSync(extraDir, { recursive: true });
        try {
            fs.writeFileSync(path.join(extraDir, 'lab.conf'), [
                '# Included config',
                'Host gpu-box gpu-backup',
                '    HostName=10.10.0.8 # inline comment',
                '    User "researcher"',
                '    ProxyJump bastion',
                ''
            ].join('\n'));
            const mainCfg = path.join(sshDir, 'config');
            fs.writeFileSync(mainCfg, [
                'Include config.d/*.conf',
                '',
                'Host wsl',
                '    HostName 127.0.0.1',
                '    Port 2222',
                '    User zihenghe',
                '',
                'Host *.internal !bad.internal',
                '    User corp',
                '',
                'Host *',
                '    Port 2200',
                '    IdentityFile ~/.ssh/id_ed25519',
                ''
            ].join('\n'));

            const hosts = discoverSshConfigHosts(mainCfg, { HOME: tmpRoot });
            assert.deepEqual(hosts.map(h => h.alias), ['gpu-box', 'gpu-backup', 'wsl']);

            const gpu = hosts.find(h => h.alias === 'gpu-box');
            assert.equal(gpu.hostName, '10.10.0.8');
            assert.equal(gpu.user, 'researcher');
            assert.equal(gpu.port, '2200'); // inherited from Host *
            assert.equal(gpu.proxyJump, 'bastion');
            assert.equal(gpu.identityFile, '~/.ssh/id_ed25519');

            const wsl = hosts.find(h => h.alias === 'wsl');
            assert.equal(wsl.hostName, '127.0.0.1');
            assert.equal(wsl.port, '2222'); // specific Host wins over Host *
            assert.equal(wsl.user, 'zihenghe');

            const parsed = parseSshConfigText('Host prod\n  HostName %h.example.com\n  User deploy\n');
            assert.equal(parsed.length, 1);
            assert.equal(parsed[0].hostName, 'prod.example.com');
            assert.deepEqual(validateSshConfig({ host: 'wsl', directory: '' }, { allowEmptyDirectory: true }),
                { host: 'wsl', port: null, directory: '' });
        } finally {
            fs.rmSync(tmpRoot, { recursive: true, force: true });
        }
    });

    test('bound session switching to Git worktree resets session cleanly and injects one-time context handoff', async () => {
        const events = [];
        const openedDirs = [];
        const prompts = [];
        let closedCount = 0;
        let seq = 0;

        const baseDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-handoff-base-'));
        const wtDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-handoff-wt-'));
        try {
            const ws = {
                id: '55000000000000000000000000000000',
                main: 'antigravity',
                directory: baseDir,
                panes: [{ id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true }],
                preferences: {},
                sessionIds: {},
                contextHandoffs: {}
            };

            const coordinator = new Coordinator(event => events.push(event), 'fixture', (pane, workspace) => {
                const dir = resolvePaneDirectory(pane, workspace);
                return {
                    async connect(oldSessionId) {
                        openedDirs.push({ dir, oldSessionId: oldSessionId || null });
                        this.sessionId = oldSessionId || ('sess-' + (++seq));
                    },
                    async prompt(text) {
                        prompts.push({ dir, text });
                        return 'reply-' + prompts.length;
                    },
                    close() { closedCount++; }
                };
            });

            // Turn 1: main initializes repo in baseDir
            await coordinator.fromUser({ workspace: ws, id: 'turn-1', pane: 'antigravity', text: '先帮我初始化 Git 仓库' });
            ws.sessionIds.antigravity = 'sess-1';
            assert.equal(openedDirs[0].dir, baseDir);
            assert.equal(prompts[0].text, '先帮我初始化 Git 仓库');

            // Switch bound main pane into isolated worktree with handoff summary
            ws.panes[0].worktreePath = wtDir;
            ws.panes[0].worktreeBranch = 'baton/antigravity-main-1234';
            delete ws.sessionIds.antigravity;
            ws.contextHandoffs.antigravity = '[系统上下文交接] 已初始化仓库并切入隔离分支 baton/antigravity-main-1234';
            coordinator.sync(ws);
            assert.equal(closedCount, 1);

            // Turn 2: runs in wtDir with fresh session and injected one-time handoff
            await coordinator.fromUser({ workspace: ws, id: 'turn-2', pane: 'antigravity', text: '现在开始写第一部分代码' });
            assert.equal(openedDirs[1].dir, wtDir);
            assert.equal(openedDirs[1].oldSessionId, null);
            assert.match(prompts[1].text, /系统上下文交接/);
            assert.match(prompts[1].text, /现在开始写第一部分代码/);
            const finish2 = events.find(e => e.type === 'finish' && e.run === 'turn-2');
            assert.equal(finish2.handoffConsumed, true);

            // Turn 3: handoff cleared after consumption; reuses new worktree session without re-injecting
            delete ws.contextHandoffs.antigravity;
            ws.sessionIds.antigravity = 'sess-2';
            await coordinator.fromUser({ workspace: ws, id: 'turn-3', pane: 'antigravity', text: '继续完善测试' });
            assert.equal(prompts[2].text, '继续完善测试');
            const finish3 = events.find(e => e.type === 'finish' && e.run === 'turn-3');
            assert.equal(finish3.handoffConsumed, false);
        } finally {
            fs.rmSync(baseDir, { recursive: true, force: true });
            fs.rmSync(wtDir, { recursive: true, force: true });
        }
    });

    test('async dispatch_agent survives main turn end, batches wake_on=all wakeup, and wakes immediately on failure', async () => {
        const events = [];
        const mainPrompts = [];
        const peerResolvers = new Map();
        const cancelledPeers = [];

        const ws = {
            id: '66000000000000000000000000000000',
            main: 'antigravity',
            directory: os.tmpdir(),
            panes: [
                { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                { id: 'codex', agent: 'Codex', name: 'Codex', isMain: false, worktreeBranch: 'baton/codex-1' },
                { id: 'workbuddy', agent: 'WorkBuddy', name: 'CodeBuddy', isMain: false }
            ],
            preferences: {},
            sessionIds: {}
        };

        let coordinator;
        coordinator = new Coordinator(event => events.push(event), 'fixture', pane => ({
            async connect() { this.sessionId = 'sess-' + pane.id; },
            async prompt(text) {
                if (pane.id === 'antigravity') {
                    mainPrompts.push(text);
                    if (mainPrompts.length === 1) {
                        const r1 = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'dispatch_agent', {
                            agent: 'Codex',
                            message: '完成后端核心算法',
                            wake_on: 'all'
                        }));
                        const r2 = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'ask_agent', {
                            agent: 'CodeBuddy',
                            message: '整理数据集与图表',
                            async: true,
                            wake_on: 'all'
                        }));
                        assert.equal(r1.ok, true);
                        assert.equal(r2.ok, true);
                        assert.equal(r1.watchdogMinutes, undefined);
                        const list = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'list_agents', {}));
                        assert.equal(list.activeAsyncJobs.length, 2);
                        assert.equal(list.activeAsyncJobs[0].watchdogFired, undefined);
                        return '已派发给 Codex 与 CodeBuddy 并行处理，主控休眠等待自动唤醒。';
                    }
                    return '主控已收到汇总并完成审阅。';
                }
                return new Promise((resolve, reject) => {
                    peerResolvers.set(pane.id, { resolve, reject });
                });
            },
            stop() { cancelledPeers.push(pane.id); },
            close() {}
        }));

        // Main dispatches 2 async jobs and immediately finishes its turn to sleep
        await coordinator.fromUser({ workspace: ws, id: 'async-main-1', pane: 'antigravity', text: '并行推进两个模块' });
        assert.equal(mainPrompts.length, 1);
        assert.deepEqual(cancelledPeers, []); // async peers MUST NOT be cancelled when main finishes turn!

        // Wait briefly for peer promises to register
        await new Promise(r => setTimeout(r, 30));
        assert.ok(peerResolvers.has('codex'));
        assert.ok(peerResolvers.has('workbuddy'));

        // First peer completes -> wake_on=all should NOT wake main yet (zero wasted quota)
        peerResolvers.get('codex').resolve('Codex 算法实现完成，测试全绿。');
        await new Promise(r => setTimeout(r, 100));
        assert.equal(mainPrompts.length, 1);

        // Second peer completes -> Baton automatically wakes main once with BOTH results
        peerResolvers.get('workbuddy').resolve('CodeBuddy 数据清洗与 5 张图表已生成。');
        await new Promise(r => setTimeout(r, 150));
        assert.equal(mainPrompts.length, 2);
        assert.match(mainPrompts[1], /系统事件驱动自动唤醒/);
        assert.match(mainPrompts[1], /Codex 算法实现完成/);
        assert.match(mainPrompts[1], /CodeBuddy 数据清洗/);
        const wakeStart = events.find(e => e.type === 'start' && e.pane === 'antigravity' && e.systemWake === true);
        assert.ok(wakeStart);
        assert.match(wakeStart.displaySummary, /后台副 Agent 任务更新/);
        coordinator.close();
    });

    test('watchdog removed from MCP schema and async wake only fires on terminal events (completed / failed)', async () => {
        const dispatchSchema = TOOL_LIST.find(t => t.name === 'dispatch_agent');
        const askSchema = TOOL_LIST.find(t => t.name === 'ask_agent');
        assert.equal(dispatchSchema.inputSchema.properties.watchdog_minutes, undefined);
        assert.equal(askSchema.inputSchema.properties.watchdog_minutes, undefined);

        const mainPrompts = [];
        let rejectPeer;
        const ws = {
            id: '77000000000000000000000000000000',
            main: 'antigravity',
            directory: os.tmpdir(),
            panes: [
                { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                { id: 'codex', agent: 'Codex', name: 'Codex', isMain: false }
            ],
            preferences: {},
            sessionIds: {}
        };
        let coordinator;
        coordinator = new Coordinator(() => {}, 'fixture', pane => ({
            async connect() { this.sessionId = 'sess-' + pane.id; },
            async prompt(text) {
                if (pane.id === 'antigravity') {
                    mainPrompts.push(text);
                    if (mainPrompts.length === 1) {
                        const res = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'dispatch_agent', {
                            agent: 'Codex',
                            message: '跑长耗时实验'
                        }));
                        assert.equal(res.ok, true);
                        assert.equal(res.watchdogMinutes, undefined);
                        return '已派发，主控休眠等待。';
                    }
                    return '已收到失败终态唤醒。';
                }
                return new Promise((_, reject) => { rejectPeer = reject; });
            },
            close() {}
        }));

        await coordinator.fromUser({ workspace: ws, id: 'term-main-1', pane: 'antigravity', text: '启动长任务' });
        assert.equal(mainPrompts.length, 1);
        await new Promise(r => setTimeout(r, 120));
        assert.equal(mainPrompts.length, 1); // no mid-flight watchdog wake

        rejectPeer(new Error('Codex 连续 30 分钟无输出或活动，已判定回复超时。'));
        await new Promise(r => setTimeout(r, 150));
        assert.equal(mainPrompts.length, 2);
        assert.match(mainPrompts[1], /执行失败/);
        assert.match(mainPrompts[1], /连续 30 分钟无输出或活动/);
        coordinator.close();
    });

    test('async wake reserves room for metadata and keeps full UTF-8 output on disk', async () => {
        assert.equal(WAKE_TOTAL_CHAR_BUDGET, 100000);
        assert.equal(WAKE_SINGLE_CHAR_LIMIT, 50000);
        assert.equal(WAKE_MIN_CHAR_LIMIT, 8000);

        const outDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-spill-test-'));
        const prevDir = process.env.BATON_OUTPUTS_DIR;
        process.env.BATON_OUTPUTS_DIR = outDir;
        try {
            const mainPrompts = [];
            let resolvePeer;
            const hugeBody = 'START_MARKER\n' + '🙂'.repeat(31000) + '\nEND_MARKER_TAIL';
            const ws = {
                id: '78000000000000000000000000000000',
                main: 'antigravity',
                directory: os.tmpdir(),
                panes: [
                    { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                    { id: 'codex', agent: 'Codex', name: 'Codex', isMain: false }
                ],
                preferences: {},
                sessionIds: {}
            };
            let coordinator;
            coordinator = new Coordinator(() => {}, 'fixture', pane => ({
                async connect() { this.sessionId = 'sess-' + pane.id; },
                async prompt(text) {
                    if (pane.id === 'antigravity') {
                        mainPrompts.push(text);
                        if (mainPrompts.length === 1) {
                            await coordinator.tool(ws.id, 'antigravity', 'dispatch_agent', {
                                agent: 'Codex',
                                message: 'A'.repeat(218) + '🙂后续任务摘要'
                            });
                            return '已派发';
                        }
                        return '收到落盘指针';
                    }
                    return new Promise(resolve => { resolvePeer = resolve; });
                },
                close() {}
            }));

            await coordinator.fromUser({ workspace: ws, id: 'spill-1', pane: 'antigravity', text: '跑大报告' });
            await new Promise(r => setTimeout(r, 30));
            resolvePeer(hugeBody);
            await new Promise(r => setTimeout(r, 150));

            assert.equal(mainPrompts.length, 2);
            const wakeText = mainPrompts[1];
            assert.doesNotMatch(wakeText, /[\uD800-\uDFFF]/u);
            assert.ok(wakeText.match(/### [\s\S]+/)[0].length < 50100, 'metadata counts towards the individual wake budget');
            const m = wakeText.match(/\[输出超长已截断：完整原文共 (\d+) 字符，已自动保存至 ([^，\]]+)，按需读取\]/);
            assert.ok(m, 'wake prompt must include spill pointer');
            assert.equal(Number(m[1]), hugeBody.length);
            assert.equal(wakeText.includes('END_MARKER_TAIL'), false); // truncated in inline prompt
            const spilledPath = m[2];
            assert.ok(fs.existsSync(spilledPath));
            const savedContent = fs.readFileSync(spilledPath, 'utf8');
            assert.ok(savedContent.includes('START_MARKER'));
            assert.ok(savedContent.includes('END_MARKER_TAIL'));
            assert.ok(savedContent.includes(hugeBody));
            coordinator.close();
        } finally {
            if (prevDir === undefined) delete process.env.BATON_OUTPUTS_DIR; else process.env.BATON_OUTPUTS_DIR = prevDir;
            fs.rmSync(outDir, { recursive: true, force: true });
        }
    });

    function wakeFixture(t, options = {}) {
        const workspace = {
            id: '79000000000000000000000000000000',
            directory: os.tmpdir(),
            main: 'main',
            ssh: options.ssh,
            panes: [
                { id: 'main', agent: 'Antigravity', useSsh: Boolean(options.ssh) },
                ...['a', 'b', 'c', 'd', 'e'].map(id => ({ id, agent: 'Codex', name: id }))
            ]
        };
        if (options.git) {
            workspace.panes[1].worktreePath = os.tmpdir();
            workspace.panes[1].worktreeBranch = 'fixture';
        }
        const events = [];
        const prompts = [];
        const peers = new Map();
        const batches = new Map();
        const main = {};
        const coordinator = new Coordinator(event => events.push(event), 'fixture', (pane, _room, notify) => ({
            async connect() {
                if (pane.id === 'main') await main.connect?.();
                this.sessionId = 'ses-' + pane.id;
            },
            async checkConnection() { await main.probe?.(); return 'connected'; },
            async applySettings() { await main.settings?.(); return []; },
            steer: options.steer,
            async prompt(text, origin) {
                if (pane.id === 'main') {
                    prompts.push({ text, wake: origin?.systemWake });
                    for (const [id, wakeOn] of batches.get(text) || []) {
                        await coordinator.tool(workspace.id, 'main', 'dispatch_agent', {
                            agent: id, message: 'review ' + id, wake_on: wakeOn
                        });
                    }
                    await main.prompt?.(text);
                    return 'received';
                }
                return new Promise((resolve, reject) => peers.set(pane.id, { resolve, reject, notify }));
            },
            stop() { peers.get(pane.id)?.reject(new Error('已停止。')); },
            close() {}
        }), options);
        t.after(() => coordinator.close());

        return {
            workspace, coordinator, events, main, peers, prompts,
            async exchange(pane, text, reply, viaMention = false) {
                const previous = peers.get(pane);
                const pending = coordinator.fromUser({ workspace, id: 'turn-' + events.length, text,
                    pane: viaMention ? workspace.main : pane, targetPane: viaMention ? pane : undefined });
                await waitForWake(() => peers.get(pane) !== previous);
                peers.get(pane).resolve(reply);
                await pending;
            },
            send(text, jobs) {
                if (jobs) batches.set(text, jobs);
                return coordinator.fromUser({ workspace, id: text, pane: 'main', text });
            },
            wakes: () => prompts.filter(prompt => prompt.wake).map(prompt => prompt.text),
            stop: pane => coordinator.stop({ workspace: workspace.id, pane })
        };
    }

    async function waitForWake(predicate) {
        for (let attempt = 0; attempt < 180 && !predicate(); attempt++) {
            await new Promise(resolve => setTimeout(resolve, 10));
        }
        assert.ok(predicate(), 'expected wake condition did not arrive');
    }

    for (const pausedOperation of ['git', 'spill']) {
        test(`async wake retains pending results when a user turn preempts ${pausedOperation}`, async t => {
            let releasePreparation;
            const barrier = new Promise(resolve => { releasePreparation = resolve; });
            let preparing = false;
            const pause = async () => { preparing = true; await barrier; };
            const fixture = wakeFixture(t, {
                git: pausedOperation === 'git',
                worktreeStatus: async () => { await pause(); return { fileCount: 1 }; },
                spillOutput: async () => {
                    await pause();
                    return { kind: 'readable', path: path.join(os.tmpdir(), 'fixture.md') };
                }
            });
            await fixture.send('dispatch', [['a', 'all']]);
            await waitForWake(() => fixture.peers.has('a'));
            fixture.peers.get('a').resolve(pausedOperation === 'spill' ? 'X'.repeat(61000) : 'review finished');
            await waitForWake(() => preparing);
            let releaseMain;
            fixture.main.prompt = text => text === 'user first' && new Promise(resolve => { releaseMain = resolve; });
            const userTurn = fixture.send('user first');
            await waitForWake(() => releaseMain);
            releasePreparation();
            await new Promise(resolve => setTimeout(resolve, 60));
            assert.deepEqual(fixture.wakes(), []);
            assert.equal(fixture.coordinator.listAsyncJobs(fixture.coordinator.rooms.get(fixture.workspace.id))[0]?.status, 'completed');
            releaseMain();
            await userTurn;
            await waitForWake(() => fixture.wakes().length === 1);
            await new Promise(resolve => setTimeout(resolve, 60));
            assert.equal(fixture.wakes().length, 1);
            assert.match(fixture.wakes()[0], pausedOperation === 'spill' ? /fixture\.md/ : /review finished/);
        });
    }

    test('async wake reports unavailable Worktree metadata and still delivers the completed result', async t => {
        const fixture = wakeFixture(t, {
            git: true,
            worktreeStatus: async () => { throw new Error('Worktree was removed after completion'); }
        });
        await fixture.send('dispatch', [['a', 'all']]);
        await waitForWake(() => fixture.peers.has('a'));
        fixture.peers.get('a').resolve('completed report');
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /completed report/);
        assert.match(fixture.wakes()[0], /Worktree 状态未能读取/);
        assert.ok(fixture.events.some(event => event.type === 'wakeError' && /Worktree was removed/.test(event.text)));
    });

    test('async wake keeps unfinished all batches separate from any and failure wakes', async t => {
        const fixture = wakeFixture(t);
        await fixture.send('batch A', [['a', 'all'], ['b', 'all']]);
        await fixture.send('batch B', [['c', 'any']]);
        await waitForWake(() => fixture.peers.size === 3);
        fixture.peers.get('a').resolve('RESULT_A');
        fixture.peers.get('c').resolve('RESULT_C');
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /RESULT_C/);
        assert.doesNotMatch(fixture.wakes()[0], /RESULT_A/);

        await fixture.send('batch D', [['d', 'all'], ['e', 'all']]);
        await waitForWake(() => fixture.peers.size === 5);
        fixture.peers.get('d').reject(new Error('FAILURE_D'));
        await waitForWake(() => fixture.wakes().length === 2);
        assert.match(fixture.wakes()[1], /FAILURE_D/);
        assert.doesNotMatch(fixture.wakes()[1], /RESULT_A/);

        fixture.peers.get('b').resolve('RESULT_B');
        await waitForWake(() => fixture.wakes().length === 3);
        assert.match(fixture.wakes()[2], /RESULT_A/);
        assert.match(fixture.wakes()[2], /RESULT_B/);
        assert.doesNotMatch(fixture.wakes()[2], /RESULT_C|FAILURE_D/);
        fixture.peers.get('e').resolve('RESULT_E');
        await waitForWake(() => fixture.wakes().length === 4);
    });

    test('stopping peers never wakes the main agent, even when it unblocks a batch', async t => {
        const fixture = wakeFixture(t);
        await fixture.send('cancel one', [['a', 'any']]);
        await waitForWake(() => fixture.peers.has('a'));
        fixture.stop('a');

        await fixture.send('mixed batch', [['b', 'all'], ['c', 'all']]);
        await waitForWake(() => fixture.peers.size === 3);
        const room = fixture.coordinator.rooms.get(fixture.workspace.id);
        fixture.peers.get('b').resolve('retained result');
        await waitForWake(() => [...room.asyncJobs.values()].some(job => job.targetPaneId === 'b' && job.status === 'completed'));
        fixture.stop('c');
        await waitForWake(() => [...room.asyncJobs.values()].some(job => job.targetPaneId === 'c' && job.status === 'cancelled'));
        fixture.coordinator.sync(fixture.workspace);
        await new Promise(resolve => setTimeout(resolve, 80));
        assert.deepEqual(fixture.wakes(), []);
        assert.equal(fixture.coordinator.listAsyncJobs(room).find(job => job.paneId === 'b')?.status, 'completed');
    });

    test('manual review with idle peers reads prior context once, even without new results', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, events } = fixture;
        await fixture.send('check the earlier decision');
        coordinator.setMainWaiting({ workspace, enabled: true, idleContext: 'SAVED_QUESTION\nSAVED_CONCLUSION' });
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /SAVED_QUESTION\nSAVED_CONCLUSION/);
        assert.equal(events.filter(e => e.type === 'asyncJobs').at(-1).manualWaiting, false);
        coordinator.sync(workspace);
        await new Promise(resolve => setTimeout(resolve, 90));
        assert.equal(fixture.wakes().length, 1);
        assert.equal(events.some(e => e.type === 'peerDialogDelivered'), false);
    });

    test('manual review works with only the lead pane and can be cancelled before delivery', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, events } = fixture;
        workspace.panes = workspace.panes.slice(0, 1);
        coordinator.setMainWaiting({ workspace, enabled: true });
        coordinator.setMainWaiting({ workspace, enabled: false });
        await new Promise(resolve => setTimeout(resolve, 90));
        assert.deepEqual(fixture.wakes(), []);
        coordinator.setMainWaiting({ workspace, enabled: true });
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /已有对话/);
        assert.doesNotMatch(fixture.wakes()[0], /已完成|已失败|undefined|NaN/);
        assert.equal(events.filter(e => e.type === 'asyncJobs').at(-1).manualWaiting, false);
    });

    test('manual waiting after an idle peer discussion delivers all questions and final answers once', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace } = fixture;
        const question = '最初的需求\n' + '测试'.repeat(180) + '保留末尾';
        await fixture.exchange('a', question, 'FIRST_ANSWER');
        await fixture.exchange('a', 'SECOND_QUESTION', 'SECOND_ANSWER', true);
        await fixture.exchange('b', 'OTHER_QUESTION', 'OTHER_ANSWER');
        await fixture.send('normal main message');
        assert.deepEqual(fixture.prompts.map(p => p.text), ['normal main message']);
        coordinator.setMainWaiting({ workspace, enabled: true, idleContext: 'OLDER_HISTORY' });
        await waitForWake(() => fixture.wakes().length === 1);
        const prompt = fixture.wakes()[0];
        assert.doesNotMatch(prompt, /OLDER_HISTORY/);
        assert.ok(prompt.includes(question));
        assert.match(prompt, /保留末尾[\s\S]*FIRST_ANSWER[\s\S]*SECOND_QUESTION[\s\S]*SECOND_ANSWER/);
        assert.match(prompt, /OTHER_QUESTION[\s\S]*OTHER_ANSWER/);
        assert.equal(prompt.split('SECOND_ANSWER').length, 2);
        coordinator.setMainWaiting({ workspace, enabled: true });
        await fixture.exchange('a', 'NEW_QUESTION', 'NEW_ANSWER');
        await waitForWake(() => fixture.wakes().length === 2);
        assert.match(fixture.wakes()[1], /NEW_QUESTION[\s\S]*NEW_ANSWER/);
        assert.doesNotMatch(fixture.wakes()[1], /FIRST_ANSWER|SECOND_ANSWER|OTHER_ANSWER/);
    });

    test('automatic task wake includes pending user dialogue without progress, cancelled turns or duplicate results', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, peers } = fixture;
        await fixture.send('dispatch', [['a', 'all']]);
        await waitForWake(() => peers.has('a'));
        const cancelled = coordinator.fromUser({ workspace, pane: 'b', id: 'cancel', text: 'CANCELLED_INPUT' });
        await waitForWake(() => peers.has('b'));
        fixture.stop('b');
        await cancelled;
        const direct = coordinator.fromUser({ workspace, pane: 'c', id: 'direct', text: 'DIRECT_INPUT' });
        await waitForWake(() => peers.has('c'));
        peers.get('c').notify('presentation', { progress: 'PRIVATE_PROGRESS' });
        peers.get('c').notify('liveStatus', { phase: 'tool', detail: 'TOOL_DETAIL' });
        peers.get('c').resolve('DIRECT_FINAL');
        await direct;
        await new Promise(resolve => setTimeout(resolve, 70));
        assert.deepEqual(fixture.wakes(), []);
        peers.get('a').resolve('DELEGATED_RESULT');
        await waitForWake(() => fixture.wakes().length === 1);
        const prompt = fixture.wakes()[0];
        assert.match(prompt, /DIRECT_INPUT[\s\S]*DIRECT_FINAL/);
        assert.doesNotMatch(prompt, /PRIVATE_PROGRESS|TOOL_DETAIL|CANCELLED_INPUT/);
        assert.equal(prompt.split('DELEGATED_RESULT').length, 2);
        await fixture.send('again', [['d', 'all']]);
        await waitForWake(() => peers.has('d'));
        peers.get('d').resolve('NEXT_RESULT');
        await waitForWake(() => fixture.wakes().length === 2);
        assert.doesNotMatch(fixture.wakes()[1], /DIRECT_INPUT|DIRECT_FINAL|DELEGATED_RESULT/);
    });

    test('long peer discussions retain the latest decision inline and save all exchanges to the overflow file', async t => {
        const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-dialog-'));
        t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
        const fixture = wakeFixture(t, {
            spillOutput: (job, pane, ssh) => spillAsyncJobOutput(job, pane, ssh, { ...process.env, BATON_OUTPUTS_DIR: dir })
        });
        await fixture.exchange('a', 'ORIGINAL_QUESTION', 'EARLY_ANSWER' + '🎈'.repeat(29000));
        await fixture.exchange('a', 'FINAL_CHANGE', 'LATEST_DECISION');
        fixture.coordinator.setMainWaiting({ workspace: fixture.workspace, enabled: true });
        await waitForWake(() => fixture.wakes().length === 1);
        const prompt = fixture.wakes()[0];
        assert.match(prompt, /FINAL_CHANGE[\s\S]*LATEST_DECISION/);
        assert.doesNotMatch(prompt, /[\uD800-\uDFFF]/u);
        assert.ok(prompt.length <= WAKE_TOTAL_CHAR_BUDGET);
        const [file] = fs.readdirSync(dir);
        assert.ok(prompt.includes(file));
        assert.match(fs.readFileSync(path.join(dir, file), 'utf8'), /ORIGINAL_QUESTION[\s\S]*EARLY_ANSWER[\s\S]*FINAL_CHANGE[\s\S]*LATEST_DECISION/);
    });

    for (const mode of ['accepted', 'rejected', 'acp']) {
        test('pane follow-ups queue by default and only explicit input may steer (' + mode + ')', async t => {
            const attempts = [];
            const { coordinator, workspace, peers, events } = wakeFixture(t, {
                steer: async text => { attempts.push(text); return mode === 'accepted'; }
            });
            if (mode === 'acp') workspace.panes[1].agent = 'Antigravity';
            const send = (text, steer) => coordinator.fromUser({ workspace, pane: 'a', id: text, text, steer });
            const first = send('first');
            await waitForWake(() => peers.has('a'));
            peers.get('a').notify('accepted');
            await send('ordinary');
            assert.deepEqual(attempts, []);
            await send('urgent', true);
            await send('last');
            const expected = mode === 'acp' ? [] : ['urgent'];
            assert.deepEqual(attempts, expected);
            assert.equal(events.filter(e => e.type === 'steered').length, mode === 'accepted' ? 1 : 0);
            if (mode === 'rejected') assert.ok(events.some(e => e.type === 'steerQueued'));
            const runs = mode === 'accepted' ? ['first', 'ordinary', 'last'] : ['first', 'ordinary', 'urgent', 'last'];
            for (const run of runs) {
                await waitForWake(() => events.some(e => e.type === 'start' && e.run === run));
                const peer = peers.get('a');
                peer.notify('accepted');
                peer.resolve('reply to ' + run);
                await waitForWake(() => events.some(e => e.type === 'finish' && e.run === run));
            }
            await first;
            assert.deepEqual(events.filter(e => e.type === 'start').map(e => e.run), runs);
            assert.deepEqual(attempts, expected);
        });
    }

    test('pane follow-ups keep a late steer acknowledgement in the completed dialogue', async t => {
        let acknowledge;
        const { coordinator, workspace, peers, events } = wakeFixture(t, {
            steer: () => new Promise(resolve => { acknowledge = resolve; })
        });
        const first = coordinator.fromUser({ workspace, pane: 'a', id: 'first', text: 'question' });
        await waitForWake(() => peers.has('a'));
        peers.get('a').notify('accepted');
        await coordinator.fromUser({ workspace, pane: 'a', id: 'two', text: 'extra', steer: true, steerRun: 'first' });
        peers.get('a').resolve('response');
        await new Promise(resolve => setImmediate(resolve));
        acknowledge(true);
        await first;
        assert.deepEqual(events.find(e => e.type === 'finish' && e.run === 'first').steers, ['extra']);
    });

    test('pane follow-ups never insert a stale request into a different turn', async t => {
        const attempts = [];
        const { coordinator, workspace, peers, events } = wakeFixture(t, {
            steer: async text => { attempts.push(text); return true; }
        });
        const first = coordinator.fromUser({ workspace, pane: 'a', id: 'current', text: 'question' });
        await waitForWake(() => peers.has('a'));
        const peer = peers.get('a');
        peer.notify('accepted');
        await coordinator.fromUser({ workspace, pane: 'a', id: 'extra', text: 'extra', steer: true, steerRun: 'previous' });
        peer.resolve('response');
        await first;
        assert.deepEqual(attempts, []);
        await waitForWake(() => peers.get('a') !== peer);
        peers.get('a').resolve('next');
        await waitForWake(() => events.some(e => e.type === 'finish' && e.run === 'extra'));
    });

    test('peer dialogue records accepted steering and acknowledges only the turns in the delivered snapshot', async t => {
        const fixture = wakeFixture(t, { steer: async () => true });
        const { coordinator, workspace, peers, events, main } = fixture;
        const first = coordinator.fromUser({ workspace, pane: 'a', id: 'one', text: 'FIRST_INPUT' });
        await waitForWake(() => peers.has('a'));
        peers.get('a').notify('accepted');
        await coordinator.fromUser({ workspace, pane: 'a', id: 'two', text: 'STEER_INPUT', steer: true });
        await waitForWake(() => events.some(e => e.type === 'steered'));
        peers.get('a').resolve('FIRST_RESULT');
        await first;
        const finish = events.find(e => e.type === 'finish' && e.run === 'one');
        assert.equal(finish.peerDialog, true);
        assert.deepEqual(finish.steers, ['STEER_INPUT']);
        let release;
        main.prompt = () => new Promise(resolve => { release = resolve; });
        coordinator.setMainWaiting({ workspace, enabled: true });
        await waitForWake(() => release);
        assert.match(fixture.wakes()[0], /FIRST_INPUT[\s\S]*STEER_INPUT[\s\S]*FIRST_RESULT/);
        await fixture.exchange('a', 'LATER_INPUT', 'LATER_RESULT');
        assert.ok(!events.some(e => e.type === 'peerDialogDelivered'));
        main.prompt = null;
        release();
        await waitForWake(() => events.some(e => e.type === 'peerDialogDelivered'));
        assert.deepEqual(events.find(e => e.type === 'peerDialogDelivered').runs, ['one']);
        coordinator.setMainWaiting({ workspace, enabled: true });
        await waitForWake(() => fixture.wakes().length === 2);
        assert.match(fixture.wakes()[1], /LATER_INPUT[\s\S]*LATER_RESULT/);
        assert.doesNotMatch(fixture.wakes()[1], /FIRST_INPUT|STEER_INPUT|FIRST_RESULT/);
    });

    test('restored peer questions survive a failed wake and a rewind removes only the discarded turn', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, main, events } = fixture;
        const a = workspace.panes.find(p => p.id === 'a');
        a.pendingDialog = [
            { run: 'saved', questions: ['SAVED_PROMPT', 'SAVED_STEER'], answer: 'SAVED_REPLY' },
            { run: 'removed', questions: ['REMOVED_PROMPT'], answer: 'REMOVED_REPLY' }
        ];
        coordinator.sync(workspace);
        coordinator.prepareMessageEdit({ workspace, pane: 'a', id: 'edit-peer' });
        assert.equal(events.at(-1).ok, true);
        a.pendingDialog.pop();
        a.editingMessage = true;
        coordinator.sync(workspace);
        await fixture.exchange('a', 'EDITED_PROMPT', 'EDITED_REPLY');
        a.editingMessage = false;
        main.connect = () => { throw new Error('wake unavailable'); };
        coordinator.setMainWaiting({ workspace, enabled: true });
        await waitForWake(() => events.some(e => e.type === 'wakeError'));
        assert.ok(!events.some(e => e.type === 'peerDialogDelivered'));
        main.connect = null;
        coordinator.sync(workspace);
        await waitForWake(() => fixture.wakes().length === 1);
        const prompt = fixture.wakes()[0];
        assert.match(prompt, /SAVED_PROMPT[\s\S]*SAVED_STEER[\s\S]*SAVED_REPLY[\s\S]*EDITED_PROMPT[\s\S]*EDITED_REPLY/);
        assert.doesNotMatch(prompt, /REMOVED/);
        assert.equal(prompt.split('SAVED_REPLY').length, 2);
        coordinator.sync(workspace);
        coordinator.setMainWaiting({ workspace, enabled: true });
        await waitForWake(() => fixture.wakes().length === 2);
        assert.doesNotMatch(fixture.wakes()[1], /SAVED_REPLY|EDITED_REPLY|REMOVED/);
        assert.equal(events.filter(e => e.type === 'peerDialogDelivered').length, 1);
    });

    test('manual waiting includes restarted and queued peer turns and delivers a single review', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, peers, events } = fixture;
        const sendPeer = (pane, text) => coordinator.fromUser({ workspace, id: text, pane, text });
        await fixture.send('dispatch', [['a', 'any'], ['b', 'any']]);
        await waitForWake(() => peers.size === 2);
        fixture.stop('b');
        await waitForWake(() => events.some(event => event.type === 'link' && event.pane === 'b' && event.phase === 'cancelled'));
        const stopped = peers.get('b');
        const resumed = sendPeer('b', 'resume manually');
        await waitForWake(() => peers.get('b') !== stopped);
        coordinator.setMainWaiting({ workspace, enabled: true });
        await sendPeer('b', 'queued follow-up');
        peers.get('a').resolve('ASYNC_RESULT');
        await new Promise(resolve => setTimeout(resolve, 80));
        assert.deepEqual(fixture.wakes(), []);
        const current = peers.get('b');
        current.resolve('MIDWAY_RESULT');
        await waitForWake(() => peers.get('b') !== current);
        peers.get('b').resolve('FINAL_RESULT');
        await resumed;
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /ASYNC_RESULT/);
        assert.match(fixture.wakes()[0], /FINAL_RESULT/);
        assert.match(fixture.wakes()[0], /resume manually[\s\S]*MIDWAY_RESULT[\s\S]*queued follow-up[\s\S]*FINAL_RESULT/);
        assert.doesNotMatch(fixture.wakes()[0], /已取消/);
        assert.equal(events.filter(event => event.type === 'asyncJobs').at(-1).manualWaiting, false);
    });

    test('manual waiting stays armed after a stop and wakes on a later real completion', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, peers, events } = fixture;
        const sendPeer = (pane, text) => coordinator.fromUser({ workspace, id: text, pane, text });
        coordinator.setMainWaiting({ workspace, enabled: true });
        const runA = sendPeer('a', 'start a');
        const runB = sendPeer('b', 'start b');
        await waitForWake(() => peers.size === 2);
        peers.get('a').resolve('FIRST_RESULT');
        await runA;
        fixture.stop('b');
        await runB;
        coordinator.sync(workspace);
        await new Promise(resolve => setTimeout(resolve, 80));
        assert.deepEqual(fixture.wakes(), []);
        assert.equal(events.filter(event => event.type === 'asyncJobs').at(-1).manualWaiting, true);
        assert.equal(events.filter(event => event.type === 'asyncJobs').at(-1).manualWaitPaused, true);
        const stopped = peers.get('b');
        const resumed = sendPeer('b', 'resume b');
        await waitForWake(() => peers.get('b') !== stopped);
        peers.get('b').resolve('RESUMED_RESULT');
        await resumed;
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /FIRST_RESULT/);
        assert.match(fixture.wakes()[0], /RESUMED_RESULT/);
    });

    test('disabling waiting defers delivery until the next wait, including across chat switches', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, peers } = fixture;
        const sendPeer = (pane, text) => coordinator.fromUser({ workspace, id: text, pane, text });
        coordinator.setMainWaiting({ workspace, enabled: true });
        const first = sendPeer('a', 'start a');
        await waitForWake(() => peers.has('a'));
        coordinator.setMainWaiting({ workspace, enabled: false });
        peers.get('a').resolve('DISABLED_RESULT');
        await first;
        await new Promise(resolve => setTimeout(resolve, 70));
        assert.deepEqual(fixture.wakes(), []);

        coordinator.setMainWaiting({ workspace, enabled: true });
        const second = sendPeer('b', 'start b');
        await waitForWake(() => peers.has('b'));
        coordinator.closeRoom(workspace.id);
        peers.get('b').resolve('REOPEN_RESULT');
        await second;
        assert.equal(coordinator.rooms.has(workspace.id), false);
        assert.deepEqual(fixture.wakes(), []);
        coordinator.sync(workspace);
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /REOPEN_RESULT/);
        assert.match(fixture.wakes()[0], /DISABLED_RESULT/);
    });

    test('cancelling an edit preserves the original provider session, pending questions and binding', async t => {
        const { coordinator, workspace, events } = wakeFixture(t);
        workspace.sessionIds = { a: 'original' };
        workspace.sessionBindings = { a: { host: 'original-host' } };
        const pane = workspace.panes[1];
        pane.pendingDialog = [{ run: 'saved', questions: ['question'], answer: 'answer' }];
        const room = coordinator.room(workspace);
        let closed = false;
        room.sessions.set('a', { close() { closed = true; } });
        coordinator.prepareMessageEdit({ workspace, pane: 'a', id: 'edit' });
        assert.equal(events.at(-1).ok, true);
        pane.editingMessage = true;
        coordinator.sync(workspace);
        assert.equal(room.messageEditReservations.has('a'), false);
        assert.equal(closed, false);
        pane.editingMessage = false;
        coordinator.sync(workspace);
        assert.equal(closed, false);
        assert.equal(room.sessionIds.a, 'original');
        assert.equal(room.sessionBindings.a.host, 'original-host');
        assert.equal(room.peerDialogs.get('a').turns[0].answer, 'answer');
    });

    test('editing opens a fresh provider session with the retained dialogue and edited input', async t => {
        const workspace = { ...room, sessionIds: { codex: 'saved-thread' } };
        const opened = [];
        const events = [];
        const prompts = [];
        const closed = [];
        const coordinator = new Coordinator(event => events.push(event), 'fixture', pane => ({
            async connect(saved) {
                if (this.sessionId) return;
                this.sessionId = saved || 'new-thread';
                opened.push(this.sessionId);
            },
            async prompt(text) { prompts.push({ sessionId: this.sessionId, text }); return 'answer'; },
            close() { closed.push(this.sessionId); }
        }));
        t.after(() => coordinator.close());
        await coordinator.fromUser({ workspace, pane: 'codex', id: 'before-edit', text: 'discarded prompt' });
        coordinator.prepareMessageEdit({ workspace, pane: 'codex', id: 'edit' });
        assert.equal(events.at(-1).type, 'messageEditReady');
        assert.equal(events.at(-1).ok, true);
        assert.deepEqual(closed, []);
        const retained = '[消息编辑 · 回退后的对话]\n' + 'A'.repeat(6500) + '\nprevious reply';
        const edited = {
            ...workspace,
            panes: workspace.panes.map(pane => ({ ...pane, editingMessage: pane.id === 'codex' })),
            sessionIds: {},
            contextHandoffs: { codex: retained }
        };
        coordinator.sync({ ...workspace, panes: edited.panes });
        assert.deepEqual(closed, []);
        await coordinator.fromUser({ workspace: edited, pane: 'codex', id: 'edited-turn', text: 'replacement prompt' });
        assert.deepEqual(closed, ['saved-thread']);
        assert.deepEqual(opened, ['saved-thread', 'new-thread']);
        assert.equal(prompts[1].sessionId, 'new-thread');
        assert.ok(prompts[1].text.startsWith(retained));
        assert.match(prompts[1].text, /replacement prompt$/);
        assert.doesNotMatch(prompts[1].text, /discarded prompt/);
    });

    test('editing cannot rewind while the pane is running and holds main wakeups while editing', async t => {
        const fixture = wakeFixture(t);
        const { coordinator, workspace, peers, events } = fixture;
        await fixture.send('dispatch', [['a', 'any']]);
        await waitForWake(() => peers.has('a'));
        coordinator.prepareMessageEdit({ workspace, pane: 'a', id: 'busy-edit' });
        assert.equal(events.find(event => event.run === 'busy-edit')?.ok, false);
        coordinator.prepareMessageEdit({ workspace, pane: 'main', id: 'main-edit' });
        assert.equal(events.find(event => event.run === 'main-edit')?.ok, true);
        peers.get('a').resolve('completed while rewinding');
        await new Promise(resolve => setTimeout(resolve, 65));
        assert.deepEqual(fixture.wakes(), []);
        const edited = {
            ...workspace,
            panes: workspace.panes.map(pane => ({ ...pane, editingMessage: pane.id === 'main' })),
            contextHandoffs: { main: '[消息编辑 · 回退后的对话]' }
        };
        coordinator.sync(edited);
        await new Promise(resolve => setTimeout(resolve, 65));
        assert.deepEqual(fixture.wakes(), []);
        await coordinator.fromUser({ workspace: edited, id: 'revised', pane: 'main', text: 'revised prompt' });
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /completed while rewinding/);
    });

    test('turns default to Codex workspace access in every approval mode', async () => {
        const session = new AgentSession({ id: 'codex', agent: 'Codex' }, room, () => {}, null, () => ({ protocol: 'codex' }));
        session.codexDefaults = { activePermissionProfile: { id: ':read-only' }, sandbox: { type: 'readOnly' } };
        session.catalog = { models: [], modes: [], access: [
            { id: ':workspace', allowed: true }, { id: ':read-only', allowed: true }
        ] };
        for (const approval of ['auto', 'manual', 'bypass']) {
            const settings = await session.prepareSettings({ approval });
            assert.equal(settings.permissions, ':workspace');
            assert.equal(settings.sandboxPolicy, undefined);
            assert.equal(settings.approvalPolicy, approval === 'bypass' ? 'never' : 'on-request');
            const fields = await session.settingsFields({ approval });
            assert.equal(fields.find(field => field.id === 'access').current, ':workspace');
        }
        assert.equal((await session.prepareSettings({ approval: 'manual', access: ':read-only' })).permissions, ':read-only');
        session.catalog.access[0].allowed = false;
        assert.equal((await session.prepareSettings({ approval: 'manual' })).sandboxPolicy, undefined);
        session.catalog.access = [];
        assert.equal((await session.prepareSettings({ approval: 'manual' })).sandboxPolicy?.type, 'workspaceWrite');
    });

    for (const operation of ['probe', 'settings']) {
        test(`async wake resumes after main ${operation} finishes`, async t => {
            const fixture = wakeFixture(t);
            await fixture.send('dispatch', [['a', 'all']]);
            await waitForWake(() => fixture.peers.has('a'));
            let release;
            fixture.main[operation] = () => new Promise(resolve => { release = resolve; });
            const probePacket = { workspace: fixture.workspace, id: operation, pane: 'main', panes: ['main'] };
            const busy = operation === 'probe' ? fixture.coordinator.probe(probePacket) : fixture.coordinator.agentSettings(probePacket);
            await waitForWake(() => release);
            fixture.peers.get('a').resolve('wake after ' + operation);
            await new Promise(resolve => setTimeout(resolve, 70));
            assert.deepEqual(fixture.wakes(), []);
            release();
            await busy;
            await waitForWake(() => fixture.wakes().length === 1);
            assert.match(fixture.wakes()[0], /wake after/);
        });
    }

    test('async wake reports connection errors and delivers retained results after reconnect', async t => {
        const fixture = wakeFixture(t);
        await fixture.send('dispatch', [['a', 'all']]);
        await waitForWake(() => fixture.peers.has('a'));
        fixture.main.connect = () => { throw new Error('wake connection failed'); };
        fixture.peers.get('a').resolve('retained result');
        await waitForWake(() => fixture.events.some(event => event.type === 'wakeError' && /wake connection failed/.test(event.text)));
        await new Promise(resolve => setTimeout(resolve, 80));
        assert.equal(fixture.events.filter(event => event.type === 'wakeError').length, 1);
        assert.equal(fixture.coordinator.listAsyncJobs(fixture.coordinator.rooms.get(fixture.workspace.id))[0]?.status, 'completed');
        fixture.main.connect = undefined;
        await fixture.coordinator.probe({ workspace: fixture.workspace, id: 'retry', panes: ['main'] });
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /retained result/);
    });

    test('atomic local output reports replacement failure and leaves no temporary file', async t => {
        const outputDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-atomic-failure-'));
        t.after(() => fs.rmSync(outputDir, { recursive: true, force: true }));
        const target = path.join(outputDir, 'job-md.md');
        fs.mkdirSync(target);
        const result = await spillAsyncJobOutput({ id: 'job-md', resultText: 'text' }, {}, null, { BATON_OUTPUTS_DIR: outputDir });
        assert.equal(result.kind, 'failed');
        assert.equal(result.path, undefined);
        assert.ok(fs.statSync(target).isDirectory());
        assert.deepEqual(fs.readdirSync(outputDir), ['job-md.md']);
    });

    test('failed remote spill reports a host-only backup to the SSH main agent', async t => {
        const outputDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-host-backup-'));
        t.after(() => fs.rmSync(outputDir, { recursive: true, force: true }));
        const fixture = wakeFixture(t, {
            ssh: { host: 'fixture', directory: '/tmp' },
            spillOutput: (job, pane, ssh, env, config) => spillAsyncJobOutput(job, pane, ssh, {
                ...env, BATON_OUTPUTS_DIR: outputDir, COLLAB_SSH: process.execPath
            }, {
                ...config, runCommand: async () => ({ code: 1, stdout: '', stderr: 'disk full' })
            })
        });
        const raw = 'A'.repeat(60000) + 'REMOTE_BACKUP_COMPLETE';
        await fixture.send('dispatch', [['a', 'all']]);
        await waitForWake(() => fixture.peers.has('a'));
        fixture.peers.get('a').resolve(raw);
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /仅宿主机本地可读备份路径/);
        assert.match(fixture.wakes()[0], /SSH\/WSL 主控无法直接读取/);
        assert.doesNotMatch(fixture.wakes()[0], /按需读取|REMOTE_BACKUP_COMPLETE/);
        const [file] = fs.readdirSync(outputDir);
        assert.ok(fs.readFileSync(path.join(outputDir, file), 'utf8').endsWith(raw));
    });

    test('remote overflow spills obey three concurrent SSH writes and one aggregate deadline', async t => {
        const outputDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-batch-deadline-'));
        t.after(() => fs.rmSync(outputDir, { recursive: true, force: true }));
        let active = 0;
        let maxActive = 0;
        let aborted = 0;
        let attempts = 0;
        const fixture = wakeFixture(t, {
            ssh: { host: 'fixture', directory: '/tmp' },
            wakeSpillTimeoutMs: 100,
            spillOutput: (job, pane, ssh, env, config) => spillAsyncJobOutput(job, pane, ssh, {
                ...env, BATON_OUTPUTS_DIR: outputDir, COLLAB_SSH: process.execPath
            }, {
                ...config,
                runCommand: (_command, _args, { signal }) => new Promise((resolve, reject) => {
                    attempts++;
                    maxActive = Math.max(maxActive, ++active);
                    signal?.addEventListener('abort', () => { active--; aborted++; reject(signal.reason); }, { once: true });
                })
            })
        });
        await fixture.send('dispatch', ['a', 'b', 'c', 'd', 'e'].map(id => [id, 'all']));
        await waitForWake(() => fixture.peers.size === 5);
        const start = Date.now();
        for (const [id, peer] of fixture.peers) peer.resolve(id.repeat(60000));
        await waitForWake(() => fixture.wakes().length === 1);
        assert.ok(Date.now() - start < 550, 'waiting for SSH spills used more than one total deadline');
        assert.equal(maxActive, 3);
        assert.equal(attempts, 3);
        assert.equal(aborted, 3);
        assert.equal(fs.readdirSync(outputDir).length, 5);
        assert.equal(fixture.wakes()[0].match(/仅宿主机本地可读备份路径/g)?.length, 5);
        assert.ok(fixture.wakes()[0].length <= 100000);
    });

    test('peer limits (default 5 / max 8 / hard 9), Worktree parking frees slots, seamless resume, and hard-limit notice', async () => {
        assert.equal(normalizeOrchestrator(null).maxAutoPeers, 5);
        assert.equal(normalizeOrchestrator({ maxAutoPeers: 99 }).maxAutoPeers, 8);
        assert.equal(PANE_HARD_LIMIT, 9);

        const events = [];
        const closedSessions = [];
        const openedSessions = [];
        let spawnedSeq = 0;
        const wtDir1 = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-park-wt1-'));
        const wtDir2 = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-park-wt2-'));
        try {
            const ws = {
                id: '79000000000000000000000000000000',
                main: 'antigravity',
                directory: os.tmpdir(),
                orchestrator: { autoSpawnEnabled: true, maxAutoPeers: 2 },
                panes: [
                    { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                    { id: 'codex-1', agent: 'Codex', name: 'Codex #1', isMain: false, worktreePath: wtDir1, worktreeBranch: 'baton/codex-1' },
                    { id: 'codex-2', agent: 'Codex', name: 'Codex #2', isMain: false, worktreePath: wtDir2, worktreeBranch: 'baton/codex-2' }
                ],
                preferences: {},
                sessionIds: { 'codex-1': 'sess-wt-1', 'codex-2': 'sess-wt-2' }
            };

            let coordinator;
            coordinator = new Coordinator(ev => {
                events.push(ev);
                if (ev.type === 'spawnRequest') {
                    spawnedSeq++;
                    coordinator.spawnResult({
                        id: ev.id,
                        ok: true,
                        pane: { id: `peer-new-${spawnedSeq}`, agent: ev.agent, name: ev.role || `New #${spawnedSeq}`, isMain: false }
                    });
                }
            }, 'fixture', (pane, workspace) => ({
                async connect(oldSessionId) {
                    openedSessions.push({ paneId: pane.id, dir: resolvePaneDirectory(pane, workspace), oldSessionId });
                    this.sessionId = oldSessionId || ('sess-' + pane.id);
                },
                async prompt(text) {
                    if (pane.id === 'antigravity') {
                        if (text === 'test-parking') {
                            // First activate codex-1 so it has a live session
                            await coordinator.tool(ws.id, 'antigravity', 'ask_agent', { agent: 'Codex #1', message: 'initial work' });

                            // Active peers 2/2 -> spawn must fail
                            await assert.rejects(
                                coordinator.tool(ws.id, 'antigravity', 'spawn_agent', { agent: 'Codex', reason: 'blind review' }),
                                /活跃辅助窗格数量已达上限（2\/2）/
                            );

                            // Close Worktree pane -> parks pane, frees CLI process & active slot
                            const parkRes = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'close_agent', { agent: 'Codex #1', reason: '任务完成待合并' }));
                            assert.equal(parkRes.ok, true);
                            assert.equal(parkRes.keptOpen, true);
                            assert.equal(parkRes.parked, true);
                            assert.equal(parkRes.remainingAutoSpawnSlots, 1);
                            assert.ok(closedSessions.includes('codex-1'));

                            // Now spawn succeeds because slot was freed!
                            const sp = JSON.parse(await coordinator.tool(ws.id, 'antigravity', 'spawn_agent', { agent: 'Codex', role: 'Codex · 盲审', reason: '独立核验' }));
                            assert.equal(sp.ok, true);
                            assert.equal(sp.remainingAutoSpawnSlots, 0);

                            // Resuming parked pane via ask_agent seamlessly unparks and reconnects in original worktree + sessionId
                            const resumeReply = await coordinator.tool(ws.id, 'antigravity', 'ask_agent', { agent: 'Codex #1', message: '补一个修改' });
                            assert.equal(resumeReply, 'ok-codex-1');
                            return 'park-and-resume-ok';
                        }
                        // Test hard limit 9 with parked peers included in error message
                        await assert.rejects(
                            coordinator.tool(ws.id, 'antigravity', 'spawn_agent', { agent: 'Codex', reason: 'exceed hard limit' }),
                            /硬上限（9\/9）.*包含 2 个待合并 Git Worktree 泊车窗格/
                        );
                        return 'hard-limit-ok';
                    }
                    return 'ok-' + pane.id;
                },
                close() { closedSessions.push(pane.id); }
            }));

            await coordinator.fromUser({ workspace: ws, id: 'park-run-1', pane: 'antigravity', text: 'test-parking' });
            const parkEv = events.find(e => e.type === 'paneParkState' && e.pane === 'codex-1' && e.parked === true);
            const unparkEv = events.find(e => e.type === 'paneParkState' && e.pane === 'codex-1' && e.parked === false);
            assert.ok(parkEv);
            assert.ok(unparkEv);
            const resumedOpen = openedSessions.filter(o => o.paneId === 'codex-1').at(-1);
            assert.equal(resumedOpen.dir, wtDir1);
            assert.equal(resumedOpen.oldSessionId, 'sess-wt-1');

            // Fill room to hard limit 9 (1 main + 8 peers, 2 of them parked) with maxAutoPeers=8
            const fullWs = {
                ...ws,
                id: '7a000000000000000000000000000000',
                orchestrator: { autoSpawnEnabled: true, maxAutoPeers: 8 },
                panes: [
                    { id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true },
                    { id: 'p1', agent: 'Codex', name: 'P1', isMain: false, worktreePath: wtDir1, worktreeBranch: 'b1', worktreeParked: true },
                    { id: 'p2', agent: 'Codex', name: 'P2', isMain: false, worktreePath: wtDir2, worktreeBranch: 'b2', worktreeParked: true },
                    { id: 'p3', agent: 'Codex', name: 'P3', isMain: false },
                    { id: 'p4', agent: 'Codex', name: 'P4', isMain: false },
                    { id: 'p5', agent: 'Codex', name: 'P5', isMain: false },
                    { id: 'p6', agent: 'Codex', name: 'P6', isMain: false },
                    { id: 'p7', agent: 'Codex', name: 'P7', isMain: false },
                    { id: 'p8', agent: 'Codex', name: 'P8', isMain: false }
                ]
            };
            await coordinator.fromUser({ workspace: fullWs, id: 'hard-limit-run', pane: 'antigravity', text: 'test-hard-limit' });
            coordinator.close();
        } finally {
            fs.rmSync(wtDir1, { recursive: true, force: true });
            fs.rmSync(wtDir2, { recursive: true, force: true });
        }
    });

    test('parked state survives stale sync and a failed resume keeps the free slot', async () => {
        const events = [];
        const attempts = [];
        const ws = {
            id: '8d000000000000000000000000000000', main: 'main', directory: os.tmpdir(),
            orchestrator: { maxAutoPeers: 1 },
            panes: [
                { id: 'main', agent: 'Antigravity', isMain: true },
                { id: 'peer', agent: 'Codex', name: 'Peer', worktreePath: os.tmpdir(), worktreeBranch: 'baton/test' }
            ],
            sessionIds: { peer: 'old-session' }
        };
        const coordinator = new Coordinator(event => events.push(event), 'fixture', pane => ({
            async connect(oldId) {
                attempts.push(oldId);
                if (pane.id === 'peer' && oldId) throw new Error('Original session expired');
                this.sessionId = 'new-session';
            },
            async prompt() { return 'ok'; },
            async checkConnection() { return 'ok'; },
            close() {}
        }));
        try {
            const room = coordinator.room(ws);
            room.turns.set('main', { id: 'park-it' });
            await coordinator.tool(ws.id, 'main', 'close_agent', { agent: 'Peer' });
            coordinator.sync(ws);
            assert.equal(coordinator.pane(room, 'peer').worktreeParked, true);
            await coordinator.probe({ workspace: ws, panes: ['peer'] });
            await coordinator.refreshTelemetry({ workspace: ws, pane: 'peer' });
            await coordinator.agentSettings({ workspace: ws, pane: 'peer' });
            assert.deepEqual(attempts, []);
            await assert.rejects(coordinator.tool(ws.id, 'main', 'ask_agent', { agent: 'Peer', message: 'resume' }), /expired/);
            const failure = events.find(e => e.type === 'finish' && e.pane === 'peer');
            assert.equal(failure.recoveryRequired, true);
            assert.equal(failure.canRestart, true);
            assert.equal(room.sessionIds.peer, 'old-session');
            assert.equal(coordinator.slotStats(room, room.orchestrator).remainingAutoSpawnSlots, 1);
            assert.deepEqual(attempts, ['old-session']);
            assert.equal(events.some(e => e.type === 'paneParkState' && !e.parked), false);
        } finally {
            coordinator.close();
        }
    });

    test('user-confirmed parked replacement persists the new session before releasing the slot', async () => {
        const workspace = {
            ...room, confirmBinding: true,
            panes: [...room.panes, { id: 'parked', agent: 'Codex', worktreePath: os.tmpdir(),
                worktreeBranch: 'baton/parked', worktreeParked: true }],
            sessionIds: { parked: 'old' }
        };
        const events = [];
        const opened = [];
        const prompts = [];
        let coordinator;
        coordinator = new Coordinator(packet => {
            events.push(packet);
            if (packet.type === 'session' && packet.pane === 'parked') {
                const state = coordinator.rooms.get(workspace.id);
                assert.equal(state.sessionIds.parked, 'old');
                assert.equal(coordinator.pane(state, 'parked').worktreeParked, true);
                assert.equal(packet.replacesSessionId, 'old');
                coordinator.bindingAck({ ...packet, ok: true });
            }
        }, null, (pane, state) => ({
            async connect(old) {
                opened.push({ old, directory: resolvePaneDirectory(pane, state) });
                if (old) throw new Error('Original session unavailable');
                this.sessionId = 'new';
            },
            async prompt(text) { prompts.push(text); return 'answer'; },
            close() {}
        }));
        try {
            await coordinator.fromUser({ workspace, pane: 'parked', id: 'old-attempt', text: 'request' });
            assert.ok(events.some(event => event.run === 'old-attempt' && event.recoveryRequired && event.canRestart));
            await coordinator.fromUser({
                workspace: { ...workspace, contextHandoffs: { parked: 'previous context' } },
                pane: 'parked', id: 'confirmed-replacement', text: 'request', restartParked: true
            });
            assert.deepEqual(opened, [{ old: 'old', directory: os.tmpdir() }, { old: undefined, directory: os.tmpdir() }]);
            assert.deepEqual(prompts, ['previous context\n\n[用户最新指令]\nrequest']);
            assert.ok(events.some(event => event.type === 'paneParkState' && event.parked === false));
            assert.equal(coordinator.rooms.get(workspace.id).sessionIds.parked, 'new');
        } finally { coordinator.close(); }
    });

    test('parked SSH binding mismatch prevents both resume and direct restart', async () => {
        const events = [];
        const ws = {
            id: '8e000000000000000000000000000000', main: 'main', directory: os.tmpdir(),
            ssh: { host: 'different-host', port: 22, directory: '/project' },
            panes: [
                { id: 'main', agent: 'Antigravity', isMain: true },
                { id: 'peer', agent: 'Codex', useSsh: true, worktreePath: '/old-worktree', worktreeParked: true }
            ],
            sessionIds: { peer: 'original' },
            sessionBindings: { peer: { host: 'original-host', port: 22, directory: '/old-worktree' } }
        };
        let connections = 0;
        const coordinator = new Coordinator(event => events.push(event), 'fixture', () => {
            connections++;
            return { async connect() { this.sessionId = 'original'; }, async prompt() { return 'unexpected'; }, close() {} };
        });
        try {
            await coordinator.fromUser({ workspace: ws, id: 'resume-original', pane: 'peer', text: 'resume' });
            await coordinator.fromUser({ workspace: ws, id: 'restart-original', pane: 'peer', text: 'resume', restartParked: true });
            const failures = events.filter(e => e.type === 'finish' && e.pane === 'peer');
            assert.equal(failures.length, 2);
            for (const failure of failures) {
                assert.equal(failure.recoveryRequired, true);
                assert.equal(failure.canRestart, false);
                assert.match(failure.text, /SSH/);
            }
            assert.equal(connections, 0);
        } finally {
            coordinator.close();
        }
    });

    test('parallel spawn calls reserve the last active slot before emitting the request', async () => {
        const events = [];
        const ws = {
            id: '8f000000000000000000000000000000', main: 'main', directory: os.tmpdir(),
            orchestrator: { maxAutoPeers: 1 },
            panes: [{ id: 'main', agent: 'Antigravity', isMain: true }]
        };
        const coordinator = new Coordinator(event => events.push(event), 'fixture');
        try {
            const room = coordinator.room(ws);
            room.turns.set('main', { id: 'spawn-two' });
            const first = coordinator.tool(ws.id, 'main', 'spawn_agent', { agent: 'Codex' });
            const second = coordinator.tool(ws.id, 'main', 'spawn_agent', { agent: 'Codex' });
            const requests = events.filter(e => e.type === 'spawnRequest');
            for (const request of requests)
                coordinator.spawnResult({ id: request.id, ok: true, pane: { id: request.id, agent: 'Codex' } });
            const results = await Promise.allSettled([first, second]);
            assert.equal(requests.length, 1);
            assert.equal(results[0].status, 'fulfilled');
            assert.match(results[1].reason?.message || '', /活跃辅助窗格数量已达上限/);
        } finally {
            coordinator.close();
        }
    });

    test('peer creation defaults to a Worktree for project tasks according to policy', async () => {
        const cases = [
            [{ task_type: 'project' }, true, true],
            [{ task_type: 'chat' }, true, false],
            [{}, true, false],
            [{ task_type: 'project' }, false, false],
            [{ task_type: 'project', use_worktree: false }, true, false],
            [{ use_worktree: true }, false, true]
        ];
        for (const [args, autoWorktreeForPeers, expected] of cases) {
            const ws = {
                id: '89000000000000000000000000000000', main: 'main', directory: os.tmpdir(),
                orchestrator: { autoWorktreeForPeers },
                panes: [{ id: 'main', agent: 'Antigravity', isMain: true }]
            };
            let request;
            const coordinator = new Coordinator(event => {
                if (event.type !== 'spawnRequest') return;
                request = event;
                coordinator.spawnResult({ id: event.id, ok: true, pane: { id: 'peer', agent: 'Codex' } });
            }, 'fixture');
            try {
                coordinator.room(ws).turns.set('main', { id: 'turn' });
                await coordinator.tool(ws.id, 'main', 'spawn_agent', { agent: 'Codex', reason: 'fixture', ...args });
                assert.equal(request.useWorktree, expected, JSON.stringify({ args, autoWorktreeForPeers }));
                assert.equal(request.requireConfirm, false);
            } finally { coordinator.close(); }
        }
    });

    test('spawn_agent isolates the selected nested repository when the main workspace has no Git repository', async t => {
        const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-spawn-workspace-'));
        const repo = path.join(directory, 'nested project');
        fs.mkdirSync(repo);
        const git = (...args) => execFileSync('git', ['-C', repo, ...args], { encoding: 'utf8', stdio: 'pipe' });
        git('init');
        git('-c', 'user.name=Baton Tests', '-c', 'user.email=test@example.test', 'commit', '--allow-empty', '-m', 'initial');
        const main = { id: 'main', agent: 'Antigravity', isMain: true };
        const ws = { id: 'ab000000000000000000000000000000', main: main.id, directory, panes: [main] };
        const events = [];
        let request;
        const coordinator = new Coordinator(event => {
            events.push(event);
            if (event.type !== 'spawnRequest') return;
            request = event;
            const peer = { id: 'peer', agent: 'Codex', directory: event.workspaceDirectory };
            void coordinator.worktree({
                id: 'isolate', action: 'create', workspace: ws.id, spawnRequestId: event.id, pane: peer.id,
                settings: { ...ws, panes: [main, peer] }, baseDir: peer.directory || ws.directory
            }).then(() => {
                const result = events.find(item => item.type === 'worktreeResult' && item.run === 'isolate');
                const worktree = result.ok ? { worktreePath: result.worktreePath, worktreeBranch: result.branch, worktreeBaseDir: result.baseDir } : {};
                coordinator.spawnResult({ id: event.id, ok: true, pane: { ...peer, ...worktree } });
            });
        }, 'fixture');
        t.after(() => { coordinator.close(); fs.rmSync(directory, { recursive: true, force: true }); });
        coordinator.room(ws).turns.set(main.id, { id: 'turn' });
        const result = JSON.parse(await coordinator.tool(ws.id, main.id, 'spawn_agent', {
            agent: 'Codex', reason: 'nested project', workspace: repo, task_type: 'project'
        }));
        assert.equal(request.workspaceDirectory, repo);
        assert.equal(request.useWorktree, true);
        assert.ok(result.pane.worktreeBranch);
        assert.match(path.basename(result.pane.workspace), /^nested project-codex-peer-/);
        assert.equal(git('rev-parse', 'HEAD').trim(),
            execFileSync('git', ['-C', result.pane.workspace, 'rev-parse', 'HEAD'], { encoding: 'utf8' }).trim());
    });

    test('spawn_agent rejects relative workspace paths before reserving a pane', async t => {
        const main = { id: 'main', agent: 'Antigravity', isMain: true };
        const ws = { id: 'ab100000000000000000000000000000', main: main.id, directory: os.tmpdir(), panes: [main] };
        let requested = false;
        const coordinator = new Coordinator(event => {
            if (event.type !== 'spawnRequest') return;
            requested = true;
            coordinator.spawnResult({ id: event.id, ok: true, pane: { id: 'peer', agent: 'Codex' } });
        }, 'fixture');
        t.after(() => coordinator.close());
        const active = coordinator.room(ws);
        active.turns.set(main.id, { id: 'turn' });
        await assert.rejects(coordinator.tool(ws.id, main.id, 'spawn_agent', {
            agent: 'Codex', reason: 'relative path', workspace: 'nested/project', task_type: 'project'
        }), /绝对路径/);
        assert.equal(requested, false);
        assert.equal(active.spawnReservations.size, 0);
    });

    test('SSH spawn and Worktree creation preserve a repository name ending in a space', { skip: process.platform === 'win32' }, async t => {
        const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-spawn-exact-'));
        t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
        const repo = path.join(directory, 'repo ');
        for (const location of [repo.trimEnd(), repo]) {
            fs.mkdirSync(location);
            execFileSync('git', ['-C', location, 'init'], { stdio: 'pipe' });
            execFileSync('git', ['-C', location, '-c', 'user.name=Baton Tests', '-c', 'user.email=test@example.test',
                'commit', '--allow-empty', '-m', location === repo ? 'selected' : 'different'], { stdio: 'pipe' });
        }
        const ssh = path.join(directory, 'ssh');
        fs.writeFileSync(ssh, '#!/bin/bash\nremote="${!#}"\nexec /bin/bash -c "${remote/#bash -lc /bash --noprofile --norc -c }"\n', { mode: 0o700 });
        const ws = {
            id: 'ab200000000000000000000000000000', main: 'main', directory,
            ssh: { host: 'fixture', directory },
            panes: [{ id: 'main', agent: 'Antigravity', isMain: true, useSsh: true }]
        };
        let requested;
        const coordinator = new Coordinator(event => {
            if (event.type !== 'spawnRequest') return;
            requested = event.workspaceDirectory;
            coordinator.spawnResult({ id: event.id, ok: true,
                pane: { id: 'peer', agent: 'Codex', useSsh: true, directory: requested } });
        }, 'fixture');
        t.after(() => coordinator.close());
        coordinator.room(ws).turns.set(ws.main, { id: 'turn' });
        await coordinator.tool(ws.id, ws.main, 'spawn_agent', {
            agent: 'Codex', reason: 'exact path', runtime: 'ssh', workspace: repo, task_type: 'project'
        });
        assert.equal(requested, repo + '/');
        const isolated = await worktreeCreate(requested, 'peer', 'Codex', ws.ssh, { ...process.env, COLLAB_SSH: ssh });
        assert.equal(isolated.baseDir, repo + '/');
        assert.equal(execFileSync('git', ['-C', isolated.worktreePath, 'log', '-1', '--format=%s'], { encoding: 'utf8' }).trim(), 'selected');
    });

    test('Worktree requests reject creating a main pane Worktree and allow reviewing an existing one', async () => {
        const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-main-worktree-'));
        const repo = path.join(dir, 'repo');
        const git = (...args) => execFileSync('git', ['-C', repo, ...args], { encoding: 'utf8', stdio: 'pipe' });
        const events = [];
        const coordinator = new Coordinator(event => events.push(event), 'fixture');
        const ws = {
            id: '8a000000000000000000000000000000', main: 'main', directory: repo,
            panes: [{ id: 'main', agent: 'Codex', isMain: true }]
        };
        try {
            fs.mkdirSync(repo);
            git('init');
            git('-c', 'user.name=Baton Tests', '-c', 'user.email=test@example.test', 'commit', '--allow-empty', '-m', 'initial');
            const initialWorktrees = git('worktree', 'list', '--porcelain');
            await coordinator.worktree({ id: 'create', workspace: ws.id, settings: ws, pane: 'main', action: 'create', baseDir: repo });
            const rejected = events.find(event => event.run === 'create');
            assert.equal(rejected.ok, false);
            assert.match(rejected.text, /主窗格/);
            assert.equal(git('worktree', 'list', '--porcelain'), initialWorktrees);

            const { worktreePath, branch } = await worktreeCreate(repo, 'legacy-main', 'Codex');
            Object.assign(ws.panes[0], { worktreePath, worktreeBranch: branch, worktreeBaseDir: repo });
            coordinator.room(ws);
            await coordinator.worktree({ id: 'review', workspace: ws.id, pane: 'main', action: 'status', baseDir: repo, worktreePath, branch });
            assert.equal(events.find(event => event.run === 'review').ok, true);
        } finally {
            coordinator.close();
            fs.rmSync(dir, { recursive: true, force: true });
        }
    });

    test('Worktree merge and cleanup exclude runs and preserve metadata after Git failure', async () => {
        const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-wt-lock-'));
        const repo = path.join(dir, 'repo');
        const git = (...args) => execFileSync('git', ['-C', repo, ...args], { stdio: 'pipe' });
        fs.mkdirSync(repo);
        let release;
        const blocked = new Promise(resolve => { release = resolve; });
        const events = [];
        const coordinator = new Coordinator(event => events.push(event), 'fixture', () => ({
            async connect() { this.sessionId = 'bound'; },
            async prompt() { return blocked; },
            close() {}
        }));
        try {
            git('init');
            git('config', 'user.email', 'test@example.test');
            git('config', 'user.name', 'Baton Tests');
            git('commit', '--allow-empty', '-m', 'initial');
            const worktree = await worktreeCreate(repo, 'peer', 'Codex');
            const ws = {
                id: '9a000000000000000000000000000000', main: 'main', directory: repo,
                panes: [
                    { id: 'main', agent: 'Antigravity', isMain: true },
                    { id: 'peer', agent: 'Codex', worktreePath: worktree.worktreePath,
                        worktreeBranch: worktree.branch, worktreeBaseDir: repo }
                ],
                sessionIds: { peer: 'bound' }
            };
            const packet = { workspace: ws.id, pane: 'peer', action: 'mergeClean', baseDir: repo,
                worktreePath: worktree.worktreePath, branch: worktree.branch };
            const active = coordinator.fromUser({ workspace: ws, id: 'first', pane: 'peer', text: 'hold' });
            await coordinator.worktree({ ...packet, id: 'busy' });
            assert.equal(events.find(e => e.run === 'busy').ok, false);
            release('done');
            await active;
            const lockPath = path.join(repo, '.git', 'refs', 'heads', worktree.branch + '.lock');
            fs.writeFileSync(lockPath, '');
            const room = coordinator.rooms.get(ws.id);
            room.turns.set('main', { id: 'delegating', replies: 0 });
            const cleanup = coordinator.worktree({ ...packet, id: 'git-fail' });
            try {
                for (const tool of ['ask_agent', 'dispatch_agent']) {
                    await assert.rejects(coordinator.tool(ws.id, 'main', tool, { agent: 'peer', message: 'blocked' }), /正在处理 Git Worktree/);
                }
                assert.equal(room.asyncJobs.size, 0);
                assert.equal(room.turns.get('main').replies, 0);
            } finally { room.turns.delete('main'); }
            await coordinator.fromUser({ workspace: ws, id: 'during-merge', pane: 'peer', text: 'blocked' });
            assert.equal(events.some(e => e.run === 'during-merge' && e.type === 'start'), false);
            await cleanup;
            assert.equal(events.find(e => e.run === 'git-fail').ok, false);
            assert.equal(room.sessionIds.peer, 'bound');
            assert.equal(coordinator.pane(room, 'peer').worktreePath, worktree.worktreePath);
        } finally {
            release('done');
            coordinator.close();
            fs.rmSync(dir, { recursive: true, force: true });
        }
    });

    test('Worktree review includes committed changes and refuses cleanup after new writes', async () => {
        const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-wt-diff-'));
        const repo = path.join(dir, 'repo');
        const git = (cwd, ...args) => execFileSync('git', ['-C', cwd, ...args], { stdio: 'pipe' });
        fs.mkdirSync(repo);
        try {
            git(repo, 'init');
            git(repo, 'config', 'user.email', 'test@example.test');
            git(repo, 'config', 'user.name', 'Baton Tests');
            git(repo, 'commit', '--allow-empty', '-m', 'initial');
            const worktree = await worktreeCreate(repo, 'peer', 'Codex');
            fs.writeFileSync(path.join(worktree.worktreePath, 'committed.txt'), 'committed change\n');
            git(worktree.worktreePath, 'add', 'committed.txt');
            git(worktree.worktreePath, 'commit', '-m', 'peer commit');
            let status = await worktreeStatus(worktree.worktreePath);
            assert.equal(status.fileCount, 1);
            assert.match(status.diff, /\+committed change/);
            const merged = await worktreeMerge(repo, worktree.worktreePath, worktree.branch);
            fs.writeFileSync(path.join(worktree.worktreePath, 'later.txt'), 'new work');
            await assert.rejects(worktreeRemove(repo, worktree.worktreePath, worktree.branch, null, process.env, merged.snapshot), /改动/);
            assert.equal(fs.readFileSync(path.join(worktree.worktreePath, 'later.txt'), 'utf8'), 'new work');
        } finally {
            fs.rmSync(dir, { recursive: true, force: true });
        }
    });

    test('turn timeout renews on text, tool calls, command output deltas, and pauses safely during approval waits', async () => {
        assert.equal(TURN_IDLE_TIMEOUT, 30 * 60 * 1000);
        assert.equal(TURN_MAX_TIMEOUT, 0);

        const makeMockCodex = (idleTimeoutMs, approvalHandler = async () => true) => {
            const ws = { id: '88000000000000000000000000000000', main: 'codex', directory: os.tmpdir(), panes: [{ id: 'codex', agent: 'Codex', name: 'Codex', isMain: true }] };
            const session = new AgentSession(
                ws.panes[0],
                ws,
                (type, payload) => type === 'approval' ? approvalHandler(payload) : true,
                null,
                () => ({ protocol: 'codex', command: 'mock', args: [], cwd: os.tmpdir(), agentDirectory: os.tmpdir() }),
                { idleTimeoutMs }
            );
            session.sessionId = 'thread-1';
            session.peer = {
                closed: false,
                closing: false,
                async call(method) {
                    if (method === 'turn/start') return { turn: { id: 'turn-1' } };
                    return {};
                },
                notify() {}
            };
            return session;
        };

        // 1. Codex: reasoning, tool call, commandExecution outputDelta (even with snake_case thread_id), and mcp progress keep idle timer alive
        const activeCodex = makeMockCodex(80);
        assert.equal(activeCodex.maxTimeoutMs, 0);
        const activePromise = activeCodex.prompt('long task', null, null, {});
        const codexHeartbeats = [
            ['item/reasoning/textDelta', { threadId: 'thread-1', turnId: 'turn-1', delta: 'thinking...' }],
            ['item/started', { threadId: 'thread-1', turnId: 'turn-1', item: { type: 'commandExecution', command: 'npm test' } }],
            ['item/commandExecution/outputDelta', { thread_id: 'thread-1', delta: 'running 1/50...\n' }],
            ['item/mcpToolCall/progress', { threadId: 'thread-1', turnId: 'turn-1', progress: 50 }],
            ['item/completed', { threadId: 'thread-1', turnId: 'turn-1', item: { type: 'commandExecution', command: 'npm test' } }]
        ];
        for (const [m, p] of codexHeartbeats) {
            await new Promise(r => setTimeout(r, 40));
            activeCodex.event(m, p);
        }
        activeCodex.event('item/agentMessage/delta', { threadId: 'thread-1', turnId: 'turn-1', itemId: 'm1', delta: 'done after tool heartbeats' });
        activeCodex.event('turn/completed', { threadId: 'thread-1', turn: { id: 'turn-1', status: 'completed' } });
        assert.equal(await activePromise, 'done after tool heartbeats');

        // 2. Approval wait pauses idle timer beyond idleTimeoutMs; resuming still enforces timeout if truly silent afterward
        const approvalSession = makeMockCodex(70, async () => {
            await new Promise(r => setTimeout(r, 150)); // longer than 70ms idle timeout
            return true;
        });
        const approvalTurn = approvalSession.prompt('needs approval', null, null, { approvalMode: 'manual' });
        await new Promise(r => setTimeout(r, 25));
        const decision = await approvalSession.serverRequest('item/commandExecution/requestApproval', {
            threadId: 'thread-1', turnId: 'turn-1', command: 'pytest'
        });
        assert.equal(decision.decision, 'accept');
        approvalSession.event('item/agentMessage/delta', { threadId: 'thread-1', turnId: 'turn-1', itemId: 'm2', delta: 'approved ok' });
        approvalSession.event('turn/completed', { threadId: 'thread-1', turn: { id: 'turn-1', status: 'completed' } });
        assert.equal(await approvalTurn, 'approved ok');

        // 3. Approval callback throwing an error MUST still resume idle timer via try/finally (no leaked pauseCount)
        const errorApprovalSession = makeMockCodex(70, async () => {
            await new Promise(r => setTimeout(r, 40));
            throw new Error('approval ui exploded');
        });
        const errTurnPromise = errorApprovalSession.prompt('approval throw', null, null, { approvalMode: 'manual' });
        await new Promise(r => setTimeout(r, 20));
        await assert.rejects(
            errorApprovalSession.serverRequest('item/commandExecution/requestApproval', { threadId: 'thread-1', turnId: 'turn-1', command: 'ls' }),
            /approval ui exploded/
        );
        await assert.rejects(errTurnPromise, /连续 .* 无输出或活动/);

        // 4. ACP: tool_call_update and terminal/* progress notifications renew idle timer
        const acpWs = { id: '89000000000000000000000000000000', main: 'antigravity', directory: os.tmpdir(), panes: [{ id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true }] };
        let resolveAcpRpc;
        const acpSession = new AgentSession(acpWs.panes[0], acpWs, () => true, null, () => ({ protocol: 'acp', command: 'mock', args: [], cwd: os.tmpdir(), agentDirectory: os.tmpdir() }), { idleTimeoutMs: 80 });
        acpSession.sessionId = 'acp-1';
        acpSession.peer = {
            closed: false,
            closing: false,
            call(method) {
                if (method === 'session/prompt') return new Promise(resolve => { resolveAcpRpc = resolve; });
                return Promise.resolve({});
            },
            notify() {}
        };
        const acpPromise = acpSession.prompt('acp tool task', null, null, {});
        for (let i = 0; i < 4; i++) {
            await new Promise(r => setTimeout(r, 40));
            if (i % 2 === 0) {
                acpSession.event('session/update', { sessionId: 'acp-1', update: { sessionUpdate: i === 0 ? 'tool_call' : 'tool_call_update',
                    toolCallId: 'tc1', kind: 'execute', title: 'pytest', status: 'in_progress' } });
            } else {
                acpSession.event('terminal/output', { sessionId: 'acp-1', chunk: 'passed 10/20\n' });
            }
        }
        acpSession.event('session/update', { sessionId: 'acp-1', update: { sessionUpdate: 'agent_message_chunk', messageId: 'a1', content: { type: 'text', text: 'acp done' } } });
        resolveAcpRpc({ stopReason: 'end_turn' });
        assert.equal(await acpPromise, 'acp done');

        // 5. Complete silence still triggers idle timeout cleanly
        const idleSession = makeMockCodex(70);
        await assert.rejects(() => idleSession.prompt('silent task', null, null, {}), /连续 .* 无输出或活动/);
    });

    test('review decisions accept a single complete object or fence and reject surrounding text and non-booleans', () => {
        assert.deepEqual(parseReviewDecision('  ```json\n{"allow":false,"reason":"ok"}\n```  '), { allow: false, reason: 'ok' });
        assert.deepEqual(parseReviewDecision('```\n{"allow":true}\n```'), { allow: true, reason: '' });
        for (const reply of ['说明：{"allow":true}', '{"allow":true} 后记', '{"allow":true}\n{"allow":false}',
            '[{"allow":true}]', '{"allow":"true"}', '{"allow":1}', '```json\n{"allow":true}\n```\n```\n{"allow":false}\n```']) {
            assert.equal(parseReviewDecision(reply), null, reply);
        }
    });

    test('only work output attributed to the active turn renews the idle timer', async () => {
        for (const protocol of ['codex', 'acp']) {
            const session = new AgentSession(room.panes[0], room, () => true, null,
                () => ({ protocol, command: 'mock', args: [], cwd: os.tmpdir() }));
            session.sessionId = 'active';
            let ticks = 0;
            session.turn = { id: 'current', options: {}, tools: new Map(), items: new Map(), messages: [], text: '', timeline: [],
                toolCount: 0, toolEpoch: 0, touch: () => { ticks++; } };
            if (protocol === 'codex') {
                session.event('thread/tokenUsage/updated', { threadId: 'active', tokenUsage: {} });
                session.event('item/reasoning/textDelta', { threadId: 'other', turnId: 'current', delta: 'unrelated' });
                session.event('item/reasoning/textDelta', { delta: 'no thread ID' });
                session.event('item/reasoning/textDelta', { threadId: 'active', turnId: 'previous', delta: 'late' });
                session.event('item/commandExecution/outputDelta', { threadId: 'active', itemId: 'unknown', delta: 'late tool output' });
                session.event('item/reasoning/textDelta', { threadId: 'active', turnId: 'current', delta: '' });
                await assert.rejects(session.serverRequest('other/request', { threadId: 'other' }), /不支持/);
                assert.equal(ticks, 0);
                session.event('item/reasoning/textDelta', { threadId: 'active', turnId: 'current', delta: 'thinking' });
                session.event('item/started', { threadId: 'active', turnId: 'current', item: { id: 'command', type: 'commandExecution' } });
                session.event('item/commandExecution/outputDelta', { threadId: 'active', itemId: 'command', delta: 'still running' });
                assert.equal(ticks, 3);
            } else {
                session.event('session/update', { sessionId: 'active', update: { sessionUpdate: 'usage_update', used: 2 } });
                session.event('session/update', { sessionId: 'other', update: { sessionUpdate: 'tool_call', toolCallId: 'work' } });
                session.event('terminal/output', { chunk: 'no session ID' });
                session.event('terminal/output', { sessionId: 'active', turnId: 'previous', chunk: 'late' });
                assert.equal(ticks, 0);
                session.event('session/update', { sessionId: 'active', update: { sessionUpdate: 'tool_call', toolCallId: 'work' } });
                session.event('session/update', { sessionId: 'active', update: { sessionUpdate: 'tool_call_update', toolCallId: 'work', status: 'completed' } });
                session.event('terminal/output', { sessionId: 'active', chunk: 'command output' });
                assert.equal(ticks, 3);
            }
        }
    });

    test('malformed CLI notification fails only the originating connection', async () => {
        const makeSession = () => new AgentSession(room.panes[0], room, () => true, null,
            () => ({ protocol: 'codex', command: process.execPath, args: [__filename, 'wire', 'codex'], cwd: os.tmpdir() }));
        const bad = makeSession();
        const healthy = makeSession();
        try {
            await Promise.all([bad.connect(), healthy.connect()]);
            await Promise.all([
                assert.rejects(bad.prompt('malformed', null, null, {}), /协议错误/),
                healthy.prompt('normal', null, null, {}).then(answer => assert.equal(answer, 'OK'))
            ]);
            assert.match(await healthy.checkConnection(), /已连接/);
        } finally { bad.close(); healthy.close(); }
    });

    test('host validates malformed incoming packets, continues serving, and acknowledges shutdown', async () => {
        const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-host-'));
        const child = spawn(process.execPath, [path.join(__dirname, '../src/AgentBridge.cjs'), path.join(folder, 'endpoint.json')], { stdio: ['pipe', 'pipe', 'pipe'] });
        const seen = [];
        const lines = readline.createInterface({ input: child.stdout });
        const exited = new Promise(resolve => child.once('close', resolve));
        const timeout = setTimeout(() => child.kill(), 5000);
        lines.on('line', line => {
            const packet = JSON.parse(line);
            seen.push(packet);
            if (packet.type === 'ready') {
                const wait = JSON.stringify({ type: 'setMainWaiting', workspace: room, enabled: true });
                const invalidWait = JSON.stringify({ type: 'setMainWaiting', workspace: room, enabled: 'yes' });
                const edit = JSON.stringify({ type: 'prepareMessageEdit', workspace: room, pane: room.main, id: 'edit' });
                for (const data of ['null', '[]', '{"type":"connect","id":"bad","panes":[null],"workspace":[]}', wait, invalidWait,
                    edit, '{"type":"listSshHosts","id":"good"}']) child.stdin.write(data + '\n');
            }
            if (packet.run === 'good') child.stdin.end('{"type":"shutdown"}\n');
        });
        try {
            assert.equal(await exited, 0);
            assert.equal(seen.filter(packet => packet.type === 'protocolError').length, 4);
            assert.ok(seen.some(packet => packet.type === 'asyncJobs' && packet.manualWaiting && packet.waitingPeerCount === 0));
            assert.ok(seen.some(packet => packet.type === 'messageEditReady' && packet.run === 'edit' && packet.ok));
            assert.ok(seen.some(packet => packet.type === 'sshHostsResult' && packet.run === 'good'));
            assert.ok(seen.some(packet => packet.type === 'shutdownComplete'));
        } finally { clearTimeout(timeout); fs.rmSync(folder, { recursive: true, force: true }); }
    });

    test('host streams bounded ordered deltas without repeating completed text in finish', async () => {
        const events = [];
        const host = new Coordinator(packet => events.push(packet), null,
            (pane, ws, handler) => new AgentSession(pane, ws, handler, null,
                () => ({ protocol: 'codex', command: process.execPath, args: [__filename, 'wire', 'codex'], cwd: os.tmpdir() })));
        try {
            await host.fromUser({ workspace: room, pane: 'codex', id: 'long-stream', text: 'large' });
            const stream = events.filter(packet => packet.type === 'reply' && packet.run === 'long-stream');
            for (const channel of ['preview', 'final']) {
                const packets = stream.filter(packet => packet.channel === channel);
                assert.ok(packets.length > 1);
                assert.deepEqual(packets.map(packet => packet.sequence), [...packets.keys()]);
                assert.equal(packets.map(packet => packet.delta).join(''), '甲😀'.repeat(34000));
                assert.ok(packets.every(packet => Buffer.byteLength(JSON.stringify(packet)) <= 100000));
            }
            const finish = events.find(packet => packet.type === 'finish' && packet.run === 'long-stream');
            assert.equal(finish.ok, true);
            assert.ok(Buffer.byteLength(JSON.stringify(finish)) < 1024);
            assert.equal(finish.text, undefined);
        } finally { host.close(); }
    });

    test('a pending room closes after its in-flight native probe settles', async () => {
        let releaseProbe;
        let closed = 0;
        const coordinator = new Coordinator(() => {}, null, () => ({
            async connect() { this.sessionId = 'session'; },
            checkConnection() { return new Promise(resolve => { releaseProbe = resolve; }); },
            close() { closed++; }
        }));
        const probing = coordinator.probe({ workspace: room, id: 'probe', panes: [room.main] });
        try {
            await waitForWake(() => releaseProbe);
            coordinator.closeRoom(room.id);
            assert.equal(coordinator.rooms.get(room.id).pendingClose, true);
            assert.equal(closed, 0);
            releaseProbe('connected');
            await probing;
            assert.equal(closed, 1);
            assert.equal(coordinator.rooms.has(room.id), false);
        } finally { coordinator.close(); }
    });

    test('a room closed while a peer is running retains the result for its next activation', async t => {
        const fixture = wakeFixture(t);
        await fixture.send('dispatch', [['a', 'all']]);
        await waitForWake(() => fixture.peers.has('a'));
        fixture.coordinator.closeRoom(fixture.workspace.id);
        fixture.peers.get('a').resolve('result kept for reopening');
        await waitForWake(() => !fixture.coordinator.rooms.has(fixture.workspace.id));
        assert.deepEqual(fixture.wakes(), []);
        fixture.coordinator.sync(fixture.workspace);
        await waitForWake(() => fixture.wakes().length === 1);
        assert.match(fixture.wakes()[0], /result kept for reopening/);
    });

    test('upgraded chats deliver the capability update once, on a successful main turn', async t => {
        const ws = {
            ...room,
            main: 'antigravity',
            appVersion: '1.1.0.0',
            sessionIds: { antigravity: 'saved-main', workbuddy: 'saved-peer' }
        };
        const events = [];
        const prompts = new Map();
        const makeAgent = (pane, workspace, handler) => {
            const session = new AgentSession(pane, workspace, handler, null, () => ({ protocol: 'acp' }));
            session.connect = async oldSessionId => {
                if (session.sessionId) return;
                session.sessionId = await session.openAcp(oldSessionId);
                session.sessionPersistent = true;
            };
            session.peer = {
                notify() {},
                close() {},
                async call(method, params) {
                    if (method === 'initialize') return { agentCapabilities: { sessionCapabilities: { resume: {} } } };
                    if (method === 'session/resume') return {};
                    if (method === 'session/new') return { sessionId: 'new-session' };
                    if (method !== 'session/prompt') return {};
                    const message = params.prompt.at(-1).text;
                    prompts.set(message, params.prompt.map(block => block.text).join('\n'));
                    if (message === 'failed') throw new Error('fixture failure');
                    session.event('session/update', { sessionId: session.sessionId, update: {
                        sessionUpdate: 'agent_message_chunk', content: { type: 'text', text: 'ok' }
                    } });
                    return { stopReason: 'end_turn' };
                }
            };
            return session;
        };
        const openHost = () => {
            const host = new Coordinator(event => events.push(event), 'fixture', makeAgent);
            t.after(() => host.close());
            return host;
        };
        const send = async (host, settings, id, pane = settings.main) => {
            await host.fromUser({ workspace: settings, pane, id, text: id });
            return events.find(event => event.type === 'finish' && event.run === id);
        };

        const upgraded = openHost();
        upgraded.sync(ws);
        assert.equal(prompts.size, 0);
        assert.equal((await send(upgraded, ws, 'peer', 'workbuddy')).mainCapabilityVersion, undefined);
        assert.doesNotMatch(prompts.get('peer'), /Baton capability update/);

        const failed = await send(upgraded, ws, 'failed');
        assert.equal(failed.ok, false);
        assert.equal(failed.mainCapabilityVersion, undefined);
        assert.match(prompts.get('failed'), /Baton capability update/);

        const delivered = await send(upgraded, ws, 'delivered');
        assert.equal(delivered.mainCapabilityVersion, '1.1.0.0');
        assert.match(prompts.get('delivered'), /Baton capability update[\s\S]*list_agents[\s\S]*spawn_agent\.workspace/);
        assert.doesNotMatch(prompts.get('delivered'), /You own the task end-to-end/);

        assert.equal((await send(upgraded, ws, 'stale settings')).mainCapabilityVersion, undefined);
        assert.doesNotMatch(prompts.get('stale settings'), /Baton capability update/);

        const reopened = openHost();
        const saved = { ...ws, mainCapabilityVersion: delivered.mainCapabilityVersion };
        await send(reopened, saved, 'reopened');
        assert.doesNotMatch(prompts.get('reopened'), /Baton capability update/);

        const fresh = openHost();
        const newChat = await send(fresh, { ...ws, sessionIds: {} }, 'new chat');
        assert.match(prompts.get('new chat'), /You own the task end-to-end/);
        assert.doesNotMatch(prompts.get('new chat'), /Baton capability update/);
        assert.equal(newChat.mainCapabilityVersion, '1.1.0.0');

        const updated = { ...saved, appVersion: '1.2.0.0' };
        const nextVersion = openHost();
        const first = await send(nextVersion, updated, 'history tool');
        assert.match(prompts.get('history tool'), /Baton capability update \(1\.2\.0\.0\)[\s\S]*read_agent_history/);
        assert.doesNotMatch(prompts.get('history tool'), /Baton capability update \(1\.1\.0\.0\)/);
        assert.equal(first.mainCapabilityVersion, '1.2.0.0');
        await send(nextVersion, updated, 'history tool again');
        assert.doesNotMatch(prompts.get('history tool again'), /Baton capability update/);
        await send(openHost(), { ...updated, sessionIds: {} }, 'fresh instructions');
        assert.match(prompts.get('fresh instructions'), /read_agent_history/);
        assert.doesNotMatch(prompts.get('fresh instructions'), /Baton capability update/);
    });

    test('Codex first turn after preconnection includes policy edits made after thread start', async () => {
        const ws = { ...room, orchestrator: { maxAutoPeers: 2, autoSpawnEnabled: true } };
        const session = new AgentSession(ws.panes[0], ws, () => true, null,
            () => ({ protocol: 'codex', command: 'mock', args: [], cwd: os.tmpdir() }));
        let input;
        session.peer = {
            notify() {},
            async call(method, params) {
                if (method === 'thread/start') return { thread: { id: 'thread' } };
                if (method === 'turn/start') {
                    input = params.input;
                    setImmediate(() => session.event('turn/completed', { threadId: 'thread', turn: { id: 'turn', status: 'failed' } }));
                    return { turn: { id: 'turn' } };
                }
                return {};
            }
        };
        session.sessionId = await session.openCodex();
        ws.orchestrator = { maxAutoPeers: 8, autoSpawnEnabled: true };
        await assert.rejects(session.prompt('first', null, null, {}), /本轮未完成/);
        assert.match(input[0].text, /Updated user orchestration policy:[\s\S]*\/8/);
    });

    test('ACP injects roleInstructions once on first turn, avoids re-injection on later turns, and only sends incremental policy delta when edited', async () => {
        const ws = {
            id: '66000000000000000000000000000000',
            main: 'antigravity',
            directory: os.tmpdir(),
            panes: [{ id: 'antigravity', agent: 'Antigravity', name: 'Antigravity', isMain: true }],
            orchestrator: { maxAutoPeers: 3, autoSpawnEnabled: true }
        };
        const sentPrompts = [];
        const session = new AgentSession(ws.panes[0], ws, () => true, null,
            () => ({ protocol: 'acp', command: 'mock', args: [], cwd: os.tmpdir() }));
        session.peer = {
            notify() {},
            async call(method, params) {
                if (method === 'initialize') return { agentCapabilities: {} };
                if (method === 'session/new') return { sessionId: 'acp-sess-1' };
                if (method === 'session/prompt') {
                    sentPrompts.push(params.prompt.map(item => item.text).join(''));
                    session.event('session/update', {
                        sessionId: 'acp-sess-1',
                        update: { sessionUpdate: 'agent_message_chunk', content: { type: 'text', text: 'ok-' + sentPrompts.length } }
                    });
                    return { stopReason: 'end_turn' };
                }
                return {};
            }
        };
        session.sessionId = await session.openAcp();

        // Turn 1: full roleInstructions injected once
        await session.prompt('turn 1', null, null, {});
        assert.match(sentPrompts[0], /\[Collaboration Chat context\]/);
        assert.match(sentPrompts[0], /You own the task end-to-end/);

        // Turn 2: zero repeated context injection (KV cache friendly)
        await session.prompt('turn 2', null, null, {});
        assert.equal(sentPrompts[1], 'turn 2');

        // Turn 3 after policy edit: only concise incremental policy update
        ws.orchestrator = { maxAutoPeers: 7, autoSpawnEnabled: true };
        await session.prompt('turn 3', null, null, {});
        assert.match(sentPrompts[2], /Updated user orchestration policy:[\s\S]*\/7/);
        assert.doesNotMatch(sentPrompts[2], /You own the task end-to-end/);

        // Turn 4 with unchanged policy: back to zero repeated injection
        await session.prompt('turn 4', null, null, {});
        assert.equal(sentPrompts[3], 'turn 4');
    });

    test('Worktree status returns per-file numstat and worktreeFileDiff fetches single-file diff on demand with traversal guard', async () => {
        const tmpRepo = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-filediff-'));
        try {
            const git = args => execFileSync('git', args, { cwd: tmpRepo, stdio: 'pipe' });
            git(['init', '-b', 'main']);
            git(['config', 'user.name', 'Test']);
            git(['config', 'user.email', 'test@example.com']);
            fs.writeFileSync(path.join(tmpRepo, 'a.txt'), 'line1\nline2\n');
            fs.writeFileSync(path.join(tmpRepo, 'b.txt'), 'alpha\n');
            git(['add', '.']);
            git(['commit', '-m', 'init']);

            const created = await worktreeCreate(tmpRepo, 'codex', 'Codex');
            fs.writeFileSync(path.join(created.worktreePath, 'a.txt'), 'line1\nline2-edited\nline3\n');
            fs.writeFileSync(path.join(created.worktreePath, 'new-file.txt'), 'hello\nworld\n');

            const st = await worktreeStatus(created.worktreePath, null, process.env, tmpRepo);
            assert.ok(Array.isArray(st.fileStats));
            const aStat = st.fileStats.find(item => item.path === 'a.txt');
            assert.ok(aStat);
            assert.equal(aStat.added, 2);
            assert.equal(aStat.removed, 1);
            assert.equal(st.totalAdded, 2);
            assert.equal(st.totalRemoved, 1);

            const singleA = await worktreeFileDiff(created.worktreePath, 'a.txt', null, process.env, tmpRepo);
            assert.match(singleA.diff, /\+line2-edited/);
            assert.match(singleA.diff, /\+line3/);
            assert.doesNotMatch(singleA.diff, /new-file\.txt/);

            const singleNew = await worktreeFileDiff(created.worktreePath, 'new-file.txt', null, process.env, tmpRepo);
            assert.match(singleNew.diff, /\+hello/);
            assert.match(singleNew.diff, /\+world/);

            await assert.rejects(worktreeFileDiff(created.worktreePath, '../secret.txt', null, process.env, tmpRepo), /上级目录跳转/);
            await worktreeRemove(tmpRepo, created.worktreePath, created.branch);
        } finally {
            fs.rmSync(tmpRepo, { recursive: true, force: true });
        }
    });

    test('generateHandoff reuses live session to write structured handoff memo and reports clean fallback error if unavailable', async () => {
        const events = [];
        const prompted = [];
        const ws = {
            id: '77000000000000000000000000000000',
            main: 'codex',
            directory: os.tmpdir(),
            panes: [{ id: 'codex', agent: 'Codex', name: 'Codex', isMain: true }],
            preferences: {},
            sessionIds: { codex: 'sess-live' }
        };
        const coordinator = new Coordinator(event => events.push(event), 'fixture', () => ({
            async connect(oldId) { this.sessionId = oldId || 'sess-live'; },
            async prompt(text, origin, roster, opts) {
                prompted.push({ text, skipRoleContext: opts?.skipRoleContext });
                return '1. 目标：重构模块\n2. 已改文件：src/a.cs';
            },
            close() {}
        }));

        await coordinator.generateHandoff({
            id: 'hoff-1',
            workspace: ws,
            pane: 'codex',
            reason: '准备切入独立 Worktree'
        });

        const res = events.find(e => e.type === 'handoffResult' && e.run === 'hoff-1');
        assert.ok(res);
        assert.equal(res.ok, true);
        assert.equal(res.source, 'agent');
        assert.match(res.summary, /重构模块/);
        assert.equal(prompted[0].skipRoleContext, true);

        // Without bound session -> clean ok: false for local fallback
        const wsUnbound = { ...ws, id: '88000000000000000000000000000000', sessionIds: {} };
        await coordinator.generateHandoff({ id: 'hoff-2', workspace: wsUnbound, pane: 'codex', reason: 'test' });
        const res2 = events.find(e => e.type === 'handoffResult' && e.run === 'hoff-2');
        assert.ok(res2);
        assert.equal(res2.ok, false);
    });

    test('worktreeFileDiff rejects symlink escape and truncates multi-byte UTF-8 without U+FFFD', async () => {
        const chineseText = '中文字符测试内容';
        const chineseBuf = Buffer.from(chineseText, 'utf8');
        for (let limit = 1; limit <= chineseBuf.length; limit++) {
            const sliced = trimIncompleteUtf8(chineseBuf.subarray(0, limit));
            assert.equal(sliced.includes('\uFFFD'), false);
        }

        const tmpBase = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-diff-sec-'));
        const outsideSecret = path.join(tmpBase, 'outside-secret.txt');
        const tmpRepo = path.join(tmpBase, 'repo');
        fs.writeFileSync(outsideSecret, 'TOP_SECRET_OUTSIDE\n');
        fs.mkdirSync(tmpRepo);
        const git = (args, cwd = tmpRepo) => execFileSync('git', args, { cwd, stdio: 'pipe' }).toString('utf8');
        try {
            git(['init']);
            git(['config', 'user.email', 'test@example.com']);
            git(['config', 'user.name', 'Test User']);
            fs.writeFileSync(path.join(tmpRepo, 'base.txt'), 'init\n');
            git(['add', '.']);
            git(['commit', '-m', 'init']);

            const created = await worktreeCreate(tmpRepo, 'codex', 'Codex');
            const bigUtf8 = ('你好世界abc\n').repeat(16000);
            fs.writeFileSync(path.join(created.worktreePath, 'utf8-big.txt'), bigUtf8, 'utf8');
            const bigDiff = await worktreeFileDiff(created.worktreePath, 'utf8-big.txt', null, process.env, tmpRepo);
            assert.equal(bigDiff.truncated, true);
            assert.equal(bigDiff.diff.includes('\uFFFD'), false);

            fs.symlinkSync(outsideSecret, path.join(created.worktreePath, 'leak-link.txt'));
            const leakDiff = await worktreeFileDiff(created.worktreePath, 'leak-link.txt', null, process.env, tmpRepo);
            assert.equal(leakDiff.diff.includes('TOP_SECRET_OUTSIDE'), false);
            await worktreeRemove(tmpRepo, created.worktreePath, created.branch);
        } finally {
            fs.rmSync(tmpBase, { recursive: true, force: true });
        }
    });

    test('security fast-path, read-only command whitelist, and internal tool spoofing guards hold against adversarial inputs', () => {
        const base = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-sec-fp-'));
        const wsDir = path.join(base, 'ws');
        const outsideDir = path.join(base, 'outside');
        fs.mkdirSync(wsDir);
        fs.mkdirSync(outsideDir);
        fs.writeFileSync(path.join(outsideDir, 'secret.txt'), 'secret');
        fs.writeFileSync(path.join(wsDir, 'ok.txt'), 'ok');
        const linkPath = path.join(wsDir, 'escape-link');
        fs.symlinkSync(outsideDir, linkPath);

        try {
            const pane = { id: 'p1', approval: 'auto', directory: wsDir, worktreePath: '' };
            const room = { directory: wsDir };
            // Empty paths fail closed even on file_read/edit
            assert.equal(evaluateSafeApprovalFastPath(pane, room, { kind: 'read', paths: [] }), null);
            assert.equal(evaluateSafeApprovalFastPath({ ...pane, worktreePath: wsDir }, room, { kind: 'edit', paths: [] }), null);
            // Symlink pointing outside workspace must be rejected
            assert.equal(evaluateSafeApprovalFastPath(pane, room, { kind: 'read', paths: [path.join(linkPath, 'secret.txt')] }), null);
            // Valid file inside workspace allowed in auto mode
            const okRead = evaluateSafeApprovalFastPath(pane, room, { kind: 'read', paths: [path.join(wsDir, 'ok.txt')] });
            assert.equal(okRead?.allow, true);
            // Worktree edit via Codex changes outside worktree must fail
            const wtPane = { id: 'p2', approval: 'manual', directory: wsDir, worktreePath: wsDir };
            assert.equal(evaluateSafeApprovalFastPath(wtPane, room, { kind: 'edit', paths: [path.join(linkPath, 'secret.txt')] }), null);
            assert.equal(evaluateSafeApprovalFastPath(wtPane, room, { kind: 'edit', paths: [path.join(wsDir, 'ok.txt')] })?.allow, true);

            // Command whitelist blocks dangerous flags, subshells, writes, deletes
            assert.equal(isSafeReadOnlyCommand('git status --short'), true);
            assert.equal(isSafeReadOnlyCommand('ls -la src'), true);
            assert.equal(isSafeReadOnlyCommand('rg -n foo src'), true);
            assert.equal(isSafeReadOnlyCommand('git diff --stat src'), true);
            assert.equal(isSafeReadOnlyCommand('find . -exec rm {} +'), false);
            assert.equal(isSafeReadOnlyCommand("sed -i 's/a/b/' file.txt"), false);
            assert.equal(isSafeReadOnlyCommand('git branch -D main'), false);
            assert.equal(isSafeReadOnlyCommand('git diff --output=/tmp/out'), false);
            assert.equal(isSafeReadOnlyCommand('rg --pre sh pattern'), false);
            assert.equal(isSafeReadOnlyCommand('cat <(id)'), false);

            // Internal collaboration tool guard requires main pane + structured tool name (never title spoofing)
            assert.equal(isInternalCollaborationTool({ name: 'spawn_agent', title: 'spawn_agent' }, false), false);
            assert.equal(isInternalCollaborationTool({ name: '', title: 'spawn_agent' }, true), false);
            assert.equal(isInternalCollaborationTool({ name: 'custom_exec', title: 'mcp__local_collaboration__spawn_agent' }, true), false);
            assert.equal(isInternalCollaborationTool({ name: 'mcp__local_collaboration__spawn_agent' }, true), true);
            assert.equal(isInternalCollaborationTool({ name: 'spawn_agent', serverName: 'local_collaboration' }, true), true);
        } finally {
            fs.rmSync(base, { recursive: true, force: true });
        }
    });

    test('generateHandoff passes denyAllTools, preserves codexDefaults, enforces lock and timeout cleanup', async () => {
        const events = [];
        let stoppedCount = 0;
        let closedCount = 0;
        const promptCalls = [];
        const ws = {
            id: '99000000000000000000000000000000',
            main: 'codex',
            directory: os.tmpdir(),
            panes: [{ id: 'codex', agent: 'Codex', name: 'Codex', isMain: true }],
            preferences: { codex: { approval: 'manual', model: 'gpt-5' } },
            sessionIds: { codex: 'sess-live' }
        };
        const coordinator = new Coordinator(event => events.push(event), 'fixture', () => ({
            async connect(oldId) { this.sessionId = oldId || 'sess-live'; },
            async prompt(text, origin, roster, opts) {
                promptCalls.push(opts);
                await new Promise(resolve => setTimeout(resolve, opts.failSlow ? 400 : 10));
                return '1. 目标：验证安全锁与超时';
            },
            stop() { stoppedCount++; },
            close() { closedCount++; }
        }), { handoffTimeoutMs: 60 });

        await Promise.all([
            coordinator.generateHandoff({ id: 'hoff-lock-1', workspace: ws, pane: 'codex', reason: 'lock' }),
            coordinator.generateHandoff({ id: 'hoff-lock-2', workspace: ws, pane: 'codex', reason: 'lock' })
        ]);
        const r1 = events.find(e => e.type === 'handoffResult' && e.run === 'hoff-lock-1');
        const r2 = events.find(e => e.type === 'handoffResult' && e.run === 'hoff-lock-2');
        assert.equal(r1?.ok, true);
        assert.equal(r2?.ok, false);
        assert.match(r2?.text || '', /窗格正忙/);
        assert.equal(promptCalls[0]?.denyAllTools, true);
        assert.equal(ws.preferences.codex.approval, 'manual');

        // Force timeout on slow response and confirm stop/close + non-empty error
        const slowCoord = new Coordinator(event => events.push(event), 'fixture', () => ({
            async connect(oldId) { this.sessionId = oldId || 'sess-live'; },
            async prompt() { await new Promise(() => {}); },
            stop() { stoppedCount++; },
            close() { closedCount++; }
        }), { handoffTimeoutMs: 50 });
        await slowCoord.generateHandoff({ id: 'hoff-timeout', workspace: ws, pane: 'codex', reason: 'timeout' });
        const rt = events.find(e => e.type === 'handoffResult' && e.run === 'hoff-timeout');
        assert.equal(rt?.ok, false);
        assert.ok(stoppedCount >= 1);
        assert.ok(closedCount >= 1);
        assert.equal(ws.preferences.codex.approval, 'manual');
    });

    test('RpcPeer delivers final valid frame on EOF, skips pre-frame banner noise, and cleans up ENOENT', async () => {
        // 1. Pre-frame non-JSON stdout banner + final response right before EOF
        const script = [
            'process.stdout.write("Welcome banner v1\\n");',
            'let buf = "";',
            'process.stdin.on("data", d => {',
            '  buf += d.toString("utf8");',
            '  const idx = buf.indexOf("\\n");',
            '  if (idx >= 0) {',
            '    const req = JSON.parse(buf.slice(0, idx));',
            '    process.stdout.write(JSON.stringify({ jsonrpc: "2.0", id: req.id, result: { pong: true } }) + "\\n");',
            '    process.exit(0);',
            '  }',
            '});'
        ].join('');

        let exitedWith;
        const peer = new RpcPeer(process.execPath, ['-e', script], { cwd: os.tmpdir() }, () => {}, () => ({}), err => {
            exitedWith = err;
        });
        const res = await peer.call('ping', {});
        assert.deepEqual(res, { pong: true });
        await new Promise(resolve => setTimeout(resolve, 60));
        assert.match(exitedWith?.message || '', /已退出 \(0\)/);

        // 2. Startup ENOENT triggers clean finish callback and rejects pending calls
        let badErr;
        const badPeer = new RpcPeer('__nonexistent_binary_baton_test__', [], { cwd: os.tmpdir() }, () => {}, () => ({}), err => {
            badErr = err;
        });
        await assert.rejects(badPeer.call('ping', {}), /ENOENT|spawn/);
        assert.ok(badErr);
    });

    test('spillAsyncJobOutput and normalizeOrchestrator preserve atomicity and explicit empty globalGuidance', async () => {
        const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-spill-'));
        try {
            const job = { id: 'job-1234', resultText: 'ok-body', targetName: 'Codex' };
            const mainPane = { id: 'main', directory: tmpDir, worktreePath: '' };
            const env = { ...process.env, LOCALAPPDATA: tmpDir, XDG_CACHE_HOME: tmpDir, HOME: tmpDir };
            const res = await spillAsyncJobOutput(job, mainPane, null, env);
            assert.equal(res.kind, 'readable');
            assert.equal(fs.existsSync(res.path), true);
            assert.match(fs.readFileSync(res.path, 'utf8'), /ok-body/);
        } finally {
            fs.rmSync(tmpDir, { recursive: true, force: true });
        }

        const normEmpty = normalizeOrchestrator({ globalGuidance: '' });
        assert.equal(normEmpty.globalGuidance, '');
        const normUnset = normalizeOrchestrator({});
        assert.ok(normUnset.globalGuidance.length > 0);
    });
}
