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
