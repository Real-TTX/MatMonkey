import { approvalFor, matches, targetPage, usesScriptAi } from './policy.js';
import { assertConnected, request, settings, synchronize } from './connection.js';
import { canRunScripts, inspect } from './page.js';
import { encodePhotos } from './tool-input.js';

const session = chrome.storage.session;
const expired = 'Die KI-Freigabe ist nicht mehr gültig. Öffne MatMonkey auf der Zielseite erneut.';
const keyFor = (tabId, id) => 'script-ai-' + tabId + '-' + id;

export async function forgetTab(tabId, keepDocument) {
    const keys = await session.getKeys();
    const tabKeys = keys.filter(key => key.startsWith(keyFor(tabId, '')));
    const records = await session.get(tabKeys);
    await session.remove(tabKeys.filter(key => records[key]?.documentId !== keepDocument));
}

// This function and encodePhotos run only in the isolated user script world.
// Neither the website nor userscripts receive the device's credentials.
function createApi(id, ticket, encode) {
    return Object.freeze({
        async ai({ prompt, images = [], format = 'text' } = {}) {
            if (typeof prompt !== 'string' || !prompt.trim() || prompt.length > 12000)
                throw new Error('Gib eine Anweisung mit bis zu 12.000 Zeichen ein.');
            if (!['text', 'json'].includes(format)) throw new Error('Erwartetes Format ist text oder json.');
            const reply = await chrome.runtime.sendMessage({
                type: 'userscript-ai', id, ticket, prompt, format, images: await encode(Array.from(images))
            });
            if (!reply || reply.error) throw new Error(reply?.error || 'MatMonkey ist nicht erreichbar.');
            return reply.value;
        }
    });
}

async function inject(target, worldId, code) {
    const [frame] = await chrome.userScripts.execute({
        target, world: 'USER_SCRIPT', worldId, js: [{ code }]
    });
    if (!frame || frame.error) throw new Error(frame?.error || 'Skript konnte nicht gestartet werden.');
    return frame.result;
}

// Chromium limits both configured worlds and isolated worlds per document.
// Keep messaging available to existing click handlers. Remove stale world
// configurations near the browser's limit, never those of active scripts.
let configuring = Promise.resolve();
function prepareWorld(target, worldId) {
    const result = configuring.then(async () => {
        const worlds = await chrome.userScripts.getWorldConfigurations();
        if (worlds.length >= 90 && !worlds.some(world => world.worldId === worldId)) {
            const keys = (await session.getKeys()).filter(key => key.startsWith('script-ai-'));
            const active = new Set(Object.values(await session.get(keys)).map(item => 'matmonkey-' + item.hash));
            for (const world of worlds) {
                if (world.worldId?.startsWith('matmonkey-') && !active.has(world.worldId))
                    await chrome.userScripts.resetWorldConfiguration(world.worldId);
            }
        }
        await chrome.userScripts.configureWorld({ worldId, messaging: true });
        if (!await inject(target, worldId, 'typeof globalThis.chrome?.runtime?.sendMessage === "function"')) {
            throw new Error('Keine eigene Skriptumgebung verfügbar. Reduziere die Zahl aktiver Skripte und lade die Seite neu.');
        }
    });
    configuring = result.catch(() => {});
    return result;
}

export async function execute(tabId, documentId, script, device, scriptAi, automatic) {
    if (!await canRunScripts()) {
        throw new Error('Bitte in den Erweiterungsdetails „Nutzerscripts zulassen“ aktivieren.');
    }
    const target = { tabId, documentIds: [documentId] };
    const worldId = 'matmonkey-' + script.hash;
    if (!usesScriptAi(script)) {
        await inject(target, worldId, script.code);
        return;
    }
    if (scriptAi !== true) throw new Error('Gib zuerst den KI-Zugriff für dieses Skript frei.');
    await forgetTab(tabId, documentId);
    await prepareWorld(target, worldId);
    await assertConnected(device);
    const { id, hash, origin } = script;
    const key = keyFor(tabId, id);
    const previous = (await session.get(key))[key];
    // Re-running a script can leave its original click handlers in place.
    const ticket = previous?.documentId === documentId && previous.hash === hash ? previous.ticket : crypto.randomUUID();
    await session.set({ [key]: { ticket, documentId, hash, origin, automatic } });
    const api = '(' + createApi.toString() + ')(' + id + ',' + JSON.stringify(ticket) + ',(' + encodePhotos.toString() + '))';
    await inject(target, worldId, '(async (MatMonkey) => {\n' + script.code + '\n})(' + api + ')');
}

function validateInput({ prompt, format, images }) {
    if (typeof prompt !== 'string' || !prompt.trim() || prompt.length > 12000 ||
        !['text', 'json'].includes(format) || !Array.isArray(images) || images.length > 3 ||
        images.some(data => typeof data !== 'string' || data.length > 500000 ||
            !/^data:image\/jpeg;base64,[A-Za-z0-9+/]+={0,2}$/.test(data))) {
        throw new Error('Prüfe Anweisung, Format und Bilder.');
    }
    return { instruction: prompt.trim(), format, images };
}

export async function scriptRequest(sender, message) {
    const { tab, documentId, origin } = sender;
    if (sender.id !== chrome.runtime.id || sender.frameId !== 0 || !tab?.active || !documentId ||
        message?.type !== 'userscript-ai' || !Number.isSafeInteger(message.id)) throw new Error(expired);
    const key = keyFor(tab.id, message.id);
    const grant = (await session.get(key))[key];
    if (!grant || grant.documentId !== documentId || grant.origin !== origin || grant.ticket !== message.ticket)
        throw new Error(expired);

    const { device } = await settings();
    if (!device || targetPage(sender.url, device.server)?.origin !== origin) throw new Error(expired);
    const input = validateInput(message);
    const scripts = await synchronize(device);
    const script = scripts.find(item => item.hash === grant.hash && item.id === message.id);
    if (!script || !usesScriptAi(script)) throw new Error(expired);

    async function checkAccess() {
        const current = await chrome.tabs.get(tab.id);
        const page = targetPage(current.url, device.server);
        if (!current.active || !matches(script, page) || (await inspect(tab.id, page)).documentId !== documentId ||
            (await session.get(key))[key]?.ticket !== grant.ticket ||
            (grant.automatic && !approvalFor(script, (await settings()).approvals))) throw new Error(expired);
        await assertConnected(device);
    }
    await checkAccess();
    const response = await request(device, 'run', {
        action: 'userscript-ai', scriptId: script.id, revision: script.revision, origin, consent: true, ...input
    });
    await checkAccess();
    if (input.format === 'text') return response.text;
    const value = JSON.parse(response.text);
    if (!value || Array.isArray(value) || typeof value !== 'object') throw new Error('Die KI hat kein JSON-Objekt geliefert.');
    return value;
}
