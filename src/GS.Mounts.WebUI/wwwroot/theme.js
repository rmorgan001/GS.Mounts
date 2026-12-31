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
        press();
        // For what draws in the theme's colours itself, such as the 3D view.
        window.dispatchEvent(new Event('gsthemechange'));
    }

    // The button of the theme in use says that it is the one.
    function press() {
        document.querySelectorAll('.theme-switch button[data-theme]').forEach(function (b) {
            var pressed = String(b.dataset.theme === root.dataset.theme);
            if (b.getAttribute('aria-pressed') !== pressed) b.setAttribute('aria-pressed', pressed);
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
        // True in the desktop window, whose web view gives the page a way to send it messages.
        hosted: function () {
            return typeof window.invokeCSharpAction === 'function';
        },
        tellHost: function (onTop) {
            window.invokeCSharpAction('on-top:' + onTop);
        },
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
        // Sizes a window opened by a page to one element, now and as that changes, as with the text size. A
        // browser ignores this for an ordinary tab, and holds a window to its own smallest size and the screen's.
        fit: function (selector, heightOnly) {
            var element = document.querySelector(selector);
            if (!element) return;
            var tries = 0, next = 0;
            // A window is sized in the screen's pixels, which are not the page's when the browser is zoomed, so
            // what is still wrong is corrected until nothing is, or the browser will go no further.
            var step = function () {
                var box = element.getBoundingClientRect();
                var wide = heightOnly ? 0 : Math.ceil(box.width) - window.innerWidth;
                var tall = Math.ceil(box.height) - window.innerHeight;
                if ((Math.abs(wide) > 1 || Math.abs(tall) > 1) && tries++ < 12) {
                    window.resizeBy(wide, tall);
                    next = setTimeout(step, 100);
                } else {
                    onScreen();
                }
            };
            // A window that has grown past an edge of the screen is brought back.
            var onScreen = function () {
                var left = screen.availLeft || 0, top = screen.availTop || 0;
                var x = Math.max(left, Math.min(window.screenX, left + screen.availWidth - window.outerWidth));
                var y = Math.max(top, Math.min(window.screenY, top + screen.availHeight - window.outerHeight));
                if (x !== window.screenX || y !== window.screenY) window.moveTo(x, y);
            };
            new ResizeObserver(function () {
                clearTimeout(next);
                tries = 0;
                step();
            }).observe(element);
        },
        // Fetches a file as pressing a link to it does, once the server has said that it may be had.
        download: function (address) {
            var link = document.createElement('a');
            link.href = address;
            link.download = '';
            document.body.appendChild(link);
            link.click();
            link.remove();
        },
        // Kept for good, unlike what is remembered for the tab.
        kept: function (key) {
            return stored(key) === 'true';
        },
        keep: function (key, value) {
            keep(key, value);
        },
        keptText: function (key) {
            return stored(key);
        },
        remember: function (key, value) {
            try { sessionStorage.setItem(key, value); } catch (e) { /* not remembered */ }
        }
    };

    // Which panels of each mount's page are on, kept by this browser. Where it cannot be, the page holds the usual
    // layout.
    var panelKey = function (slot, panel) { return 'gsmounts.panels.' + slot + '.' + panel; };
    window.gsmPanels = {
        read: function (slot, panels) {
            var shown = {};
            panels.forEach(function (panel) {
                var value = stored(panelKey(slot, panel));
                if (value === 'Expanded' || value === 'Off') shown[panel] = value === 'Expanded';
            });
            return { shown: shown, narrow: window.innerWidth < 900 };
        },
        write: function (slot, panel, shown) {
            keep(panelKey(slot, panel), shown ? 'Expanded' : 'Off');
        }
    };

    // The language menu, and a field’s help, close on a click elsewhere, or Escape, as a list would.
    document.addEventListener('click', function (e) {
        document.querySelectorAll('details.lang-menu[open], details.help-tip[open]').forEach(function (menu) {
            if (!menu.contains(e.target)) menu.open = false;
        });
    });
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape') return;
        document.querySelectorAll('details.lang-menu[open], details.help-tip[open]').forEach(function (menu) { menu.open = false; });
    });

    // The size of the text: everything measured in rem follows the root's.
    var sizeKey = 'gsm-text-size';
    var sizes = [80, 90, 100, 110, 125, 140, 160];

    function textSize() {
        var size = Number(stored(sizeKey));
        return sizes.indexOf(size) < 0 ? 100 : size;
    }

    function resize(size) {
        root.style.fontSize = size === 100 ? '' : size + '%';
    }

    window.gsmText = {
        step: function (by) {
            var next = sizes[Math.max(0, Math.min(sizes.length - 1, sizes.indexOf(textSize()) + by))];
            keep(sizeKey, next);
            resize(next);
        }
    };

    resize(textSize());
    // Other windows of these pages follow at once, in the size of the text and in the colours.
    window.addEventListener('storage', function (e) {
        if (e.key === sizeKey) resize(textSize());
        if (e.key === 'gsm-theme' || e.key === 'gsm-colours') {
            var name = stored('gsm-theme');
            apply(themes.indexOf(name) < 0 ? 'dark' : name);
        }
    });

    // Copies a ProgId, and says so on the button for a moment.
    window.gsmCopy = function (button) {
        if (!navigator.clipboard) return;
        navigator.clipboard.writeText(button.dataset.copy).then(function () {
            button.classList.add('copied');
            setTimeout(function () { button.classList.remove('copied'); }, 1200);
        }).catch(function () { /* refused by the browser */ });
    };

    // Sends this window to its Notices page for a pop-out of it. False if this is not a main window. It does not go by
    // this window's own badge: a mount's pages count that mount's notices alone, so the window may have none while the
    // pop-out has one. A pop-out of a mount gives its slot, and its own tab opens.
    window.gsmShowNotices = function (slot) {
        if (!document.querySelector('.alert-centre:not(.floating)')) return false;
        var notices = new URL('notices', document.baseURI);
        if (slot) notices.search = '?slot=' + slot;
        if (location.pathname === notices.pathname && (!slot || location.search === notices.search)) return true;
        if (window.Blazor && window.Blazor.navigateTo) window.Blazor.navigateTo(notices.href);
        else location.assign(notices.href);
        return true;
    };

    // A pop-out's notice button: the notices show in the window that opened it, or else in a full-size one.
    window.gsmOpenNotices = function (slot) {
        var main = window.opener;
        try {
            if (main && !main.closed && main.gsmShowNotices && main.gsmShowNotices(slot)) {
                main.focus(); // The browser may refuse.
                return;
            }
        } catch (e) { /* the opener has gone to another site */ }
        var made = window.open(slot ? 'notices?slot=' + slot : 'notices', 'gs-mounts-main', 'width=1000,height=800');
        if (made) made.focus();
    };

    // The menu folded to its pictures.
    var menuKey = 'gsm-menu-collapsed';

    function fold(folded) {
        root.classList.toggle('menu-collapsed', folded);
    }

    fold(stored(menuKey) === 'true');

    // The menu begins where the top bar ends, however many lines the bar takes.
    var bar = null;
    var barSize = window.ResizeObserver && new ResizeObserver(function () {
        if (bar && bar.isConnected) root.style.setProperty('--header-now', bar.offsetHeight + 'px');
    });

    function watchBar() {
        if (!barSize || (bar && bar.isConnected)) return;
        barSize.disconnect();
        bar = document.querySelector('.shell > header');
        if (bar) barSize.observe(bar, { box: 'border-box' });
    }

    // A page's row of buttons stands on its foot, however many messages that has.
    var foot = null;
    var footSize = window.ResizeObserver && new ResizeObserver(function () {
        if (foot && foot.isConnected) root.style.setProperty('--foot-now', foot.offsetHeight + 'px');
    });

    function watchFoot() {
        if (!footSize || (foot && foot.isConnected)) return;
        footSize.disconnect();
        foot = document.querySelector('.page-foot');
        if (foot) footSize.observe(foot, { box: 'border-box' });
    }

    // The bar and its theme buttons may be drawn after this script, and drawn again as the page comes to life.
    new MutationObserver(function () {
        watchBar();
        watchFoot();
        press();
    }).observe(root, { childList: true, subtree: true });
    watchBar();
    watchFoot();

    window.gsmToggleMenu = function () {
        var folded = !root.classList.contains('menu-collapsed');
        keep(menuKey, folded);
        fold(folded);
    };
})();
