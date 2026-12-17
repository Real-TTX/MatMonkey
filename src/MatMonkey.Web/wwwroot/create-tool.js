'use strict';

const builder = document.getElementById('create-tool');
const generating = document.getElementById('generating');
const preview = document.getElementById('tool-preview');
if (preview) {
    preview.scrollIntoView({ block: 'nearest' });
    builder.addEventListener('input', () => { preview.hidden = true; });
}

// Wait for MatUi validation before locking the form against duplicate paid requests.
window.addEventListener('submit', event => {
    if (event.target !== builder || event.defaultPrevented) return;
    if (builder.inert) {
        event.preventDefault();
        return;
    }
    if (event.submitter?.id === 'generate') {
        builder.inert = true;
        generating.hidden = false;
        generating.scrollIntoView({ block: 'nearest' });
    }
});
window.addEventListener('pageshow', () => {
    builder.inert = false;
    generating.hidden = true;
});
