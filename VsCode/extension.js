const vscode = require('vscode');
const { spawn } = require('node:child_process');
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
const fallbackPrompt = 'Read DESIGN-BRIEF.md and AGENTS.md. Propose an implementation and verification plan for review. Ask about open decisions and wait for approval before implementing.';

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

    await codex.activate();
    await vscode.commands.executeCommand('chatgpt.openSidebar');
    await vscode.commands.executeCommand('chatgpt.newChat');
    // Older Codex extensions can still use the brief through the prompt.
    try { await vscode.commands.executeCommand('chatgpt.addFileToThread', brief); } catch {}
    await vscode.env.clipboard.writeText(prompt);
    void vscode.window.showInformationMessage(
        'Codex draft ready. Select Plan mode, then paste and send the prompt to start the conversation.',
        'Copy prompt'
    ).then(action => {
        if (action === 'Copy prompt') return vscode.env.clipboard.writeText(prompt);
    }).catch(() => {});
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
