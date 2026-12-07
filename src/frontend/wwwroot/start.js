// Starts Blazor (index.html loads blazor.webassembly.js with autostart="false").
// The imprint and the privacy policy can be opened in a fixed language (?lang=de / ?lang=en, e.g. from the German landing page),
// whatever language the browser has. Blazor only loads the texts of the language it starts with, so it has to start in it.
(function () {
    var lang = /^\/legal\//.test(location.pathname) ? new URLSearchParams(location.search).get("lang") : null;
    Blazor.start(lang === "de" || lang === "en" ? { applicationCulture: lang } : {});
})();
