const fs = require('node:fs');
const { createRequire } = require('node:module');
const path = require('node:path');

async function scaffold(ProjectFactory, project, name, packageName, scope, sdkVersion) {
    if (!path.isAbsolute(project) || !fs.statSync(project).isDirectory() || fs.readdirSync(project).length !== 0)
        throw new Error('Scaffolding requires an empty project directory.');
    // Use the pinned SDK's public API and bundled base template. The CLI also
    // checks registry templates and instance credentials, which this wizard has
    // already resolved and does not need for local project creation.
    await new ProjectFactory(fs).createProject(project, {
        name, packageName, scope, sdkVersion,
        description: '',
        projectVersion: '0.0.1',
        templateId: 'base',
    });

    // Do not treat a zero exit code as success if the scaffold is incomplete.
    const config = JSON.parse(fs.readFileSync(path.join(project, 'now.config.json'), 'utf8'));
    const manifest = JSON.parse(fs.readFileSync(path.join(project, 'package.json'), 'utf8'));
    if (config.name !== name || config.scope !== scope || !/^[a-f0-9]{32}$/i.test(config.scopeId)
        || manifest.name !== packageName || manifest.devDependencies?.['@servicenow/sdk'] !== sdkVersion) {
        throw new Error('The SDK generated an incomplete or unexpected base scaffold.');
    }
}

async function serve(sdkEntry, sdkVersion) {
    // Reserve stdout for the narrow parent/child protocol.
    console.log = (...args) => console.error(...args);
    console.info = console.log;
    const { ProjectFactory } = createRequire(sdkEntry)('@servicenow/sdk-api');
    const lines = require('node:readline').createInterface({ input: process.stdin, crlfDelay: Infinity });
    let idle;
    const armIdle = () => {
        clearTimeout(idle);
        idle = setTimeout(() => { lines.close(); process.stdin.destroy(); }, 10 * 60 * 1000);
        idle.unref();
    };
    const reply = response => process.stdout.write(JSON.stringify(response) + '\n');
    reply({ ready: true });
    armIdle();
    let requests = 0;
    try {
        for await (const line of lines) {
            clearTimeout(idle);
            let id = null;
            try {
                if (line.length > 65536) throw new Error('The scaffold request is too large.');
                const request = JSON.parse(line);
                if (!request || typeof request !== 'object' || Array.isArray(request)
                    || Object.keys(request).some(key => !['id', 'project', 'name', 'packageName', 'scope'].includes(key))
                    || !['id', 'project', 'name', 'packageName', 'scope'].every(key => typeof request[key] === 'string')
                    || request.id.length > 64 || request.project.length > 4096 || request.name.length > 255
                    || request.packageName.length > 214 || request.scope.length > 18)
                    throw new Error('The scaffold request is invalid.');
                id = request.id;
                await scaffold(ProjectFactory, request.project, request.name, request.packageName, request.scope, sdkVersion);
                reply({ id, success: true });
            } catch (error) {
                reply({ id, success: false, error: String(error.message).slice(0, 4096) });
            }
            if (++requests >= 32) break;
            armIdle();
        }
    } finally {
        clearTimeout(idle);
        lines.close();
        process.stdin.destroy();
    }
}

async function main() {
    const args = process.argv.slice(1);
    if (args[0] === '--worker') return serve(args[1], args[2]);
    const [sdkEntry, name, packageName, scope, sdkVersion] = args;
    const { ProjectFactory } = createRequire(sdkEntry)('@servicenow/sdk-api');
    return scaffold(ProjectFactory, process.cwd(), name, packageName, scope, sdkVersion);
}

main().catch(error => {
    console.error(error.message);
    process.exitCode = 1;
});
