import { execFileSync } from 'node:child_process';
import { readFileSync, statSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const project = process.argv[2] ? resolve(process.argv[2]) : root;
const checks = [];

function check(id, status, evidence) {
    checks.push({ id, status, evidence });
}

function git(...args) {
    return execFileSync('git', ['--no-optional-locks', ...args], {
        cwd: project,
        encoding: 'utf8',
        timeout: 10_000,
        stdio: ['ignore', 'pipe', 'pipe']
    }).trim();
}

function isFile(path) {
    return statSync(path, { throwIfNoEntry: false })?.isFile() === true;
}

function readJson(path) {
    return JSON.parse(readFileSync(path, 'utf8'));
}

try {
    check('revision', 'PASS', git('rev-parse', 'HEAD'));
    check('branch', 'PASS', git('rev-parse', '--abbrev-ref', 'HEAD'));
    const dirty = git('status', '--porcelain');
    check('working-tree', dirty ? 'WARN' : 'PASS', dirty ? 'Local changes present and preserved' : 'Clean');
    try {
        const upstream = git('rev-parse', '@{upstream}');
        const [ahead, behind] = git('rev-list', '--left-right', '--count', 'HEAD...@{upstream}')
            .split(/\s+/).map(Number);
        check('cached-upstream', ahead || behind ? 'WARN' : 'PASS', {
            upstream, ahead, behind, note: 'Local tracking ref only'
        });
    } catch {
        check('cached-upstream', 'WARN', 'No accessible upstream');
    }
    check('remote-freshness', 'WARN', 'Offline check. Compare with the remote when authorized and material.');
} catch {
    check('git', 'FAIL', 'Git executable, repository, or committed revision unavailable for the project');
}

try {
    const router = readFileSync(resolve(root, 'AGENTS.md'), 'utf8');
    const references = [...router.matchAll(/\]\((docs\/[A-Za-z0-9._-]+\.md)\)/g)].map(match => match[1]);
    const missing = references.filter(path => !isFile(resolve(root, path)));
    check('router', references.length && !missing.length ? 'PASS' : 'FAIL', {
        references: references.length, missing
    });
} catch {
    check('router', 'FAIL', 'Cannot read AGENTS.md or its referenced standards');
}

for (const name of ['now.config.json', 'package.json', 'package-lock.json']) {
    try {
        const present = isFile(resolve(project, name));
        check(name, present ? 'PASS' : 'WARN', present ? 'Present' : 'Missing from application folder');
    } catch {
        check(name, 'WARN', 'Unable to inspect project file');
    }
}

try {
    const manifest = readJson(resolve(project, 'package.json'));
    const declared = manifest.devDependencies?.['@servicenow/sdk'] ?? manifest.dependencies?.['@servicenow/sdk'];
    const path = resolve(project, 'node_modules/@servicenow/sdk/package.json');
    const installed = isFile(path) ? readJson(path).version : null;
    const exactPin = typeof declared === 'string' && /^\d+\.\d+\.\d+(?:[-+][\w.+-]+)?$/.test(declared);
    const verified = declared && installed && (!exactPin || declared === installed);
    check('sdk', verified ? 'PASS' : 'WARN', { declared: declared ?? null, installed });
} catch {
    check('sdk', 'WARN', 'SDK version unverified');
}

const status = checks.some(check => check.status === 'FAIL') ? 'FAIL'
    : checks.some(check => check.status === 'WARN') ? 'PASS_WITH_WARNINGS' : 'PASS';
console.log(JSON.stringify({ status, checks }, null, 2));
process.exitCode = status === 'FAIL' ? 1 : 0;
