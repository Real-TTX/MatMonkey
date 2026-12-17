'use strict';
if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => {});

const setTheme = () => {
    document.querySelector('meta[name="theme-color"]').content =
        getComputedStyle(document.documentElement).getPropertyValue('--mat-bg').trim();
};
setTheme();
new MutationObserver(setTheme).observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
matchMedia('(prefers-color-scheme: dark)').addEventListener('change', setTheme);

for (const time of document.querySelectorAll('time[datetime]')) {
    const date = new Date(time.dateTime);
    if (!isNaN(date)) time.textContent = date.toLocaleString('de-DE', { dateStyle: 'medium', timeStyle: 'short' });
}

const banner = document.querySelector('#network');
const updateOnline = () => {
    if (banner) banner.hidden = navigator.onLine;
};
updateOnline();
window.addEventListener('online', updateOnline);
window.addEventListener('offline', updateOnline);
window.addEventListener('pageshow', event => {
    if (event.persisted && !document.querySelector('.mat-form')) location.replace(location.pathname + location.search);
});

for (const form of document.querySelectorAll('form[method="post"]')) {
    form.addEventListener('submit', event => {
        if (!navigator.onLine) {
            event.preventDefault();
            updateOnline();
            if (!banner) window.alert('Keine Verbindung. Bitte erneut versuchen, sobald du online bist.');
        }
    });
}
for (const dialog of document.querySelectorAll('dialog[id^="list-"]')) {
    dialog.addEventListener('close', () => {
        for (const radio of dialog.querySelectorAll('input[type="radio"]')) radio.checked = radio.defaultChecked;
    });
}
