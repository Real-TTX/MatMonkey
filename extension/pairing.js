import { serverOrigin, webPage } from './policy.js';

// An action popup can disappear immediately after an input event. Write
// directly to session storage instead of waiting for blur or a timer.
const key = 'pairingDraft';

export function savePairingDraft({ server, name }) {
    return chrome.storage.session.set({ [key]: { server, name } });
}

export async function readPairingDraft() {
    const draft = (await chrome.storage.session.get(key))[key];
    if (typeof draft?.server === 'string' && typeof draft.name === 'string') {
        return { server: draft.server, name: draft.name };
    }
}

export function clearPairingDraft() {
    return chrome.storage.session.remove(key);
}

const automaticServer = 'https://monkey.rltx.de';

export function pairingServer(raw) {
    const url = webPage(raw);
    if (!url || url.pathname !== '/Devices' || url.search !== '?handler=Pair' || url.hash) return null;
    try { return serverOrigin(url.origin); } catch { return null; }
}

export function isPairingPage(sender) {
    return sender.id === chrome.runtime.id && sender.frameId === 0 && sender.tab?.active === true &&
        sender.origin === automaticServer && pairingServer(sender.url) === automaticServer;
}

// Serialized by chrome.scripting for the active tab. Read only the
// marked challenge in the current top-level document, never a URL from its DOM.
function readChallenge(expectedUrl) {
    if (window !== window.top || location.href !== expectedUrl || document.visibilityState !== 'visible') return null;
    return document.querySelector('[data-matmonkey-pair] #pairing-code')?.textContent.trim();
}

export async function pairingFromTab(tab) {
    if (!tab?.active) return null;
    const server = pairingServer(tab.url);
    if (!server) return null;
    try {
        const [frame] = await chrome.scripting.executeScript({
            target: { tabId: tab.id, frameIds: [0] }, world: 'ISOLATED',
            func: readChallenge, args: [tab.url]
        });
        if (frame?.frameId === 0 && validCode(frame.result))
            return { server, code: frame.result, documentId: frame.documentId };
    } catch { /* The tab changed or access was denied. Keep manual pairing available. */ }
    return null;
}

function validCode(code) {
    return typeof code === 'string' && /^[A-Za-z0-9_-]{24}$/.test(code);
}

// Only update the document that supplied this code, even after navigation.
export async function showPaired(tabId, documentId) {
    try {
        await chrome.scripting.executeScript({
            target: { tabId, documentIds: [documentId] }, world: 'ISOLATED',
            func: () => {
                const card = document.querySelector('[data-matmonkey-pair]');
                const hint = card?.querySelector('#pair-hint');
                if (!hint) return;
                card.querySelector('#pair-details')?.remove();
                hint.textContent = 'Dieser Browser ist verbunden.';
            }
        });
    } catch { /* The pairing already succeeded even if the tab closed. */ }
}
