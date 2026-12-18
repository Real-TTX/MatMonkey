import { hostPattern, serverOrigin, usesScriptAi, usesScriptStorage } from './policy.js';
import { pairingFromTab, readPairingDraft, savePairingDraft, showPaired } from './pairing.js';

const byId = id => document.getElementById(id);
const show = (id, value) => { byId(id).hidden = !value; };
let state = {};
let tabId;
let selected;
let pending = false;
let offer;

async function send(type, options = {}) {
    const reply = await chrome.runtime.sendMessage({ type, tabId, page: state.page, ...options });
    if (reply.error) throw new Error(reply.error);
    return reply.value;
}

function status(message, type = 'info') {
    byId('status').className = 'mat-alert mat-alert--' + type;
    byId('status').textContent = message;
    show('status', !!message);
}

async function busy(task, label = 'Wird geladen …') {
    if (pending) return;
    pending = true;
    status(label);
    byId('status').scrollIntoView({ block: 'nearest' });
    byId('connected').inert = byId('pair').inert = true;
    try {
        const message = await task();
        status(message || state.error || '', state.error ? 'danger' : 'success');
    } catch (error) {
        status(error.message, 'danger');
        byId('status').scrollIntoView();
    } finally {
        pending = false;
        byId('connected').inert = byId('pair').inert = false;
    }
}

async function grant(origin) {
    const granted = await chrome.permissions.request({ origins: [hostPattern(origin)] });
    if (!granted) throw new Error('Zugriff nicht erteilt.');
}

function devicesLink() {
    try {
        byId('devices').href = serverOrigin(byId('server').value) + '/Devices';
    } catch {
        byId('devices').removeAttribute('href');
    }
}

function button(label, onClick) {
    const element = document.createElement('button');
    element.className = 'mat-btn mat-btn--secondary mat-btn--sm';
    element.textContent = label;
    element.onclick = onClick;
    return element;
}

function renderApprovals() {
    byId('approved').replaceChildren();
    byId('grants').querySelector('summary').textContent = 'Website-Buttons und Automatik (' + state.approvals.length + ')';
    for (const approval of state.approvals) {
        const entry = document.createElement('div');
        const text = document.createElement('span');
        text.textContent = approval.name + ' · ' + approval.origin + (approval.launcher ? approval.path : '') +
            (approval.consent ? ' · mit Seitentext' : '') + (approval.scriptAi ? ' · KI und Bilder' : '') +
            (approval.scriptStorage ? ' · lokaler Speicher' : '');
        entry.append(text, button(approval.launcher ? 'Button entfernen' : 'Beenden', () => stop(approval)));
        byId('approved').append(entry);
    }
    show('grants', state.approvals.length);
}

function renderResults() {
    byId('results').replaceChildren();
    if (!state.results.length) return;
    const heading = document.createElement('h3');
    heading.textContent = 'Beim Laden';
    byId('results').append(heading);
    for (const result of state.results) {
        const name = document.createElement('strong');
        name.textContent = result.name;
        const output = document.createElement('pre');
        output.textContent = result.error ? 'Fehler: ' + result.error : result.text;
        byId('results').append(name, output);
    }
}

