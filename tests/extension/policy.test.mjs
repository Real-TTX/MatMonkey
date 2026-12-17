import { test } from 'node:test';
import assert from 'node:assert/strict';
import { aiInput, approvalFor, hostPattern, matches, review, serverOrigin, targetPage, trustedEditUrl } from '../../extension/policy.js';

const server = 'https://monkey.example';
const origin = 'https://news.example:8443';
const page = targetPage(origin + '/item/12?name=private#details', server);
const script = {
    id: 5, revision: 1, name: 'Lesemodus', origin, path: '/item/', kind: 'js', trigger: 'load',
    code: 'document.body.style.color = "black";', allowContext: false
};

test('pairing requires a bare HTTPS origin, except on loopback', () => {
    assert.equal(serverOrigin(server + '/'), server);
    assert.equal(serverOrigin('http://localhost:8097'), 'http://localhost:8097');
    assert.equal(serverOrigin('http://[::1]:8097'), 'http://[::1]:8097');
    for (const address of ['http://example.test', 'file:///path', 'data:text/plain,x',
        server + '/admin', server + '?secret', 'https://user:pass@news.example', 'https://*.example']) {
        assert.throws(() => serverOrigin(address));
    }
});

test('targeting compares scheme, hostname, port and path independently of browser host permissions', () => {
    assert.deepEqual(page, { origin, path: '/item/12' });
    assert.equal(hostPattern(origin), 'https://news.example/*');
    assert.ok(matches(script, page));
    for (const address of ['https://news.example/item/', 'http://news.example:8443/item/',
        'https://other.news.example:8443/item/', origin + '/item/../other', origin + '/Item/',
        origin + '/item-12', server + '/item/', 'chrome://extensions', 'file:///item/']) {
        assert.equal(matches(script, targetPage(address, server)), false);
    }
    assert.equal(targetPage(server + '/Scripts', server), null);
});

test('saved approvals cannot survive edits to code, trigger, origin, context or scope', async () => {
    const original = await review(script);
    const approvals = [{ id: script.id, origin, hash: original.hash }];
    assert.ok(approvalFor(await review(script), approvals));
    for (const update of [{ code: 'alert(1)' }, { name: 'Test' }, { origin: 'https://example.test' },
        { id: 7 }, { revision: 2 }, { trigger: 'manual' }, { path: '/' }, { allowContext: true }, { kind: 'ai' }]) {
        assert.equal(approvalFor(await review({ ...script, ...update }), approvals), undefined);
    }
    for (const update of [{ kind: 'html' }, { code: '' }, { trigger: 'other' }, { path: '*' },
        { id: NaN }, { allowContext: 'true' }, { origin: 'https://*' }]) {
        await assert.rejects(() => review({ ...script, ...update }));
    }
});

test('AI context requires explicit local consent and permission of the saved action', () => {
    const ai = { ...script, kind: 'ai', allowContext: true };
    const options = { action: 'script', instruction: 'Highlight', consent: true, context: 'private' };
    const request = aiInput(page, ai, options);
    assert.deepEqual(request, { scriptId: 5, revision: 1, action: 'text', instruction: '', origin, consent: true, context: 'private' });
    for (const blocked of [
        aiInput(page, ai, { ...options, consent: false }),
        aiInput(page, { ...ai, allowContext: false }, options),
        aiInput(page, undefined, { ...options, consent: 'true' })
    ]) {
        assert.equal(blocked.consent, false);
        assert.equal(blocked.context, undefined);
        assert.doesNotMatch(JSON.stringify(blocked), /private/);
    }
    const custom = aiInput(page, undefined, { ...options, context: 'x'.repeat(13000) });
    assert.equal(custom.context.length, 12000);
    assert.equal(custom.action, 'script');
    assert.throws(() => aiInput(page, script, options));
    assert.throws(() => aiInput(page, { ...ai, path: '/account' }, options));
    assert.throws(() => aiInput(page, undefined, { instruction: ' ' }));
});

test('only the paired server may supply an edit link', () => {
    const link = server + '/Scripts/Edit?id=5';
    assert.equal(trustedEditUrl(link, server), link);
    for (const invalid of ['javascript:alert(1)', origin + '/Scripts/Edit', server + '/logout',
        'https://monkey.example@other.example/Scripts/Edit']) {
        assert.equal(trustedEditUrl(invalid, server), null);
    }
});
