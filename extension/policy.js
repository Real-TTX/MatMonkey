// Only origins cross the API boundary. Chrome host patterns do not distinguish ports.
export function webPage(raw) {
    const url = URL.parse(raw);
    if (!url || !['https:', 'http:'].includes(url.protocol) || url.username || url.password ||
        url.hostname.includes('*')) return null;
    return url;
}

export function serverOrigin(raw) {
    const url = webPage(raw);
    if (!url || url.href !== url.origin + '/' ||
        (url.protocol !== 'https:' && !['localhost', '127.0.0.1', '[::1]'].includes(url.hostname))) {
        throw new Error('Bitte die HTTPS-Adresse ohne Pfad angeben. HTTP ist nur lokal möglich.');
    }
    return url.origin;
}

export function hostPattern(origin) {
    const url = webPage(origin);
    if (!url || url.origin !== origin) throw new Error('Ungültige Website.');
    return url.protocol + '//' + url.hostname + '/*';
}

export function targetPage(raw, server) {
    const url = webPage(raw);
    if (!url || url.origin === server || url.hostname === 'chromewebstore.google.com' ||
        url.hostname === 'microsoftedge.microsoft.com') return null;
    return { origin: url.origin, path: url.pathname };
}

export function matches(script, page) {
    return !!page && script.origin === page.origin && page.path.startsWith(script.path);
}

export async function review(script) {
    const { id, revision, name, origin, path, kind, trigger, code, allowContext } = script;
    if (!Number.isSafeInteger(id) || id < 1 || typeof name !== 'string' ||
        !webPage(origin) || webPage(origin).origin !== origin ||
        typeof path !== 'string' || !path.startsWith('/') || /[?#*\\]/.test(path) || !['js', 'ai', 'tool'].includes(kind) ||
        (kind === 'tool' && (trigger !== 'manual' || code?.length > 40000)) ||
        ((kind === 'tool' || usesScriptAi(script) || usesScriptStorage(script)) && (!Number.isSafeInteger(revision) || revision < 1)) ||
        !['manual', 'load'].includes(trigger) || typeof code !== 'string' || !code.trim() ||
        typeof allowContext !== 'boolean') throw new Error('Ungültiges Skript vom Server.');
    const data = JSON.stringify([id, revision, name, origin, path, kind, trigger, code, allowContext]);
    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(data));
    const hash = Array.from(new Uint8Array(digest), b => b.toString(16).padStart(2, '0')).join('');
    // Keep literal dot segments non-matching instead of expanding a scope like /docs/../ to /.
    const prefix = /\/(?:\.|%2e){1,2}(?:\/|$)/i.test(path) ? path : new URL(origin + path).pathname;
    return { id, revision, name, origin, path: prefix, kind, trigger, code, allowContext, hash };
}

export function usesScriptAi(script) {
    return script.kind === 'js' && /^[ \t]*\/\/[ \t]*@grant[ \t]+MatMonkey\.ai[ \t]*$/m.test(script.code);
}

export function usesScriptStorage(script) {
    return script.kind === 'js' && /^[ \t]*\/\/[ \t]*@grant[ \t]+MatMonkey\.storage[ \t]*$/m.test(script.code);
}

export function approvalFor(script, approvals) {
    const launcher = script.kind === 'tool' && script.trigger === 'manual';
    if (!launcher && script.trigger !== 'load') return undefined;
    return approvals.find(a => a.id === script.id && a.hash === script.hash && a.origin === script.origin &&
        (a.launcher === true) === launcher && (!launcher || a.path === script.path) &&
        (!usesScriptAi(script) || a.scriptAi === true) && (!usesScriptStorage(script) || a.scriptStorage === true));
}

export function aiInput(page, script, options) {
    if (!page || (script && (script.kind !== 'ai' || !matches(script, page)))) {
        throw new Error('Die Aktion passt nicht zu dieser Seite.');
    }
    const consent = options.consent === true && (!script || script.allowContext);
    const instruction = script ? '' : options.instruction?.trim();
    if (!script && (!instruction || instruction.length > 2000)) {
        throw new Error('Bitte eine Anweisung mit maximal 2.000 Zeichen eingeben.');
    }
    return {
        scriptId: script?.id,
        revision: script?.revision,
        action: !script && ['script', 'userscript'].includes(options.action) ? options.action : 'text',
        instruction,
        origin: page.origin,
        consent,
        context: consent ? options.context?.slice(0, 12000) : undefined
    };
}

export function trustedEditUrl(link, server, reviewChanges = false) {
    const url = link && webPage(link);
    const path = reviewChanges ? '/scripts/review' : '/scripts/edit';
    if (url && url.origin === server && url.pathname.toLowerCase() === path) return url.href;
    return null;
}
