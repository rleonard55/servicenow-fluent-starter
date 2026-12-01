const vscode = require('vscode');
const { spawn } = require('node:child_process');
const { createInterface } = require('node:readline');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');

function activate(context) {
    let preparingPlan = false;
    const preparePlan = async () => {
        if (preparingPlan || vscode.workspace.isTrusted === false)
            return;
        preparingPlan = true;
        try {
            await openPendingCodexChat();
        } catch {
            vscode.window.showInformationMessage('Open a new Codex chat, select Plan mode, and ask it to read DESIGN-BRIEF.md.');
        } finally {
            preparingPlan = false;
        }
    };
    context.subscriptions.push(vscode.workspace.onDidGrantWorkspaceTrust(preparePlan));
    preparePlan();

    context.subscriptions.push(vscode.commands.registerCommand('fluentStarter.startCodexPlan', async () => {
        const document = vscode.window.activeTextEditor?.document.uri;
        const folder = (document && vscode.workspace.getWorkspaceFolder(document)) ?? vscode.workspace.workspaceFolders?.[0];
        if (!folder) {
            vscode.window.showInformationMessage('Open the project folder containing DESIGN-BRIEF.md to start the plan.');
            return;
        }
        try {
            await startPlan(folder);
        } catch {
            vscode.window.showInformationMessage('Open a new Codex chat, select Plan mode, and ask it to read DESIGN-BRIEF.md.');
        }
    }));

    let running = false;
    context.subscriptions.push(vscode.commands.registerCommand('fluentStarter.newApp', async () => {
        if (running) {
            vscode.window.showInformationMessage('The ServiceNow Fluent Starter wizard is already open.');
            return;
        }
        running = true;
        try {
            const localData = process.env.LOCALAPPDATA;
            if (process.platform !== 'win32' || !localData)
                throw new Error('ServiceNow Fluent Starter requires Windows.');
            const executable = path.join(localData, 'Programs', 'ServiceNow Fluent Starter', 'ServiceNowFluent.exe');
            const directory = await fs.mkdtemp(path.join(os.tmpdir(), 'fluent-starter-vscode-'));
            const resultFile = path.join(directory, 'project.txt');
            const previewFile = resultFile + '.preview';
            const waiting = new AbortController();
            let handoff;
            try {
                const editor = vscode.env.appName.toLowerCase().includes('antigravity') ? 'antigravity' : 'vscode';
                const closing = runWizard(executable, editor, resultFile);
                handoff = await Promise.race([
                    closing.then(async () => {
                        const preview = await readIfPresent(previewFile);
                        if (preview) return JSON.parse(preview);
                        return { project: await readIfPresent(resultFile) };
                    }),
                    waitForPreview(previewFile, waiting.signal)
                ]);
            } finally {
                waiting.abort();
                await fs.unlink(resultFile).catch(() => {});
                await fs.unlink(previewFile).catch(() => {});
                await fs.unlink(previewFile + '.tmp').catch(() => {});
                await fs.rmdir(directory).catch(() => {});
            }
            if (handoff?.project) {
                const options = { forceReuseWindow: true };
                if (handoff.preview)
                    options.filesToOpen = [vscode.Uri.file(handoff.preview)];
                await vscode.commands.executeCommand('vscode.openFolder', vscode.Uri.file(handoff.project), options);
            }
        } catch (error) {
            vscode.window.showErrorMessage(error.code === 'ENOENT'
                ? 'Install ServiceNow Fluent Starter before running this command.'
                : `ServiceNow Fluent Starter: ${error.message}`);
        } finally {
            running = false;
        }
    }));
}

const briefName = 'DESIGN-BRIEF.md';
const fallbackPrompt = 'Read DESIGN-BRIEF.md and AGENTS.md. Propose an implementation and verification plan for review. Use interactive question prompts for open decisions, then wait for explicit design approval before implementing.';

