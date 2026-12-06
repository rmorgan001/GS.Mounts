/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */

// Cards that can be dragged by their headings into another order, which this browser keeps. A container says it
// allows this with data-cards="name", and each of its cards is named with data-card. The cards are not moved in
// the page, whose parts the server keeps track of: only the order they are shown in is changed.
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
        var card = held.card, target = held.target;
        let_go();
        if (target) move(card, target);
    });
    document.addEventListener('pointercancel', let_go);
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') let_go(); });

    window.gsmCards = {
        reset: function (name) {
            write(name, []);
            arrange();
        }
    };

    // The cards may be drawn after this script, and drawn again as the page changes.
    new MutationObserver(arrange).observe(document.documentElement, { childList: true, subtree: true });
    // Other windows of these pages follow at once.
    window.addEventListener('storage', function (e) { if (e.key && e.key.indexOf('gsm-cards.') === 0) arrange(); });
})();
