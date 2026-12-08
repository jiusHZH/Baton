'use strict';

const assert = require('node:assert/strict');
const childProcess = require('node:child_process');
const { EventEmitter } = require('node:events');
const os = require('node:os');
const { PassThrough } = require('node:stream');
const { test } = require('node:test');
const { AgentSession, Coordinator } = require('../src/AgentBridge.cjs');
const WORKSPACE_ID = '79000000000000000000000000000001';

async function setup(t, agent, extras = {}) {
    const events = [];
    const workspace = {
        id: WORKSPACE_ID,
        directory: os.tmpdir(),
        main: 'peer',
        panes: [{ id: 'peer', agent }]
    };
    const coordinator = new Coordinator(event => events.push(event), null, (pane, room, handle) => {
        const session = new AgentSession(pane, room, handle, null, () => ({
            protocol: agent === 'Codex' ? 'codex' : 'acp'
        }), extras);
        session.connect = async () => { session.sessionId = 'original-session'; };
        return session;
    });
    t.after(() => coordinator.close());
    const room = coordinator.room(workspace);
    const session = await coordinator.openSession(room, workspace.main);
    room.turns.set('peer', { id: 'run-a' });
    session.turn = { id: 'original-turn', options: { approvalMode: 'bypass' } };
    const decision = (question, answers) => ({
        type: 'questionDecision', workspace: workspace.id, pane: 'peer', run: question.run, id: question.id,
        action: 'submit', answers
    });
    const question = () => {
        const event = events.findLast(event => event.type === 'question');
        assert.ok(event, 'the provider request should emit a question event');
        return event;
    };
    return { coordinator, session, events, room, question, decision };
}

function askCodex(session, requestId = 7, turnId = 'original-turn') {
    return session.serverRequest('item/tool/requestUserInput', {
        threadId: 'original-session', turnId, itemId: 'input-1', isBlocking: true,
        questions: [{ id: 'layout', header: 'Density', question: 'Which layout density?',
            isOther: true, options: [{ label: 'Compact', description: 'Fit more on screen.' }, { label: 'Comfortable' }] }]
    }, requestId);
}

function askForm(session, requestedSchema, requestId = 3) {
    return session.serverRequest('elicitation/create', {
        mode: 'form', message: 'Choose reply settings.', sessionId: 'original-session', toolCallId: 'form-1',
        requestedSchema: { type: 'object', ...requestedSchema }
    }, requestId);
}

test('Codex receives the selected option from the original workspace, pane, and run', async t => {
    const { coordinator, events, question, decision, session } = await setup(t, 'Codex');
    const pending = askCodex(session);
    void pending.catch(() => {});
    const event = question();
    const layout = event.fields[0];
    assert.equal(layout.label, 'Which layout density?');
    assert.equal(layout.kind, 'choice');
    assert.equal(layout.allowOther, true);
    assert.equal(layout.options[0].description, 'Fit more on screen.');
    assert.notEqual(layout.options[0].value, 'Compact');
    const submit = decision(event, { layout: [layout.options[0].value] });
    coordinator.questionDecision({ ...submit, workspace: 'other-room' });
    coordinator.questionDecision({ ...submit, pane: 'other-peer' });
    coordinator.questionDecision({ ...submit, run: 'stale-run' });
    assert.equal(events.some(event => event.type === 'questionClosed'), false);
    coordinator.questionDecision(submit);
    assert.deepEqual(await pending, { answers: { layout: { answers: ['Compact'] } } });
    assert.deepEqual(events.at(-1), {
        type: 'questionClosed', workspace: WORKSPACE_ID, pane: 'peer', agent: 'peer', run: 'run-a',
        id: event.id, outcome: 'answered'
    });
    coordinator.questionDecision(submit);
    assert.equal(events.filter(event => event.type === 'questionClosed').length, 1);
    assert.equal(events.some(event => event.type === 'approval'), false);
});

test('ACP form questions preserve strings, booleans, numbers, labeled choices, and arrays', async t => {
    const { coordinator, question, decision, session } = await setup(t, 'Antigravity');
    const pending = askForm(session, {
        properties: {
            density: { type: 'string', title: 'Density', oneOf: [
                { const: 'compact-id', title: 'Compact' }, { const: 'comfortable-id', title: 'Comfortable' }
            ] },
            labels: { type: 'array', items: { anyOf: [{ const: 'a', title: 'Alpha' }, { const: 'b', title: 'Beta' }] } },
            flag: { type: 'boolean' }, rows: { type: 'integer' }, ratio: { type: 'number' }, empty: { type: 'string' }
        }, required: ['density', 'rows']
    });
    void pending.catch(() => {});
    const event = question();
    const [density, labels, flag, rows, ratio, empty] = event.fields;
    assert.deepEqual(event.fields.map(({ kind }) => kind), ['choice', 'multichoice', 'boolean', 'integer', 'number', 'text']);
    assert.equal(density.options[0].label, 'Compact');
    assert.equal(density.required, true);
    assert.equal(labels.required, false);
    coordinator.questionDecision(decision(event, {
        [density.id]: [density.options[0].value], [labels.id]: labels.options.map(option => option.value),
        [flag.id]: ['false'], [rows.id]: ['6'], [ratio.id]: ['0.8'], [empty.id]: ['   ']
    }));
    assert.deepEqual(await pending, {
        action: 'accept', content: { density: 'compact-id', labels: ['a', 'b'], flag: false, rows: 6, ratio: 0.8 }
    });
});