function renderCatalog() {
    const term = byId('search').value.toLocaleLowerCase('de');
    const filter = byId('filter').value;
    const direction = Number(byId('sort').value);
    const scripts = state.scripts.filter(s =>
        (!filter || filter === s.kind) && s.name.toLocaleLowerCase('de').includes(term));
    scripts.sort((a, b) => direction * a.name.localeCompare(b.name, 'de'));
    byId('scripts').replaceChildren();
    for (const script of scripts) {
        const row = byId('row').content.cloneNode(true);
        const tool = script.kind === 'tool';
        const ai = script.kind === 'ai';
        const mode = script.trigger === 'manual' ? 'Manuell' : script.approval ? 'Automatisch' : 'Automatik aus';
        row.querySelector('use').setAttribute('href', tool ? '#mat-i-layers' : ai ? '#mat-i-sparkles' : '#mat-i-code');
        row.querySelector('.mat-item__title').textContent = script.name;
        const label = ai ? 'KI' : usesScriptAi(script) ? 'JavaScript · KI und Bilder' : 'JavaScript';
        row.querySelector('.mat-item__text').textContent = tool ? 'Erweiterung · Dialog öffnen' : label + ' · ' + mode;
        row.querySelector('button').onclick = () => tool ? dialog('saved', script.hash) : openReview(script);
        if (script.kind === 'js') {
            const edit = button('Mit KI bearbeiten', () => dialog('userscript-edit', script.hash));
            edit.setAttribute('aria-label', script.name + ' mit KI bearbeiten');
            const entry = row.querySelector('li');
            entry.classList.add('tool-entry');
            entry.append(edit);
        } else if (tool) {
            const toggle = button(script.approval ? 'Button entfernen' : 'Button auf Website anzeigen',
                () => script.approval ? stop(script.approval) : pin(script));
            toggle.title = script.origin + script.path;
            const entry = row.querySelector('li');
            entry.classList.add('tool-entry');
            entry.append(toggle);
        }
        byId('scripts').append(row);
    }
    byId('empty').textContent = !state.page ? 'Auf dieser Seite sind Skripte gesperrt.' :
        state.error ? 'Skriptliste nicht verfügbar.' : state.scripts.length ? 'Keine Treffer.' :
            'Für diese Seite ist noch kein Skript aktiviert.';
    show('empty', !scripts.length);
    show('scripts', scripts.length);
    show('tools', state.scripts.length);
}

function openReview(script) {
    selected = script;
    const ai = script.kind === 'ai';
    byId('title').textContent = script.name;
    byId('source-label').textContent = ai ? 'KI-Anweisung' : 'JavaScript';
    byId('source').textContent = script.code;
    byId('edit').href = state.server + '/Scripts/Edit?id=' + script.id;
    show('edit-ai', script.kind === 'js');
    show('convert', ai);
    if (ai) byId('convert').href = state.server + '/Scripts/CreateScript?source=' + script.id;
    const grant = byId('allow-script-ai');
    const needsAi = usesScriptAi(script), needsStorage = usesScriptStorage(script);
    show('script-ai-grant', needsAi || needsStorage);
    show('ai-hint', needsAi);
    show('storage-hint', needsStorage);
    const access = needsAi && needsStorage ? 'KI-Zugriff und lokalen Speicher' : needsAi ? 'KI-Zugriff' : 'Lokalen Speicher';
    byId('access-label').textContent = access + ' für diese Skriptversion erlauben';
    grant.disabled = grant.checked = !!script.approval && (needsAi || needsStorage);
    grant.onchange = () => {
        const missing = (needsAi || needsStorage) && !grant.checked;
        byId('approve').disabled = byId('execute').disabled = missing;
    };
    grant.onchange();
    byId('scope').textContent = 'Gilt für alle Adressen, die mit ' + script.origin + script.path + ' beginnen.' +
        (script.approval?.consent ? ' Der Seitentext wird automatisch übermittelt.' : '') +
        (ai ? ' KI-Aufrufe können Kosten verursachen.' : ' Prüfe den Code vor der Freigabe.');
    byId('share-auto').checked = false;
    show('allow-auto', ai && script.allowContext && !script.approval);
    show('automatic', script.trigger === 'load');
    show('approve', !script.approval);
    byId('approve').textContent = ai ? 'Beim Laden starten' : 'Jetzt und beim Laden starten';
    show('stop', script.approval);
    show('script-ai', ai);
    if (ai) aiControls('script-ai', script);
    show('output', false);
    show('catalog', false);
    show('review', true);
    status('');
    byId('back').focus({ preventScroll: true });
}

