const fs = require('node:fs');
const { createRequire } = require('node:module');

async function scaffold() {
    const [sdkEntry, name, packageName, scope, sdkVersion] = process.argv.slice(1);
    // Use the pinned SDK's public API and bundled base template. The CLI also
    // checks registry templates and instance credentials, which this wizard has
    // already resolved and does not need for local project creation.
    const { ProjectFactory } = createRequire(sdkEntry)('@servicenow/sdk-api');
    await new ProjectFactory(fs).createProject(process.cwd(), {
        name, packageName, scope, sdkVersion,
        description: '',
        projectVersion: '0.0.1',
        templateId: 'base',
    });

    // Do not treat a zero exit code as success if the scaffold is incomplete.
    const config = JSON.parse(fs.readFileSync('now.config.json', 'utf8'));
    const manifest = JSON.parse(fs.readFileSync('package.json', 'utf8'));
    if (config.name !== name || config.scope !== scope || !/^[a-f0-9]{32}$/i.test(config.scopeId)
        || manifest.name !== packageName || manifest.devDependencies?.['@servicenow/sdk'] !== sdkVersion) {
        throw new Error('The SDK generated an incomplete or unexpected base scaffold.');
    }
}

scaffold().catch(error => {
    console.error(error.message);
    process.exitCode = 1;
});