test('invalid form values keep the original request available for correction', async t => {
    const { coordinator, events, question, decision, session } = await setup(t, 'WorkBuddy');
    const pending = askForm(session, {
        properties: {
            density: { type: 'string', enum: ['compact', 'comfortable'], default: 'comfortable' },
            rows: { type: 'integer', minimum: 1, maximum: 12 },
            title: { type: 'string', minLength: 3 }
        }, required: ['density', 'rows', 'title']
    });
    void pending.catch(() => {});
    const event = question();
    const [density] = event.fields;
    assert.deepEqual(density.defaultValue, [density.options[1].value]);
    const submit = decision(event, { density: density.defaultValue, rows: ['30'], title: ['AB'] });
    coordinator.questionDecision(submit);
    assert.deepEqual(events.at(-1), {
        type: 'questionError', workspace: WORKSPACE_ID, pane: 'peer', agent: 'peer', run: 'run-a',
        id: event.id, text: '请检查「rows」的答案。'
    });
    coordinator.questionDecision({ ...submit, answers: { ...submit.answers, rows: ['10'] } });
    assert.equal(events.at(-1).text, '请检查「title」的答案。');
    coordinator.questionDecision({ ...submit, answers: { ...submit.answers, rows: ['10'], title: ['ABC'] } });
    assert.deepEqual(await pending, { action: 'accept', content: { density: 'comfortable', rows: 10, title: 'ABC' } });
});

test('ACP sends an empty array when a required multiselect permits zero selections', async t => {
    const { coordinator, events, question, decision, session } = await setup(t, 'Antigravity');
    const pending = askForm(session, {
        properties: { labels: { type: 'array', items: { enum: ['Alpha', 'Beta'] }, minItems: 0 } },
        required: ['labels']
    });
    void pending.catch(() => {});
    coordinator.questionDecision(decision(question(), { labels: [] }));
    assert.equal(events.at(-1).outcome, 'answered');
    assert.deepEqual(await pending, { action: 'accept', content: { labels: [] } });
});

test('CodeBuddy answers its native multiple-choice tool through its question extension', async t => {
    const { coordinator, events, question, decision, session } = await setup(t, 'WorkBuddy');
    const calls = [];
    session.peer = {
        async call(method, params) { calls.push({ method, params }); return { resolved: true }; },
        close() {}
    };
    const pending = session.serverRequest('session/request_permission', {
        sessionId: 'original-session',
        toolCall: {
            toolCallId: 'codebuddy-tool', _meta: { 'codebuddy.ai/toolName': 'AskUserQuestion' },
            rawInput: { questions: [{ question: 'Which labels?', header: 'Labels', multiSelect: true,
                options: [{ label: 'Alpha', description: 'First label' }, { label: 'Beta' }] }] }
        }, options: [{ kind: 'allow_once', optionId: 'allow' }, { kind: 'reject_once', optionId: 'reject' }]
    }, 'choice-1');
    void pending.catch(() => {});
    const event = question();
    const [field] = event.fields;
    assert.equal(field.kind, 'multichoice');
    coordinator.questionDecision(decision(event, { [field.id]: field.options.map(option => option.value) }));
    assert.deepEqual(await pending, { outcome: { outcome: 'cancelled' } });
    assert.deepEqual(calls, [{ method: '_codebuddy.ai/resolveInterruption', params: {
        sessionId: 'original-session', toolCallId: 'codebuddy-tool', decision: 'allow', answers: { q_0: ['Alpha', 'Beta'] }
    } }]);
    assert.equal(events.some(event => event.type === 'approval'), false);
});

test('Codex server resolution clears the matching question and rejects stale turns', async t => {
    const { coordinator, events, question, decision, session } = await setup(t, 'Codex');
    await assert.doesNotReject(async () => assert.deepEqual(await askCodex(session, 8, 'stale-turn'), { answers: {} }));
    const pending = askCodex(session);
    void pending.catch(() => {});
    const open = question();
    session.event('serverRequest/resolved', { threadId: 'wrong-session', requestId: 7 });
    session.event('serverRequest/resolved', { threadId: 'original-session', requestId: 8 });
    assert.equal(events.some(event => event.type === 'questionClosed'), false);
    session.event('serverRequest/resolved', { threadId: 'original-session', requestId: 7 });
    assert.deepEqual(await pending, { answers: {} });
    assert.equal(events.at(-1).outcome, 'cancelled');
    coordinator.questionDecision(decision(open, { layout: ['Ignored'] }));
    assert.equal(events.filter(event => event.type === 'questionClosed').length, 1);
});

