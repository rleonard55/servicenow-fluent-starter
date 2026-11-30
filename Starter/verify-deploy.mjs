import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';

const categories = ['update', 'unload', 'unload.demo', 'apply_once'];
const { name, version } = JSON.parse(readFileSync('package.json', 'utf8'));
const { scope } = JSON.parse(readFileSync('now.config.json', 'utf8'));
const generatedModules = new Set([
    `${scope}/${name}/${version}/package.json`,
    `${scope}/${name}/${version}/bom.json`,
]);

function isAppRecord(entry) {
    if (!entry.isFile() || !entry.name.endsWith('.xml'))
        return false;
    if (!entry.name.startsWith('sys_module_'))
        return true;
    const xml = readFileSync(join(entry.parentPath, entry.name), 'utf8');
    const modulePath = /^\s*<path>([^<]+)<\/path>\s*$/m.exec(xml)?.[1];
    return !generatedModules.has(modulePath);
}

const hasAppMetadata = categories.some(category => {
    const records = join('dist', 'app', category);
    return existsSync(records) && readdirSync(records, { recursive: true, withFileTypes: true }).some(isAppRecord);
});

if (!hasAppMetadata) {
    console.error('Deployment stopped. The SDK build produced only the scaffold. Add the app implementation and rebuild before deploying.');
    process.exitCode = 1;
}
