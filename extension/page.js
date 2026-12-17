// chrome.scripting serializes this function. Do not reference extension state here.
function inspectPage(expected, includeText) {
    if (location.origin !== expected.origin || location.pathname !== expected.path) return null;
    if (!includeText) return { context: '' };

    const skip = 'input,textarea,select,script,style,noscript,template,[hidden],[inert],[aria-hidden=true]';
    const selection = document.getSelection();
    const selected = selection && !selection.isCollapsed ? selection.getRangeAt(0) : null;
    const root = document.body;
    if (!root) return { context: '' };

    // Skip form values, editable text, hidden subtrees and subframes. Keep simple
    // CSS hints so the server can propose an effect for an element on this page.
    const tree = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    let context = 'Titel: ' + document.title.slice(0, 300) + (selected ? '\nAuswahl:' : '\nSeiteninhalt:');
    let node;
    let remaining = 12000;
    while ((node = tree.nextNode()) && remaining-- && context.length < 12000) {
        const parent = node.parentElement;
        if (!parent || !node.data.trim() || parent.isContentEditable || parent.closest(skip) ||
            (selected && !selected.intersectsNode(node)) || !parent.checkVisibility({ visibilityProperty: true })) continue;
        const start = node === selected?.startContainer ? selected.startOffset : 0;
        const end = node === selected?.endContainer ? selected.endOffset : node.length;
        const text = node.data.slice(start, end).trim();
        if (!text) continue;
        const safe = /^[a-zA-Z_-][\w-]{0,62}$/;
        const suffix = safe.test(parent.id) ? '#' + parent.id :
            Array.from(parent.classList).filter(name => safe.test(name)).slice(0, 2).map(name => '.' + name).join('');
        context += '\n' + parent.localName + suffix + ': ' + text.slice(0, 12000);
    }
    return { context: context.slice(0, 12000) };
}

export async function inspect(tabId, page, includeText = false) {
    let frame;
    try {
        [frame] = await chrome.scripting.executeScript({
            target: { tabId, frameIds: [0] },
            world: 'ISOLATED',
            func: inspectPage,
            args: [page, includeText]
        });
    } catch {
        throw new Error('Der Browser erlaubt keinen Zugriff auf diese Seite.');
    }
    if (!frame?.documentId || !frame.result) throw new Error('Die Seite hat sich geändert. Bitte erneut öffnen.');
    return { documentId: frame.documentId, context: frame.result.context };
}

export async function canRunScripts() {
    try {
        await chrome.userScripts.getScripts();
        return true;
    } catch {
        return false;
    }
}

export async function execute(tabId, documentId, script) {
    if (!await canRunScripts()) {
        throw new Error('Bitte in den Erweiterungsdetails „Nutzerscripts zulassen“ aktivieren.');
    }
    const [frame] = await chrome.userScripts.execute({
        target: { tabId, documentIds: [documentId] },
        world: 'USER_SCRIPT',
        worldId: 'matmonkey-' + script.id,
        js: [{ code: script.code }]
    });
    if (!frame || frame.error) throw new Error(frame?.error || 'Skript konnte nicht gestartet werden.');
}