async function startPlan(folder, prompt = fallbackPrompt) {
    if (vscode.workspace.isTrusted === false) {
        vscode.window.showInformationMessage('Trust this workspace to open Codex planning.');
        return;
    }

    const brief = vscode.Uri.joinPath(folder.uri, briefName);
    try {
        await vscode.workspace.fs.stat(brief);
    } catch (error) {
        if (error.code !== 'FileNotFound' && error.code !== 'ENOENT')
            throw error;
        vscode.window.showInformationMessage('Open the project folder containing DESIGN-BRIEF.md to start the plan.');
        return;
    }

    const codex = vscode.extensions.getExtension('openai.chatgpt');
    if (!codex) {
        vscode.window.showInformationMessage('Install the Codex extension to plan in VS Code. Your design is saved in DESIGN-BRIEF.md.');
        return;
    }

    const project = folder.uri.fsPath;
    if (runningPlans.has(project))
        return;
    runningPlans.add(project);
    try {
        await codex.activate();
        planOutput ??= vscode.window.createOutputChannel('ServiceNow Fluent Plan');
        planOutput.clear();
        planOutput.show(true);
        const thread = await vscode.window.withProgress({
            location: vscode.ProgressLocation.Notification, title: 'Starting Codex in Plan mode', cancellable: true
        }, (progress, token) => runPlan(project, codex, progress, token));
        if (!thread)
            return;
        const uri = vscode.Uri.from({scheme: 'openai-codex', authority: 'route', path: '/local/' + thread});
        try {
            await vscode.commands.executeCommand('vscode.openWith', uri, 'chatgpt.conversationEditor', {preview: false});
            planOutput.hide();
        } catch {
            vscode.window.showInformationMessage('Codex saved the planning conversation. Reopen it from Codex chat history.');
        }
    } catch (error) {
        void vscode.window.showWarningMessage(`Could not start the Codex plan: ${error.message}`, 'Open draft')
            .then(async action => {
                if (action !== 'Open draft')
                    return;
                await vscode.commands.executeCommand('chatgpt.openSidebar');
                await vscode.commands.executeCommand('chatgpt.newChat');
                await vscode.env.clipboard.writeText(prompt);
                vscode.window.showInformationMessage('Select Plan mode, then paste and send the copied planning prompt.');
            }).catch(() => {
                vscode.window.showInformationMessage('Open a new Codex chat in Plan mode and ask it to read DESIGN-BRIEF.md.');
            });
    } finally {
        runningPlans.delete(project);
    }
}


const runningPlans = new Set();
let planOutput;

async function promptForPlanningInput(questions, token) {
    if (!Array.isArray(questions) || questions.length < 1 || questions.length > 3
        || new Set(questions.map(question => question?.id)).size !== questions.length
        || questions.some(question => !question || typeof question.id !== 'string' || !question.id.trim()
            || typeof question.question !== 'string' || !question.question.trim()
            || (question.options != null && (!Array.isArray(question.options)
                || question.options.some(option => typeof option?.label !== 'string' || !option.label.trim()
                    || typeof option.description !== 'string')))))
        throw new Error('Codex returned invalid planning questions.');
    if (questions.some(question => question.isSecret))
        throw new Error('Planning cannot request secrets. Use the approved credential setup instead.');
    const answers = Object.create(null);
    for (const question of questions) {
        if (token.isCancellationRequested) return;
        let answer;
        if (question.options?.length) {
            const items = question.options.map(option => ({ label: option.label, detail: option.description }));
            items.push({ label: 'Write an answer…', custom: true });
            const choice = await vscode.window.showQuickPick(items, {
                title: question.header || 'App design question', placeHolder: question.question, ignoreFocusOut: true
            }, token);
            if (!choice || token.isCancellationRequested) return;
            if (!choice.custom) answer = choice.label;
        }
        if (answer === undefined) {
            answer = await vscode.window.showInputBox({
                title: question.header || 'App design question', prompt: question.question, ignoreFocusOut: true,
                validateInput: value => value.trim() ? undefined : 'Enter an answer to continue.'
            }, token);
            if (answer === undefined || token.isCancellationRequested) return;
            answer = answer.trim();
            if (!answer) return;
        }
        answers[question.id] = { answers: [answer] };
    }
    return { answers };
}

