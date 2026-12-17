(() => {
    const form = document.getElementById("ai-profile");
    const provider = form.elements.Provider;
    const address = form.elements.Address;
    const model = form.elements.ModelName;
    const list = document.getElementById("models");
    const picker = document.getElementById("model-picker");
    const load = document.getElementById("load-models");
    const connect = document.getElementById("connect");
    const status = document.getElementById("ai-status");

    function announce(text, error = false) {
        status.textContent = text;
        status.className = error ? "mat-alert mat-alert--danger" : "mat-hint";
        status.hidden = !text;
    }

    function reset() {
        list.replaceChildren();
        picker.hidden = true;
        announce("");
        load.hidden = provider.value === "ChatGPT" && !connect;
    }

    provider.addEventListener("change", () => {
        const template = provider.selectedOptions[0].dataset;
        address.readOnly = provider.value !== "Eigener Server";
        address.value = template.address;
        model.value = template.model;
        form.elements.key.value = "";
        reset();
    });
    address.addEventListener("input", reset);
    list.addEventListener("change", () => {
        if (list.value) model.value = list.value;
    });
    reset();

    async function request(url, data) {
        const response = await fetch(url, { method: "POST", body: data, redirect: "error", cache: "no-store" });
        if (!response.headers.get("content-type")?.includes("application/json"))
            throw new Error("Anfrage fehlgeschlagen. Bitte die Seite neu laden.");
        const result = await response.json();
        if (!response.ok) throw new Error(result.error || "Anfrage fehlgeschlagen.");
        return result;
    }

    load.addEventListener("click", async () => {
        load.disabled = true;
        const previous = address.value;
        announce("Modellliste wird geladen …");
        try {
            const models = await request(load.dataset.url, new FormData(form));
            if (previous !== address.value) return;
            list.replaceChildren(new Option("Modell auswählen", ""),
                ...models.map(({ id, free }) => new Option(free ? id + " · kostenlos" : id, id)));
            picker.hidden = false;
            announce(models.length === 1 ? "Ein Modell geladen." : models.length + " Modelle geladen.");
            list.focus();
        } catch (error) {
            announce(error.message, true);
        } finally {
            load.disabled = false;
        }
    });

    connect?.addEventListener("click", async () => {
        connect.disabled = true;
        const panel = document.getElementById("device");
        announce("Gerätecode wird angefordert …");
        try {
            const data = new FormData();
            data.set("__RequestVerificationToken", form.elements.__RequestVerificationToken.value);
            data.set("start", "true");
            let reply = await request(connect.dataset.url, data);
            document.getElementById("device-code").textContent = reply.code;
            panel.hidden = false;
            announce("Warte auf Bestätigung …");
            data.set("start", "false");
            while (!reply.connected) {
                await new Promise(resolve => setTimeout(resolve, 5000));
                reply = await request(connect.dataset.url, data);
            }
            announce("Anmeldung bestätigt.");
            location.reload();
        } catch (error) {
            announce(error.message, true);
        } finally {
            panel.hidden = true;
            connect.disabled = false;
        }
    });
})();