function closeReview() {
    selected = undefined;
    show('output', false);
    show('catalog', true);
    show('review', false);
}

function showOutput(result, preview) {
    byId('output-title').textContent = preview ? 'Vollständige Anweisung' : result.editUrl ? 'Entwurf erstellt' : 'Antwort';
    byId('answer').textContent = preview ? result.prompt : result.text;
    show('draft', result.editUrl);
    if (result.editUrl) byId('draft').href = result.editUrl;
    show('output', true);
    byId('output').scrollIntoView({ block: 'nearest' });
}

function aiControls(id, script) {
    const container = byId(id);
    container.replaceChildren(byId('ai-controls').content.cloneNode(true));
    const consent = container.querySelector('.consent');
    const context = container.querySelector('.context');
    if (script && !script.allowContext) {
        consent.closest('label').hidden = true;
        container.querySelector('p').textContent = 'Der Server erhält die Website-Adresse ohne Pfad. Die KI erhält nur die gespeicherte Anweisung.';
    }
    consent.onchange = () => {
        context.value = '';
        context.closest('label').hidden = true;
        if (!consent.checked) return;
        busy(async () => {
            try {
                context.value = await send('context');
                context.closest('label').hidden = false;
            } catch (error) {
                consent.checked = false;
                throw error;
            }
        });
    };
    container.querySelector('.preview').onclick = () => runAi(script, true);
}

function runAi(script, preview) {
    if (!script && !byId('ask').reportValidity()) return;
    const container = byId(script ? 'script-ai' : 'custom-ai');
    const consent = container.querySelector('.consent').checked;
    busy(async () => {
        show('output', false);
        const result = await send(preview ? 'preview' : 'run', {
            hash: script?.hash, action: byId('action').value,
            instruction: script ? '' : byId('instruction').value,
            consent, context: consent ? container.querySelector('.context').value : undefined
        });
        showOutput(result, preview);
    }, preview ? 'Vorschau wird geladen …' : 'KI arbeitet. Bitte das Fenster offen lassen …');
}

async function refresh() {
    state = await send('state');
    show('pair', !state.server);
    show('sync', state.server);
    show('connected', state.server);
    byId('origin').textContent = state.server ? state.page?.origin || 'Geschützte Seite' : 'Browser verbinden';
    if (!state.server) {
        byId('pair').reset();
        const [draft, challenge] = await Promise.all([
            readPairingDraft(),
            chrome.tabs.get(tabId).then(pairingFromTab).catch(() => null)
        ]);
        if (draft) {
            byId('server').value = draft.server;
            byId('name').value = draft.name;
        }
        offer = challenge;
        if (offer) {
            byId('server').value = offer.server;
            byId('code').value = offer.code;
            byId('pair-source').textContent = 'Adresse und Code von ' + offer.server + ' übernommen. Prüfe den Server und bestätige mit „Verbinden“.';
        }
        show('pair-source', !!offer);
        byId('ask').reset();
        byId('custom-ai').replaceChildren();
        byId('script-ai').replaceChildren();
        byId('site-tab').click();
        devicesLink();
        return;
    }
    show('ask', state.page);
    show('ai-tools', state.page);
    show('new-tool', state.page);
    show('unsupported', !state.page);
    show('new', state.page);
    show('permission', !state.canRun && state.scripts.some(s => s.kind === 'js'));
    if (state.page) byId('new').href = state.server + '/Scripts/Edit?origin=' + encodeURIComponent(state.page.origin);
    byId('manage').href = state.server + '/';
    byId('device-name').textContent = state.name;
    byId('device-server').textContent = state.server;
    byId('device-server').href = state.server + '/Devices';
    byId('sync-time').textContent = state.lastSync ?
        'Synchronisiert am ' + new Date(state.lastSync).toLocaleString('de-DE') : 'Noch nicht synchronisiert';
    byId('about').textContent = 'v' + (chrome.runtime.getManifest().version_name || chrome.runtime.getManifest().version);
    byId('about').href = state.server + '/About';
    aiControls('custom-ai');
    closeReview();
    renderCatalog();
    renderApprovals();
    renderResults();
}