test('Codex resolution during turn startup clears the request before the card shows', async t => {
    const { coordinator, events, session } = await setup(t, 'Codex');
    let start;
    session.turn.id = null;
    session.turn.started = new Promise(resolve => { start = resolve; });
    const pending = askCodex(session);
    session.event('serverRequest/resolved', { threadId: 'original-session', requestId: 7 });
    session.turn.id = 'original-turn';
    start();
    await new Promise(setImmediate);
    assert.equal(events.some(event => event.type === 'question'), false);
    assert.equal(coordinator.questions.size, 0);
    assert.deepEqual(await pending, { answers: {} });
});

test('ACP cancels requests when request and cancellation arrive in the same stdout chunk', { timeout: 3000 }, async t => {
    const { coordinator, events, session } = await setup(t, 'Antigravity');
    const child = Object.assign(new EventEmitter(), {
        stdin: new PassThrough(), stdout: new PassThrough(), stderr: new PassThrough()
    });
    child.stdin.once('finish', () => child.emit('close', 0, null));
    const bridgePath = require.resolve('../src/AgentBridge.cjs');
    const cached = require.cache[bridgePath];
    const spawn = t.mock.method(childProcess, 'spawn', () => child);
    let RpcPeer;
    try {
        delete require.cache[bridgePath];
        ({ RpcPeer } = require(bridgePath));
    } finally {
        require.cache[bridgePath] = cached;
        spawn.mock.restore();
    }
    const frames = [
        { jsonrpc: '2.0', id: 3, method: 'elicitation/create', params: {
            mode: 'form', message: 'Choose a title.', sessionId: 'original-session',
            requestedSchema: { type: 'object', properties: { title: { type: 'string' } } }
        } },
        { jsonrpc: '2.0', method: '$/cancel_request', params: { requestId: 3 } }
    ].map(value => JSON.stringify(value)).join('\n') + '\n';
    const peer = new RpcPeer('in-memory-agent', [], { cwd: os.tmpdir() },
        (method, params) => session.event(method, params),
        (method, params, id) => session.serverRequest(method, params, id), () => {});
    t.after(() => peer.close());
    child.stdout.write(frames);
    await new Promise(setImmediate);
    assert.equal(coordinator.questions.size, 0);
    assert.equal(events.at(-1)?.outcome, 'cancelled');
});

test('closing the originating room cancels its form', async t => {
    const { coordinator, events, question, session } = await setup(t, 'WorkBuddy');
    const pending = askForm(session, { properties: { detail: { type: 'string' } } });
    void pending.catch(() => {});
    question();
    coordinator.closeRoom(WORKSPACE_ID);
    assert.deepEqual(await pending, { action: 'cancel', content: null });
    assert.equal(events.at(-1).outcome, 'cancelled');
});

test('reviewer, URL, and DSH form requests do not reach the question surface', async t => {
    const review = await setup(t, 'Antigravity', { reviewerMode: true });
    assert.deepEqual(await askForm(review.session, { properties: { detail: { type: 'string' } } }),
        { action: 'decline', content: null });
    assert.deepEqual(await review.session.serverRequest('elicitation/create', {
        mode: 'url', sessionId: 'original-session', url: 'https://example.invalid', message: 'Open the link'
    }, 4), { action: 'decline', content: null });
    assert.equal(review.events.some(event => event.type === 'question'), false);
    const dsh = await setup(t, 'Dsh');
    await assert.rejects(askForm(dsh.session, { properties: { detail: { type: 'string' } } }), /不支持/);
    assert.equal(dsh.events.some(event => event.type === 'question'), false);
});

test('ACP negotiation enables forms only for supported providers and the CodeBuddy native extension only for CodeBuddy', async () => {
    for (const [agent, reviewerMode, clientCapabilities] of [
        ['WorkBuddy', false, { elicitation: { form: {} }, _meta: { 'codebuddy.ai': { question: true } } }],
        ['Antigravity', false, { elicitation: { form: {} } }],
        ['Dsh', false, {}],
        ['WorkBuddy', true, {}]
    ]) {
        const workspace = { directory: os.tmpdir(), main: agent };
        const session = new AgentSession(agent, workspace, () => {}, null, () =>
            ({ protocol: 'acp', agentDirectory: workspace.directory }), { reviewerMode });
        session.peer = { async call(method, params) {
            if (method === 'initialize') {
                assert.deepEqual(params.clientCapabilities, clientCapabilities);
                return { protocolVersion: 1, agentCapabilities: {} };
            }
            assert.equal(method, 'session/new');
            return { sessionId: 'opened' };
        } };
        assert.equal(await session.openAcp(), 'opened');
    }
});
