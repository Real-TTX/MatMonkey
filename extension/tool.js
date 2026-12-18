import { assertConnected, request, settings } from './connection.js';
import { matches, review, targetPage, trustedEditUrl } from './policy.js';
import { inspect } from './page.js';
import { applyActions, inspectFields, matchField, undoActions } from './actions.js';
import { parseTool } from './tool-schema.js';
import { assistInput, encodePhotos, planInput, resolveSteps } from './tool-input.js';

const el = id => document.getElementById(id);
const show = (id, yes) => { el(id).hidden = !yes; };
const effectNames = { fill: 'Ausfüllen', hide: 'Ausblenden', highlight: 'Hervorheben', scroll: 'Hinscrollen', focus: 'Fokussieren' };
const fields = new Map();
let scope, device, script, tool, steps = [], undoId;

function node(tag, className, text) {
    const item = document.createElement(tag);
    item.className = className;
    if (text) item.textContent = text;
    return item;
}

function status(text, kind) {
    el('status').className = 'mat-alert mat-alert--' + kind;
    el('status').textContent = text;
    show('status', !!text);
}

async function busy(task, message = 'Website wird geprüft …') {
    if (el('workspace').inert) return;
    el('workspace').inert = true;
    status(message, 'info');
    try {
        const result = await task();
        status(result?.message || '', result?.warning ? 'warning' : 'success');
        if (result?.section) el(result.section).scrollIntoView({ block: 'nearest' });
    } catch (error) {
        status(error.message, 'danger');
    } finally {
        el('workspace').inert = false;
    }
}

async function checkPage(readText = false) {
    await assertConnected(device);
    const { tabId, page, documentId } = scope;
    const tab = await chrome.tabs.get(tabId);
    const current = targetPage(tab.url, device.server);
    if (!tab.active || current?.origin !== page.origin || current.path !== page.path) {
        throw new Error('Aktiviere die ursprüngliche Seite wieder oder öffne MatMonkey erneut.');
    }
    const frame = await inspect(tabId, page, readText);
    if (frame.documentId !== documentId) throw new Error('Die Seite wurde neu geladen. Öffne MatMonkey erneut.');
    return frame.context;
}

async function refreshScript() {
    // Confirm the original revision is still enabled for this device immediately
    // before applying a plan. The dialog does not maintain automatic approvals.
    const scripts = await request(device, 'scripts');
    await checkPage();
    if (!['saved', 'userscript-edit'].includes(scope.mode)) return;
    const kind = scope.mode === 'saved' ? 'tool' : 'js';
    for (const candidate of scripts) {
        if (candidate.kind !== kind || (script && candidate.id !== script.id)) continue;
        const current = await review(candidate);
        if (current.hash === scope.hash && matches(current, scope.page)) {
            script = current;
            return;
        }
    }
    throw new Error('Das Skript wurde geändert oder deaktiviert. Öffne MatMonkey erneut.');
}

async function currentFields() {
    await checkPage();
    return inspectFields(scope.tabId, scope.documentId, scope.page);
}

