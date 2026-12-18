// Extension-origin IndexedDB keeps photos out of the website's storage and
// separate from chrome.storage.local, which holds the pairing and approvals.
const limit = 8 * 1024 * 1024;
const store = 'scripts';

async function databaseName(device) {
    const bytes = new TextEncoder().encode(JSON.stringify([device.server, device.token]));
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    return 'matmonkey-' + Array.from(digest, b => b.toString(16).padStart(2, '0')).join('');
}

function open(name) {
    return new Promise((resolve, reject) => {
        const request = indexedDB.open(name, 1);
        request.onupgradeneeded = () => request.result.createObjectStore(store);
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(new Error('Der lokale Skriptspeicher ist nicht verfügbar.'));
    });
}

export async function clearScriptStorage(device) {
    if (!globalThis.indexedDB) return;
    const name = await databaseName(device);
    await new Promise((resolve, reject) => {
        const request = indexedDB.deleteDatabase(name);
        request.onsuccess = resolve;
        request.onerror = () => reject(new Error('Die lokalen Skriptdaten konnten nicht gelöscht werden.'));
    });
}

export function prepareWrite({ version, value }) {
    const json = JSON.stringify(value);
    if (json === undefined || new TextEncoder().encode(json).length > limit)
        throw new Error('Das Skript kann bis zu 8 MiB im Browser speichern. Reduziere die Datenmenge.');
    return { version, json };
}

// The read and the compare-and-set share a transaction. An old tab cannot
// overwrite a newer draft, even if its worker was suspended between edits.
export async function scriptStorage(device, script, update) {
    const key = [script.origin, script.id];
    const db = await open(await databaseName(device));
    try {
        return await new Promise((resolve, reject) => {
            const tx = db.transaction(store, update ? 'readwrite' : 'readonly');
            const records = tx.objectStore(store);
            const request = records.get(key);
            let result;
            tx.onabort = () => reject(new Error('Fehler im lokalen Skriptspeicher. Prüfe den freien Speicherplatz.'));
            tx.oncomplete = () => resolve(result);
            request.onsuccess = () => {
                const saved = request.result;
                const current = saved?.version ?? null;
                if (!update) {
                    result = { version: current, value: saved ? JSON.parse(saved.json) : null };
                    return;
                }
                if (update.version !== current) {
                    reject(new Error('Ein anderer Tab hat die Daten geändert. Lade die Seite neu, bevor du weiterarbeitest.'));
                    return;
                }
                const version = update.json === 'null' ? null : crypto.randomUUID();
                if (version) records.put({ version, json: update.json }, key);
                else records.delete(key);
                result = { version };
            };
        });
    } finally {
        db.close();
    }
}
