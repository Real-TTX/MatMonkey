import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const server = 'https://monkey.example';
const origin = 'https://news.example';
const token = crypto.randomUUID();
const permissions = new Set();
const calls = [];
let local = {}, alarm, sessionCleared, reply;
const manifest = JSON.parse(await readFile(new URL('../../extension/manifest.json', import.meta.url), 'utf8'));

// Minimal MV3 API surface. This exercises the real request and consent lifecycle without a browser profile.
globalThis.chrome = {
    runtime: { getManifest: () => manifest },
    storage: {
        local: {
            setAccessLevel({ accessLevel }) { assert.equal(accessLevel, 'TRUSTED_CONTEXTS'); },
            get: defaults => ({ ...defaults, ...structuredClone(local) }),
            set: values => Object.assign(local, values),
            clear() { local = {}; }
        },
        session: { clear() { sessionCleared = true; } }
    },
    alarms: { get: () => alarm, create(name) { alarm = name; }, clear() { alarm = null; } },
    permissions: {
        getAll: () => ({ origins: [...permissions] }),
        contains: ({ origins }) => origins.every(p => permissions.has(p)),
        remove({ origins }) { origins.forEach(p => permissions.delete(p)); }
    }
};

globalThis.fetch = async (url, options) => {
    calls.push({ url, ...options });
    return reply();
};

const { settings, pair, request, synchronize, updateApprovals, disconnect, checkPermissions } =
    await import('../../extension/connection.js');

async function connect() {
    permissions.add(server + '/*');
    reply = () => Response.json({ token });
    await pair({ server, name: 'Test', code: 'code' });
    return (await settings()).device;
}

test('no host access at installation, no content scripts, no external messages', () => {
    assert.equal(manifest.host_permissions, undefined);
    assert.equal(manifest.content_scripts, undefined);
    assert.equal(manifest.externally_connectable, undefined);
    assert.ok(!manifest.permissions.includes('tabs'));
});

test('pairing is anonymous, subsequent requests are signed and never follow redirects', async () => {
    const device = await connect();
    const pair = calls.at(-1);
    assert.equal(pair.url, server + '/api/extension/pair');
    assert.equal(pair.headers.Authorization, undefined);
    assert.equal(pair.credentials, 'omit');
    assert.equal(pair.redirect, 'error');
    assert.ok(alarm);
    reply = () => new Response('\n\n{"text":"ok"}\n');
    assert.deepEqual(await request(device, 'run', { action: 'text' }), { text: 'ok' });
    assert.equal(calls.at(-1).headers.Authorization, 'Bearer ' + token);
    assert.equal(calls.at(-1).headers.Accept, 'application/x-ndjson');
    reply = () => new Response('\n{"error":"Budget"}');
    await assert.rejects(() => request(device, 'run', {}), /Budget/);
    await disconnect(device);
    assert.ok(sessionCleared);
    assert.equal(permissions.size, 0);
});

test('resync revokes changed scripts and releases host permissions', async () => {
    const device = await connect();
    permissions.add(origin + '/*');
    const script = { id: 1, revision: 1, name: 'Test', kind: 'js', code: '1+1', origin, path: '/', trigger: 'load', allowContext: false };
    reply = () => Response.json([script]);
    const [approved] = await synchronize(device);
    assert.equal(calls.at(-1).headers['X-MatMonkey-Tools'], '1');
    await updateApprovals(device, () => [{ id: 1, origin, hash: approved.hash }]);
    await synchronize(device);
    assert.equal((await settings()).approvals.length, 1);
    script.code = '2+2';
    await synchronize(device);
    assert.equal((await settings()).approvals.length, 0);
    assert.deepEqual([...permissions], [server + '/*']);
    permissions.clear();
    await checkPermissions();
    assert.equal((await settings()).device, null);
});

test('offline runs fail closed, HTTP 401 erases the pairing and all approvals', async () => {
    const device = await connect();
    permissions.add(origin + '/*');
    await updateApprovals(device, () => [{ id: 1, origin, hash: 'test' }]);
    reply = () => { throw new Error('offline'); };
    await assert.rejects(() => synchronize(device), /nicht erreichbar/);
    assert.equal((await settings()).device.token, token);
    reply = () => new Response(null, { status: 401 });
    await assert.rejects(() => synchronize(device), /widerrufen/);
    assert.deepEqual(local, {});
    assert.ok(!alarm);
    assert.equal(permissions.size, 0);
});
