import { validateActions } from './tool-schema.js';

export function planInput({ origin, mode, instruction, shareFields, structure, shareText, context, shareCode, script }) {
    if (!['create', 'once', 'userscript', 'userscript-edit'].includes(mode) || !instruction.trim() || instruction.length > 6000) {
        throw new Error('Gib einen Auftrag mit bis zu 6.000 Zeichen ein.');
    }
    const shared = [shareFields === true && structure, shareText === true && context].filter(Boolean).join('\n\n');
    if (shared.length > 12000) throw new Error('Kürze die freigegebenen Angaben auf insgesamt 12.000 Zeichen.');
    const request = { action: mode, origin, instruction: instruction.trim(), consent: !!shared, context: shared || undefined };
    if (mode === 'userscript-edit') {
        if (script?.kind !== 'js' || script.origin !== origin || !Number.isSafeInteger(script.revision) || script.revision < 1)
            throw new Error('Das Skript gehört nicht zu dieser Seite oder wurde geändert.');
        if (shareCode !== true) throw new Error('Gib zuerst den Quelltext für die Bearbeitung frei.');
        return { ...request, scriptId: script.id, revision: script.revision, consent: true };
    }
    return request;
}

export function assistInput(script, tool, { consent, instruction, values, images }) {
    if (consent !== true) throw new Error('Gib deine Eingaben vor dem Senden frei.');
    const selected = Object.fromEntries(tool.fields.map(({ key }) => [key, values[key] || '']));
    const entries = Object.values(selected);
    if (entries.some(value => value.length > 3000) || entries.join('').length > 32000) {
        throw new Error('Kürze die Angaben auf 3.000 Zeichen je Feld und insgesamt 32.000 Zeichen.');
    }
    return {
        action: 'assist', scriptId: script.id, revision: script.revision, origin: script.origin,
        consent, instruction: instruction.trim(), values: selected, images
    };
}

// Keep the editable form free of the suffix so applying it twice never appends it twice.
export function resolveSteps(rows, values, suffixField, suffix) {
    const actions = rows.filter(row => row.enabled).map(({ step, target, literal }) => {
        const { effect, field } = step;
        if (effect !== 'fill') return { effect, target };
        let value = field ? values[field] : literal;
        if (field && field === suffixField && suffix.trim() && value.trim() && !value.trimEnd().endsWith(suffix.trim())) {
            value = value.trimEnd() + '\n\n' + suffix.trim();
        }
        return { effect, target, value };
    }).filter(action => action.effect !== 'fill' || action.value.trim());
    if (!actions.length) throw new Error('Wähle mindestens eine Aktion mit einem Wert oder Ziel aus.');
    return validateActions(actions);
}

export async function encodePhotos(files) {
    if (files.length > 3) throw new Error('Wähle bis zu drei Bilder aus.');
    const images = [];
    for (const file of files) {
        if (file.size > 16 * 1024 * 1024 || !['image/jpeg', 'image/png', 'image/webp'].includes(file.type)) {
            throw new Error('Wähle JPEG-, PNG- oder WebP-Bilder mit maximal 16 MB je Datei.');
        }
        // Encode only the pixels. Lower the quality or scale further for noisy photos.
        const bitmap = await createImageBitmap(file).catch(() => null);
        if (!bitmap) throw new Error('Ein Bild konnte nicht geöffnet werden. Prüfe das Dateiformat.');
        try {
            const canvas = document.createElement('canvas');
            const context = canvas.getContext('2d', { alpha: false });
            let image;
            for (const [edge, quality] of [[1440, .85], [1280, .74], [1024, .67], [768, .58], [512, .5]]) {
                const scale = Math.min(1, edge / Math.max(bitmap.width, bitmap.height));
                canvas.width = Math.max(1, Math.round(bitmap.width * scale));
                canvas.height = Math.max(1, Math.round(bitmap.height * scale));
                context.fillStyle = 'white';
                context.fillRect(0, 0, canvas.width, canvas.height);
                context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
                const data = canvas.toDataURL('image/jpeg', quality);
                if (data.startsWith('data:image/jpeg;base64,') && data.length <= 500000) {
                    image = data;
                    break;
                }
            }
            if (!image) throw new Error('Ein Bild ist nach dem Verkleinern zu groß.');
            images.push(image);
        } finally {
            bitmap.close();
        }
    }
    return images;
}
