/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */

// The colour theme: day, dark (the default), dusk, night, or the user's own colours; and whether the menu is folded.
// Each browser keeps its choices. Loaded in the <head>, so they apply before anything is drawn.
(function () {
    var root = document.documentElement;
    var themes = ['day', 'dark', 'dusk', 'night', 'custom'];
    var colours = ['bg', 'text', 'accent', 'warn', 'fail'];
    var presets = {
        day: { bg: '#f4f7f8', text: '#14202a', accent: '#1f7a52', warn: '#8a6100', fail: '#b3261e' },
        dark: { bg: '#070b0e', text: '#e8e6df', accent: '#52b788', warn: '#f2c84b', fail: '#ef6461' },
        dusk: { bg: '#0a0500', text: '#ffb066', accent: '#e0a050', warn: '#ffb066', fail: '#ff6a3d' },
        night: { bg: '#000000', text: '#ff0000', accent: '#ff0000', warn: '#ff0000', fail: '#ff0000' }
    };

    function stored(key) {
        try { return localStorage.getItem(key); } catch (e) { return null; }
    }

    function keep(key, value) {
        try { localStorage.setItem(key, value); } catch (e) { /* not remembered */ }
    }

    function custom() {
        try {
            var value = JSON.parse(stored('gsm-colours'));
            if (value && colours.every(function (k) { return /^#[0-9a-fA-F]{6}$/.test(value[k]); })) return value;
        } catch (e) { /* none saved */ }
        return Object.assign({}, presets.dark);
    }

    // A light background wants the browser's own controls light too.
    function isLight(hex) {
        var n = parseInt(hex.slice(1), 16);
        return (0.2126 * ((n >> 16) & 255) + 0.7152 * ((n >> 8) & 255) + 0.0722 * (n & 255)) / 255 > 0.5;
    }

    function apply(name) {
        root.dataset.theme = name;
        var own = custom();
        colours.forEach(function (k) {
            if (name === 'custom') root.style.setProperty('--c-' + k, own[k]);
            else root.style.removeProperty('--c-' + k);
        });
        if (name === 'custom') root.style.colorScheme = isLight(own.bg) ? 'light' : 'dark';
        else root.style.removeProperty('color-scheme');
        document.querySelectorAll('.theme-switch button[data-theme]').forEach(function (b) {
            b.setAttribute('aria-pressed', b.dataset.theme === name);
        });
    }

    function set(name) {
        if (themes.indexOf(name) < 0) name = 'dark';
        keep('gsm-theme', name);
        apply(name);
    }

    function fill() {
        var own = custom();
        document.querySelectorAll('.theme-pop input[data-colour]').forEach(function (input) {
            input.value = own[input.dataset.colour];
        });
    }

    window.gsmTheme = {
        set: set,
        // Opens or closes the panel of the user's own colours, showing them.
        edit: function () {
            var panel = document.querySelector('.theme-pop');
            if (!panel) return;
            panel.hidden = !panel.hidden;
            if (panel.hidden) return;
            fill();
            set('custom');
        },
        colour: function (key, value) {
            var own = custom();
            own[key] = value;
            keep('gsm-colours', JSON.stringify(own));
            set('custom');
        },
        startFrom: function (name) {
            if (!presets[name]) return;
            keep('gsm-colours', JSON.stringify(presets[name]));
            fill();
            set('custom');
        }
    };

    // The night switch of earlier builds becomes the night theme.
    var chosen = stored('gsm-theme') || (stored('gsm-night') === 'true' ? 'night' : null) || 'dark';
    apply(themes.indexOf(chosen) < 0 ? 'dark' : chosen);
    document.addEventListener('DOMContentLoaded', function () { apply(root.dataset.theme); });

    // What "On top" needs of the browser: a title to find the window by, and to know when this tab is showing.
    var watcher = null;

    document.addEventListener('visibilitychange', function () {
        if (watcher) watcher.invokeMethodAsync('Visible', document.visibilityState === 'visible').catch(function () { });
    });

    window.gsmWindow = {
        watch: function (page) {
            watcher = page;
            return document.visibilityState === 'visible';
        },
        setTitle: function (title) {
            var previous = document.title;
            document.title = title;
            return previous;
        },
        remembered: function (key) {
            try { return sessionStorage.getItem(key) === 'true'; } catch (e) { return false; }
        },
        // Sizes a window opened by a page to one element, now and as that changes. A browser ignores this for
        // an ordinary tab.
        fit: function (selector) {
            var element = document.querySelector(selector);
            if (!element) return;
            var resize = function () {
                var box = element.getBoundingClientRect();
                window.resizeTo(Math.ceil(box.width) + window.outerWidth - window.innerWidth,
                    Math.ceil(box.height) + window.outerHeight - window.innerHeight);
            };
            new ResizeObserver(resize).observe(element);
            resize();
        },
        // Kept for good, unlike what is remembered for the tab.
        kept: function (key) {
            return stored(key) === 'true';
        },
        keep: function (key, value) {
            keep(key, value);
        },
        remember: function (key, value) {
            try { sessionStorage.setItem(key, value); } catch (e) { /* not remembered */ }
        }
    };

    // The language menu closes on a click elsewhere, or Escape, as a list would.
    document.addEventListener('click', function (e) {
        document.querySelectorAll('details.lang-menu[open]').forEach(function (menu) {
            if (!menu.contains(e.target)) menu.open = false;
        });
    });
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape') return;
        document.querySelectorAll('details.lang-menu[open]').forEach(function (menu) { menu.open = false; });
    });

    // The menu folded to its pictures.
    var menuKey = 'gsm-menu-collapsed';

    function fold(folded) {
        root.classList.toggle('menu-collapsed', folded);
    }

    fold(stored(menuKey) === 'true');

    window.gsmToggleMenu = function () {
        var folded = !root.classList.contains('menu-collapsed');
        keep(menuKey, folded);
        fold(folded);
    };
})();
