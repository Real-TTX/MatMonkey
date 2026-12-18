import { aiInput, approvalFor, hostPattern, matches, targetPage, trustedEditUrl, usesScriptAi, usesScriptStorage } from './policy.js';
import { assertConnected, checkPermissions, disconnect, pair, releaseUnused, request, scheduleSync, settings, synchronize, updateApprovals } from './connection.js';
import { canRunScripts, inspect } from './page.js';
import { execute, forgetTab, scriptRequest } from './userscript.js';
import { isPairingPage } from './pairing.js';
import { buttonsChanged, displayButtons, openLauncher, pinTool } from './website-buttons.js';

const resultsKey = tabId => 'results-' + tabId;
const session = chrome.storage.session;

async function state(tabId) {
    const { device } = await settings();
    if (!device) return {};
    let scripts = [], error;
    try {
        scripts = await synchronize(device);
    } catch (reason) {
        error = reason.message;
    }
    const current = await settings();
    if (device.token !== current.device?.token) return { error };
    const tab = await chrome.tabs.get(tabId);
    const page = targetPage(tab.url, device.server);
    const key = resultsKey(tabId);
    const last = (await session.get(key))[key];
    return {
        server: device.server, name: device.name, page, error,
        lastSync: current.lastSync, canRun: await canRunScripts(),
        scripts: scripts.filter(script => matches(script, page)).map(script => ({
            ...script, approval: approvalFor(script, current.approvals)
        })),
        approvals: current.approvals,
        results: last && matches(last, page) && last.path === page.path ? last.items : []
    };
}

async function runAi(device, page, script, options, preview) {
    const result = await request(device, preview ? 'preview' : 'run', aiInput(page, script, options));
    await assertConnected(device);
    if (preview) return { prompt: result.prompt };
    return { text: result.text, editUrl: trustedEditUrl(result.editUrl, device.server) };
}

async function openDialog(device, tabId, page, documentId, mode, hash) {
    const ticket = crypto.randomUUID();
    const key = 'dialog-' + ticket;
    // Hand the new window a single-use reference, never a URL containing
    // page data or access keys.
    await session.set({ [key]: { tabId, page, documentId, mode, hash, expires: Date.now() + 30000 } });
    try {
        await assertConnected(device);
        await chrome.windows.create({
            url: chrome.runtime.getURL('tool.html#' + ticket), type: 'popup', width: 780, height: 840
        });
    } catch (error) {
        await session.remove(key);
        throw error;
    }
}

async function handle(message) {
    const { type, tabId, page } = message;
    if (type === 'pair') return pair(message);
    if (type === 'state') return state(tabId);
    if (type === 'pin') return pinTool(message);
    // Keep the click gesture and finish even if the native prompt closes the popup.
    if (type === 'approve' && !await chrome.permissions.request({ origins: [hostPattern(page.origin)] }))
        throw new Error('Zugriff nicht erteilt.');
    const { device } = await settings();
    if (!device) throw new Error('Bitte das Gerät neu verbinden.');
    if (type === 'disconnect') return disconnect(device);
    if (type === 'stop') return updateApprovals(device, approvals => approvals.filter(a => a.id !== message.id));

    const tab = await chrome.tabs.get(tabId);
    const current = targetPage(tab.url, device.server);
    if (!tab.active || !current || current.origin !== page?.origin || current.path !== page.path) {
        throw new Error('Die Seite hat sich geändert. Bitte erneut öffnen.');
    }
    if (type === 'context') return (await inspect(tabId, page, true)).context;
    if (type === 'dialog' && ['once', 'create', 'saved', 'userscript', 'userscript-edit'].includes(message.mode)) {
        const { documentId } = await inspect(tabId, page);
        return openDialog(device, tabId, page, documentId, message.mode, message.hash);
    }

    let script;
    if (message.hash) {
        script = (await synchronize(device)).find(candidate => candidate.hash === message.hash && matches(candidate, page));
        if (!script) throw new Error('Das Skript wurde geändert oder deaktiviert. Bitte synchronisieren.');
    }
    if (type === 'approve' && script?.trigger === 'load') {
        if (!await chrome.permissions.contains({ origins: [hostPattern(page.origin)] })) {
            throw new Error('Die Freigabe der Website fehlt.');
        }
        const { id, hash, name, origin } = script;
        const consent = script.kind === 'ai' && script.allowContext && message.consent === true;
        const scriptAi = usesScriptAi(script);
        const scriptStorage = usesScriptStorage(script);
        if ((scriptAi || scriptStorage) && message.granted !== true) throw new Error('Bestätige die angeforderten Zugriffe.');
        const { documentId } = await inspect(tabId, page);
        if (script.kind === 'js' && !await canRunScripts())
            throw new Error('Bitte in den Erweiterungsdetails „Nutzerscripts zulassen“ aktivieren.');
        await updateApprovals(device, previous => [...previous.filter(a => a.id !== id), { id, hash, name, origin, consent, scriptAi, scriptStorage }]);
        if (script.kind === 'js') {
            try {
                await execute(tabId, documentId, script, device, message.granted, true);
            } catch (error) {
                await updateApprovals(device, previous => previous.filter(item => item.hash !== hash));
                throw error;
            }
        }
        return;
    }
    if (type === 'execute' && script?.kind === 'js') {
        const { documentId } = await inspect(tabId, page);
        await assertConnected(device);
        const automatic = !!approvalFor(script, (await settings()).approvals);
        await execute(tabId, documentId, script, device, message.granted, automatic);
        return;
    }
    if (type === 'run' || type === 'preview') return runAi(device, page, script, message, type === 'preview');
    throw new Error('Unbekannte Aktion.');
}

