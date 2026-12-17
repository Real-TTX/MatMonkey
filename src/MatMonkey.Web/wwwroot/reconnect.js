async function reconnect() {
    try {
        const response = await fetch('/health', { cache: 'no-store', signal: AbortSignal.timeout(4500) });
        if (response.ok) location.replace(location.pathname === '/offline.html' ? '/' : location.href);
    } catch { /* Retry when connectivity returns. */ }
}
document.querySelector('button').addEventListener('click', reconnect);
addEventListener('online', reconnect);
setInterval(reconnect, 10000);
