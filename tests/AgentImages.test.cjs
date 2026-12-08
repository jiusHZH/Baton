'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const readline = require('node:readline');
const { AgentSession } = require('../src/AgentBridge.cjs');

const data = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNQTVgFAAHdATADNa0nAAAAAElFTkSuQmCC';
const otherData = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4v+o/AAVUAqkwdCvdAAAAAElFTkSuQmCC';
const image = { type: 'image', mimeType: 'image/png', data };

if (process.argv[2] === 'wire') {
    const send = msg => process.stdout.write(`${JSON.stringify({ jsonrpc: '2.0', ...msg })}\n`);
    const acp = update => send({ method: 'session/update', params: { sessionId: 'session', update } });
    const codex = (type, item) => send({ method: `item/${type}`, params: { threadId: 'thread', turnId: 'turn', item } });
    readline.createInterface({ input: process.stdin }).on('line', line => {
        const { method, params, id } = JSON.parse(line);
        const respond = result => send({ id, result });
        if (method === 'initialize') respond({ protocolVersion: 1 });
        if (method === 'session/new') respond({ sessionId: 'session' });
        if (method === 'thread/start') respond({ thread: { id: 'thread' } });
        if (method === 'session/prompt') {
            const mode = params.prompt.at(-1).text;
            if (mode === 'tool') {
                const content = [{ type: 'content', content: image }];
                acp({ sessionUpdate: 'tool_call', toolCallId: 'tool', title: 'Preview', content });
                acp({ sessionUpdate: 'tool_call_update', toolCallId: 'tool', status: 'completed', content });
            } else {
                acp({ sessionUpdate: 'agent_thought_chunk', content: image });
                acp({ sessionUpdate: 'agent_message_chunk', content: mode === 'invalid' ? { ...image, data: 'bm90IGFuIGltYWdl' } : image });
            }
            respond({ stopReason: 'end_turn' });
        }
        if (method === 'turn/start') {
            const mode = params.input.at(-1).text;
            respond({ turn: { id: 'turn' } });
            if (mode === 'tool') {
                const item = { type: 'mcpToolCall', id: 'item', server: 'mock', tool: 'preview', status: 'completed', result: { content: [image] } };
                codex('completed', item);
                codex('completed', item);
            } else if (mode === 'saved') {
                codex('completed', { type: 'imageGeneration', id: 'item', status: 'completed', fileId: 'file', savedPath: path.join(process.cwd(), 'image file.png') });
            } else if (mode === 'markdown') {
                codex('completed', { type: 'agentMessage', id: 'item', phase: 'final_answer', text: '![Preview](image%20file.png)\n\n![Other](../outside.png)\n\n![Linked](linked.png)' });
            } else {
                codex('completed', { type: 'imageGeneration', id: 'item', status: 'completed', result: data });
            }
            send({ method: 'turn/completed', params: { threadId: 'thread', turn: { id: 'turn', status: 'completed' } } });
        }
    });
} else {
    const test = require('node:test');

    async function run(protocol, mode, directory = process.cwd(), remoteEnv = null) {
        const pane = { id: 'pane', agent: protocol === 'codex' ? 'Codex' : 'Antigravity', isMain: true };
        const room = { main: pane.id, directory, panes: [pane] };
        if (remoteEnv) room.ssh = { host: 'fixture', directory };
        const images = [];
        const agent = new AgentSession(pane, room, (type, value) => {
            if (type === 'agentImage') images.push(value);
        }, null, () => ({ protocol, command: process.execPath, args: [__filename, 'wire'], cwd: directory, remote: Boolean(remoteEnv), env: remoteEnv || process.env }));
        try {
            await agent.connect();
            return { reply: await agent.prompt(mode, null, null, { skipRoleContext: true }), images };
        } finally {
            await agent.close();
        }
    }

    for (const [protocol, mode] of [['acp', 'message'], ['acp', 'tool'], ['codex', 'tool'], ['codex', 'generated']]) {
        test(`${protocol} sends a ${mode} image once and completes an image-only turn`, async () => {
            const output = await run(protocol, mode);
            assert.equal(output.reply, '');
            assert.deepEqual(output.images, [{ mimeType: 'image/png', data }]);
        });
    }

    test('ACP ignores mislabeled image data and private thought content', async () => {
        await assert.rejects(run('acp', 'invalid'), /未返回正文/);
    });

    test('Codex delivers a saved generated image scoped to the pane directory', async t => {
        const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-image-'));
        t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
        fs.writeFileSync(path.join(directory, 'image file.png'), data, 'base64');
        assert.deepEqual(await run('codex', 'saved', directory), { reply: '', images: [{ mimeType: 'image/png', data }] });
    });

    test('Codex attaches explicit Markdown images under the pane directory only', async t => {
        const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-image-'));
        t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
        const paneDirectory = path.join(directory, 'pane');
        fs.mkdirSync(paneDirectory);
        fs.writeFileSync(path.join(paneDirectory, 'image file.png'), data, 'base64');
        fs.writeFileSync(path.join(directory, 'outside.png'), otherData, 'base64');
        assert.deepEqual((await run('codex', 'markdown', paneDirectory)).images, [{ mimeType: 'image/png', data, alt: 'Preview' }]);
    });

    test('SSH image reads quote pane paths and reject links that resolve outside the pane', { skip: process.platform === 'win32' }, async t => {
        const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-image-ssh-'));
        t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
        const paneDirectory = path.join(directory, "team's pane");
        const outside = path.join(directory, 'outside.png');
        fs.mkdirSync(paneDirectory);
        fs.writeFileSync(path.join(paneDirectory, 'image file.png'), data, 'base64');
        fs.writeFileSync(outside, otherData, 'base64');
        fs.symlinkSync(outside, path.join(paneDirectory, 'linked.png'));
        const ssh = path.join(directory, 'ssh');
        // Execute only the generated remote shell command inside the local fixture.
        fs.writeFileSync(ssh, '#!/bin/bash\nremote="${!#}"\nexec /bin/bash -c "${remote/#bash -lc /bash --noprofile --norc -c }"\n', { mode: 0o700 });
        const remoteEnv = { ...process.env, COLLAB_SSH: ssh, CODEX_HOME: directory };
        assert.deepEqual((await run('codex', 'markdown', paneDirectory, remoteEnv)).images, [{ mimeType: 'image/png', data, alt: 'Preview' }]);
    });
}
