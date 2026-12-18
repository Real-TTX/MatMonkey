import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createContext, runInContext } from 'node:vm';
import { setImmediate } from 'node:timers/promises';

const code = readFileSync(new URL('../../scripts/kleinanzeigen-template-manager.user.js', import.meta.url), 'utf8');
const origin = 'https://www.kleinanzeigen.de';

// Exercise the exact Store script in a fresh userscript world. Only the
// site's form fields are reachable through document.querySelectorAll.
function fixture() {
    const controls = [], calls = [], events = [];
    class Element {
        constructor(tag) { this.tag = tag; }
        children = [];
        attrs = {};
        value = '';
        setAttribute(name, value) { this.attrs[name] = value; }
        append(node) { this.children.push(node); node.parentElement = this; node.isConnected = true; }
        replaceChildren() { this.children = []; }
        attachShadow({ mode }) { assert.equal(mode, 'closed'); return new Element(); }
        addEventListener() {}
        showModal() { this.open = true; }
        close() { this.open = false; }
        focus() {}
        scrollIntoView() {}
        querySelectorAll(tag) { return this.children.filter(node => node.tag === tag); }
        getContext() { return { drawImage() {} }; }
    }
    const field = () => class {
        constructor(id, type = 'text') { Object.assign(this, { id, type, isConnected: true }); }
        get value() { return this.text ?? ''; }
        set value(value) { this.text = value; }
        matches() { return false; }
        closest() { return null; }
        checkVisibility() { return true; }
        getClientRects() { return [{}]; }
        getAttribute() { return null; }
        dispatchEvent(event) { events.push([this.id, event.type]); }
    };
    const Input = field(), Textarea = field();
    const title = new Input('pstad-title'), description = new Textarea('pstad-description'), price = new Input('pstad-price', 'tel');
    const site = [title, description, price];
    const window = { addEventListener() {}, innerWidth: 400 };
    window.top = window;
    const world = createContext({
        window, location: { origin }, HTMLInputElement: Input, HTMLTextAreaElement: Textarea, Event,
        document: {
            documentElement: new Element(), getElementById: () => null,
            querySelectorAll: selector => selector === 'input' ? site.filter(node => node instanceof Input) : site,
            createElementNS: () => new Element(),
            createElement(tag) { const node = new Element(tag); controls.push(node); return node; }
        },
        CSSStyleSheet: class { replaceSync() {} }, MutationObserver: class { observe() {} },
        requestAnimationFrame(fn) { fn(); },
        async createImageBitmap() { return { width: 10, height: 10, close() {} }; },
        MatMonkey: { async ai(input) { calls.push(input); return { titel: 'Lampe', beschreibung: 'Mit Kabel', preis: 25 }; } }
    });
    const mount = () => runInContext(code, world);
    const click = (name, isTrusted = true) => controls.find(node => node.attrs['aria-label'] === name)
        .onclick({ isTrusted, stopPropagation() {} });
    const input = caption => controls.find(node => node.tag === 'label' && node.children[0].textContent === caption).children[1];
    return { world, mount, controls, calls, click, input, site, title, description, price, events, Input };
}

test('the listing manager mounts only once on the exact origin in the top frame', () => {
    const { world, mount, controls } = fixture();
    world.location.origin = origin + '.invalid';
    mount();
    world.location.origin = origin;
    world.window.top = {};
    mount();
    assert.equal(controls.length, 0);
    world.window.top = world.window;
    mount();
    mount();
    assert.equal(controls.filter(node => node.tag === 'dialog').length, 1);
});

test('photo analysis is explicit and excludes private edits, suffix and site data', async () => {
    const { mount, click, calls, controls, input, title } = fixture();
    title.value = 'PRIVATE';
    mount();
    click('Template Manager');
    input('Titel').value = 'PRIVATE';
    input('Zusatztext (optional)').value = 'PRIVATE';
    const files = controls.find(node => node.multiple);
    const image = { name: 'photo.jpg', size: 1024, type: 'image/jpeg' };
    files.files = [image, image, { ...image, type: 'image/svg+xml' }, { ...image, size: 17 * 1024 * 1024 }];
    files.onchange({ isTrusted: true });
    await setImmediate();
    click('Mit KI ausfüllen', false);
    assert.equal(calls.length, 0);
    click('Mit KI ausfüllen');
    await setImmediate();
    assert.equal(calls.length, 1);
    assert.equal(calls[0].format, 'json');
    assert.deepEqual([...calls[0].images], [image]);
    assert.doesNotMatch(calls[0].prompt, /PRIVATE|Privatverkauf/);
    assert.equal(input('Titel').value, 'PRIVATE');
    assert.equal(input('Beschreibung').value, 'Mit Kabel');
    assert.equal(input('Preis in €').value, '25');
    click('Neuer Artikel');
    click('Neuer Artikel');
    assert.equal(input('Beschreibung').value, '');
    assert.equal(input('Zusatztext (optional)').value, 'PRIVATE');
    click('Mit KI ausfüllen');
    assert.equal(calls.length, 1);
});

test('transfer rejects ambiguous targets, confirms replacements and preserves later edits on undo', () => {
    const { mount, click, input, site, title, description, price, events, Input } = fixture();
    title.value = 'Alt';
    mount();
    click('Template Manager');
    input('Titel').value = 'Neu';
    input('Beschreibung').value = 'Mit Kabel';
    input('Preis in €').value = '25';
    const other = new Input('other', 'number');
    other.labels = [{ innerText: 'Preis in €' }];
    site.push(other);
    click('Übernehmen');
    click('Übernehmen');
    assert.equal(events.length, 0);
    site.pop();
    click('Übernehmen');
    assert.equal(events.length, 0);
    click('Übernehmen');
    assert.deepEqual(events, site.flatMap(node => [[node.id, 'input'], [node.id, 'change']]));
    assert.equal(description.value, 'Mit Kabel\n\nPrivatverkauf, keine Garantie oder Rücknahme.');
    assert.equal(price.value, '25');
    price.value = '30';
    click('Template Manager');
    click('Rückgängig');
    assert.equal(title.value, 'Alt');
    assert.equal(description.value, '');
    assert.equal(price.value, '30');
});