async function offerPairing(tab) {
    if ((await settings()).device) return 'connected';
    const current = await chrome.tabs.get(tab.id);
    if (!current.active || current.windowId !== tab.windowId || !(await chrome.windows.get(tab.windowId)).focused)
        return 'manual';
    await chrome.action.openPopup({ windowId: tab.windowId });
    return 'opened';
}

chrome.runtime.onUserScriptMessage?.addListener((message, sender, reply) => {
    scriptRequest(sender, message).then(value => reply({ value }), error => reply({ error: error.message }));
    return true;
});

chrome.runtime.onMessage.addListener((message, sender, reply) => {
    if (message?.type === 'open-launcher') {
        openLauncher(sender, message.hash, openDialog).then(() => reply({ value: true }), error => reply({ error: error.message }));
        return true;
    }
    if (message?.type === 'offer-pairing' && isPairingPage(sender)) {
        offerPairing(sender.tab).then(reply, () => reply('manual'));
        return true;
    }
    if (sender.id !== chrome.runtime.id || sender.url !== chrome.runtime.getURL('popup.html')) return false;
    handle(message).then(value => reply({ value }), async error => {
        // The native permission dialog runs before fetching the approved revision.
        // A failed sync must not leave the new site grant behind.
        if (message.type === 'approve' || message.type === 'pin')
            await releaseUnused([message.page.origin]).catch(() => {});
        reply({ error: error.message });
    });
    return true;
});

async function onLoad(tab, buttonsOnly = false) {
    const { device, approvals } = await settings();
    if (!device) return;
    const page = targetPage(tab.url, device.server);
    if (!page || !approvals.some(a => a.origin === page.origin)) return;

    const hasButtons = approvals.some(a => a.launcher && a.origin === page.origin);
    if (buttonsOnly && !hasButtons) return;
    if (buttonsOnly && !approvals.some(a => a.launcher && matches(a, page))) {
        return displayButtons(tab, page, undefined, []);
    }
    const items = [];
    let documentId;
    try {
        // Refresh before every automatic run. A revoked device, changed code or
        // loss of connectivity must not fall back to executing a cached script.
        documentId = (await inspect(tab.id, page)).documentId;
        const scripts = await synchronize(device);
        if (hasButtons) await displayButtons(tab, page, documentId, (await settings()).approvals).catch(() => {});
        if (buttonsOnly) return;
        for (const script of scripts) {
            if (script.kind === 'tool' || script.trigger !== 'load' || !matches(script, page)) continue;
            const approval = approvalFor(script, (await settings()).approvals);
            if (!approval) continue;
            const { name } = script;
            try {
                const frame = await inspect(tab.id, page, approval.consent);
                if (frame.documentId !== documentId) return;
                await assertConnected(device);
                if (script.kind === 'js') {
                    await execute(tab.id, documentId, script, device, approval.scriptAi || approval.scriptStorage, true);
                    items.push({ name, text: 'Ausgeführt' });
                } else {
                    const { text } = await runAi(device, page, script, {
                        context: frame.context, consent: approval.consent
                    });
                    items.push({ name, text });
                }
            } catch (error) {
                items.push({ name, error: error.message });
            }
        }
    } catch (error) {
        items.push({ name: 'Synchronisierung', error: error.message });
    }
    if (!items.length || !documentId || device.token !== (await settings()).device?.token) return;
    if ((await inspect(tab.id, page)).documentId !== documentId) return;
    await session.set({ [resultsKey(tab.id)]: { ...page, items } });
    await chrome.action.setBadgeText({ tabId: tab.id, text: items.some(item => item.error) ? '!' : String(items.length) });
}

chrome.tabs.onUpdated.addListener((tabId, change, tab) => {
    if (change.status === 'loading') {
        session.remove(resultsKey(tabId));
        chrome.action.setBadgeText({ tabId, text: '' }).catch(() => {});
    }
    if (change.status === 'complete' && tab.url) {
        onLoad(tab).catch(() => {}); // Navigation or closing the tab can invalidate the final document check.
    } else if (change.url && tab.status === 'complete') {
        onLoad(tab, true).catch(() => {}); // Same-document navigation must never repeat automatic actions.
    }
});
chrome.storage.onChanged.addListener((changes, area) => {
    if (area === 'local' && changes.approvals) buttonsChanged(changes.approvals).catch(() => {});
});
chrome.tabs.onRemoved.addListener(tabId => {
    session.remove(resultsKey(tabId));
    forgetTab(tabId).catch(() => {});
});
chrome.permissions.onRemoved.addListener(() => checkPermissions());
chrome.runtime.onStartup.addListener(() => scheduleSync());
chrome.runtime.onInstalled.addListener(() => scheduleSync());
chrome.alarms.onAlarm.addListener(async () => {
    const { device } = await settings();
    if (device) await synchronize(device).catch(() => {}); // Opening the popup retries and presents errors.
});
