import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createContext, runInContext } from 'node:vm';
import { setImmediate } from 'node:timers/promises';

const code = readFileSync(new URL('../../scripts/kleinanzeigen-template-manager.user.js', import.meta.url), 'utf8');
const origin = 'https://www.kleinanzeigen.de';

// Exercise the exact Store script in a fresh userscript world. Only the
// site's form fields are reachable through document.querySelectorAll.
function fixture(storage) {
    const controls = [], calls = [], events = [], downloads = [];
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
        click() {}
        remove() {}
        focus() {}
        scrollIntoView() {}
        querySelector() { return this.children.find(node => node.attrs['aria-current'] === 'true').children[1].children[0]; }
        querySelectorAll(tag) { return this.children.filter(node => node.tag === tag); }
        getContext() { return { fillRect() {}, drawImage: image => { this.image = image; } }; }
        toDataURL() { return 'data:image/jpeg;base64,/9j/' + btoa(this.image.file.name); }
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
        atob, File, Blob, structuredClone, clearTimeout,
        setTimeout: (callback, ms) => setTimeout(callback, ms).unref(),
        URL: { createObjectURL(blob) { downloads.push(blob); return 'blob:local'; }, revokeObjectURL() {} },
        document: {
            documentElement: new Element(), getElementById: () => null,
            querySelectorAll: selector => selector === 'input' ? site.filter(node => node instanceof Input) : site,
            createElementNS: () => new Element(),
            createElement(tag) { const node = new Element(tag); controls.push(node); return node; }
        },
        CSSStyleSheet: class { replaceSync() {} }, MutationObserver: class { observe() {} },
        requestAnimationFrame(fn) { fn(); },
        async createImageBitmap(file) { return { file, width: 10, height: 10, close() {} }; },
        MatMonkey: { storage, async ai(input) {
            calls.push(input);
            return { entwuerfe: [{ fotos: input.images.map((_, i) => i + 1), titel: 'Lampe', beschreibung: 'Mit Kabel', preis: 25 }] };
        } }
    });
    const mount = () => runInContext(code, world);
    const click = (name, isTrusted = true) => controls.findLast(node => node.attrs['aria-label'] === name)
        .onclick({ isTrusted, stopPropagation() {} });
    const input = caption => controls.find(node => node.tag === 'label' && node.children[0].textContent === caption).children[1];
    const byLabel = label => controls.find(node => node.attrs['aria-label'] === label);
    return { world, mount, controls, calls, click, input, site, title, description, price, events, Input, downloads, byLabel };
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
    assert.deepEqual(controls.filter(node => node.tag === 'dialog').map(node => node.className), ['', 'preferences']);
});

test('photo analysis is explicit and excludes private edits, suffix and site data', async () => {
    const { mount, click, calls, controls, input, title } = fixture();
    title.value = 'PRIVATE';
    mount();
    click('Template Manager');
    input('Titel').value = 'PRIVATE';
    input('Titel').oninput();
    input('Zusatztext (optional)').value = 'PRIVATE';
    input('Zusatztext (optional)').oninput();
    const files = controls.find(node => node.multiple);
    const image = { name: 'photo.jpg', size: 1024, type: 'image/jpeg' };
    files.files = [image, image, { ...image, type: 'image/svg+xml' }, { ...image, size: 17 * 1024 * 1024 }];
    files.onchange({ isTrusted: true });
    await setImmediate();
    click('Entwürfe erstellen', false);
    assert.equal(calls.length, 0);
    click('Entwürfe erstellen');
    await setImmediate();
    assert.equal(calls.length, 1);
    assert.equal(calls[0].format, 'json');
    assert.equal(calls[0].images.length, 1);
    assert.equal(calls[0].images[0].name, 'foto-1.jpg');
    assert.equal(calls[0].images[0].type, 'image/jpeg');
    assert.doesNotMatch(calls[0].prompt, /PRIVATE|Privatverkauf/);
    assert.equal(input('Titel').value, 'PRIVATE');
    assert.equal(input('Beschreibung').value, 'Mit Kabel');
    assert.equal(input('Preis in €').value, '25');
    click('Neuer Artikel');
    assert.equal(input('Beschreibung').value, '');
    assert.equal(input('Zusatztext (optional)').value, 'PRIVATE');
    click('Entwürfe erstellen');
    assert.equal(calls.length, 1);
});

