// Clubnetz website: tabs, the YouTube facade, live prices and calm loop videos. No dependencies, no cookies.
(function () {
    "use strict";

    var lang = document.documentElement.lang === "de" ? "de" : "en";

    // ---------- tabs ----------
    // Without JavaScript every panel stays visible, one below the other.
    document.querySelectorAll("[data-tabs]").forEach(function (root) {
        var tabs = Array.prototype.slice.call(root.querySelectorAll('[role="tab"]'));
        if (!tabs.length) return;
        root.classList.add("tabs--ready");

        function select(tab, focus) {
            tabs.forEach(function (t) {
                var on = t === tab;
                t.setAttribute("aria-selected", on ? "true" : "false");
                t.tabIndex = on ? 0 : -1;
                var panel = document.getElementById(t.getAttribute("aria-controls"));
                if (panel) panel.hidden = !on;
            });
            if (focus) tab.focus();
        }

        tabs.forEach(function (tab, i) {
            tab.addEventListener("click", function () { select(tab, false); });
            tab.addEventListener("keydown", function (e) {
                var next = null;
                if (e.key === "ArrowRight") next = tabs[(i + 1) % tabs.length];
                else if (e.key === "ArrowLeft") next = tabs[(i - 1 + tabs.length) % tabs.length];
                else if (e.key === "Home") next = tabs[0];
                else if (e.key === "End") next = tabs[tabs.length - 1];
                if (next) { e.preventDefault(); select(next, true); }
            });
        });
        select(tabs.filter(function (t) { return t.getAttribute("aria-selected") === "true"; })[0] || tabs[0], false);
    });

    // ---------- the menu closes after a click on one of its links ----------
    document.querySelectorAll("details.menu").forEach(function (menu) {
        menu.addEventListener("click", function (e) {
            if (e.target.closest("a")) menu.open = false;
        });
        document.addEventListener("keydown", function (e) {
            if (e.key === "Escape" && menu.open) { menu.open = false; menu.querySelector("summary").focus(); }
        });
        document.addEventListener("click", function (e) {
            if (menu.open && !menu.contains(e.target)) menu.open = false;
        });
    });

    // ---------- YouTube: nothing loads from YouTube before a click ----------
    document.querySelectorAll("button.player[data-youtube]").forEach(function (button) {
        button.addEventListener("click", function () {
            var id = button.getAttribute("data-youtube");
            if (!/^[A-Za-z0-9_-]{6,20}$/.test(id)) return;
            var frame = document.createElement("iframe");
            frame.src = "https://www.youtube-nocookie.com/embed/" + id + "?autoplay=1&rel=0&hl=" + lang;
            frame.title = button.getAttribute("data-title") || "Video";
            frame.allow = "accelerometer; autoplay; clipboard-write; encrypted-media; gyroscope; picture-in-picture";
            frame.allowFullscreen = true;
            frame.className = "player__frame";
            var wrap = document.createElement("div");
            wrap.className = "player player--playing";
            wrap.appendChild(frame);
            button.replaceWith(wrap);
            frame.focus();
        });
    });

    // ---------- loop videos: still for people who asked for less motion, paused off screen ----------
    var videos = document.querySelectorAll("video.shot__video");
    var calm = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)");
    var pausedByUser = new WeakSet();
    var labels = lang === "de" ? { pause: "Video anhalten", play: "Video abspielen" } : { pause: "Pause video", play: "Play video" };
    videos.forEach(function (v) {
        var button = document.createElement("button");
        button.type = "button";
        button.className = "shot__pause";
        function sync() {
            var playing = !v.paused;
            button.setAttribute("aria-label", playing ? labels.pause : labels.play);
            button.setAttribute("data-state", playing ? "playing" : "paused");
        }
        button.addEventListener("click", function () {
            if (v.paused) { pausedByUser.delete(v); var p = v.play(); if (p && p.catch) p.catch(function () { }); }
            else { pausedByUser.add(v); v.pause(); }
        });
        v.addEventListener("play", sync);
        v.addEventListener("pause", sync);
        v.insertAdjacentElement("afterend", button);
        sync();
    });

    function visible(v) {
        var r = v.getBoundingClientRect();
        return r.bottom > 0 && r.top < window.innerHeight;
    }

    function applyMotion() {
        videos.forEach(function (v) {
            if (calm && calm.matches) { v.pause(); v.removeAttribute("autoplay"); }
            else if (!pausedByUser.has(v) && visible(v)) { var p = v.play(); if (p && p.catch) p.catch(function () { }); }
        });
    }
    applyMotion();
    if (calm && calm.addEventListener) calm.addEventListener("change", applyMotion);
    if ("IntersectionObserver" in window && videos.length) {
        var seen = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                var v = entry.target;
                if (entry.isIntersecting && !(calm && calm.matches) && !pausedByUser.has(v)) { var p = v.play(); if (p && p.catch) p.catch(function () { }); }
                else v.pause();
            });
        }, { threshold: 0.15 });
        videos.forEach(function (v) { seen.observe(v); });
    }

    // ---------- live prices ----------
    // The page carries the prices of the day it was built; the price list of the app wins when it can be read.
    var priced = document.querySelectorAll("[data-price]");
    if (!priced.length || !window.fetch) return;

    var catalogUrl = "https://my.clubnetz.app/api/Billing/catalog";
    var local = /^(localhost|127\.0\.0\.1|\[::1\])$/.test(location.hostname);
    var override = local && new URLSearchParams(location.search).get("catalog");
    if (override) catalogUrl = override;

    var number0 = new Intl.NumberFormat(lang === "de" ? "de-AT" : "en-GB", { minimumFractionDigits: 0, maximumFractionDigits: 0 });
    var number2 = new Intl.NumberFormat(lang === "de" ? "de-AT" : "en-GB", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    function money(cents) {
        if (typeof cents !== "number" || !isFinite(cents)) return null;
        var amount = (cents % 100 === 0 ? number0 : number2).format(cents / 100);
        return lang === "de" ? amount + " €" : "€" + amount;
    }

    // The court tiers sorted by their first court, as the calculator of the app uses them
    function tiers(c) {
        return c.courtTiers.slice().sort(function (a, b) { return a.fromCourt - b.fromCourt; });
    }

    // What a year costs: license + courts tier by tier + courts x package + members (like BillingCalculator.YearPrice)
    function yearCents(c, courts, members, packageCents) {
        var t = tiers(c), sum = c.licenseCents + courts * packageCents + members * c.perMemberCents;
        for (var court = 1; court <= courts; court++) {
            var price = null;
            t.forEach(function (tier) { if (tier.fromCourt <= court) price = tier.perCourtCents; });
            if (price === null) return null;
            sum += price;
        }
        return sum;
    }

    function value(c, key) {
        var modules = {};
        (c.modulePrices || []).forEach(function (m) { modules[m.module] = m.perCourtCents; });
        var packages = {};
        (c.packages || []).forEach(function (p) { packages[p.key] = p; });

        if (key === "license") return money(c.licenseCents);
        if (key === "member") return money(c.perMemberCents);
        if (key === "discount") return typeof c.firstYearDiscountPercent === "number" ? c.firstYearDiscountPercent + " %" : null;
        if (key === "courtmax") return money(tiers(c)[0].perCourtCents);
        if (key === "courtmin") return money(tiers(c)[c.courtTiers.length - 1].perCourtCents);
        if (key === "guarantee") return typeof c.priceGuaranteeYears === "number" ? String(c.priceGuaranteeYears) : null;

        var parts = key.split(":");
        if (parts[0] === "module" && parts[1] in modules) return money(modules[parts[1]]);
        if (parts[0] === "package" && packages[parts[1]]) return money(packages[parts[1]].perCourtCents);
        if (parts[0] === "tier") {
            var tier = c.courtTiers.filter(function (t) { return t.fromCourt === +parts[1]; })[0];
            return tier ? money(tier.perCourtCents) : null;
        }
        if (parts[0] === "package-single" && packages[parts[1]]) {
            if (!Array.isArray(packages[parts[1]].modules)) return null;
            if (packages[parts[1]].modules.some(function (m) { return !(m in modules); })) return null;
            return money(packages[parts[1]].modules.reduce(function (sum, m) { return sum + (modules[m] || 0); }, 0));
        }
        if (parts[0] === "example") {
            var n = parts[1].split("-");
            var courts = +n[0], members = +n[1], pkg = n[2] || "";
            if (pkg && !packages[pkg]) return null;
            return money(yearCents(c, courts, members, pkg ? packages[pkg].perCourtCents : 0));
        }
        return null;
    }

    function valid(c) {
        return c && typeof c.licenseCents === "number" && typeof c.perMemberCents === "number" &&
            Array.isArray(c.courtTiers) && c.courtTiers.length > 0 &&
            c.courtTiers.every(function (t) { return typeof t.fromCourt === "number" && typeof t.perCourtCents === "number"; }) &&
            Array.isArray(c.modulePrices) && Array.isArray(c.packages);
    }

    // A list of court tiers shows the tiers of the day it was built: other tiers in the catalog keep the whole page as it is
    function sameTiers(c) {
        var built = document.querySelectorAll("[data-price-tiers]");
        var live = tiers(c).map(function (t) { return t.fromCourt; }).join(",");
        for (var i = 0; i < built.length; i++) {
            if (built[i].getAttribute("data-price-tiers") !== live) return false;
        }
        return true;
    }

    var controller = "AbortController" in window ? new AbortController() : null;
    var timer = setTimeout(function () { if (controller) controller.abort(); }, 5000);
    fetch(catalogUrl, { mode: "cors", credentials: "omit", signal: controller ? controller.signal : undefined })
        .then(function (r) { return r.ok ? r.json() : null; })
        .then(function (body) {
            clearTimeout(timer);
            var catalog = body && body.priceList;
            if (!valid(catalog) || !sameTiers(catalog)) return;
            // All or nothing: one page never mixes two price lists. A price the catalog no longer
            // knows (a module or package renamed or removed) keeps the whole page on its built prices.
            var texts = [];
            try {
                for (var i = 0; i < priced.length; i++) {
                    var text = value(catalog, priced[i].getAttribute("data-price"));
                    if (text === null || /NaN|undefined/.test(text)) return;
                    texts.push(text);
                }
            } catch (e) {
                return;
            }
            priced.forEach(function (el, i) {
                if (el.textContent !== texts[i]) el.textContent = texts[i];
            });
            document.documentElement.classList.add("prices-live");
        })
        .catch(function () { clearTimeout(timer); });
})();
