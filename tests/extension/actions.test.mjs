import { test } from 'node:test';
import assert from 'node:assert/strict';
import { applyActions, inspectFields, matchField, undoActions } from '../../extension/actions.js';
import { parseTool, validateActions } from '../../extension/tool-schema.js';

const field = { key: 'title', type: 'text', label: 'Titel' };
const step = { effect: 'fill', field: 'title', target: '#pstad-title' };
const tool = { name: 'Artikel', fields: [field], steps: [step] };

test('one-off steps and reusable dialog fields have explicit defaults', () => {
    const plan = parseTool(JSON.stringify(tool));
    assert.deepEqual(plan.fields[0], { ...field, value: '' });
    assert.deepEqual(plan.steps[0], { ...step, value: '' });
    assert.equal(plan.instruction, '');
    assert.deepEqual(parseTool({ name: 'Dialog', fields: [field], suffix: 'Ende', suffixField: 'title' }).steps, []);
    assert.deepEqual(parseTool({ name: 'Markieren', steps: [{ effect: 'highlight', target: 'main > h1.title' }] }).fields, []);
    assert.equal(parseTool({ ...tool, fields: [{ ...field, type: 'number', value: '19,95' }] }).fields[0].value, '19,95');
});

test('unknown operations, untrusted text and invalid field references are rejected before execution', () => {
    for (const patch of [
        { name: ' ' }, { steps: [], fields: [] }, { instruction: 'eval(x)' }, { suffix: 'Ext' },
        { fields: [field, field] }, { fields: Array(17).fill(field) }, { code: 'JS' }, { steps: Array(25).fill(step) },
        { fields: [{ ...field, type: 'number' }], suffix: 'X', suffixField: 'title' },
        { fields: [{ ...field, key: 'constructor' }], steps: [] }, { fields: [{ ...field, type: 'password' }] },
        { fields: [{ ...field, type: 'number', value: '10 EUR' }] }, { fields: [{ ...field, label: '<em>Text</em>' }] },
        { steps: [{ ...step, field: 'other' }] }, { steps: [{ ...step, value: 'ambiguous' }] },
        { steps: [{ effect: 'hide', value: 'test', target: 'main' }] }, { steps: [{ ...step, url: 'https://other.invalid' }] }
    ]) assert.throws(() => parseTool({ ...tool, ...patch }));
    for (const action of [
        { effect: 'submit', target: 'form' }, { effect: 'click', target: 'button' },
        { effect: 'hide', target: '[name=secret]' }, { effect: 'scroll', target: 'body:has(input)' },
        { effect: 'fill', target: 'Titel', value: '<svg/>' }, { effect: 'fill', target: 'Ort', value: 'javascript:run' },
        { effect: 'fill', target: 'Titel', value: 'x'.repeat(5101) }
    ]) {
        assert.throws(() => parseTool({ ...tool, steps: [action] }));
        assert.throws(() => validateActions([action]));
    }
});

test('German labels and template aliases match uniquely and never replace explicit ids', () => {
    const fields = [
        { target: '#pstad-title', label: 'Titel *', type: 'text' },
        { target: '#pstad-price', label: 'Preis (€)', type: 'number' }
    ];
    assert.equal(matchField(fields, 'Titel'), fields[0]);
    assert.equal(matchField(fields, 'price'), fields[1]);
    assert.equal(matchField(fields, '#title'), undefined);
    const extra = { target: '#other', label: 'Preis (€)', type: 'number' };
    assert.equal(matchField([...fields, extra], 'Preis'), undefined);
    assert.equal(matchField([...fields, extra], '#other'), extra);
});

// Minimal form surface to exercise the exact injected function in Node. No
// browser, network, persistent profile or DOM package is needed in CI.
test('document edits use native setters, exclude sensitive fields and undo only unchanged values', async t => {
    const page = { origin: 'https://listing.example', path: '/neu' };
    const args = [23, 'document-42', page];
    const events = [];
    class Input {
        #value = 'PRIVATE';
        constructor(id, type = 'text') { Object.assign(this, { id, type, isConnected: true }); }
        get value() { return this.#value; }
        set value(value) { this.#value = value; }
        matches() { return false; }
        closest() { return null; }
        checkVisibility() { return true; }
        getClientRects() { return [{}]; }
        getAttribute() { return null; }
        dispatchEvent(event) { events.push([this.id, event.type]); }
    }
    const title = new Input('title'), price = new Input('price', 'number');
    const password = new Input('password', 'password');
    const fields = [title, price, password, new Input('token'), new Input('photo', 'file')];
    const frame = {
        window: { top: null }, location: { origin: page.origin, pathname: page.path },
        HTMLInputElement: Input, HTMLTextAreaElement: class {}, HTMLSelectElement: class {},
        document: {
            body: { contains: () => true },
            getElementById: () => null,
            querySelectorAll: selector => selector === 'input,textarea,select'
                ? fields : fields.filter(f => '#' + f.id === selector)
        },
        chrome: { scripting: { executeScript({ target, world, func, args }) {
            assert.deepEqual(target, { tabId: 23, documentIds: ['document-42'] });
            assert.equal(world, 'ISOLATED');
            return [{ documentId: 'document-42', result: func(...args) }];
        } } }
    };
    frame.window.top = frame.window;
    Object.assign(globalThis, frame);
    t.after(() => {
        for (const key of Object.keys(frame)) delete globalThis[key];
        delete globalThis[Symbol.for('MatMonkey.tools')];
    });
    const inspected = await inspectFields(...args);
    assert.deepEqual(inspected.map(f => f.target), ['#title', '#price']);
    assert.doesNotMatch(JSON.stringify(inspected), /PRIVATE/);
    const change = await applyActions(...args, [
        { effect: 'fill', target: 'Titel', value: 'Lampe' },
        { effect: 'fill', target: 'Preis', value: '19,50' },
        { effect: 'fill', target: '#password', value: 'ignored' }
    ]);
    assert.equal(change.changed, 2);
    assert.equal(change.skipped, 1);
    assert.equal(price.value, '19.50');
    assert.equal(password.value, 'PRIVATE');
    assert.deepEqual(events, [['title', 'input'], ['title', 'change'], ['price', 'input'], ['price', 'change']]);
    title.value = 'Meine Änderung';
    await assert.rejects(undoActions(...args, 'wrong-id'));
    assert.deepEqual(await undoActions(...args, change.undoId), { changed: 1, skipped: 1 });
    assert.equal(title.value, 'Meine Änderung');
    assert.equal(price.value, 'PRIVATE');
    await assert.rejects(undoActions(...args, change.undoId));
    const mobilePrice = new Input('pstad-price', 'tel');
    fields.push(mobilePrice, new Input('phone', 'tel'));
    assert.deepEqual((await inspectFields(...args)).map(f => f.target), ['#title', '#price', '#pstad-price']);
    await applyActions(...args, [{ effect: 'fill', target: '#pstad-price', value: '59' }]);
    assert.equal(mobilePrice.value, '59');
    frame.location.pathname = '/other';
    await assert.rejects(inspectFields(...args));
});
