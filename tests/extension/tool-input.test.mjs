import { test } from 'node:test';
import assert from 'node:assert/strict';
import { assistInput, encodePhotos, planInput, resolveSteps } from '../../extension/tool-input.js';
import { approvalFor, review } from '../../extension/policy.js';
import { parseTool } from '../../extension/tool-schema.js';

const origin = 'https://market.example';
const tool = parseTool({
    name: 'Artikel', fields: [{ key: 'title', label: 'Titel', type: 'text' }, { key: 'body', label: 'Beschreibung', type: 'textarea' }],
    steps: [{ effect: 'fill', field: 'title', target: 'Titel' }, { effect: 'fill', field: 'body', target: 'Beschreibung' }]
});
const script = {
    name: tool.name, id: 8, revision: 3, trigger: 'manual', kind: 'tool', allowContext: false, code: JSON.stringify(tool),
    origin, path: '/anzeigen/'
};

test('a saved tool always needs a manual gesture and an identifiable revision', async () => {
    const saved = await review(script);
    assert.equal(approvalFor(saved, [{ ...saved }]), undefined);
    await assert.rejects(() => review({ ...script, trigger: 'load' }));
    await assert.rejects(() => review({ ...script, revision: undefined }));
});

test('planning discloses field names and page text independently and only by explicit choice', () => {
    const input = {
        origin, mode: 'create', instruction: 'Dialog', structure: 'FORM', context: 'PAGE',
        shareFields: 'true', shareText: 1
    };
    const privatePlan = planInput(input);
    assert.equal(privatePlan.consent, false);
    assert.doesNotMatch(JSON.stringify(privatePlan), /FORM|PAGE/);
    assert.equal(planInput({ ...input, shareFields: true }).context, 'FORM');
    const once = planInput({ ...input, mode: 'once', shareText: true });
    assert.equal(once.action, 'once');
    assert.equal(once.context, 'PAGE');
    assert.throws(() => planInput({ ...input, shareFields: true, shareText: true, context: 'x'.repeat(12000) }));
    assert.throws(() => planInput({ ...input, mode: 'assist' }));
});

test('only approved dialog inputs and selected images are sent with the saved revision', async () => {
    const input = { consent: true, instruction: ' Kamera ', values: { title: 'A', other: 'private' }, images: ['test-image'] };
    assert.deepEqual(assistInput(script, tool, input), {
        action: 'assist', scriptId: 8, revision: 3, origin, consent: true, values: { title: 'A', body: '' },
        images: ['test-image'], instruction: 'Kamera'
    });
    assert.throws(() => assistInput(script, tool, { ...input, consent: false }));
    assert.throws(() => assistInput(script, tool, { ...input, values: { title: 'x'.repeat(3001) } }));
    await assert.rejects(() => encodePhotos([{}, {}, {}, {}]));
    await assert.rejects(() => encodePhotos([{ type: 'image/svg+xml', size: 23 }]));
    await assert.rejects(() => encodePhotos([{ type: 'image/png', size: 17 * 1024 * 1024 }]));
});

test('field mapping and suffix apply to the selected nonempty fields only, never twice', () => {
    const rows = tool.steps.map(step => ({ enabled: true, target: '#' + step.field, step }));
    const values = { title: 'Kamera', body: 'Wie neu' };
    assert.deepEqual(resolveSteps(rows, values, 'body', 'Privatverkauf'), [
        { effect: 'fill', target: '#title', value: 'Kamera' },
        { effect: 'fill', target: '#body', value: 'Wie neu\n\nPrivatverkauf' }
    ]);
    assert.equal(values.body, 'Wie neu');
    assert.equal(resolveSteps(rows, values, '', 'Privatverkauf')[1].value, values.body);
    assert.equal(resolveSteps(rows, { ...values, body: '' }, 'body', 'Privatverkauf').length, 1);
    rows[0].enabled = false;
    assert.deepEqual(resolveSteps(rows, { ...values, body: 'Wie neu\n\nPrivatverkauf' }, 'body', 'Privatverkauf'),
        [{ effect: 'fill', target: '#body', value: 'Wie neu\n\nPrivatverkauf' }]);
    assert.throws(() => resolveSteps(rows, values, 'body', '<script>'));
    assert.throws(() => resolveSteps(rows, { ...values, body: '' }));
    assert.deepEqual(resolveSteps([{ enabled: true, step: { effect: 'fill' }, literal: 'Test', target: 'Titel' }], {}, '', ''),
        [{ effect: 'fill', value: 'Test', target: 'Titel' }]);
});