test('transfer rejects ambiguous targets, confirms replacements and preserves later edits on undo', () => {
    const { mount, click, input, site, title, description, price, events, Input } = fixture();
    title.id = 'ad-title';
    description.id = 'ad-description';
    price.id = 'ad-price-amount';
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

test('AI partitions each batch exactly once and grouped articles survive navigation', async () => {
    let saved = null;
    const storage = {
        async get() { return structuredClone(saved); },
        async set(data) { saved = structuredClone(data); }
    };
    const { mount, click, controls, world } = fixture(storage);
    mount();
    click('Template Manager');
    await setImmediate();
    const picker = controls.find(node => node.multiple);
    picker.files = [1, 2, 3, 4].map(i => ({ name: 'private' + i + '.png', size: 15, type: 'image/png' }));
    picker.onchange({ isTrusted: true });
    await setImmediate();
    assert.equal(saved.drafts[0].photos.length, 4);
    const original = structuredClone(saved);
    const item = (fotos, titel) => ({ fotos, titel, preis: 30, fragen: ['Wie alt?'] });
    for (const invalid of [[[1], [1, 2, 3]], [[1, 2]], [[1, 2, 4]], [[0, 1, 2, 3]]]) {
        world.MatMonkey.ai = async () => ({ entwuerfe: invalid.map(group => item(group, 'A')) });
        click('Entwürfe erstellen');
        await setImmediate();
        assert.deepEqual(saved, original);
    }
    const sizes = [];
    world.MatMonkey.ai = async ({ images }) => {
        sizes.push(images.length);
        return { entwuerfe: images.length === 3 ? [item([1, 3], 'A'), item([2], 'B')] : [item([1], 'C')] };
    };
    click('Entwürfe erstellen');
    await setImmediate();
    assert.deepEqual(sizes, [3, 1]);
    assert.deepEqual(saved.drafts.map(draft => draft.photos.length), [2, 1, 1]);
    assert.equal(saved.drafts[0].hint, 'Wie alt?');
    assert.equal(saved.drafts[0].photos[1], original.drafts[0].photos[2]);
    assert.doesNotMatch(JSON.stringify(saved), /private/);
    const move = controls.findLast(node => node.attrs['aria-label'] === 'Foto 2 verschieben');
    move.value = '1';
    move.onchange({ isTrusted: true });
    await setImmediate();
    assert.deepEqual(saved.drafts.map(draft => draft.photos.length), [1, 2, 1]);
    click('Übernehmen');
    await setImmediate();
    assert.equal(saved.drafts[0].done, true);
    click('Template Manager');
    await setImmediate();
    click('Nächster Entwurf');
    await setImmediate();
    assert.equal(saved.current, 1);
    const second = fixture(storage);
    second.mount();
    second.click('Template Manager');
    await setImmediate();
    assert.equal(second.input('Titel').value, 'B');
    for (let i = 0; i < 3; i++) {
        second.click('Entwurf löschen');
        second.click('Entwurf löschen');
        await setImmediate();
    }
    assert.equal(saved, null);
});

test('a stale storage revision pauses writes until explicit reload', async () => {
    let attempts = 0;
    const { mount, click, controls, input } = fixture({
        async get() { return null; },
        async set() { attempts++; throw new Error('Andere Version im zweiten Tab'); }
    });
    mount();
    click('Template Manager');
    await setImmediate();
    const status = controls.find(node => node.className === 'storage');
    input('Stichpunkte (optional)').value = 'Lampe';
    input('Stichpunkte (optional)').oninput();
    click('Entwürfe erstellen');
    await setImmediate();
    assert.equal(status.attrs['data-state'], 'error');
    click('Neuer Artikel');
    await setImmediate();
    assert.equal(attempts, 1);
    click('Speicher neu laden');
    assert.equal(status.attrs['data-state'], 'error');
    click('Speicher neu laden');
    await setImmediate();
    assert.equal(status.attrs['data-state'], 'saved');
    assert.equal(input('Titel').value, '');
});

test('global instructions reach all batches, while private text stays local and survives an empty queue', async () => {
    let saved = null;
    const storage = {
        async get() { return structuredClone(saved); },
        async set(data) { saved = structuredClone(data); }
    };
    const { mount, click, controls, calls, byLabel, downloads, description } = fixture(storage);
    const instruction = 'Schreibe knapp. Erwähne Abholung.';
    const imprint = 'Impressum\nFiktive Firma\n  Nur ein Beispiel  \n';
    mount();
    click('Template Manager');
    await setImmediate();
    click('Vorgaben');
    byLabel('KI-Anweisungen').value = instruction;
    byLabel('Textanhang (z. B. Impressum)').value = imprint;
    byLabel('Anhang aktivieren').checked = true;
    click('Fertig');
    await setImmediate();
    assert.equal(saved.drafts.length, 0);
    assert.equal(saved.preferences.attachment, imprint);
    const picker = controls.find(node => node.multiple);
    picker.files = [1, 2, 3, 4].map(i => ({ name: i + '.png', size: 15, type: 'image/png' }));
    picker.onchange({ isTrusted: true });
    await setImmediate();
    click('Entwürfe erstellen');
    await setImmediate();
    assert.equal(calls.length, 2);
    for (const { prompt } of calls) {
        assert.ok(prompt.includes(instruction));
        assert.doesNotMatch(prompt, /Impressum|Fiktive Firma/);
    }
    click('Vorlage speichern');
    const exported = await downloads[0].text();
    assert.doesNotMatch(exported, /Fiktive Firma|Erwähne Abholung|Impressum/);
    click('Übernehmen');
    await setImmediate();
    const body = 'Mit Kabel\n\nPrivatverkauf, keine Garantie oder Rücknahme.';
    assert.equal(description.value, body + '\n\n' + imprint);
    click('Template Manager');
    await setImmediate();
    click('Übernehmen');
    assert.equal(description.value, body + '\n\n' + imprint);
    click('Nächster Entwurf');
    const option = byLabel('Textanhang hinzufügen');
    option.checked = false;
    option.onchange();
    click('Übernehmen');
    click('Übernehmen');
    await setImmediate();
    assert.equal(description.value, body);
    assert.equal(saved.drafts[1].attach, false);

    const other = fixture(storage);
    other.mount();
    other.click('Template Manager');
    await setImmediate();
    assert.equal(other.byLabel('Textanhang hinzufügen').checked, false);
    other.click('Neuer Artikel');
    assert.equal(other.byLabel('Textanhang hinzufügen').checked, true);
    for (let i = 0; i < 3; i++) {
        other.click('Entwurf löschen');
        other.click('Entwurf löschen');
        await setImmediate();
    }
    assert.equal(saved.drafts.length, 0);
    assert.equal(saved.preferences.instructions, instruction);
    assert.equal(saved.preferences.attachment, imprint);
    other.click('Vorgaben');
    other.byLabel('KI-Anweisungen').value = '';
    other.byLabel('Textanhang (z. B. Impressum)').value = '';
    other.byLabel('Anhang aktivieren').checked = false;
    other.click('Fertig');
    await setImmediate();
    assert.equal(saved, null);
});

test('legacy drafts without preferences are readable and too-long attachments block all changes', async () => {
    const old = {
        version: 1, current: 0, drafts: [{
            values: { notes: '', title: 'Tisch', description: 'Holz', price: '15', extra: 'Abholung', suffix: 'Privat' },
            include: true, done: false, photos: [], generated: [], hint: ''
        }]
    };
    const { mount, click, byLabel, input, events, description } = fixture({ async get() { return old; }, async set() {} });
    mount();
    click('Template Manager');
    await setImmediate();
    assert.equal(input('Titel').value, 'Tisch');
    click('Vorgaben');
    assert.equal(byLabel('KI-Anweisungen').value, '');
    assert.equal(byLabel('Anhang aktivieren').checked, false);
    byLabel('Textanhang (z. B. Impressum)').value = 'Beispiel\nZeile zwei';
    byLabel('Anhang aktivieren').checked = true;
    click('Fertig');
    description.maxLength = 30;
    click('Übernehmen');
    assert.deepEqual(events, []);
    description.maxLength = 100;
    click('Übernehmen');
    assert.equal(description.value, 'Holz\n\nAbholung\n\nPrivat\n\nBeispiel\nZeile zwei');
});
