const { test } = require('node:test');
const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');

const project = process.env.FLUENT_TEST_PROJECT;
assert.ok(project, 'Set FLUENT_TEST_PROJECT to an isolated installed recipe project.');

// Exercise real dependency consumers in separate processes. Malformed-input
// checks have a process timeout so a regression cannot hang the test runner.
function check(name, operation) {
    test(name, () => {
        const source = `const assert = require('node:assert/strict');
            const req = require('node:module').createRequire(require('node:path').join(process.cwd(), 'package.json'));
            Promise.resolve((${operation.toString()})()).catch(error => { console.error(error); process.exitCode = 1; });`;
        const result = spawnSync(process.execPath, ['--eval', source],
            { cwd: path.resolve(project), encoding: 'utf8', timeout: 8000, env: { ...process.env, NO_TELEMETRY: '1' } });
        assert.equal(result.error, undefined, result.error?.message);
        assert.equal(result.status, 0, result.stderr || result.stdout);
    });
}

check('graph excludes the reported versions while preserving the legacy matcher API', () => {
    const lock = req('./package-lock.json');
    const semver = req('semver');
    const affected = { glob: '>=9 <14.0.6', minimatch: '>=7 <11.0.8', 'fast-xml-parser': '<=5.11.2' };
    for (const [location, value] of Object.entries(lock.packages)) {
        const name = location.split('/').pop();
        if (affected[name]) assert.equal(semver.satisfies(value.version, affected[name]), false, location);
    }
    assert.equal(lock.packages['node_modules/@servicenow/sdk'].version, '4.14.3');
    assert.equal(typeof req('minimatch'), 'function', 'An override broke the unaffected v3 API.');
    assert.equal(req('minimatch')('src/test.ts', 'src/**/*.ts'), true);
});

check('minimatch rejects amplified patterns within its configured limit', () => {
    const fromCommon = require('node:module').createRequire(req.resolve('@ts-morph/common'));
    const { Minimatch } = fromCommon('minimatch');
    const payload = Array.from({ length: 14 }, (_, i) => `**/../x${i}/y${i}`).join('/');
    assert.throws(() => new Minimatch(payload, { optimizationLevel: 2, braceExpandMax: 1000 }), RangeError);
});

check('minimatch escaped literals cannot become negation, comments, or wildcards', () => {
    const fromCommon = require('node:module').createRequire(req.resolve('@ts-morph/common'));
    const { minimatch, escape } = fromCommon('minimatch');
    for (const platform of ['linux', 'win32']) {
        for (const windowsPathsNoEscape of [false, true]) {
            const options = { platform, windowsPathsNoEscape };
            for (const literal of ['!secret.txt', '#notes.md', 'report*.xml', 'report[1].xml']) {
                const pattern = escape(literal, options);
                assert.equal(minimatch(literal, pattern, options), true, literal);
                assert.equal(minimatch('unrelated.xml', pattern, options), false, literal);
            }
        }
    }
    // A literal backslash is a POSIX filename character; Windows treats it as a separator.
    const options = { platform: 'linux' };
    const pattern = escape('x\\*') + '.{js,ts}';
    assert.equal(minimatch('x\\*.js', pattern, options), true);
    assert.equal(minimatch('xanything.js', pattern, options), false);
});

check('minimatch wildcard compilation stays bounded for long paths', () => {
    const fromCommon = require('node:module').createRequire(req.resolve('@ts-morph/common'));
    const { Minimatch } = fromCommon('minimatch');
    const matcher = new Minimatch(Array(30000).fill('*').join('/'));
    assert.equal(matcher.set.length, 1);
    assert.equal(matcher.set[0].length, 30000);
    assert.equal(new Minimatch('src/**/*.ts').match('src/app.ts'), true);
});

check('glob enforces the bound for ignore patterns', () => {
    const payload = Array.from({ length: 14 }, (_, i) => `**/../x${i}/y${i}`).join('/');
    assert.throws(() => req('glob').globSync('**/*', { cwd: process.cwd(), ignore: payload }), RangeError);
});