function pin(script) {
    busy(async () => {
        await send('pin', { hash: script.hash });
        await refresh();
        return 'Der Button erscheint rechts unten auf der Website.';
    }, 'Websitezugriff wird geprüft …');
}

function stop(approval) {
    busy(async () => {
        await send('stop', { id: approval.id });
        await refresh();
        return approval.launcher ? 'Button entfernt.' : 'Automatik beendet.';
    });
}

byId('server').oninput = byId('name').oninput = event => {
    if (offer && event.target === byId('server')) {
        byId('code').value = '';
        offer = undefined;
        show('pair-source', false);
    }
    devicesLink();
    savePairingDraft({ server: byId('server').value, name: byId('name').value })
        .catch(() => status('Die Eingaben konnten nicht zwischengespeichert werden.', 'warning'));
};
function dialog(mode, hash) {
    busy(() => send('dialog', { mode, hash }), 'Dialog wird geöffnet …');
}
byId('new-tool').onclick = byId('create').onclick = () => dialog('userscript');
byId('edit-ai').onclick = () => dialog('userscript-edit', selected.hash);
byId('once').onclick = () => dialog('once');
byId('pair').onsubmit = event => {
    event.preventDefault();
    busy(async () => {
        const server = serverOrigin(byId('server').value);
        if (offer && server !== offer.server) throw new Error('Die Serveradresse hat sich geändert. Öffne die Kopplungsseite erneut.');
        const code = byId('code').value.trim();
        const name = byId('name').value.trim();
        if (!name || !code) throw new Error('Bitte Gerätenamen und Kopplungscode eingeben.');
        await grant(server);
        await send('pair', { server, name, code });
        if (offer?.code === code) await showPaired(tabId, offer.documentId);
        offer = undefined;
        byId('code').value = '';
        await refresh();
        if (state.server) {
            byId('device-tab').click();
            if (!state.error) return 'Browser verbunden.';
        }
    }, 'Wird verbunden …');
};
byId('sync').onclick = () => busy(refresh, 'Synchronisiere …');
byId('disconnect').onclick = () => busy(async () => {
    const warning = await send('disconnect');
    await refresh();
    return warning;
});
byId('back').onclick = closeReview;
byId('search').oninput = byId('filter').onchange = byId('sort').onchange = renderCatalog;
byId('approve').onclick = () => busy(async () => {
    const js = selected.kind === 'js';
    await send('approve', { hash: selected.hash, consent: byId('share-auto').checked, granted: byId('allow-script-ai').checked });
    await refresh();
    return js ? 'Skript gestartet. Automatik aktiv.' : 'Automatik aktiv. Sie startet beim nächsten Laden.';
});
byId('stop').onclick = () => stop(selected.approval);
byId('execute').onclick = () => {
    if (selected.kind === 'ai') return runAi(selected, false);
    busy(async () => {
        await send('execute', { hash: selected.hash, granted: byId('allow-script-ai').checked });
        return 'Skript ausgeführt.';
    });
};
byId('connected').oninput = () => show('output', false);
byId('connected').addEventListener('click', event => {
    if (event.target.closest('[role=tab]')) show('output', false);
});
byId('action').onchange = () => show('draft-info', byId('action').value === 'userscript');
byId('ask').onsubmit = event => {
    event.preventDefault();
    runAi(undefined, false);
};

busy(async () => {
    const sprite = await (await fetch('matui/matui-icons.svg')).text();
    const svg = new DOMParser().parseFromString(sprite, 'image/svg+xml').documentElement;
    document.body.prepend(svg);
    const [active] = await chrome.tabs.query({ active: true, currentWindow: true });
    tabId = active.id;
    await refresh();
});
