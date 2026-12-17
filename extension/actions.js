import { validateActions } from './tool-schema.js';

// Match the exact field first. For reusable templates a label may be more
// stable than a site's generated id. Ambiguity always needs a manual choice.
export function matchField(fields, target) {
    const direct = fields.find(field => field.target === target);
    if (direct || !target || /^[.#]/.test(target)) return direct;
    const normalize = value => value.toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
    const name = normalize(target);
    if (!name) return;
    const hits = fields.filter(f => normalize(f.label) === name || normalize(f.target) === name);
    if (hits.length) return hits.length === 1 ? hits[0] : undefined;
    const aliases = [
        ['title', 'titel', 'anzeigentitel', 'überschrift', 'headline'],
        ['description', 'beschreibung', 'artikelbeschreibung', 'desc', 'descr'],
        ['price', 'preis', 'verkaufspreis']
    ].find(group => group.includes(name));
    if (!aliases) return;
    const candidates = fields.filter(f =>
        normalize(f.label + ' ' + f.target).split(' ').some(word => aliases.includes(word)));
    if (candidates.length === 1) return candidates[0];
}

// Serialized by chrome.scripting into this extension's isolated world. DOM
// references and previous values never leave this document, even for undo.
function inDocument(page, operation, payload) {
    const samePage = () => window === window.top && location.origin === page.origin && location.pathname === page.path;
    if (!samePage()) return null;
    const state = globalThis[Symbol.for('MatMonkey.tools')] ??= { names: new WeakMap(), sequence: 0 };
    const blocked = '[inert],[hidden],[aria-hidden=true],[aria-disabled=true],[contenteditable],script,style,template';
    const visible = node => node.isConnected && !node.closest(blocked) &&
        node.checkVisibility({ visibilityProperty: true, opacityProperty: true }) && node.getClientRects().length > 0;
    const sensitive = /password|passwort|passcode|secret|captcha|token|one.?time|verification.?code|security.?code|credit.?card|card.?number|kreditkarte|cc-|iban|karten.?nummer|(?:^|[\W_])(?:otp|pin|cvc|cvv|tan|2fa|mfa)(?:$|[\W_])/i;
    function writable(node) {
        // Some mobile forms request the numeric keypad with type=tel for a price.
        const price = node.type === 'tel' && /(?:^|[^a-z])(?:price|preis)(?:$|[^a-z])/i.test([node.id, node.name, node.getAttribute('aria-label')].join(' '));
        return (node instanceof HTMLInputElement && (price || ['text', 'number', 'search'].includes(node.type)) ||
            node instanceof HTMLTextAreaElement || node instanceof HTMLSelectElement && !node.multiple) &&
            !node.readOnly && !node.matches(':disabled,[aria-readonly=true]') && visible(node) &&
            !node.form?.querySelector('input[type=password]') &&
            !sensitive.test([node.id, node.name, node.autocomplete, node.getAttribute('aria-label'), node.placeholder].join(' '));
    }

    // Never use a label's entire textContent. A wrapping label can contain a
    // textarea, a select, hidden explanatory text or other private content.
    function labelText(node) {
        const label = node.labels?.[0] || document.getElementById(node.getAttribute('aria-labelledby') || '');
        let text = '';
        if (label && label !== document.body) {
            const walker = document.createTreeWalker(label, NodeFilter.SHOW_TEXT);
            for (let i = 0; i < 32 && walker.nextNode(); i++) {
                const parent = walker.currentNode.parentElement;
                if (parent && !parent.closest('textarea,select,option,input,button,output') && visible(parent))
                    text += ' ' + walker.currentNode.data.slice(0, 100);
            }
        }
        return (text.trim() || node.getAttribute('aria-label') || node.placeholder || node.name || node.id || '')
            .replace(/\s+/g, ' ').trim().slice(0, 100);
    }

    function fields() {
        const items = [];
        for (const node of document.querySelectorAll('input,textarea,select')) {
            if (!writable(node)) continue;
            const label = labelText(node);
            if (sensitive.test(label)) continue;
            const type = node instanceof HTMLSelectElement ? 'select' : node.type;
            const names = [node.id && '#' + node.id, node.name, label].filter(value =>
                /^[\p{L}\p{M}\p{N}_.#> /\-()€%&+!*?]{1,150}$/u.test(value) && !/^Feld-\d+$/.test(value));
            items.push({ node, label, type, names });
            if (items.length >= 100) break;
        }
        for (const item of items) {
            const name = item.names.find(value => !items.some(other => other !== item && other.names.includes(value)));
            if (!name && !state.names.has(item.node)) state.names.set(item.node, 'Feld-' + ++state.sequence);
            item.target = name || state.names.get(item.node);
            item.label ||= item.target;
        }
        return items;
    }

    if (operation === 'inspect') return fields().map(({ target, label, type }) => ({ target, label, type }));
    if (operation === 'undo') {
        if (!state.last || state.last.id !== payload) return { error: 'Nur die letzte Änderung dieser Seite lässt sich zurücknehmen.' };
        const { changes } = state.last;
        state.last = null;
        let changed = 0;
        for (const restore of changes.reverse()) {
            if (samePage() && restore()) changed++;
        }
        return { changed, skipped: changes.length - changed };
    }
    if (operation !== 'apply') return null;

    function query(target) {
        // No attributes, pseudo-classes, escaping, wildcards or selector lists.
        const parts = target.split(/ *>\s*| +/);
        if (parts.length > 12 || !parts.every(part =>
            /^[.#]?[A-Za-z_][A-Za-z0-9_-]*(?:[.#][A-Za-z_][A-Za-z0-9_-]*)*$/.test(part))) return [];
        const found = [];
        for (const node of document.querySelectorAll(target)) {
            if (node !== document.body && document.body.contains(node) && visible(node)) found.push(node);
            if (found.length > 100) return [];
        }
        return found;
    }

    const changes = [];
    function write(node, value) {
        // Frameworks such as React track instance-level writes. Use the native
        // setter, then announce the edit through the normal form events.
        const owner = node instanceof HTMLInputElement ? HTMLInputElement :
            node instanceof HTMLSelectElement ? HTMLSelectElement : HTMLTextAreaElement;
        const setter = Object.getOwnPropertyDescriptor(owner.prototype, 'value').set;
        setter.call(node, value);
        node.dispatchEvent(new Event('input', { bubbles: true, composed: true }));
        node.dispatchEvent(new Event('change', { bubbles: true }));
    }

    function fill(node, value) {
        if (!value.trim() || !writable(node)) return;
        if (node instanceof HTMLSelectElement) {
            const options = Array.from(node.options).filter(option => !option.matches(':disabled') &&
                (option.value === value || option.label.trim().toLowerCase() === value.trim().toLowerCase()));
            if (options.length !== 1) return;
            value = options[0].value;
            if (!value || Array.from(node.options).filter(option => option.value === value).length !== 1) return;
        } else if (node.type === 'number' || node.type === 'tel') {
            value = value.trim().replace(',', '.');
            if (!/^-?\d+(?:\.\d+)?$/.test(value) || !Number.isFinite(Number(value))) return;
        } else {
            if (node instanceof HTMLInputElement && /[\r\n]/.test(value)) return;
            if (node.maxLength >= 0 && value.length > node.maxLength) return;
        }
        const before = node.value;
        if (before === value) return;
        write(node, value);
        const after = node.value;
        if (before !== after) changes.push(() => {
            if (!writable(node) || node.value !== after) return false;
            write(node, before);
            return node.value === before;
        });
    }

    function decorate(node, hide) {
        const properties = hide ? ['display'] : ['outline-color', 'outline-width', 'outline-style'];
        const read = () => properties.map(key => [key, node.style.getPropertyValue(key), node.style.getPropertyPriority(key)]);
        const before = read();
        node.style.setProperty(hide ? 'display' : 'outline', hide ? 'none' : '3px solid #bd4619', 'important');
        const after = JSON.stringify(read());
        changes.push(() => {
            if (!node.isConnected || JSON.stringify(read()) !== after) return false;
            for (const [key, value, priority] of before) node.style.setProperty(key, value, priority);
            return true;
        });
    }

    function reveal(node, focus) {
        const active = document.activeElement;
        const scroll = [];
        for (let parent = node.parentElement; parent; parent = parent.parentElement) {
            if (parent.scrollHeight > parent.clientHeight || parent.scrollWidth > parent.clientWidth)
                scroll.push({ parent, left: parent.scrollLeft, top: parent.scrollTop });
        }
        if (focus) {
            node.focus({ preventScroll: true });
            if (document.activeElement !== node) return;
        }
        node.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
        for (const pos of scroll) {
            pos.x = pos.parent.scrollLeft;
            pos.y = pos.parent.scrollTop;
        }
        changes.push(() => {
            if (focus && document.activeElement === node) {
                node.blur();
                if (active?.isConnected) active.focus({ preventScroll: true });
            }
            for (const pos of scroll) {
                if (pos.parent.isConnected && pos.parent.scrollLeft === pos.x && pos.parent.scrollTop === pos.y)
                    pos.parent.scrollTo({ left: pos.left, top: pos.top, behavior: 'instant' });
            }
            return true;
        });
    }

    let skipped = 0;
    let controls;
    function targets(target, editable) {
        const matches = query(target);
        if (!editable && matches.length) return matches;
        controls ??= fields();
        const control = controls.find(field => field.target === target);
        if (control) return [control.node];
        const byName = controls.filter(field => field.names.includes(target));
        if (byName.length) return byName.length === 1 ? [byName[0].node] : [];
        return matches.filter(node => controls.some(f => f.node === node));
    }

    for (const { effect, target, value } of payload.actions) {
        const count = changes.length;
        if (samePage() && count < 100) {
            if (effect === 'fill' || effect === 'focus') {
                const candidates = targets(target, true);
                if (candidates.length === 1 && writable(candidates[0])) {
                    if (effect === 'fill') fill(candidates[0], value);
                    else reveal(candidates[0], true);
                }
            } else if (effect === 'highlight' || effect === 'hide') {
                const nodes = targets(target, false);
                if (nodes.length + count <= 100) for (const node of nodes) decorate(node, effect === 'hide');
            } else if (effect === 'scroll') {
                const node = targets(target, false)[0];
                if (node) reveal(node, false);
            }
        }
        if (count === changes.length) skipped++;
    }
    if (changes.length) state.last = { id: payload.id, changes };
    return { changed: changes.length, skipped, undoId: changes.length ? payload.id : null };
}

async function run(tabId, documentId, page, operation, payload) {
    let frame;
    try {
        [frame] = await chrome.scripting.executeScript({
            target: { tabId, documentIds: [documentId] }, world: 'ISOLATED',
            func: inDocument, args: [{ origin: page.origin, path: page.path }, operation, payload]
        });
    } catch { /* Navigation can revoke activeTab access. */ }
    if (!frame?.result || frame.documentId !== documentId)
        throw new Error('Zugriff auf die Seite verloren. Bitte das Werkzeug erneut öffnen.');
    if (frame.result.error) throw new Error(frame.result.error);
    return frame.result;
}

export function inspectFields(tabId, documentId, page) {
    return run(tabId, documentId, page, 'inspect', null);
}

export async function applyActions(tabId, documentId, page, input) {
    const actions = validateActions(input);
    if (actions.some(a => a.effect === 'fill' || a.effect === 'focus')) {
        const fields = await inspectFields(tabId, documentId, page);
        for (const action of actions) {
            if (action.effect === 'fill' || action.effect === 'focus')
                action.target = matchField(fields, action.target)?.target ?? action.target;
        }
    }
    return run(tabId, documentId, page, 'apply', { actions, id: crypto.randomUUID() });
}

export function undoActions(tabId, documentId, page, undoId) {
    return run(tabId, documentId, page, 'undo', undoId);
}
