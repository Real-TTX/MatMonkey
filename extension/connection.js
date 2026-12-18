import { approvalFor, hostPattern, review, serverOrigin } from './policy.js';
import { clearPairingDraft } from './pairing.js';
import { clearScriptStorage } from './script-storage.js';

const local = chrome.storage.local;
const trusted = local.setAccessLevel({ accessLevel: 'TRUSTED_CONTEXTS' });
const alarm = 'matmonkey-sync';

export async function settings() {
    await trusted;
    return local.get({ device: null, approvals: [], lastSync: null });
}

export async function assertConnected(device) {
    if (!device || (await settings()).device?.token !== device.token) throw new Error('Das Gerät ist nicht mehr verbunden.');
}

export async function releaseUnused(origins) {
    const { device, approvals } = await settings();
    const used = new Set(approvals.map(item => hostPattern(item.origin)));
    if (device) used.add(hostPattern(device.server));
    const required = chrome.runtime.getManifest().host_permissions ?? [];
    const remove = [...new Set(origins.map(hostPattern))].filter(pattern => !used.has(pattern) && !required.includes(pattern));
    if (remove.length) await chrome.permissions.remove({ origins: remove });
}

async function reset(device) {
    const current = await settings();
    if (current.device?.token !== device.token) return;
    await local.clear();
    await chrome.storage.session.clear();
    await chrome.alarms.clear(alarm);
    await releaseUnused([device.server, ...current.approvals.map(a => a.origin)]);
    await clearScriptStorage(device);
}

export async function request(device, endpoint, body) {
    const pairing = endpoint === 'pair';
    if (!pairing) await assertConnected(device);
    if (!await chrome.permissions.contains({ origins: [hostPattern(device.server)] })) {
        if (!pairing) await reset(device);
        throw new Error('Kein Zugriff auf den Server. Bitte erneut verbinden.');
    }
    const streaming = endpoint === 'run';
    const headers = { Accept: streaming ? 'application/x-ndjson' : 'application/json' };
    if (endpoint === 'scripts') headers['X-MatMonkey-Tools'] = '1';
    if (!pairing) headers.Authorization = 'Bearer ' + device.token;
    if (body) headers['Content-Type'] = 'application/json';
    let response;
    try {
        response = await fetch(device.server + '/api/extension/' + endpoint, {
            method: endpoint === 'scripts' ? 'GET' : 'POST',
            body: JSON.stringify(body), headers,
            credentials: 'omit', redirect: 'error', cache: 'no-store',
            signal: AbortSignal.timeout(streaming ? 290000 : 15000)
        });
    } catch {
        throw new Error('MatMonkey ist nicht erreichbar. Bitte Verbindung und Serveradresse prüfen.');
    }
    if (!pairing && response.status === 401) {
        await reset(device);
        throw new Error('Die Verbindung wurde widerrufen. Bitte erneut koppeln.');
    }
    if (response.status === 429) throw new Error('Zu viele Anfragen. Bitte in einer Minute erneut versuchen.');
    if (response.ok && endpoint === 'disconnect') return;
    let data;
    try {
        // The server flushes whitespace before a long AI response. Checking the
        // device on every chunk also keeps the MV3 worker alive while reading.
        if (streaming && response.ok) {
            let buffer = '';
            const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
            while (true) {
                const { done, value } = await reader.read();
                if (done) break;
                await assertConnected(device);
                buffer += value;
            }
            data = JSON.parse(buffer);
        } else {
            data = await response.json();
        }
    } catch {
        throw new Error('Die Serverantwort war unvollständig oder ungültig (HTTP ' + response.status + ').');
    }
    if (!response.ok || data?.error) throw new Error(data?.error || 'Serverfehler (HTTP ' + response.status + ').');
    return data;
}

export async function pair({ server, name, code }) {
    if ((await settings()).device) throw new Error('Das Gerät ist schon verbunden.');
    server = serverOrigin(server);
    try {
        const { token } = await request({ server }, 'pair', { name, code });
        if (typeof token !== 'string' || !token) throw new Error('Keine gültige Geräteanmeldung.');
        await local.set({ device: { server, token, name }, approvals: [] });
        await clearPairingDraft();
        await scheduleSync();
    } catch (error) {
        await releaseUnused([server]);
        throw error;
    }
}

export async function disconnect(device) {
    let warning = '';
    try {
        await request(device, 'disconnect');
    } catch {
        warning = 'Lokal getrennt. Bitte das Gerät zusätzlich auf dem Server widerrufen.';
    }
    await reset(device);
    return warning;
}

// A navigation, the periodic sync and a click in the popup can overlap. Apply
// each change to the most recent list so a stale sync cannot restore a grant.
let write = Promise.resolve();
export function updateApprovals(device, change) {
    const result = write.then(async () => {
        const current = await settings();
        if (current.device?.token !== device.token) throw new Error('Das Gerät ist nicht mehr verbunden.');
        const approvals = change(current.approvals);
        await local.set({ approvals });
        await releaseUnused(current.approvals.map(a => a.origin));
    });
    write = result.catch(() => {});
    return result;
}

export async function synchronize(device) {
    const response = await request(device, 'scripts');
    if (!Array.isArray(response)) throw new Error('Die Skriptliste ist ungültig.');
    const scripts = await Promise.all(response.map(review));
    await assertConnected(device);
    await updateApprovals(device, previous =>
        scripts.map(script => approvalFor(script, previous)).filter(Boolean));
    await local.set({ lastSync: Date.now() });
    return scripts;
}

export async function scheduleSync() {
    if ((await settings()).device && !await chrome.alarms.get(alarm)) {
        await chrome.alarms.create(alarm, { periodInMinutes: 5 });
    }
}

export async function checkPermissions() {
    const { device } = await settings();
    if (!device) return;
    const allowed = await chrome.permissions.getAll();
    const has = origin => allowed.origins.includes(hostPattern(origin));
    if (!has(device.server)) return reset(device);
    await updateApprovals(device, previous => previous.filter(item => has(item.origin)));
}
