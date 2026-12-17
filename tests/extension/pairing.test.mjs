import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';
import { isPairingPage, pairingFromTab, pairingServer, showPaired } from '../../extension/pairing.js';

const server = 'https://monkey.rltx.de';
const path = '/Devices?handler=Pair';
const url = server + path;
const code = 'abcdef123456ABCDEF7890-_';
const script = await readFile(new URL('../../extension/pair-page.js', import.meta.url), 'utf8');
globalThis.chrome = { runtime: { id: 'matmonkey' } };

test('only the active top frame on the production pairing page can open the popup', () => {
    const sender = { id: chrome.runtime.id, tab: { active: true }, frameId: 0, url, origin: server };
    assert.equal(isPairingPage(sender), true);
    for (const change of [
        { id: 'other' }, { tab: { active: false } }, { frameId: 1 }, { origin: 'null' },
        { url: server + '/Devices' }, { url: server + ':4433' + path },
        { url: server + '.example' + path }, { url: url + '&extra=1' }, { url: url + '#other' }
    ]) assert.equal(isPairingPage({ ...sender, ...change }), false);
});

function documentFor(href, value = code, visibilityState = 'visible') {
    const window = {};
    window.top = window;
    return {
        window, location: { href },
        document: {
            visibilityState,
            querySelector: selector => selector === '[data-matmonkey-pair] #pairing-code' && value
                ? { textContent: value } : null,
            getElementById: () => null
        }
    };
}

test('the automatic prompt signals only the presence of a valid code, never its value', () => {
    const messages = [];
    const runtime = { sendMessage: async message => messages.push({ ...message }) };
    for (const page of [
        documentFor(url, null), documentFor(url, code + 'x'), documentFor(url, '!'.repeat(24)),
        documentFor(url, code, 'hidden'), documentFor('https://other.example' + path),
        documentFor(url + '#fragment'), { ...documentFor(url), window: { top: {} } }
    ]) runInNewContext(script, { ...page, chrome: { runtime } });
    assert.deepEqual(messages, []);
    runInNewContext(script, { ...documentFor(url), chrome: { runtime } });
    assert.deepEqual(messages, [{ type: 'offer-pairing' }]);
});

test('ordinary tabs and insecure servers never trigger page reads', async () => {
    let calls = 0;
    chrome.scripting = { async executeScript() { calls++; } };
    for (const raw of [undefined, 'http://remote.example' + path, 'file:///Devices?handler=Pair',
        'https://user@monkey.rltx.de' + path, server + '/', url + '&next=test', url + '#extra']) {
        assert.equal(pairingServer(raw), null);
        assert.equal(await pairingFromTab({ active: true, url: raw }), null);
    }
    assert.equal(await pairingFromTab({ active: false, url }), null);
    assert.equal(calls, 0);
});

test('prefill uses the live, visible document and its real origin, including local and self-hosted servers', async () => {
    let page;
    const calls = [];
    chrome.scripting = { async executeScript({ target, world, func, args }) {
        calls.push({ target, world });
        const result = runInNewContext('(' + func.toString() + ')(expected)', { ...page, expected: args[0] });
        return [{ frameId: 0, documentId: 'original', result }];
    }};
    for (const origin of [server, 'https://custom.example:9443', 'http://localhost:8097']) {
        const tab = { id: 8, active: true, url: origin + path };
        page = documentFor(tab.url, ' ' + code + ' ');
        assert.deepEqual(await pairingFromTab(tab), { server: origin, code, documentId: 'original' });
        assert.deepEqual(calls.at(-1), { target: { tabId: 8, frameIds: [0] }, world: 'ISOLATED' });
        for (page of [documentFor(tab.url, null), documentFor(tab.url, 'bad'),
            documentFor(tab.url, code, 'hidden'), documentFor(tab.url + '#changed')]) {
            assert.equal(await pairingFromTab(tab), null);
        }
    }
    chrome.scripting.executeScript = async () => { throw new Error('tab closed'); };
    assert.equal(await pairingFromTab({ id: 8, active: true, url }), null);
});

test('only the original pairing document receives the success notice and loses the consumed code', async () => {
    let target, removed = false;
    const hint = {};
    const elements = { '#pair-hint': hint, '#pair-details': { remove() { removed = true; } } };
    const card = { querySelector: selector => elements[selector] };
    const document = { querySelector: selector => selector === '[data-matmonkey-pair]' ? card : null };
    chrome.scripting.executeScript = async options => {
        target = options.target;
        runInNewContext('(' + options.func.toString() + ')()', { document });
    };
    await showPaired(8, 'original');
    assert.deepEqual(target, { tabId: 8, documentIds: ['original'] });
    assert.ok(removed);
    assert.match(hint.textContent, /verbunden/);
});
