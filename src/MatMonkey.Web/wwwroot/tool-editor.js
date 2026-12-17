'use strict';

const byId = id => document.getElementById(id);
const kind = byId('Input_Kind'), nameInput = byId('Input_Name'), code = byId('Input_Code');
const editor = byId('tool-editor'), fields = byId('tool-fields'), steps = byId('tool-steps');
const suffix = byId('suffix'), suffixField = byId('suffix-field'), prompt = byId('tool-prompt');
const trigger = byId('Input_Trigger');
const all = parent => Array.from(parent.children);
const find = (row, key) => row.querySelector('[data-' + key + ']');
const label = row => find(row, 'label-text').value;
let nextId = 0;
const drafts = new Map([[kind.value, code.value]]);
let previous = kind.value;

function options(select, initial, value) {
    const choices = all(fields).filter(field => select !== suffixField || find(field, 'type').value !== 'number').map((field, index) =>
        new Option(label(field) || 'Feld ' + (index + 1), field.dataset.key));
    select.replaceChildren(new Option(initial, ''), ...choices);
    if (choices.some(item => item.value === value)) select.value = value;
}

function refresh() {
    options(suffixField, 'Kein Schlusstext', suffixField.value);
    byId('suffix-options').hidden = !fields.childElementCount;
    suffix.disabled = !suffixField.value;
    for (const row of steps.children) {
        const select = find(row, 'field');
        options(select, 'Fester Text', select.value);
        find(row, 'fill').hidden = find(row, 'effect').value !== 'fill';
        find(row, 'value').closest('label').hidden = !!select.value;
    }
    byId('add-field').disabled = fields.childElementCount >= 16;
    byId('add-step').disabled = steps.childElementCount >= 24;
}

function addRow(parent, template) {
    const row = byId(template).content.firstElementChild.cloneNode(true);
    parent.append(row);
    find(row, 'remove').addEventListener('click', () => {
        if (parent === fields) {
            for (const step of all(steps)) {
                if (find(step, 'effect').value === 'fill' && find(step, 'field').value === row.dataset.key) step.remove();
            }
            if (suffixField.value === row.dataset.key) suffix.value = '';
        }
        row.remove();
        refresh();
        sync();
    });
    return row;
}

function addField(field = {}) {
    const row = addRow(fields, 'tool-field');
    let key = field.key;
    while (!key || all(fields).some(other => other !== row && other.dataset.key === key)) key = 'field' + ++nextId;
    row.dataset.key = key;
    find(row, 'label-text').value = field.label ?? '';
    find(row, 'type').value = field.type ?? 'text';
    find(row, 'value').value = field.value ?? '';
    return row;
}

function addStep(step = {}) {
    const row = addRow(steps, 'tool-step');
    find(row, 'effect').value = step.effect ?? 'fill';
    find(row, 'target').value = step.target ?? '';
    options(find(row, 'field'), 'Fester Text', step.field ?? fields.firstElementChild?.dataset.key);
    find(row, 'value').value = step.value ?? '';
    return row;
}

function sync() {
    if (editor.hidden) return;
    code.value = JSON.stringify({
        name: nameInput.value.trim(), instruction: prompt.value,
        fields: all(fields).map(row => ({
            key: row.dataset.key, label: label(row).trim(), type: find(row, 'type').value, value: find(row, 'value').value
        })),
        steps: all(steps).map(row => {
            const effect = find(row, 'effect').value;
            const step = { effect, target: find(row, 'target').value.trim() };
            if (effect === 'fill') {
                const field = find(row, 'field').value;
                if (field) step.field = field;
                else step.value = find(row, 'value').value;
            }
            return step;
        }),
        suffixField: suffixField.value, suffix: suffixField.value ? suffix.value : ''
    });
}

function updateEditor() {
    drafts.set(previous, code.value);
    previous = kind.value;
    code.value = drafts.get(previous) ?? '';
    const isTool = previous === 'tool';
    editor.hidden = true;
    byId('source-editor').hidden = false;
    nameInput.maxLength = isTool ? 80 : 100;
    if (isTool) trigger.value = 'manual';
    trigger.querySelector('[value="load"]').disabled = isTool;
    byId('trigger-help').textContent = isTool ? 'Prüfe die Vorschau im Dialog, bevor du Aktionen anwendest.' :
        'Automatische Starts musst du im Browser zusätzlich freigeben.';
    if (!isTool) return;

    fields.replaceChildren();
    steps.replaceChildren();
    try {
        const plan = code.value ? JSON.parse(code.value) : { fields: [{ key: 'title', label: 'Titel' }],
            steps: [{ target: 'Titel', field: 'title' }] };
        for (const field of plan.fields ?? []) addField(field);
        for (const step of plan.steps ?? []) addStep({ field: '', ...step });
        prompt.value = plan.instruction ?? '';
        suffix.value = plan.suffix ?? '';
        options(suffixField, 'Kein Schlusstext', plan.suffixField);
        refresh();
    } catch {
        // Preserve the submitted source for correction if it cannot be rendered.
        return;
    }
    editor.hidden = false;
    byId('source-editor').hidden = true;
    sync();
}

byId('add-field').addEventListener('click', () => {
    const row = addField();
    refresh();
    sync();
    find(row, 'label-text').focus();
});
byId('add-step').addEventListener('click', () => {
    const row = addStep();
    refresh();
    sync();
    find(row, 'target').focus();
});
editor.addEventListener('input', event => {
    if (event.target.matches('[data-label-text], select')) refresh();
    sync();
});
nameInput.addEventListener('input', sync);
kind.addEventListener('change', updateEditor);
code.form.addEventListener('submit', sync);
updateEditor();
