import { approvalFor, hostPattern, matches, targetPage } from './policy.js';
import { inspect } from './page.js';
import { settings, synchronize, updateApprovals } from './connection.js';
import { renderLaunchers } from './launcher.js';

const changed = 'Die Erweiterung ist nicht mehr für diese Seite freigegeben. Öffne MatMonkey erneut.';

export async function pinTool({ tabId, page, hash }) {
    // Request immediately during the popup's click gesture. The native prompt
    // can close the toolbar popup, so finish the operation in the worker.
    const origins = [hostPattern(page.origin)];
    if (!await chrome.permissions.request({ origins })) throw new Error('Zugriff nicht erteilt.');
    const { device } = await settings();
    if (!device) throw new Error('Bitte das Gerät neu verbinden.');
    const scripts = await synchronize(device);
    const tab = await chrome.tabs.get(tabId);
    const current = targetPage(tab.url, device.server);
    const tool = scripts.find(item => item.kind === 'tool' && item.hash === hash && matches(item, current));
    if (!tool || !tab.active || current.origin !== page.origin || current.path !== page.path ||
        !await chrome.permissions.contains({ origins })) throw new Error(changed);
    await inspect(tabId, current);
    const { id, name, origin, path } = tool;
    await updateApprovals(device, previous => [
        ...previous.filter(a => a.id !== id), { id, hash, name, origin, path, launcher: true }
    ]);
}

export async function openLauncher(sender, hash, openDialog) {
    // Never use tab IDs, pages or dialog modes supplied by a content script.
    if (sender.id !== chrome.runtime.id || sender.frameId !== 0 || !sender.documentId ||
        !sender.tab?.active || typeof hash !== 'string') throw new Error(changed);
    const { device, approvals } = await settings();
    if (!device) throw new Error(changed);
    // On history.pushState the sender's document URL can keep the original
    // path. Use the tab's current path and still require the same origin and document.
    const page = targetPage(sender.tab.url, device.server);
    if (!page || page.origin !== sender.origin || targetPage(sender.url, device.server)?.origin !== page.origin ||
        !approvals.some(a => a.launcher && a.hash === hash && matches(a, page)) ||
        !await chrome.permissions.contains({ origins: [hostPattern(page.origin)] })) throw new Error(changed);

    const scripts = await synchronize(device);
    const tool = scripts.find(item => item.kind === 'tool' && item.hash === hash && matches(item, page));
    if (!tool || !approvalFor(tool, (await settings()).approvals)) throw new Error(changed);
    const tab = await chrome.tabs.get(sender.tab.id);
    const current = targetPage(tab.url, device.server);
    if (!tab.active || current?.origin !== page.origin || current.path !== page.path ||
        (await inspect(tab.id, page)).documentId !== sender.documentId) throw new Error(changed);
    await openDialog(device, tab.id, page, sender.documentId, 'saved', tool.hash);
}

export async function displayButtons(tab, page, documentId, approvals) {
    const tools = approvals.filter(a => a.launcher && matches(a, page));
    if (!tools.length) {
        await chrome.tabs.sendMessage(tab.id, { type: 'remove-launchers' }, { frameId: 0 }).catch(() => {});
        return;
    }
    const id = documentId || (await inspect(tab.id, page)).documentId;
    await renderLaunchers(tab.id, id, page, tools);
}

// Reconcile existing documents on pin, unpin, sync, revocation and disconnect.
// A revoked host can already be missing from tab.url, but its old isolated
// content script can still receive a cleanup message.
export async function buttonsChanged({ oldValue = [], newValue = [] }) {
    const before = new Map(oldValue.filter(a => a.launcher).map(a => [a.hash, a.origin]));
    const after = new Map(newValue.filter(a => a.launcher).map(a => [a.hash, a.origin]));
    const origins = new Set();
    for (const [hash, origin] of before) if (!after.has(hash)) origins.add(origin);
    for (const [hash, origin] of after) if (!before.has(hash)) origins.add(origin);
    if (!origins.size) return;
    const revoked = [...origins].some(origin => !newValue.some(a => a.origin === origin));
    const tabs = await chrome.tabs.query({});
    const { device, approvals } = await settings();
    await Promise.allSettled(tabs.map(tab => {
        const page = targetPage(tab.url, device?.server);
        if ((!tab.url && revoked) || origins.has(page?.origin))
            return displayButtons(tab, page, undefined, approvals);
    }));
}
