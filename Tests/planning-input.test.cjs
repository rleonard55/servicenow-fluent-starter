const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { resolve } = require('node:path');
const vm = require('node:vm');
const { EventEmitter } = require('node:events');
const { PassThrough } = require('node:stream');

class CancellationTokenSource {
    constructor() {
        this.events = new EventEmitter();
        this.token = {
            isCancellationRequested: false,
            onCancellationRequested: handler => {
                this.events.on('cancel', handler);
                return { dispose: () => this.events.off('cancel', handler) };
            }
        };
    }
    cancel() { this.token.isCancellationRequested = true; this.events.emit('cancel'); }
    dispose() { this.events.removeAllListeners(); }
}

async function run(questions, responses = {}) {
    const child = new EventEmitter();
    child.stdin = new PassThrough();
    child.stdout = new PassThrough();
    const source = new CancellationTokenSource();
    const prompts = [];
    const submitted = [];
    let ended = false;
    const finish = code => {
        if (ended) return;
        ended = true;
        clearTimeout(timeout);
        child.stdout.end();
        setImmediate(() => child.emit('close', code));
    };
    const timeout = setTimeout(() => finish(1), 150);
    child.stdin.on('data', chunk => {
        for (const line of chunk.toString().trim().split('\n')) {
            if (line === 'cancel') finish(1);
            else {
                const response = JSON.parse(line);
                submitted.push(response);
                child.stdout.write(JSON.stringify({ thread: '00000000-0000-4000-8000-000000000001' }) + '\n');
                finish(0);
            }
        }
    });
    const vscode = {
        CancellationTokenSource,
        window: {
            async showQuickPick(items, options, token) {
                prompts.push({ type: 'choice', items, options });
                if (responses.waitForCancel || responses.earlyExit) return new Promise(resolve => token.onCancellationRequested(() => resolve(undefined)));
                if (responses.cancel) return undefined;
                return responses.custom ? items.at(-1) : items[1];
            },
            async showInputBox(options) { prompts.push({ type: 'text', options }); return responses.text ?? 'A custom answer'; }
        }
    };
    const context = vm.createContext({
        module: { exports: {} }, process: { ...process, env: { ...process.env, LOCALAPPDATA: 'C:\\fixture' } },
        require: name => name === 'vscode' ? vscode : name === 'node:child_process' ? { spawn: () => child } : require(name)
    });
    vm.runInContext(readFileSync(resolve(__dirname, '../VsCode/extension.js'), 'utf8'), context);
    vm.runInContext('planOutput = { append() {} };', context);
    setImmediate(() => {
        child.stdout.write(JSON.stringify({ inputRequest: { id: 77, params: { questions } } }) + '\n');
        if (responses.waitForCancel) setTimeout(() => source.cancel(), 20);
        if (responses.earlyExit) setTimeout(() => finish(1), 20);
    });
    let thread, error;
    try { thread = await context.runPlan('C:\\fixture\\app', { extensionPath: 'C:\\fixture\\codex' }, { report() {} }, source.token); }
    catch (failure) { error = failure; }
    finally { clearTimeout(timeout); source.dispose(); }
    return { thread, error, prompts, submitted };
}

const question = {
    id: 'approver', header: 'Approval', question: 'Who approves equipment requests?',
    options: [ { label: 'Manager', description: 'Use the manager.' }, { label: 'Custodian', description: 'Use the custodian.' } ]
};
test('returns the selected answer with its request and question identities', async () => {
    const result = await run([question]);
    assert.equal(result.error, undefined);
    assert.equal(result.prompts[0]?.options.placeHolder, 'Who approves equipment requests?');
    assert.deepEqual(result.submitted, [{ inputResponse: { id: 77, result: { answers: { approver: { answers: ['Custodian'] } } } } }]);
});
test('supports a custom answer instead of a suggested option', async () => {
    const result = await run([question], { custom: true, text: '  Department lead  ' });
    assert.equal(result.error, undefined);
    assert.deepEqual(result.submitted[0]?.inputResponse.result.answers.approver.answers, ['Department lead']);
});
test('collects each question without options as a text prompt', async () => {
    const result = await run([{ id: 'audience', header: 'Audience', question: 'Who can request equipment?' }]);
    assert.equal(result.error, undefined);
    assert.equal(result.prompts[0]?.type, 'text');
    assert.deepEqual(result.submitted[0]?.inputResponse.result.answers.audience.answers, ['A custom answer']);
});
test('collects a complete group of decisions before returning answers', async () => {
    const result = await run([question, { id: 'audience', header: 'Audience', question: 'Who can request equipment?' }]);
    assert.equal(result.error, undefined);
    assert.equal(result.prompts.length, 2);
    assert.deepEqual(result.submitted[0]?.inputResponse.result.answers, {
        approver: { answers: ['Custodian'] }, audience: { answers: ['A custom answer'] }
    });
});
test('does not choose a default or send answers after Escape', async () => {
    const result = await run([question], { cancel: true });
    assert.equal(result.error, undefined);
    assert.equal(result.thread, undefined);
    assert.deepEqual(result.submitted, []);
});
test('cancels an open question when planning is cancelled', async () => {
    const result = await run([question], { waitForCancel: true });
    assert.equal(result.error, undefined);
    assert.equal(result.thread, undefined);
    assert.deepEqual(result.submitted, []);
});
test('closes the prompt and sends no answer if the planning process exits', async () => {
    const result = await run([question], { earlyExit: true });
    assert.ok(result.error);
    assert.equal(result.thread, undefined);
    assert.deepEqual(result.submitted, []);
});
test('rejects secret requests without displaying an input prompt', async () => {
    const result = await run([{ ...question, isSecret: true }]);
    assert.match(result.error?.message ?? '', /secret/i);
    assert.deepEqual(result.prompts, []);
    assert.deepEqual(result.submitted, []);
});
test('rejects duplicate question IDs without displaying prompts', async () => {
    const result = await run([question, question]);
    assert.match(result.error?.message ?? '', /invalid/i);
    assert.deepEqual(result.prompts, []);
    assert.deepEqual(result.submitted, []);
});