async function open() {
    const ticket = location.hash.slice(1);
    const key = 'dialog-' + ticket;
    scope = ticket && (await chrome.storage.session.get(key))[key];
    await chrome.storage.session.remove(key);
    if (!scope || scope.expires < Date.now()) throw new Error('Öffne diesen Dialog über MatMonkey auf der gewünschten Website.');
    ({ device } = await settings());
    await checkPage();
    const sprite = await (await fetch('matui/matui-icons.svg')).text();
    document.body.prepend(new DOMParser().parseFromString(sprite, 'image/svg+xml').documentElement);
    const once = scope.mode === 'once';
    const saved = scope.mode === 'saved';
    const userscript = scope.mode === 'userscript';
    const editing = scope.mode === 'userscript-edit';
    if (saved || editing) {
        await refreshScript();
        el('editor').href = device.server + '/Scripts/Edit?id=' + script.id;
        if (saved) await showPlan(parseTool(script.code));
    }
    el('title').textContent = editing ? 'Mit KI bearbeiten · ' + script.name :
        saved ? script.name : once ? 'Einmalige Aktion' : userscript ? 'Userscript erstellen' : 'Erweiterung erstellen';
    document.title = el('title').textContent + ' · MatMonkey';
    el('origin').textContent = scope.page.origin;
    show('editor', saved);
    show('planner', !saved);
    if (editing) {
        el('question').firstChild.textContent = 'Was möchtest du an diesem Skript ändern?';
        el('goal').placeholder = 'Zeige den Button direkt neben „Inserieren“ und öffne den Dialog über die gesamte Seite.';
        el('scope').textContent = 'Beschreibe die gewünschte Änderung. Das Skript bleibt unverändert, bis du den Vorschlag im Vergleich überprüfst und übernimmst.';
        el('code-title').textContent = 'Quelltext prüfen · Version ' + script.revision;
        el('current-code').textContent = script.code;
        show('code-permission', true);
        el('plan-label').textContent = 'Änderungen vorschlagen';
        el('draft-link-text').textContent = 'Änderungen prüfen und übernehmen';
        el('draft-hint').textContent = 'Vergleiche die Änderungen mit deinem Original. Nach der Übernahme lade die Website neu und gib die neue Fassung in MatMonkey frei.';
        el('restart').textContent = 'Neuer Vorschlag';
    } else if (userscript) {
        el('question').firstChild.textContent = 'Was soll dein Skript auf dieser Website tun?';
        el('scope').textContent = 'Beschreibe, wo Buttons und Dialoge erscheinen sollen und wann das Skript die KI nutzen darf. Die KI erhält die Website ohne Pfad und erstellt einen inaktiven JavaScript-Entwurf.';
        el('draft-hint').textContent = 'Prüfe den Code, aktiviere und speichere ihn. Öffne danach MatMonkey auf der Website. Wähle dein Skript, erlaube bei Bedarf den KI-Zugriff und klicke auf „Jetzt und beim Laden starten“.';
    } else if (once) {
        el('question').firstChild.textContent = 'Was soll auf dieser Seite passieren?';
        el('goal').placeholder = 'Hebe die Überschrift hervor und scrolle zum ersten Eingabefeld.';
        el('scope').textContent = 'Die KI schlägt Aktionen vor. Du prüfst die Liste und wählst aus, was angewendet wird.';
        el('plan-label').textContent = 'Aktionen planen';
    }
    show('workspace', true);
}

function share(check, panel, output, read) {
    el(check).onchange = () => {
        el(output).value = '';
        show(panel, false);
        if (!el(check).checked) return;
        busy(async () => {
            try {
                el(output).value = await read();
                show(panel, true);
            } catch (error) {
                el(check).checked = false;
                throw error;
            }
        });
    };
}

share('share-fields', 'fields-preview', 'structure', async () => {
    const targets = await currentFields();
    if (!targets.length) throw new Error('Keine geeigneten Formularfelder gefunden. Du kannst dein Ziel auch direkt beschreiben.');
    return targets.map(item => JSON.stringify(item)).join('\n').slice(0, 8000);
});
share('share-text', 'text-preview', 'context', () => checkPage(true));

async function ask(input, preview) {
    show('preview', false);
    await checkPage();
    const response = await request(device, preview ? 'preview' : 'run', input);
    await assertConnected(device);
    if (preview) {
        el('prompt').textContent = response.prompt;
        show('preview', true);
    }
    return response;
}

function draft(response, plan) {
    const editing = scope.mode === 'userscript-edit';
    const link = trustedEditUrl(response.editUrl, device.server, editing);
    if (!link) throw new Error('Prüfe den gespeicherten Entwurf auf deinem MatMonkey-Server.');
    el('draft-link').href = link;
    el('draft-title').textContent = editing ? 'Änderungen an „' + script.name + '“' : plan ? plan.name : 'Userscript für ' + scope.page.origin;
    el('draft-text').textContent = response.text;
    const lines = !plan ? [] : [
        plan.fields.length > 0 && 'Felder für ' + plan.fields.map(item => item.label).join(', '),
        plan.instruction, plan.suffix && 'Schlusstext „' + plan.suffix + '“',
        ...plan.steps.map(step => effectNames[step.effect] + ' · ' + step.target)
    ];
    el('summary').replaceChildren(...lines.filter(Boolean).map(line => node('li', '', line)));
    show('draft', true);
    show('planner', false);
}

function plan(preview) {
    busy(async () => {
        const instruction = el('goal').value;
        if (!instruction.trim()) {
            el('goal-error').textContent = 'Beschreibe dein Ziel.';
            throw new Error('Gib zuerst einen Auftrag ein.');
        }
        const editing = scope.mode === 'userscript-edit';
        if (editing) await refreshScript();
        const response = await ask(planInput({
            mode: scope.mode, origin: scope.page.origin, instruction,
            script, shareCode: el('share-code').checked,
            shareFields: el('share-fields').checked, structure: el('structure').value,
            shareText: el('share-text').checked, context: el('context').value
        }), preview);
        if (preview) return { section: 'preview' };
        if (editing || scope.mode === 'create' || scope.mode === 'userscript') {
            draft(response, scope.mode === 'create' ? parseTool(response.tool) : null);
            if (editing) return { message: 'Der Vorschlag ist bereit. Das Original läuft unverändert weiter.', section: 'draft' };
            return { message: 'Der Entwurf ist gespeichert und noch inaktiv.', section: 'draft' };
        }
        await checkPage();
        const result = parseTool(response.tool);
        await showPlan(result);
        return { message: response.text || result.name, section: result.fields.length ? 'form-card' : 'actions' };
    }, preview ? 'Vorschau wird geladen …' : 'Die KI erstellt einen Vorschlag …');
}

