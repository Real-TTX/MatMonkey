// Validate both synchronized tools and one-off plans before showing them. A
// tool is data only. Even a compromised server cannot add new operations here.
const unsafe = /<[/!a-z][^>]*>|(?:javascript|vbscript|data|https?|file):|www\.|[\u0000-\u0008\u000B\u000C\u000E-\u001F]|(?:document|window|location|console|globalThis)\.|(?:eval|alert|fetch|setTimeout|setInterval)\s*\(|function\s*\w*\s*\(|=>/i;
const effects = ['fill', 'hide', 'highlight', 'scroll', 'focus'];

function requireValid(condition) {
    if (!condition) throw new Error('Das Werkzeug enthält ungültige Felder oder Aktionen.');
}

function object(value, keys) {
    requireValid(value && typeof value === 'object' && !Array.isArray(value) &&
        Object.keys(value).every(key => keys.includes(key)));
}

function text(value = '', max = 3000) {
    requireValid(typeof value === 'string' && value.length <= max && !unsafe.test(value));
    return value;
}

function title(value, max = 80) {
    const result = text(value, max);
    requireValid(result.trim() && !/\p{Cc}/u.test(result));
    return result.trim();
}

function targetName(value) {
    const result = title(value, 150);
    requireValid(/^[\p{L}\p{M}\p{N}_.#> /\-()€%&+!*?]+$/u.test(result));
    return result;
}

export function parseTool(input) {
    let tool = input;
    if (typeof input === 'string') {
        requireValid(input.length <= 40000);
        try { tool = JSON.parse(input); }
        catch { throw new Error('Das Werkzeug enthält ungültiges JSON.'); }
    }
    object(tool, ['name', 'instruction', 'fields', 'suffix', 'suffixField', 'steps']);
    const { fields = [], steps = [] } = tool;
    requireValid(Array.isArray(fields) && fields.length <= 16 &&
        Array.isArray(steps) && steps.length <= 24 && fields.length + steps.length > 0);

    const keys = new Set();
    const inputs = fields.map(field => {
        object(field, ['key', 'label', 'type', 'value']);
        const { key, type } = field;
        requireValid(typeof key === 'string' && /^[a-zA-Z][a-zA-Z0-9_]{0,31}$/.test(key) &&
            !['constructor', 'prototype', '__proto__'].includes(key) && !keys.has(key));
        keys.add(key);
        requireValid(['text', 'textarea', 'number'].includes(type));
        const value = text(field.value);
        if (type === 'number' && value) requireValid(/^-?[0-9]+([.,][0-9]+)?$/.test(value.trim()));
        return { key, label: title(field.label), type, value };
    });
    const suffix = text(tool.suffix, 2000);
    const suffixField = text(tool.suffixField, 32);
    requireValid((!suffix && !suffixField) || inputs.some(item => item.key === suffixField && item.type !== 'number'));
    const actions = steps.map(step => {
        object(step, ['effect', 'target', 'field', 'value']);
        const { effect } = step;
        const field = text(step.field, 32);
        const value = text(step.value);
        requireValid(effects.includes(effect));
        requireValid(effect === 'fill'
            ? (field ? keys.has(field) && !value : !!value.trim())
            : !field && !value);
        return { effect, target: targetName(step.target), field, value };
    });
    const validated = {
        name: title(tool.name), instruction: text(tool.instruction, 2000),
        fields: inputs, suffix, suffixField, steps: actions
    };
    requireValid(JSON.stringify(validated).length <= 40000);
    return validated;
}

// Validate again after resolving field references and applying any user edits.
export function validateActions(actions) {
    requireValid(Array.isArray(actions) && actions.length && actions.length <= 24);
    return actions.map(action => {
        object(action, ['effect', 'target', 'value']);
        const { effect } = action;
        const value = text(action.value, 5100);
        requireValid(effects.includes(effect) && (effect === 'fill' || !value));
        return { effect, target: targetName(action.target), value };
    });
}
