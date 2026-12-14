// The remembered theme, applied before anything is drawn so a page never flashes the other one. Kept out of
// index.html as its own file so the page carries no inline script and the Content-Security-Policy can refuse any.
// js/theme.js keeps it current once the app runs.
(function () {
    var mode = 'auto';
    try { mode = localStorage.getItem('stealthdesk:theme') || 'auto'; } catch (e) { }
    var dark = mode === 'dark' || (mode === 'auto' && window.matchMedia('(prefers-color-scheme: dark)').matches);
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';
})();