function addField({ key, label, type, value }) {
    const multiline = type === 'textarea';
    const item = node('div', 'mat-field' + (multiline ? ' mat-field--full' : ''));
    const field = node(multiline ? 'textarea' : 'input', multiline ? 'mat-textarea' : 'mat-input');
    field.id = 'tool-field-' + key;
    field.autocomplete = 'off';
    field.maxLength = 3000;
    if (multiline) field.rows = 5;
    else field.type = type;
    if (type === 'number') field.step = 'any';
    field.value = type === 'number' ? value.trim().replace(',', '.') : value;
    const title = node('label', 'mat-label', label);
    title.htmlFor = field.id;
    item.append(title, field);
    fields.set(key, field);
    el('fields').append(item);
    if (type !== 'number') el('suffix-field').add(new Option(label, key));
}

function values() {
    return Object.fromEntries([...fields].map(([key, field]) => [key, field.value]));
}

function addStep(step, index, available) {
    const { effect, field, target } = step;
    const row = node('div', 'step');
    const toggle = node('label', 'mat-check');
    const check = node('input', '');
    check.type = 'checkbox';
    check.id = 'action-' + index;
    check.checked = true;
    const description = field ? tool.fields.find(item => item.key === field).label : target;
    toggle.append(check, node('span', 'mat-check__text', effectNames[effect] + ' · ' + description));
    row.append(toggle);
    let dropdown, literal, sample;
    if (effect === 'fill') {
        dropdown = node('select', 'mat-select');
        dropdown.id = 'target-' + index;
        dropdown.setAttribute('aria-label', 'Zielfeld für ' + description);
        row.append(dropdown);
        if (field) {
            sample = node('p', 'sample');
            row.append(sample);
        } else {
            literal = node('textarea', 'mat-textarea');
            literal.id = 'literal-' + index;
            literal.setAttribute('aria-label', 'Wert für ' + description);
            literal.rows = 2;
            literal.maxLength = 3000;
            literal.value = step.value;
            row.append(literal);
        }
    }
    el('steps').append(row);
    const binding = { step, check, dropdown, literal, sample };
    mapTargets(binding, available);
    return binding;
}

function mapTargets({ dropdown, step }, available) {
    if (!dropdown) return;
    const matched = matchField(available, dropdown.value || step.target);
    dropdown.replaceChildren(new Option('Ziel wählen für „' + step.target + '“', ''));
    for (const { target, label } of available) {
        dropdown.add(new Option(label && label !== target ? label + ' · ' + target : target, target));
    }
    dropdown.value = matched?.target || '';
}

function readStep({ step, check, dropdown, literal }) {
    return { step, enabled: check.checked, target: dropdown ? dropdown.value : step.target, literal: literal?.value };
}

function resolve(rows) {
    const suffixField = el('include-suffix').checked ? el('suffix-field').value : '';
    return resolveSteps(rows, values(), suffixField, el('suffix').value);
}

function updateSamples() {
    show('suffix-settings', el('include-suffix').checked);
    for (const binding of steps) {
        const { sample, check, dropdown, literal } = binding;
        if (dropdown) dropdown.disabled = !check.checked;
        if (literal) literal.disabled = !check.checked;
        if (!sample) continue;
        const row = readStep(binding);
        if (!row.enabled) sample.textContent = '';
        else if (!values()[row.step.field].trim()) sample.textContent = 'Leer, wird übersprungen.';
        else {
            try { sample.textContent = resolve([{ ...row, target: row.target || row.step.target }])[0].value; }
            catch { sample.textContent = 'Bitte prüfe den eingegebenen Text.'; }
        }
    }
}

