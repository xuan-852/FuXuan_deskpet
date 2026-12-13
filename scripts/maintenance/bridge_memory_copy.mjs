// Offline only: copy the memory document to a fresh root; never copy credentials or chat history.
import { readFileSync, writeFileSync, lstatSync, mkdirSync, existsSync } from 'node:fs';
import { resolve, join } from 'node:path';
import { createHash } from 'node:crypto';
import { memoryStore, openStorage, verifiedMirror } from '../../code/desktop_unity/bridge-storage.mjs';

function run([mode, input, output, user, character, ...extra]) {
    if (!['import', 'rollback'].includes(mode) || !input || !output || extra.length ||
        ![user, character].every(id => typeof id === 'string' && /^[a-z0-9_-]{1,64}$/.test(id))) {
        console.error('Usage: node bridge_memory_copy.mjs import|rollback <source-dir> <new-dir> <profile-id> <character-id>');
        process.exitCode = 2;
        return;
    }
    const src = resolve(input);
    const dest = resolve(output);
    const json = join(src, 'pet_memory.json');
    const database = join(src, 'bridge.sqlite');
    const env = { FU_XUAN_STORAGE: 'sqlite', FU_XUAN_PROFILE_ID: user, FU_XUAN_CHARACTER_ID: character };
    if (existsSync(dest) || !lstatSync(src).isDirectory() || !lstatSync(json).isFile())
        throw new Error('Invalid source or destination');
    if (mode === 'import' ? existsSync(database) : !lstatSync(database).isFile())
        throw new Error('Incorrect migration direction');
    const snapshot = mode === 'import' ? memoryStore(src).read() : verifiedMirror(src, env);
    if (snapshot.data.entries.some(item => !item || typeof item !== 'object' || Array.isArray(item)))
        throw new Error('Invalid entry');
    const bytes = readFileSync(json);
    if (createHash('sha256').update(bytes).digest('hex') !== snapshot.revision)
        throw new Error('Source changed');
    mkdirSync(dest, { mode: 0o700 });
    writeFileSync(join(dest, 'pet_memory.json'), bytes, { flag: 'wx', mode: 0o600 });
    const store = openStorage(dest, memoryStore(dest), { ...env, FU_XUAN_DATA: dest,
        FU_XUAN_STORAGE: mode === 'import' ? 'sqlite' : 'json' });
    try {
        if (store.memory.read().revision !== snapshot.revision) throw new Error('Copy mismatch');
    } finally { store.close?.(); }
    console.log('[OK] Verified memory copy; entries=' + snapshot.data.entries.length);
}

try { run(process.argv.slice(2)); }
catch {
    console.error('Copy failed. Check offline state, source format, profile, permissions and unused destination. Do not activate an incomplete copy.');
    process.exitCode = 1;
}
