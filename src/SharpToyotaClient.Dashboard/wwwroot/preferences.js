// Keep the theme select in sync with the server-rendered <html data-theme>. The interactive circuit
// can initialise without an HttpContext, so its selected option may otherwise fall back to "auto".
function syncThemeSelect() {
    const select = document.getElementById('theme-select');
    const theme = document.documentElement.dataset.theme;
    if (select instanceof HTMLSelectElement && theme) {
        select.value = theme;
    }
}

window.addEventListener('DOMContentLoaded', syncThemeSelect);
window.addEventListener('load', syncThemeSelect);
window.setTimeout(syncThemeSelect, 150);

// Auto-submit the preference forms when a select changes. Event delegation keeps this working after
// Blazor enhanced navigation replaces the page content.
document.addEventListener('submit', (event) => {
    const form = event.target instanceof Element ? event.target.closest('form[data-auto-submit]') : null;
    const input = form?.querySelector('input[name="returnUrl"]');
    if (!(input instanceof HTMLInputElement)) {
        return;
    }

    const base = document.querySelector('base')?.getAttribute('href') || '/';
    const basePath = new URL(base, location.origin).pathname;
    const path = location.pathname + location.search;
    input.value = path === basePath || path === basePath.replace(/\/$/, '')
        ? '/'
        : path.startsWith(basePath)
            ? '/' + path.slice(basePath.length)
            : path;
});

document.addEventListener('change', (event) => {
    const target = event.target;
    if (!(target instanceof HTMLSelectElement)) {
        return;
    }

    const form = target.closest('form[data-auto-submit]');
    if (form) {
        form.requestSubmit();
    }
});

// Close the mobile drawer after a navigation link is used. Blazor enhanced navigation keeps the
// layout alive, so without this the checkbox would stay checked on the next page.
document.addEventListener('click', (event) => {
    const link = event.target instanceof Element
        ? event.target.closest('.nav a, .nav button[type="submit"]')
        : null;
    const toggle = document.querySelector('#nav-toggle');
    if (link && toggle instanceof HTMLInputElement) {
        toggle.checked = false;
    }
});
