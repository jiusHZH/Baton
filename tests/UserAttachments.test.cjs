'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { AgentSession, Coordinator } = require('../src/AgentBridge.cjs');

const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNQTVgFAAHdATADNa0nAAAAAElFTkSuQmCC';

function fixture(t, { protocol = 'acp', image = false, remote = false } = {}) {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-user-attachment-'));
    t.after(() => fs.rmSync(directory, { recursive: true, force: true }));
    const env = { ...process.env };
    if (remote) {
        const ssh = path.join(directory, 'ssh');
        fs.writeFileSync(ssh, '#!/bin/bash\nremote="${!#}"\nexec /bin/bash -c "${remote/#bash -lc /bash --noprofile --norc -c }"\n', { mode: 0o700 });
        Object.assign(env, { COLLAB_SSH: ssh, HOME: directory });
    }
    const workspace = {
        id: '55555555555555555555555555555555', main: 'main', directory,
        panes: [{ id: 'main', agent: 'Codex', isMain: true }, { id: 'peer', agent: 'WorkBuddy', useSsh: remote }],
        ssh: remote ? { host: 'fixture', directory } : null
    };
    const packets = [];
    const requests = [];
    const host = new Coordinator(packet => packets.push(packet), null, (pane, room, handler) => {
        const session = new AgentSession(pane, room, handler, null, () => ({ protocol, remote, env, cwd: directory }));
        session.connect = async () => {
            if (session.sessionId) return;
            session.sessionId = protocol === 'codex' ? 'fixture' : await session.openAcp();
            session.sessionPersistent = true;
        };
        session.peer = {
            close() {},
            async call(method, params) {
                if (method === 'initialize') return { agentCapabilities: { promptCapabilities: { image } } };
                if (method === 'session/new') return { sessionId: 'fixture' };
                if (method === 'session/prompt') {
                    requests.push({ pane: pane.id, blocks: params.prompt });
                    session.event('session/update', { sessionId: 'fixture', update: {
                        sessionUpdate: 'agent_message_chunk', content: { type: 'text', text: 'received' }
                    } });
                    return { stopReason: 'end_turn' };
                }
                if (method === 'turn/start') {
                    requests.push({ pane: pane.id, blocks: params.input });
                    setImmediate(() => {
                        session.event('item/completed', { threadId: 'fixture', turnId: 'turn', item: {
                            type: 'agentMessage', id: 'answer', phase: 'final_answer', text: 'received'
                        } });
                        session.event('turn/completed', { threadId: 'fixture', turn: { id: 'turn', status: 'completed' } });
                    });
                    return { turn: { id: 'turn' } };
                }
                return {};
            }
        };
        return session;
    });
    t.after(() => host.close());
    const attach = (name, bytes) => {
        const file = path.join(directory, name);
        fs.writeFileSync(file, bytes);
        return { name, path: file };
    };
    const send = (text, attachments, targetPane) => host.fromUser({
        id: 'attachment-test', workspace, pane: 'main', text, attachments, targetPane
    });
    return { send, attach, packets, requests };
}

test('Codex accepts an image-only turn with a native image input', async t => {
    const { send, attach, packets, requests } = fixture(t, { protocol: 'codex' });
    const file = attach('paste.png', Buffer.from(png, 'base64'));
    await send('', [file]);
    assert.ok(packets.some(packet => packet.type === 'finish' && packet.ok), JSON.stringify(packets.filter(packet => packet.type === 'finish' || packet.type === 'error')));
    assert.deepEqual(packets.find(packet => packet.type === 'start').attachments, [file]);
    assert.deepEqual(requests[0].blocks.find(block => block.type === 'localImage'), { type: 'localImage', path: file.path });
});

test('ACP uses native image input when advertised and provides paths for files', async t => {
    const { send, attach, requests } = fixture(t, { image: true });
    const screenshot = attach('paste.png', Buffer.from(png, 'base64'));
    const note = attach('file with spaces.txt', 'some content');
    await send('inspect attachments', [screenshot, note]);
    assert.deepEqual(requests[0].blocks.find(block => block.type === 'image'), { type: 'image', mimeType: 'image/png', data: png });
    assert.ok(requests[0].blocks.some(block => block.type === 'text' && block.text.includes(JSON.stringify(note.path))));
    assert.equal(requests[0].blocks.at(-1).text, 'inspect attachments');
});

test('ACP without image support receives a readable file path for the image', async t => {
    const { send, attach, requests } = fixture(t);
    const screenshot = attach('paste.png', Buffer.from(png, 'base64'));
    await send('', [screenshot]);
    assert.ok(requests[0].blocks.every(block => block.type === 'text'));
    assert.ok(requests[0].blocks.some(block => block.text.includes(JSON.stringify(screenshot.path))));
});

test('a manual dispatch uploads attachments to the target SSH host', { skip: process.platform === 'win32' }, async t => {
    const { send, attach, requests, packets } = fixture(t, { remote: true });
    const file = attach("file 'name'.bin", Buffer.from([0, 1, 192, 255]));
    await send('', [file], 'peer');
    assert.ok(packets.some(packet => packet.type === 'finish' && packet.ok), JSON.stringify(packets.filter(packet => packet.type === 'finish' || packet.type === 'error')));
    assert.equal(requests[0].pane, 'peer');
    const block = requests[0].blocks.find(block => block.type === 'text' && block.text.startsWith('User attachments'));
    const remotePath = JSON.parse(block.text.split('\n').at(-1).slice(2));
    assert.notEqual(remotePath, file.path);
    assert.deepEqual(fs.readFileSync(remotePath), fs.readFileSync(file.path));
});

test('an attached follow-up waits for its own turn instead of steering with text alone', async t => {
    const directory = fs.mkdtempSync(path.join(os.tmpdir(), 'baton-attachment-queue-'));
    const file = { name: 'note.txt', path: path.join(directory, 'note.txt') };
    fs.writeFileSync(file.path, 'attachment');
    const workspace = { id: '66666666666666666666666666666666', main: 'main', directory,
        panes: [{ id: 'main', agent: 'Codex', isMain: true }] };
    let releaseFirst;
    let startFirst;
    let finishSecond;
    const firstStarted = new Promise(resolve => { startFirst = resolve; });
    const secondFinished = new Promise(resolve => { finishSecond = resolve; });
    const calls = [];
    const steered = [];
    const host = new Coordinator(event => {
        if (event.type === 'finish' && event.run === 'second') finishSecond(event);
    }, null, (pane, room, handler) => ({
        async connect() { this.sessionId = 'session'; },
        async prompt(text, origin) {
            calls.push(origin.attachments);
            handler('accepted');
            if (text === 'first') {
                await new Promise(resolve => { releaseFirst = resolve; startFirst(); });
            }
            return 'received';
        },
        async steer(text) { steered.push(text); return true; },
        close() {}
    }));
    t.after(() => {
        releaseFirst?.();
        host.close();
        fs.rmSync(directory, { recursive: true, force: true });
    });
    const first = host.fromUser({ workspace, pane: 'main', id: 'first', text: 'first' });
    await firstStarted;
    await host.fromUser({ workspace, pane: 'main', id: 'second', text: '', attachments: [file], steer: true });
    assert.deepEqual(steered, []);
    assert.equal(calls.length, 1);
    releaseFirst();
    await first;
    assert.equal((await secondFinished).ok, true);
    assert.deepEqual(calls[1], [file]);
});
