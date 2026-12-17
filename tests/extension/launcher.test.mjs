import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createContext, runInContext } from 'node:vm';
import { renderLaunchers } from '../../extension/launcher.js';

const page = { origin: 'https://listing.example', path: '/neu' };
const template = { name: 'Template Manager', hash: 'first-revision' };
const other = { name: '<img src=x>', hash: 'second-revision' };
const click = { isTrusted: true, stopPropagation() {} };

// Keep one isolated world per document to exercise repeated, serialized injections.
function fixture(t) {
    const listeners = new Set(), calls = [];
    const runtime = {
        id: 'matmonkey',
        onMessage: { addListener: fn => listeners.add(fn), removeListener: fn => listeners.delete(fn) },
        async sendMessage(message) { calls.push({ ...message }); return {}; }
    };
    class Element {
        children = [];
        attrs = {};
        setAttribute(name, value) { this.attrs[name] = value; }
        append(node) { this.children.push(node); node.parent = this; }
        remove() { this.parent.children = this.parent.children.filter(x => x !== this); }
        get isConnected() { return this.parent?.children.includes(this); }
        attachShadow({ mode }) {
            assert.equal(mode, 'closed');
            this.shadow = new Element();
            return this.shadow;
        }
        focus() { this.focused = true; }
    }
    const html = new Element();
    const window = {};
    window.top = window;
    const world = createContext({
        window, chrome: { runtime }, CSSStyleSheet: class { replaceSync() {} },
        location: { origin: page.origin, pathname: page.path },
        document: {
            documentElement: html, visibilityState: 'visible',
            createElement: () => new Element(), createElementNS: () => new Element()
        }
    });
    t.after(() => { delete globalThis.chrome; });
    globalThis.chrome = { scripting: { executeScript({ target, world: name, func, args }) {
        assert.deepEqual(target, { tabId: 7, documentIds: ['document-1'] });
        assert.equal(name, 'ISOLATED');
        assert.doesNotMatch(JSON.stringify(args), /SECRET/);
        world.args = args;
        return [{ result: runInContext('(' + func.toString() + ')(...args)', world) }];
    }}};
    return {
        html, runtime, listeners, calls, world,
        mount: tools => renderLaunchers(7, 'document-1', { ...page, query: 'SECRET' }, tools),
        controls() {
            const [status, panel] = html.children[0].shadow.children;
            const [list, toggle] = panel.children;
            return { status, panel, list, toggle, buttons: list.children };
        }
    };
}

test('launchers are scoped to the top document and exact route', async t => {
    const { html, mount, world } = fixture(t);
    world.location.pathname = '/other';
    assert.equal(await mount([template]), false);
    world.location.pathname = page.path;
    world.location.origin = page.origin + ':8888';
    assert.equal(await mount([template]), false);
    world.location.origin = page.origin;
    world.window.top = {};
    assert.equal(await mount([template]), false);
    assert.equal(html.children.length, 0);
});

test('a trusted click selects only the chosen revision without exposing code or page data', async t => {
    const { controls, mount, calls, world } = fixture(t);
    await mount([{ ...template, code: 'SECRET' }, other]);
    const { list, buttons } = controls();
    assert.equal(list.hidden, false);
    assert.equal(buttons.length, 2);
    assert.equal(buttons[1].children[1].children[1].textContent, other.name);
    await buttons[0].onclick({ isTrusted: false });
    world.document.visibilityState = 'hidden';
    await buttons[0].onclick(click);
    world.document.visibilityState = 'visible';
    await Promise.all([buttons[1].onclick(click), buttons[0].onclick(click)]);
    world.location.pathname = '/different';
    await buttons[0].onclick(click);
    assert.deepEqual(calls, [{ type: 'open-launcher', hash: other.hash }]);
});

test('refresh preserves minimization and does not duplicate controls or event listeners', async t => {
    const { html, listeners, mount, controls, calls } = fixture(t);
    await mount([template]);
    const original = controls();
    original.panel.onkeydown({ key: 'Escape', stopPropagation() {} });
    assert.equal(original.toggle.focused, true);
    assert.equal(original.toggle.attrs['aria-expanded'], 'false');
    await mount([template]);
    assert.equal(controls().panel, original.panel);
    await mount([other]);
    assert.equal(html.children.length, 1);
    assert.equal(listeners.size, 1);
    assert.equal(controls().list.hidden, true);
    controls().toggle.onclick();
    assert.equal(controls().list.hidden, false);
    await original.buttons[0].onclick(click);
    assert.deepEqual(calls, []);
    const [notify] = listeners;
    notify({ type: 'remove-launchers' }, { id: 'untrusted' });
    assert.equal(html.children.length, 1);
    notify({ type: 'remove-launchers' }, { id: 'matmonkey' });
    assert.equal(html.children.length, 0);
    assert.equal(listeners.size, 0);
    await mount([template]);
    await mount([]);
    assert.equal(html.children.length, 0);
    assert.equal(listeners.size, 0);
});

test('failed opens are announced and do not block retries', async t => {
    const { runtime, mount, controls } = fixture(t);
    await mount([template]);
    const { status, buttons } = controls();
    assert.equal(status.attrs.role, 'status');
    runtime.sendMessage = async () => ({ error: 'Freigabe fehlt.' });
    await buttons[0].onclick(click);
    assert.equal(status.textContent, 'Freigabe fehlt.');
    runtime.sendMessage = async () => { throw new Error('SECRET'); };
    await buttons[0].onclick(click);
    assert.match(status.textContent, /Seite neu/);
    runtime.sendMessage = async () => ({});
    await buttons[0].onclick(click);
    assert.equal(status.textContent, '');
});