function runPlan(project, codex, progress, token) {
    if (token.isCancellationRequested)
        return Promise.resolve();
    const localData = process.env.LOCALAPPDATA;
    if (!localData)
        return Promise.reject(new Error('The Starter is unavailable on this computer.'));
    const executable = path.join(localData, 'Programs', 'ServiceNow Fluent Starter', 'ServiceNowFluent.exe');
    const arch = process.arch === 'arm64' ? 'aarch64' : 'x86_64';
    const bundle = path.join(codex.extensionPath, 'bin', 'windows-' + arch, 'codex.exe');
    return new Promise((resolve, reject) => {
        let thread, failure, closed = false, cancelled = false;
        let questionWork = Promise.resolve();
        const inputCancellation = new vscode.CancellationTokenSource();
        const child = spawn(executable, ['--start-codex-plan', project, bundle], {
            cwd: project, windowsHide: true, stdio: ['pipe', 'pipe', 'ignore']
        });
        const lines = createInterface({input: child.stdout, crlfDelay: Infinity});
        const stop = error => {
            if (error) failure = error.message;
            else cancelled = true;
            inputCancellation.cancel();
            if (!closed && !child.stdin.destroyed && !child.stdin.writableEnded) child.stdin.end('cancel\n');
        };
        const cancellation = token.onCancellationRequested(() => stop());
        child.stdin.on('error', () => {});
        lines.on('line', line => {
            let event;
            try { event = JSON.parse(line); } catch { return; }
            if (typeof event.progress === 'string') progress.report({message: event.progress});
            if (typeof event.delta === 'string') planOutput.append(event.delta);
            if (typeof event.error === 'string') failure = event.error;
            if (event.inputRequest) {
                questionWork = questionWork.then(async () => {
                    if (closed || cancelled || failure) return;
                    const request = event.inputRequest;
                    if (typeof request.id !== 'string' && typeof request.id !== 'number')
                        throw new Error('Codex returned an invalid planning request.');
                    const result = await promptForPlanningInput(request.params?.questions, inputCancellation.token);
                    if (closed || cancelled) return;
                    if (!result) { stop(); return; }
                    child.stdin.write(JSON.stringify({ inputResponse: { id: request.id, result } }) + '\n');
                }).catch(stop);
            }
            if (typeof event.thread === 'string' && /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(event.thread))
                thread = event.thread;
        });
        const cleanup = () => {
            closed = true;
            cancellation.dispose();
            inputCancellation.cancel();
            inputCancellation.dispose();
        };
        child.once('error', error => { cleanup(); reject(error); });
        child.once('close', code => {
            cleanup();
            if (token.isCancellationRequested || cancelled) resolve();
            else if (code === 0 && thread) resolve(thread);
            else reject(new Error(failure || 'The installed Starter could not start planning. Update the Starter and try again.'));
        });
    });
}

async function openPendingCodexChat() {
    for (const folder of vscode.workspace.workspaceFolders ?? []) {
        if (folder.uri.scheme !== 'file')
            continue;

        // The wizard writes this one-time file before opening the generated workspace.
        const marker = path.join(folder.uri.fsPath, '.git', 'fluent-starter-codex-plan');
        let prompt;
        try {
            prompt = await fs.readFile(marker, 'utf8');
            await fs.unlink(marker);
        } catch (error) {
            if (error.code === 'ENOENT' || error.code === 'ENOTDIR')
                continue;
            throw error;
        }

        await startPlan(folder, prompt.trim() || fallbackPrompt);
        return;
    }
}

async function readIfPresent(file) {
    try {
        return await fs.readFile(file, 'utf8');
    } catch (error) {
        if (error.code !== 'ENOENT') throw error;
        return undefined;
    }
}

async function waitForPreview(file, signal) {
    while (!signal.aborted) {
        const preview = await readIfPresent(file);
        if (preview) return JSON.parse(preview);
        await delay(200, undefined, { signal });
    }
}

function runWizard(executable, editor, resultFile) {
    const env = { ...process.env };
    // The wizard runs Git independently of the editor's temporary config overrides.
    for (const key of Object.keys(env)) {
        if (/^GIT_CONFIG_(COUNT|KEY_\d+|VALUE_\d+)$/i.test(key))
            delete env[key];
    }
    return new Promise((resolve, reject) => {
        const child = spawn(executable, ['--editor-result', editor, resultFile], { stdio: 'ignore', detached: true, env });
        child.once('error', reject);
        child.once('exit', (code) => {
            if (code === 0) resolve();
            else reject(new Error(`The wizard exited with code ${code}.`));
        });
    });
}

module.exports = { activate };
