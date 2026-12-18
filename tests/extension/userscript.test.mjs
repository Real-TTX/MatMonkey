import { test, beforeEach } from 'node:test';
import assert from 'node:assert/strict';
import { runInNewContext } from 'node:vm';
import { aiInput, approvalFor, review, usesScriptAi } from '../../extension/policy.js';
import { planInput } from '../../extension/tool-input.js';

const origin = 'https://site.example';
const device = { server: 'https://monkey.example', token: 'private-test-token' };
const script = await review({
    id: 8, revision: 3, name: 'Listing', origin, path: '/sell/', kind: 'js', trigger: 'load',
    code: '// @grant MatMonkey.ai\r\nglobalThis.ask = MatMonkey.ai;', allowContext: false
});
const tab = { id: 7, active: true, url: origin + '/sell/new?secret' };
const sender = { id: 'extension', origin, url: tab.url, tab, frameId: 0, documentId: 'original' };
const approval = { origin, hash: script.hash, id: script.id, scriptAi: true };
let local, session, current, page, messages, sent, worlds, scripts;
globalThis.chrome = {
    runtime: { id: sender.id, getManifest: () => ({}) },
    storage: {
        local: {
            setAccessLevel() {},
            get: defaults => ({ ...defaults, ...structuredClone(local) }),
            set: values => Object.assign(local, values)
        },
        session: {
            getKeys: () => Object.keys(session),
            get: keys => Object.fromEntries([keys].flat().filter(key => key in session).map(key => [key, session[key]])),
            set: values => Object.assign(session, values),
            remove: keys => [keys].flat().forEach(key => delete session[key])
        }
    },
    tabs: { get: () => current },
    scripting: { executeScript: () => [{ documentId: 'original', result: { context: '' } }] },
    permissions: { contains: () => true, remove() {} },
    userScripts: {
        getScripts: () => [],
        configureWorld: world => worlds.push(world),
        getWorldConfigurations: () => worlds,
        resetWorldConfiguration: id => { worlds = worlds.filter(w => w.worldId !== id); },
        async execute({ target, world, worldId, js }) {
            assert.deepEqual(target, { tabId: tab.id, documentIds: [sender.documentId] });
            assert.equal(world, 'USER_SCRIPT');
            assert.equal(worldId, 'matmonkey-' + script.hash);
            assert.ok(!js[0].code.includes(device.token));
            return [{ result: await runInNewContext(js[0].code, page) }];
        }
    }
};
globalThis.fetch = async (url, options) => {
    assert.equal(options.headers.Authorization, 'Bearer ' + device.token);
    if (url === device.server + '/api/extension/scripts') return Response.json(scripts);
    assert.equal(url, device.server + '/api/extension/run');
    const data = JSON.parse(options.body);
    sent.push(data);
    return Response.json({ text: data.format === 'json' ? '{"preis":15}' : 'Antwort' });
};
const { execute, forgetTab, scriptRequest } = await import('../../extension/userscript.js');
const run = (authorized = true, auto = true) => execute(tab.id, sender.documentId, script, device, authorized, auto);

beforeEach(() => {
    local = { device, approvals: [approval] };
    scripts = [script];
    session = {};
    current = tab;
    sent = [];
    worlds = [];
    messages = [];
    page = { chrome: { runtime: { async sendMessage(message) {
        messages.push(message);
        return { value: await scriptRequest(sender, message) };
    } } } };
});

test('userscript generation only includes context selected for sharing', () => {
    const options = { mode: 'userscript', origin, instruction: 'Button', structure: 'form', context: 'secret' };
    const plan = planInput({ ...options, shareFields: true });
    assert.deepEqual(plan, { action: 'userscript', origin, instruction: 'Button', context: 'form', consent: true });
    assert.equal(aiInput({ origin }, null, { ...options, action: options.mode }).action, 'userscript');
});

test('AI requires a standalone grant and separate consent bound to the exact version', async () => {
    assert.ok(usesScriptAi(script));
    await assert.rejects(() => review({ ...script, revision: undefined }));
    for (const code of ['alert(1)', '// @grant MatMonkey.aiExtra', 'x // @grant MatMonkey.ai', '// @grant MatMonkey.ai x'])
        assert.ok(!usesScriptAi({ ...script, code }));
    assert.equal(approvalFor(script, [{ ...approval, scriptAi: undefined }]), undefined);
    await assert.rejects(() => run(false));
    assert.deepEqual(session, {});
    assert.deepEqual(worlds, []);
    assert.deepEqual(sent, []);
});

test('the isolated API returns text and parsed JSON and only forwards the allowed fields', async () => {
    await run();
    assert.equal(worlds[0].messaging, true);
    assert.equal(page.MatMonkey, undefined);
    assert.ok(!JSON.stringify(session).includes(device.token));
    assert.equal(await page.ask({ prompt: ' Test ', origin: 'other', context: 'private' }), 'Antwort');
    assert.deepEqual(sent[0], {
        action: 'userscript-ai', scriptId: 8, revision: 3, origin, consent: true,
        instruction: 'Test', format: 'text', images: []
    });
    const first = page.ask;
    await run();
    assert.deepEqual(await first({ prompt: 'Preis?', format: 'json' }), { preis: 15 });
    await assert.rejects(() => page.ask({ prompt: 'Test', images: [{ type: 'text/plain' }] }));
    await assert.rejects(() => page.ask({ prompt: 'Test', format: 'script' }));
    assert.equal(sent.length, 2);
});

test('a ticket is useless on another document, tab, origin, script or revision', async () => {
    await run();
    await page.ask({ prompt: 'Test' });
    const message = messages[0];
    for (const change of [{ id: 'other' }, { origin: 'https://other.example' }, { url: 'https://other.example/' },
        { frameId: 1 }, { documentId: 'other' }, { tab: { ...tab, id: 25 } }, { tab: { ...tab, active: false } }]) {
        await assert.rejects(() => scriptRequest({ ...sender, ...change }, message));
    }
    for (const change of [{ ticket: 'other' }, { type: 'approve' }, { id: 12 }, { prompt: '' },
        { images: ['https://site.example/image'] }, { images: Array(4).fill('data:image/jpeg;base64,QQ==') }]) {
        await assert.rejects(() => scriptRequest(sender, { ...message, ...change }));
    }
    current = { ...tab, url: origin + '/private' };
    await assert.rejects(() => scriptRequest(sender, message));
    current = tab;
    scripts = [{ ...script, revision: 4 }];
    await assert.rejects(() => scriptRequest(sender, message));
    assert.deepEqual(local.approvals, []);
    assert.equal(sent.length, 1);
});

test('stopping an automatic script invalidates the running API, manual access ends with the tab', async () => {
    await run();
    local.approvals = [];
    await assert.rejects(() => page.ask({ prompt: 'Denied' }));
    await run(true, false);
    await page.ask({ prompt: 'Manuell' });
    await forgetTab(tab.id);
    await assert.rejects(() => page.ask({ prompt: 'Denied' }));
    assert.equal(sent.length, 1);
});
