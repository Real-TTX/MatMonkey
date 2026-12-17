// The worker only needs a signal. The popup reads the current tab itself.
(() => {
    function code() {
        if (window !== window.top || location.href !== 'https://monkey.rltx.de/Devices?handler=Pair' ||
            document.visibilityState !== 'visible') return null;
        const value = document.querySelector('[data-matmonkey-pair] #pairing-code')?.textContent.trim();
        return /^[A-Za-z0-9_-]{24}$/.test(value || '') ? value : null;
    }

    if (code()) {
        chrome.runtime.sendMessage({ type: 'offer-pairing' }).then(result => {
            const hint = document.getElementById('pair-hint');
            if (hint && result === 'connected') {
                hint.textContent = 'Die Erweiterung ist bereits mit einem Server verbunden. Prüfe im Reiter „Gerät“, welche Verbindung aktiv ist.';
            }
        }).catch(() => {});
    }
})();
