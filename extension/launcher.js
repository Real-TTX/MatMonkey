// This function is serialized into the extension's isolated world. Keep the
// live controls there rather than looking them up in an untrusted page DOM.
function mountLaunchers(page, tools) {
    const here = () => window === window.top && location.origin === page.origin && location.pathname === page.path;
    if (!here()) return false;
    const key = Symbol.for('MatMonkey.launcher');
    const previous = globalThis[key];
    const signature = JSON.stringify([page, tools]);
    if (previous?.host.isConnected && previous.signature === signature) return true;
    previous?.remove();
    if (!tools.length) return true;

    const host = document.createElement('div');
    host.setAttribute('data-matmonkey-launcher', '');
    host.lang = 'de';
    const root = host.attachShadow({ mode: 'closed' });
    const css = new CSSStyleSheet();
    css.replaceSync(`
        :host {
            all: initial !important;
            display: block !important;
            position: fixed !important;
            z-index: 2147483647 !important;
            right: max(14px, env(safe-area-inset-right)) !important;
            bottom: max(14px, env(safe-area-inset-bottom)) !important;
            max-width: min(320px, 90vw) !important;
            direction: ltr !important;
        }
        * { box-sizing: border-box }
        [hidden] { display: none !important }
        section {
            display: flex; align-items: flex-start; overflow: hidden;
            background: #2f211e; color: white; border: 1px solid #ffffff47; border-radius: 17px;
            box-shadow: 0 2px 6px #16090324, 0 8px 26px #1609032b;
            font: 600 14px/1.35 system-ui, sans-serif;
        }
        #tools { min-width: 0; max-height: min(240px, 45dvh); overflow: auto; overscroll-behavior: contain }
        button {
            display: flex; align-items: center; gap: 10px; min-height: 44px;
            border: 0; font: inherit; color: inherit; background: transparent;
            cursor: pointer; touch-action: manipulation;
        }
        button:hover { background: #ffffff17 }
        button:focus-visible { outline: 3px solid #ffbd89; outline-offset: -4px; border-radius: 12px }
        #tools button { width: 100%; padding: 9px 14px 9px 10px; text-align: left }
        #tools button + button { border-top: 1px solid #ffffff29 }
        #tools[aria-busy=true] button { opacity: .7; cursor: progress }
        small { display: block; color: #ffbc89; font: 600 11px/1.5 system-ui, sans-serif }
        bdi { display: block; overflow-wrap: anywhere }
        svg { flex: none; width: 34px; height: 34px }
        .toggle { flex: none; align-self: stretch; justify-content: center; width: 44px; padding: 0 }
        .toggle[aria-expanded=true] { border-left: 1px solid #ffffff29 }
        .toggle[aria-expanded=true]::before { content: ''; width: 13px; border-top: 2px solid currentColor }
        .toggle[aria-expanded=true] svg { display: none }
        [role=status]:not(:empty) {
            background: #fff3e6; border: 1px solid #bd4619; border-radius: 12px;
            color: #702a12; padding: 10px; margin-bottom: 6px; overflow-wrap: anywhere;
            font: 500 13px/1.4 system-ui, sans-serif;
        }
    `);
    root.adoptedStyleSheets = [css];

    function add(parent, tag, text) {
        const element = document.createElement(tag);
        if (tag === 'button') element.type = 'button';
        if (text) element.textContent = text;
        parent.append(element);
        return element;
    }

    // The local MatMonkey mark works even on pages that block external images.
    function mark(parent) {
        const ns = 'http://www.w3.org/2000/svg';
        const svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 128 128');
        svg.setAttribute('aria-hidden', 'true');
        for (const [fill, d] of [
            ['#bd4619', 'M34 1H94Q127 1 127 34V94Q127 127 94 127H34Q1 127 1 94V34Q1 1 34 1Z'],
            ['#381e18', 'M22 51Q29 28 58 22L52 12Q70 12 78 24Q101 29 106 51C129 51 129 85 104 85C94 129 34 129 24 85C0 85 0 51 22 51Z'],
            ['#ffb571', 'M23 59a9 9 0 1 0 .1 0M105 59a9 9 0 1 0 .1 0'],
            ['#fff0d6', 'M64 49C86 22 113 54 93 76Q101 103 64 106Q27 103 35 76C15 54 42 22 64 49Z'],
            ['#381e18', 'M51 53L37 64L51 75V67L47 64L51 61ZM77 53L91 64L77 75V67L81 64L77 61ZM49 85Q64 94 79 85V91Q64 102 49 91Z'],
            ['#bd4619', 'M66 51H72L62 76H56Z']
        ]) {
            const path = document.createElementNS(ns, 'path');
            path.setAttribute('fill', fill);
            path.setAttribute('d', d);
            svg.append(path);
        }
        parent.append(svg);
    }

    const status = add(root, 'div');
    status.setAttribute('role', 'status');
    const panel = add(root, 'section');
    panel.setAttribute('aria-label', 'MatMonkey');
    const list = add(panel, 'div');
    list.id = 'tools';
    const toggle = add(panel, 'button');
    toggle.className = 'toggle';
    toggle.setAttribute('aria-controls', list.id);
    mark(toggle);
    function collapse(hidden) {
        list.hidden = hidden;
        toggle.title = hidden ? 'MatMonkey öffnen' : 'MatMonkey minimieren';
        toggle.setAttribute('aria-label', toggle.title);
        toggle.setAttribute('aria-expanded', String(!hidden));
        if (hidden) status.textContent = '';
    }
    collapse(previous?.list.hidden ?? false);
    toggle.onclick = () => collapse(!list.hidden);
    panel.onkeydown = event => {
        if (event.key !== 'Escape' || list.hidden) return;
        event.stopPropagation();
        collapse(true);
        toggle.focus();
    };

    let pending = false;
    for (const { name, hash } of tools) {
        const button = add(list, 'button');
        button.title = name + ' öffnen';
        mark(button);
        const label = add(button, 'span');
        add(label, 'small', 'MatMonkey');
        add(label, 'bdi', name);
        button.onclick = async event => {
            if (!event.isTrusted || pending || !host.isConnected || document.visibilityState !== 'visible') return;
            event.stopPropagation();
            if (!here()) {
                status.textContent = 'Die Seite hat sich geändert. Öffne MatMonkey erneut.';
                return;
            }
            pending = true;
            list.setAttribute('aria-busy', 'true');
            status.textContent = '';
            try {
                const reply = await chrome.runtime.sendMessage({ type: 'open-launcher', hash });
                if (!reply) throw new Error();
                if (reply.error && !list.hidden) status.textContent = reply.error;
            } catch {
                if (!list.hidden) status.textContent = 'MatMonkey ist nicht erreichbar. Lade die Seite neu.';
            } finally {
                list.setAttribute('aria-busy', 'false');
                pending = false;
            }
        };
    }

    function receive(message, sender) {
        if (sender.id === chrome.runtime.id && message?.type === 'remove-launchers') remove();
    }
    function remove() {
        host.remove();
        chrome.runtime.onMessage.removeListener(receive);
        delete globalThis[key];
    }
    globalThis[key] = { host, list, signature, remove };
    chrome.runtime.onMessage.addListener(receive);
    document.documentElement.append(host);
    return true;
}

export async function renderLaunchers(tabId, documentId, page, tools) {
    const [frame] = await chrome.scripting.executeScript({
        target: { tabId, documentIds: [documentId] }, world: 'ISOLATED',
        func: mountLaunchers,
        args: [{ origin: page.origin, path: page.path }, tools.map(({ name, hash }) => ({ name, hash }))]
    });
    return frame?.result === true;
}
