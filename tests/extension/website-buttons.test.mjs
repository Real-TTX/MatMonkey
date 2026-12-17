import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { approvalFor, review, targetPage } from '../../extension/policy.js';

const server = 'https://monkey.example', origin = 'https://site.example';
const device = { server, token: 'test' };
const script = {
    id: 1, revision: 1, origin, path: '/offers/', name: 'Template Manager',
    kind: 'tool', trigger: 'manual', code: '{"name":"Manager"}', allowContext: false
};
const tool = await review(script);
const tab = { id: 3, url: origin + '/offers/create', active: true };
const page = targetPage(tab.url, server);
const sender = {
    id: 'matmonkey', frameId: 0, origin, url: origin + '/home', tab, documentId: 'original'
};
let local, scripts, liveTab, grants, requests, opened, removed;
globalThis.chrome = {
    runtime: { id: 'matmonkey', getManifest: () => ({}) },
    storage: { local: {
        setAccessLevel() {},
        get: defaults => ({ ...defaults, ...structuredClone(local) }),
        set: updates => Object.assign(local, updates)
    }},
    tabs: {
        get: () => liveTab, query: () => [liveTab],
        async sendMessage(id, message) { removed.push([id, message]); }
    },
    permissions: {
        request({ origins }) { origins.forEach(item => grants.add(item)); return true; },
        contains: ({ origins }) => origins.every(item => grants.has(item)),
        remove({ origins }) { origins.forEach(item => grants.delete(item)); }
    },
    scripting: { executeScript: () => [{ frameId: 0, documentId: 'original', result: { context: '' } }] }
};
globalThis.fetch = async (url, options) => {
    requests.push([url, options.method]);
    return Response.json(scripts);
};
const { buttonsChanged, openLauncher, pinTool } = await import('../../extension/website-buttons.js');
const { synchronize } = await import('../../extension/connection.js');
const pin = () => pinTool({ tabId: tab.id, page, hash: tool.hash });
const click = (change = {}, hash = tool.hash) =>
    openLauncher({ ...sender, ...change }, hash, (...args) => opened.push(args));

beforeEach(() => {
    local = { device, approvals: [] };
    scripts = [script];
    liveTab = tab;
    grants = new Set([server + '/*']);
    requests = []; opened = []; removed = [];
});

test('pin is separate from auto-run and is specific to one device, tool and revision', async () => {
    const saving = pin();
    assert.ok(grants.has(origin + '/*'), 'request permission during the original click');
    await saving;
    const pinRecord = approvalFor(tool, local.approvals);
    assert.equal(pinRecord.launcher, true);
    assert.equal(approvalFor(tool, [{ ...pinRecord, launcher: false }]), undefined);
    assert.equal(approvalFor({ ...tool, kind: 'ai', trigger: 'load' }, local.approvals), undefined);
    assert.equal(approvalFor({ ...tool, path: '/' }, local.approvals), undefined);
    await synchronize(device);
    assert.equal(local.approvals.length, 1);
    // Same document, new path via history.pushState.
    await click();
    assert.deepEqual(opened, [[device, tab.id, page, 'original', 'saved', tool.hash]]);
    assert.ok(requests.every(([url, method]) => method === 'GET' && url === server + '/api/extension/scripts'));
    scripts = [{ ...script, revision: 2 }];
    await assert.rejects(() => click());
    assert.equal(opened.length, 1);
    assert.deepEqual(local.approvals, []);
    assert.deepEqual([...grants], [server + '/*']);
});

test('rejects unapproved, cross-site, stale, background and subframe launches', async () => {
    await assert.rejects(() => click());
    await pin();
    for (const change of [
        { id: 'other' }, { origin: 'https://other.example' }, { frameId: 1 },
        { url: 'https://other.example/offers/' }, { documentId: 'old' }, { documentId: null },
        { tab: { ...tab, active: false } }, { tab: { ...tab, url: origin + '/private' } }
    ]) await assert.rejects(() => click(change));
    await assert.rejects(() => click({}, 'different'));
    liveTab = { ...tab, url: origin + '/offers/another' };
    await assert.rejects(() => click());
    liveTab = tab;
    grants.delete(origin + '/*');
    await assert.rejects(() => click());
    assert.deepEqual(opened, []);
});

test('revocation removes existing controls even when the browser no longer exposes the URL', async () => {
    await pin();
    const oldValue = local.approvals;
    scripts = [];
    await synchronize(device);
    liveTab = { id: tab.id };
    await buttonsChanged({ oldValue, newValue: local.approvals });
    assert.deepEqual(removed, [[tab.id, { type: 'remove-launchers' }]]);
    await assert.rejects(() => click());
});

test('ordinary actions cannot become website buttons', async () => {
    for (const kind of ['ai', 'js']) {
        scripts = [{ ...script, kind }];
        const { hash } = await review(scripts[0]);
        await assert.rejects(() => pinTool({ tabId: tab.id, page, hash }));
    }
    assert.deepEqual(local.approvals, []);
});
