// One data root, one Bridge writer, one profile. JSON remains Unity's startup view.
import { createHash, randomUUID } from 'node:crypto';
import { existsSync, lstatSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { join, isAbsolute, resolve } from 'node:path';

const require = createRequire(import.meta.url);
const hash = value => createHash('sha256').update(value).digest('hex');
export const turnLimit = 60;
const maxTasks = 20;

function emptyMemory() {
    return { entries: [], coreFacts: [], conversationSummary: '', conversationSummaryAt: '',
        lastReflectionIndex: 0, lastReflectionAt: '', lastReflectionId: '' };
}

// Stored corruption is a service failure. Only malformed request JSON should return 400.
function parseStoredJson(text) {
    try {
        return JSON.parse(text);
    } catch (error) {
        if (!(error instanceof SyntaxError)) throw error;
        throw Object.assign(new Error('Invalid memory format'), { status: 503 });
    }
}

export function memoryStore(dataRoot) {
    const path = join(dataRoot, 'pet_memory.json');
    function read() {
        let source;
        if (existsSync(path)) {
            source = readFileSync(path, 'utf8');
        } else {
            source = JSON.stringify(emptyMemory());
        }
        const revision = hash(source);
        const data = parseStoredJson(source.replace(/^\uFEFF/, ''));
        if (!data || !Array.isArray(data.entries))
            throw Object.assign(new Error('Invalid memory format'), { status: 503 });
        return { data, revision };
    }
    function write(data) {
        mkdirSync(dataRoot, { recursive: true });
        const temporary = path + '.' + randomUUID() + '.tmp';
        try {
            writeFileSync(temporary, JSON.stringify(data, null, 2), { flag: 'wx' });
            renameSync(temporary, path);
        } finally {
            rmSync(temporary, { force: true });
        }
        return read();
    }
    return { read, write };
}

function transaction(db, work) {
    db.exec('BEGIN IMMEDIATE');
    try {
        const result = work();
        db.exec('COMMIT');
        return result;
    } catch (err) {
        db.exec('ROLLBACK');
        throw err;
    }
}

function validate(data) {
    if (!Array.isArray(data.entries) || data.entries.some(item =>
        !item || typeof item !== 'object' || Array.isArray(item)))
        throw new Error('Invalid memory entries');
}

function replaceMemory(db, data, revision, previous) {
    validate(data);
    db.prepare('INSERT OR REPLACE INTO memory_state VALUES (1, ?, ?, ?)').run(
        JSON.stringify({ ...data, entries: [] }), revision, previous);
    db.exec('DELETE FROM memories');
    const insert = db.prepare('INSERT INTO memories(position, body) VALUES (?, ?)');
    data.entries.forEach((entry, i) => insert.run(i, JSON.stringify(entry)));
}

function createSchema(db, profile, legacy) {
    const initial = legacy.read();
    db.exec(`
        CREATE TABLE identity(singleton INTEGER PRIMARY KEY CHECK(singleton=1), profile TEXT NOT NULL);
        CREATE TABLE memory_state(singleton INTEGER PRIMARY KEY CHECK(singleton=1),
            metadata TEXT NOT NULL, revision TEXT NOT NULL, previous TEXT);
        CREATE TABLE memories(position INTEGER PRIMARY KEY, body TEXT NOT NULL CHECK(json_valid(body)),
            entry_id TEXT GENERATED ALWAYS AS (json_extract(body, '$.id')) VIRTUAL,
            tier TEXT GENERATED ALWAYS AS (json_extract(body, '$.tier')) VIRTUAL);
        CREATE TABLE turns(seq INTEGER PRIMARY KEY, id TEXT UNIQUE NOT NULL,
            epoch INTEGER NOT NULL, created INTEGER NOT NULL, origin TEXT NOT NULL,
            question TEXT NOT NULL, answer TEXT NOT NULL);
        CREATE TABLE task_history(seq INTEGER PRIMARY KEY, id TEXT UNIQUE NOT NULL,
            created INTEGER NOT NULL, state TEXT NOT NULL
            CHECK(state IN ('queued','running','cancelled','done','error','interrupted')));
        PRAGMA user_version=1;
    `);
    db.prepare('INSERT INTO identity VALUES (1, ?)').run(profile);
    replaceMemory(db, initial.data, initial.revision, null);
}

function sqliteMemory(db, legacy) {
    const state = db.prepare('SELECT * FROM memory_state WHERE singleton=1');
    const entries = db.prepare('SELECT body FROM memories ORDER BY position');
    const acknowledge = db.prepare('UPDATE memory_state SET previous=NULL WHERE singleton=1');
    function read() {
        const row = state.get();
        const mirror = legacy.read();
        const data = parseStoredJson(row.metadata);
        data.entries = entries.all().map(entry => parseStoredJson(entry.body));
        // A crash between commit and atomic rename can leave either revision on disk.
        // Never overwrite independent offline edits or resurrect a removed file.
        if (mirror.revision !== row.revision) {
            if (row.previous === null || mirror.revision !== row.previous ||
                hash(JSON.stringify(data, null, 2)) !== row.revision)
                throw new Error('Memory mirror conflict');
            if (legacy.write(data).revision !== row.revision) throw new Error('Mirror write failed');
        } else if (JSON.stringify(data) !== JSON.stringify(mirror.data)) {
            throw new Error('Database and mirror content differ');
        }
        if (row.previous !== null) acknowledge.run();
        return { data, revision: row.revision };
    }
    function write(data, expected) {
        if (read().revision !== expected)
            throw Object.assign(new Error('Memory revision conflict'), { status: 409 });
        const revision = hash(JSON.stringify(data, null, 2));
        if (revision !== expected)
            transaction(db, () => replaceMemory(db, data, revision, expected));
        return read();
    }
    return { read, write };
}

function history(db) {
    const turns = db.prepare(`SELECT id, epoch, created AS createdAt, origin,
        question AS text, answer AS reply, 'completed' AS status FROM turns ORDER BY seq`).all();
    // No worker tokens, approvals, arguments, tool results or runnable jobs survive a restart.
    db.exec("UPDATE task_history SET state='interrupted' WHERE state IN ('queued','running')");
    const tasks = db.prepare('SELECT id, created AS createdAt, state FROM task_history ORDER BY seq').all()
        .map(({ id, createdAt, state }) => ({
            id, createdAt, status: state === 'interrupted' ? 'error' : state,
            text: '历史任务 · ' + id.slice(0, 8), steps: [], pendingApproval: null,
            error: state === 'interrupted' ? '连接中断，执行结果未知。请核实后再决定是否重试。' : null,
            result: null, historical: true,
        }));
    return {
        turns, tasks,
        complete(turn) {
            if (turn.sensitive || turn.status !== 'completed') return;
            transaction(db, () => {
                db.prepare('INSERT INTO turns(id,epoch,created,origin,question,answer) VALUES(?,?,?,?,?,?)')
                    .run(turn.id, turn.epoch, turn.createdAt, turn.origin, turn.text, turn.reply);
                db.prepare('DELETE FROM turns WHERE seq NOT IN (SELECT seq FROM turns ORDER BY seq DESC LIMIT ?)')
                    .run(turnLimit);
            });
        },
        task(entry) {
            transaction(db, () => {
                db.prepare(`INSERT INTO task_history(id,created,state) VALUES(?,?,?)
                    ON CONFLICT(id) DO UPDATE SET state=excluded.state`)
                    .run(entry.id, entry.createdAt, entry.status);
                db.prepare(`DELETE FROM task_history WHERE state NOT IN ('running','queued')
                    AND seq NOT IN (SELECT seq FROM task_history ORDER BY seq DESC LIMIT ?)`).run(maxTasks);
            });
        },
    };
}

function profileKey(env) {
    const ids = [env.FU_XUAN_PROFILE_ID, env.FU_XUAN_CHARACTER_ID];
    if (!ids.every(id => typeof id === 'string' && /^[a-z0-9_-]{1,64}$/.test(id)))
        throw new Error('SQLite requires explicit lowercase profile and character IDs');
    return hash(JSON.stringify(ids));
}

// Offline rollback only. Never take the write lock, replay pending mirrors or mutate the source.
export function verifiedMirror(dataRoot, env) {
    const { DatabaseSync } = require('node:sqlite');
    const db = new DatabaseSync(join(dataRoot, 'bridge.sqlite'), { readOnly: true });
    try {
        db.exec('BEGIN');
        if (db.prepare('PRAGMA user_version').get().user_version !== 1 ||
            db.prepare('SELECT profile FROM identity WHERE singleton=1').get()?.profile !== profileKey(env))
            throw new Error('Wrong schema or profile');
        const state = db.prepare('SELECT previous FROM memory_state WHERE singleton=1').get();
        if (state.previous !== null) throw new Error('Unfinished projection');
        const legacy = memoryStore(dataRoot);
        return sqliteMemory(db, { read: legacy.read, write() { throw new Error('Read-only'); } }).read();
    } finally { db.close(); }
}

export function openStorage(dataRoot, legacy, env = process.env) {
    const file = join(dataRoot, 'bridge.sqlite');
    const mode = env.FU_XUAN_STORAGE || 'json';
    if (mode === 'json') {
        if (existsSync(file)) throw new Error('SQLite root detected. Verify profile or use a separate JSON rollback root.');
        return { memory: legacy };
    }
    if (mode !== 'sqlite') throw new Error('Unsupported FU_XUAN_STORAGE');
    const profile = profileKey(env);
    if (!env.FU_XUAN_DATA || !isAbsolute(env.FU_XUAN_DATA) ||
        resolve(env.FU_XUAN_DATA) !== resolve(dataRoot) || !lstatSync(dataRoot).isDirectory())
        throw new Error('SQLite requires an existing dedicated FU_XUAN_DATA directory');
    if (!existsSync(file)) {
        // Parse before SQLite creates a file: a failed first migration must not block JSON mode.
        try { validate(legacy.read().data); }
        catch { throw new Error('Invalid legacy memory; migration not started'); }
    } else if (!lstatSync(file).isFile()) {
        throw new Error('Bridge database must be a regular file');
    }
    const { DatabaseSync } = require('node:sqlite');
    const db = new DatabaseSync(file);
    try {
        // This root is single-writer. A second Bridge must not mark live work interrupted.
        db.exec('PRAGMA locking_mode=EXCLUSIVE; PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA secure_delete=ON');
        transaction(db, () => {
            const version = db.prepare('PRAGMA user_version').get().user_version;
            if (version === 0) {
                if (db.prepare('SELECT 1 FROM sqlite_master LIMIT 1').get())
                    throw new Error('Unexpected existing schema');
                createSchema(db, profile, legacy);
            }
            if (version !== 0 && version !== 1) throw new Error('Unsupported Bridge schema');
            if (db.prepare('SELECT profile FROM identity WHERE singleton=1').get()?.profile !== profile)
                throw new Error('Profile mismatch');
        });
        const memory = sqliteMemory(db, legacy);
        memory.read();
        return { memory, history: env.FU_XUAN_HISTORY === '1' ? history(db) : null, close: () => db.close() };
    } catch (err) {
        db.close();
        throw new Error('Cannot open Bridge storage: check profile, schema, memory mirror and exclusive access');
    }
}

// The original root has one fixed identity. Other roles use sibling storage under characters/.
export function openRoleStorage(dataRoot, characterId, env = process.env) {
    const primary = env.FU_XUAN_CHARACTER_ID || 'fuxuan';
    if (characterId === primary)
        return openStorage(dataRoot, memoryStore(dataRoot), env);
    if (!/^[a-z0-9][a-z0-9_-]{1,31}$/.test(characterId))
        throw new Error('Invalid character ID');
    const parent = join(dataRoot, 'characters');
    const roleRoot = join(parent, characterId);
    for (const dir of [parent, roleRoot]) {
        if (existsSync(dir) && !lstatSync(dir).isDirectory()) throw new Error('Invalid role directory');
    }
    if (env.FU_XUAN_STORAGE === 'sqlite') {
        if (!env.FU_XUAN_DATA || !isAbsolute(env.FU_XUAN_DATA) ||
            resolve(env.FU_XUAN_DATA) !== resolve(dataRoot) || !lstatSync(dataRoot).isDirectory())
            throw new Error('SQLite requires an existing dedicated FU_XUAN_DATA directory');
        mkdirSync(roleRoot, { recursive: true });
    }
    return openStorage(roleRoot, memoryStore(roleRoot),
        { ...env, FU_XUAN_DATA: roleRoot, FU_XUAN_CHARACTER_ID: characterId });
}
