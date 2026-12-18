// Applies the saved theme before Angular boots to avoid a light/dark flash. Kept external for the CSP (no inline scripts).
(function () {
  try {
    var pref = localStorage.getItem('np-theme') || 'system';
    var dark = pref === 'dark' || (pref === 'system' && window.matchMedia('(prefers-color-scheme: dark)').matches);
    document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  } catch (e) { /* storage unavailable */ }
})();