check('glob stops filesystem traversal after cancellation', async () => {
    const fs = require('node:fs');
    const os = require('node:os');
    const path = require('node:path');
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluent-glob-cancel-'));
    try {
        fs.mkdirSync(path.join(root, 'one', 'two'), { recursive: true });
        fs.writeFileSync(path.join(root, 'one', 'two', 'fixture.txt'), 'fixture');
        const controller = new AbortController();
        let reads = 0;
        const wrapped = Object.create(fs);
        wrapped.readdir = (directory, options, callback) => {
            reads++;
            fs.readdir(directory, options, (...args) => { controller.abort(); callback(...args); });
        };
        await assert.rejects(req('glob').glob('**/*', { cwd: root, fs: wrapped, signal: controller.signal }));
        await new Promise(resolve => setImmediate(resolve));
        await new Promise(resolve => setImmediate(resolve));
        assert.equal(reads, 1, 'Traversal continued after the first directory read was cancelled.');
    } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

check('SDK XML parser preserves metadata and rejects unterminated stop-node data', () => {
    const fromSdk = require('node:module').createRequire(req.resolve('@servicenow/sdk-api'));
    const { XMLParser, XMLBuilder } = fromSdk('fast-xml-parser');
    const options = { ignoreAttributes: false, parseTagValue: false };
    const xml = '<record_update table="fixture"><fixture><name>A &amp; B</name><active>true</active></fixture></record_update>';
    const parser = new XMLParser(options);
    const value = parser.parse(xml);
    assert.equal(value.record_update['@_table'], 'fixture');
    assert.equal(value.record_update.fixture.name, 'A & B');
    assert.deepEqual(parser.parse(new XMLBuilder(options).build(value)), value);
    const stopParser = new XMLParser({ stopNodes: ['root.stop'] });
    assert.throws(() => stopParser.parse('<root><stop>' + '<a '.repeat(20000)));
});

check('actual SDK payload parser preserves record actions, entities, and CDATA', async () => {
    const path = require('node:path');
    const { Project } = req('@servicenow/sdk-api');
    const { Parser } = req(path.join(path.dirname(req.resolve('@servicenow/sdk-api')), 'context/parser.js'));
    const project = new Project({ rootDir: process.cwd() });
    const parser = new Parser(project);
    const records = await parser.parsePayload({ path: 'src/metadata/fixture.xml', content:
        '<record_update table="x_fluent_patch_item"><x_fluent_patch_item action="INSERT_OR_UPDATE">' +
        '<sys_id>11111111111111111111111111111111</sys_id><name>A &amp; B</name>' +
        '<description><![CDATA[if (a < b) { value = "fixture"; }]]></description>' +
        '</x_fluent_patch_item></record_update>' });
    assert.equal(records.length, 1);
    assert.equal(records[0].getTable(), 'x_fluent_patch_item');
    assert.equal(records[0].getAction(), 'INSERT_OR_UPDATE');
    assert.equal(records[0].get('name').asString().getValue(), 'A & B');
    assert.equal(records[0].get('description').asString().getValue(), 'if (a < b) { value = "fixture"; }');
});

check('ts-morph still resolves include and exclude patterns through its matcher', () => {
    const { Project } = req('ts-morph');
    const project = new Project({ useInMemoryFileSystem: true });
    project.getFileSystem().writeFileSync('/src/include.ts', 'export const value = 1;');
    project.getFileSystem().writeFileSync('/src/excluded.ts', 'export const other = 2;');
    const files = project.addSourceFilesAtPaths(['/src/**/*.ts', '!/src/excluded.ts']);
    assert.deepEqual(files.map(file => file.getBaseName()), ['include.ts']);
    assert.equal(project.getPreEmitDiagnostics().length, 0);
});

check('cacache retains store, read, enumeration, and verification through upgraded glob', async () => {
    const fs = require('node:fs');
    const os = require('node:os');
    const path = require('node:path');
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluent-cache-compat-'));
    try {
        const cache = req('cacache');
        await cache.put(root, 'fixture', 'synthetic content');
        assert.equal((await cache.get(root, 'fixture')).data.toString(), 'synthetic content');
        assert.ok((await cache.ls(root)).fixture);
        const result = await cache.verify(root);
        assert.equal(result.verifiedContent, 1);
    } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

check('SDK static-server dependency still registers and serves fixture files', async () => {
    const fs = require('node:fs');
    const os = require('node:os');
    const path = require('node:path');
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'fluent-static-compat-'));
    const app = req('fastify')();
    try {
        fs.writeFileSync(path.join(root, 'fixture.txt'), 'synthetic content');
        await app.register(req('@fastify/static'), { root });
        const response = await app.inject('/fixture.txt');
        assert.equal(response.statusCode, 200);
        assert.equal(response.body, 'synthetic content');
    } finally { await app.close(); fs.rmSync(root, { recursive: true, force: true }); }
});
