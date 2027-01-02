/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */

// Cards that can be dragged by their headings into another order, which this browser keeps. A container says it
// allows this with data-cards="name", and each of its cards is named with data-card. The cards are not moved in
// the page, whose parts the server keeps track of: only the order they are shown in is changed. A click on a
// heading, which is not a drag, folds the card to its heading or opens it again; this is kept too. In a container
// that has data-fold-rows the cards beside it do the same.
(function () {
    // What is taken hold of: a card's heading, or the whole of one that says it is its own handle.
    var heading = '[data-cards] > [data-card] > h3, [data-cards] > [data-card][data-handle]';
    var kept = {}; // for a browser that keeps nothing: the order lasts until the page is left
    var held = null; // the card being dragged

    var key = function (name) { return 'gsm-cards.' + name; };

    function read(name) {
        try {
            var value = JSON.parse(localStorage.getItem(key(name)));
            if (Array.isArray(value)) return value;
        } catch (e) { return kept[name] || []; }
        return [];
    }

    function write(name, order) {
        kept[name] = order;
        try {
            if (order.length) localStorage.setItem(key(name), JSON.stringify(order));
            else localStorage.removeItem(key(name));
        } catch (e) { /* not remembered */ }
    }

    var shut = function (name) { return 'gsm-collapsed.' + name; };

    // The cards of a container that has data-shut-default are all folded until the browser has kept a choice.
    function container(name) { return document.querySelector('[data-cards="' + name + '"]'); }

    function shutByDefault(name) {
        var c = container(name);
        return c !== null && c.hasAttribute('data-shut-default');
    }

    function allIds(name) {
        return cards(container(name)).map(function (card) { return card.dataset.card; });
    }

    function readShut(name) {
        var value = null;
        try {
            value = JSON.parse(localStorage.getItem(shut(name)));
        } catch (e) { value = kept['shut.' + name]; }
        if (Array.isArray(value)) return value;
        return shutByDefault(name) ? allIds(name) : [];
    }

    function writeShut(name, ids) {
        kept['shut.' + name] = ids;
        try {
            // A choice of none folded is a choice too, where the usual is all folded.
            if (ids.length || shutByDefault(name)) localStorage.setItem(shut(name), JSON.stringify(ids));
            else localStorage.removeItem(shut(name));
        } catch (e) { /* not remembered */ }
    }

    // The cards that a click on one of them folds: itself or, where a row goes together, those that start level with it.
    function together(card) {
        if (!card.parentElement.hasAttribute('data-fold-rows')) return [card];
        var top = card.getBoundingClientRect().top;
        return cards(card.parentElement).filter(function (other) {
            return other === card || (other.offsetParent !== null && Math.abs(other.getBoundingClientRect().top - top) < 2);
        });
    }

    // Folds or opens a card, and those that go with it, and remembers which are folded.
    function fold(card) {
        var name = card.parentElement.dataset.cards;
        var row = together(card).map(function (one) { return one.dataset.card; });
        var ids = readShut(name).filter(function (id) { return row.indexOf(id) < 0; });
        if (!card.hasAttribute('data-collapsed')) ids = ids.concat(row);
        writeShut(name, ids);
        arrange();
    }

    function cards(container) {
        return Array.prototype.filter.call(container.children, function (c) { return c.hasAttribute('data-card'); });
    }

    // The kept order, with any card it does not know put after the one it usually follows. Cards it knows that are
    // not here now keep their places.
    function whole(container) {
        var order = read(container.dataset.cards).slice();
        var before = null;
        cards(container).forEach(function (card) {
            var id = card.dataset.card;
            if (order.indexOf(id) < 0) order.splice(before === null ? 0 : order.indexOf(before) + 1, 0, id);
            before = id;
        });
        return order;
    }

    function arrange() {
        document.querySelectorAll('[data-cards]').forEach(function (container) {
            var chosen = read(container.dataset.cards).length > 0;
            var order = chosen ? whole(container) : [];
            cards(container).forEach(function (card) {
                var place = chosen ? String(order.indexOf(card.dataset.card)) : '';
                if (card.style.order !== place) card.style.order = place;
            });
            var folded = readShut(container.dataset.cards);
            cards(container).forEach(function (card) {
                var title = card.querySelector(':scope > h3');
                if (!title) return;
                var shutNow = folded.indexOf(card.dataset.card) >= 0;
                if (card.hasAttribute('data-collapsed') !== shutNow) card.toggleAttribute('data-collapsed', shutNow);
                if (title.getAttribute('aria-expanded') !== String(!shutNow)) title.setAttribute('aria-expanded', String(!shutNow));
                if (!title.hasAttribute('tabindex')) title.setAttribute('tabindex', '0');
                if (!title.hasAttribute('role')) title.setAttribute('role', 'button');
            });
            // Says whether every card is folded, which the expand/collapse icon beside the page's heading follows.
            var all = cards(container).length > 0 && cards(container).every(function (card) { return card.hasAttribute('data-collapsed'); });
            if (container.hasAttribute('data-all-shut') !== all) container.toggleAttribute('data-all-shut', all);
        });
    }

    // Moved to where the other is: before it when moved earlier, after it when moved later.
    function move(card, onto) {
        var container = card.parentElement;
        var order = whole(container);
        var to = order.indexOf(onto.dataset.card);
        order.splice(order.indexOf(card.dataset.card), 1);
        order.splice(to, 0, card.dataset.card);
        write(container.dataset.cards, order);
        arrange();
    }

    function mark(target) {
        if (held.target === target) return;
        if (held.target) held.target.removeAttribute('data-card-target');
        held.target = target;
        if (target) target.setAttribute('data-card-target', '');
    }

    function let_go() {
        if (!held) return;
        mark(null);
        clearInterval(held.scrolling);
        held.card.removeAttribute('data-card-dragging');
        held = null;
    }

    document.addEventListener('pointerdown', function (e) {
        var handle = e.button === 0 && e.target.closest && e.target.closest(heading);
        if (!handle) return;
        held = { card: handle.hasAttribute('data-handle') ? handle : handle.parentElement, pointer: e.pointerId, x: e.clientX, y: e.clientY, moving: false, target: null };
    });

    document.addEventListener('pointermove', function (e) {
        if (!held || e.pointerId !== held.pointer) return;
        // A click that wavers is not a drag.
        if (!held.moving && Math.abs(e.clientX - held.x) + Math.abs(e.clientY - held.y) < 6) return;
        held.moving = true;
        held.card.setAttribute('data-card-dragging', '');
        e.preventDefault();
        held.at = { x: e.clientX, y: e.clientY };
        aim();
        if (!held.scrolling) held.scrolling = setInterval(scroll, 30);
    });

    // Marks the card under the pointer as the one to drop on.
    function aim() {
        var under = document.elementFromPoint(held.at.x, held.at.y);
        var card = under && under.closest('[data-card]');
        mark(card && card !== held.card && card.parentElement === held.card.parentElement ? card : null);
    }

    // Held near the top or bottom of what can be seen, between the bar above and any buttons that stay below, the
    // page scrolls to reach the rest, for as long as it is held there.
    function scroll() {
        var bar = document.querySelector('.shell > header');
        var buttons = document.querySelector('.actions.sticky');
        var top = bar ? Math.max(0, bar.getBoundingClientRect().bottom) : 0;
        var bottom = buttons ? Math.min(window.innerHeight, buttons.getBoundingClientRect().top) : window.innerHeight;
        var by = held.at.y < top + 40 ? -18 : held.at.y > bottom - 40 ? 18 : 0;
        if (!by) return;
        window.scrollBy({ top: by, behavior: 'instant' });
        aim();
    }

    document.addEventListener('pointerup', function (e) {
        if (!held || e.pointerId !== held.pointer) return;
        var card = held.card, target = held.target, dragged = held.moving;
        var title = e.target.closest && e.target.closest('[data-cards] > [data-card] > h3');
        let_go();
        if (target) move(card, target);
        else if (!dragged && title && title.parentElement === card && !card.hasAttribute('data-handle')) fold(card);
    });
    document.addEventListener('pointercancel', let_go);
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') let_go();
        var title = (e.key === 'Enter' || e.key === ' ') && e.target.matches && e.target.matches('[data-cards] > [data-card] > h3');
        if (title) {
            e.preventDefault();
            fold(e.target.parentElement);
        }
    });

    window.gsmCards = {
        // Folds every card of a container, or opens them all.
        setAll: function (name, folded) {
            writeShut(name, folded ? allIds(name) : []);
            arrange();
        },
        // Opens a folded card as a click on its heading does; one that is open stays so.
        open: function (card) { if (card.hasAttribute('data-collapsed')) fold(card); },
        reset: function (name) {
            write(name, []);
            // Back to the usual: all folded where that is usual, none where it is not.
            delete kept['shut.' + name];
            try { localStorage.removeItem(shut(name)); } catch (e) { /* not remembered */ }
            arrange();
        }
    };

    // The cards may be drawn after this script, and drawn again as the page changes.
    new MutationObserver(arrange).observe(document.documentElement, { childList: true, subtree: true });
    // Other windows of these pages follow at once.
    window.addEventListener('storage', function (e) {
        if (e.key && (e.key.indexOf('gsm-cards.') === 0 || e.key.indexOf('gsm-collapsed.') === 0)) arrange();
    });
})();
