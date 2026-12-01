const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { createInterface } = require('node:readline');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const sdk = process.env.FLUENT_TEST_SDK_ENTRY;
assert.ok(sdk, 'Set FLUENT_TEST_SDK_ENTRY to the pinned SDK bin/index.js.');
const script = fs.readFileSync(path.join(__dirname, '../Starter/scaffold-project.cjs'), 'utf8');

test('base scaffold is local, preserves SDK defaults, and generates independent identities', () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluent-scaffold-test-'));
    try {
        const ids = [];
        const guard = path.join(root, 'offline.cjs');
        const attempts = path.join(root, 'network-attempts.txt');
        fs.writeFileSync(guard, `const deny = () => {
                require('node:fs').appendFileSync(process.env.OFFLINE_ATTEMPTS, 'attempt\\n');
                throw new Error('Scaffolding attempted network access');
            };
            globalThis.fetch = deny;
            require('node:net').Socket.prototype.connect = deny;`);
        const snapshots = [];
        for (const suffix of ['one', 'two']) {
            const project = path.join(root, suffix);
            fs.mkdirSync(project);
            const started = performance.now();
            const result = spawnSync(process.execPath, ['--require', guard, '--eval', script, sdk,
                'Scaffold test', 'scaffold-test', 'x_fluent_test', '4.14.3'],
                { cwd: project, encoding: 'utf8', timeout: 30000, env: { ...process.env, OFFLINE_ATTEMPTS: attempts } });
            assert.equal(result.status, 0, result.stderr || result.error?.message);
            assert.equal(fs.existsSync(attempts), false, 'Scaffolding attempted network access, even if SDK caught the error.');
            const config = JSON.parse(fs.readFileSync(path.join(project, 'now.config.json')));
            const manifest = JSON.parse(fs.readFileSync(path.join(project, 'package.json')));
            assert.equal(config.name, 'Scaffold test');
            assert.equal(config.scope, 'x_fluent_test');
            assert.match(config.scopeId, /^[a-f0-9]{32}$/);
            ids.push(config.scopeId);
            assert.equal(manifest.name, 'scaffold-test');
            assert.equal(manifest.version, '0.0.1');
            assert.equal(manifest.devDependencies['@servicenow/sdk'], '4.14.3');
            assert.equal(manifest.scripts.build, 'now-sdk build');
            assert.ok(fs.existsSync(path.join(project, '.gitignore')));
            assert.ok(fs.existsSync(path.join(project, '.vscode', 'extensions.json')));
            assert.equal(fs.existsSync(path.join(project, 'dist')), false);
            assert.equal(fs.existsSync(path.join(project, 'node_modules')), false);
            snapshots.push(snapshot(project));
            console.log(`Offline SDK scaffold ${suffix}: ${((performance.now() - started) / 1000).toFixed(2)}s`);
        }
        assert.notEqual(ids[0], ids[1]);
        assert.deepEqual(snapshots[0], snapshots[1]);

        // Compare every scaffold file with the pinned CLI, allowing its optional
        // network checks to fail offline. Only the fresh identity is normalized.
        const baseline = path.join(root, 'cli');
        fs.mkdirSync(baseline);
        const cli = spawnSync(process.execPath, ['--require', guard, sdk, 'init', '--app-name', 'Scaffold test',
            '--package-name', 'scaffold-test', '--scope-name', 'x_fluent_test', '--template', 'base'],
            { cwd: baseline, encoding: 'utf8', timeout: 30000,
                env: { ...process.env, NO_TELEMETRY: '1', OFFLINE_ATTEMPTS: attempts } });
        assert.equal(cli.status, 0, cli.stderr || cli.error?.message);
        assert.deepEqual(snapshot(baseline), snapshots[0]);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

function snapshot(project) {
    return fs.readdirSync(project, { recursive: true, withFileTypes: true })
        .filter(entry => entry.isFile())
        .map(entry => {
            const file = path.join(entry.parentPath, entry.name);
            const relative = path.relative(project, file);
            let content = fs.readFileSync(file, 'utf8');
            if (relative === 'now.config.json') {
                const config = JSON.parse(content);
                config.scopeId = '<SDK-generated identity>';
                content = JSON.stringify(config);
            }
            return [relative, content];
        }).sort(([left], [right]) => left.localeCompare(right));
}

test('SDK validation errors fail scaffolding', () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluent-scaffold-invalid-'));
    try {
        const result = spawnSync(process.execPath, ['--eval', script, sdk,
            'Scaffold test', 'INVALID PACKAGE', 'x_fluent_test', '4.14.3'], { cwd: root, encoding: 'utf8', timeout: 30000 });
        assert.notEqual(result.status, 0);
        assert.match(result.stderr, /package/i);
        assert.equal(fs.existsSync(path.join(root, 'now.config.json')), false);
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
});

test('warmed helper creates fresh identities and refuses nonempty projects', { timeout: 30000 }, async () => {
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluent-warm-scaffold-'));
    const child = spawn(process.execPath, ['--eval', script, '--', '--worker', sdk, '4.14.3'],
        { cwd: root, stdio: ['pipe', 'pipe', 'pipe'] });
    const closed = once(child, 'close');
    const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    const errors = [];
    child.stderr.on('data', data => errors.push(data.toString()));
    try {
        assert.equal(JSON.parse((await lines.next()).value).ready, true, errors.join(''));
        const ids = [];
        for (const id of ['one', 'two']) {
            const project = path.join(root, id);
            fs.mkdirSync(project);
            child.stdin.write(JSON.stringify({ id, project, name: 'Warm scaffold', packageName: 'warm-scaffold', scope: 'x_fluent_warm' }) + '\n');
            assert.deepEqual(JSON.parse((await lines.next()).value), { id, success: true });
            ids.push(JSON.parse(fs.readFileSync(path.join(project, 'now.config.json'))).scopeId);
        }
        assert.notEqual(ids[0], ids[1]);
        child.stdin.write(JSON.stringify({ id: 'occupied', project: path.join(root, 'one'), name: 'Warm scaffold', packageName: 'warm-scaffold', scope: 'x_fluent_warm' }) + '\n');
        const response = JSON.parse((await lines.next()).value);
        assert.equal(response.id, 'occupied');
        assert.equal(response.success, false);
        assert.match(response.error, /empty/i);
        assert.equal(JSON.parse(fs.readFileSync(path.join(root, 'one', 'now.config.json'))).scopeId, ids[0]);
        child.stdin.end();
        assert.equal((await closed)[0], 0, errors.join(''));
    } finally {
        child.kill();
        await closed;
        fs.rmSync(root, { recursive: true, force: true });
    }
});