async function showPlan(plan) {
    const hasFill = plan.steps.some(step => step.effect === 'fill');
    const available = hasFill ? await currentFields() : [];
    tool = plan;
    fields.clear();
    el('fields').replaceChildren();
    el('steps').replaceChildren();
    el('suffix-field').replaceChildren();
    tool.fields.forEach(addField);
    el('task').textContent = tool.instruction || 'Lass aus deinen Angaben einen Vorschlag für die Felder unten erstellen.';
    el('suffix').value = tool.suffix;
    el('include-suffix').checked = !!tool.suffix;
    const suffix = tool.suffixField || tool.fields.find(field => field.type === 'textarea')?.key;
    if (suffix) el('suffix-field').value = suffix;
    steps = tool.steps.map((step, index) => addStep(step, index, available));
    show('actions', steps.length);
    el('apply').disabled = false;
    show('refresh', hasFill);
    show('form-card', fields.size);
    show('assistant', script && fields.size);
    show('suffix-options', tool.steps.some(step => step.field) && el('suffix-field').length);
    updateSamples();
}

function consentChanged() {
    el('suggest').disabled = el('preview-ai').disabled = !el('consent').checked;
}

function suggest(preview) {
    busy(async () => {
        await checkPage();
        const input = assistInput(script, tool, {
            values: values(), instruction: el('hints').value, consent: el('consent').checked,
            images: await encodePhotos(el('photos').files)
        });
        const result = await ask(input, preview);
        if (preview) return { section: 'preview' };
        let updated = 0;
        for (const [key, value] of Object.entries(result.values)) {
            if (!fields.has(key) || typeof value !== 'string' || !value.trim()) continue;
            fields.get(key).value = value;
            updated++;
        }
        el('reply').textContent = result.text;
        show('reply', result.text);
        el('consent').checked = false;
        consentChanged();
        updateSamples();
        if (input.images.length && !updated)
            return { message: 'Keine Feldvorschläge. Prüfe den KI-Hinweis, ergänze Details oder wähle deutlichere Bilder.', warning: true, section: 'form-card' };
        return { message: 'Prüfe die Vorschläge und mögliche Schätzwerte vor dem Anwenden.', section: 'form-card' };
    }, preview ? 'Vorschau wird geladen …' : el('photos').files.length ? 'Die KI wertet deine Bilder aus …' : 'Die KI verarbeitet deine Angaben …');
}

async function apply() {
    const rows = steps.map(readStep);
    if (rows.some(row => row.enabled && !row.target && (row.step.field ? values()[row.step.field] : row.literal)?.trim())) {
        throw new Error('Wähle die fehlenden Zielfelder aus oder deaktiviere die betroffenen Aktionen.');
    }
    const actions = resolve(rows);
    await refreshScript();
    const result = await applyActions(scope.tabId, scope.documentId, scope.page, actions);
    if (result.undoId) undoId = result.undoId;
    show('undo', undoId);
    return { message: result.changed + ' ausgeführt, ' + result.skipped + ' übersprungen. Prüfe das Ergebnis auf der Website.', warning: !!result.skipped };
}

async function undo() {
    await checkPage();
    const result = await undoActions(scope.tabId, scope.documentId, scope.page, undoId);
    undoId = undefined;
    show('undo', false);
    return { message: result.changed + ' zurückgesetzt, ' + result.skipped + ' übersprungen.', warning: !!result.skipped };
}

el('planner').onsubmit = event => { event.preventDefault(); plan(false); };
el('planner').oninput = () => {
    if (steps.length) {
        el('apply').disabled = true;
        status('Der Auftrag wurde geändert. Plane die Aktionen erneut.', 'info');
    }
};
el('goal').oninput = () => { el('goal-error').textContent = ''; };
el('restart').onclick = () => { show('draft', false); show('planner', true); el('goal').focus(); };
el('preview-plan').onclick = () => plan(true);
el('preview-ai').onclick = () => suggest(true);
el('suggest').onclick = () => suggest(false);
el('consent').onchange = consentChanged;
const photoHint = el('photo-hint').textContent;
el('workspace').addEventListener('mat:upload-change', event => {
    const count = event.detail.files.length;
    el('photo-hint').textContent = count
        ? (count === 1 ? 'Ein Bild ausgewählt.' : count + ' Bilder ausgewählt.') + ' Gib die Bilder frei und wähle „Mit KI ausfüllen“.'
        : photoHint;
    el('consent').checked = false;
    consentChanged();
    show('preview', false);
});
el('workspace').oninput = event => {
    show('preview', false);
    if (event.target !== el('consent')) {
        el('consent').checked = false;
        consentChanged();
    }
    updateSamples();
};
el('refresh').onclick = () => busy(async () => {
    const available = await currentFields();
    steps.forEach(binding => mapTargets(binding, available));
    updateSamples();
    return { message: available.length + ' Formularfelder gefunden. Prüfe die Zuordnung.' };
});
el('apply').onclick = () => busy(apply);
el('undo').onclick = () => busy(undo);
busy(open);
