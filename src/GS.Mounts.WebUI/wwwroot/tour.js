// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// The guided tours: the page dimmed, one part of it lit, and a card that says what that part is for. The steps come from
// the server, already in the page's language. While a tour is open the page underneath is inert: nothing in it can be
// pressed, tabbed to or read out, so a tour can never connect or move a mount.
(function () {
    var OFFERED = 'gsm-tour-offered';
    var SPEAK = 'gsm-tour-speak';
    var tour = null;
    var offerBox = null;

    function remember(key, value) {
        try { localStorage.setItem(key, value); } catch (e) { /* private browsing: it is asked again */ }
    }

    function recall(key) {
        try { return localStorage.getItem(key); } catch (e) { return null; }
    }

    function make(tag, className, text) {
        var element = document.createElement(tag);
        if (className) element.className = className;
        if (text !== undefined) element.textContent = text;
        return element;
    }

    function button(label, className, tip, onClick) {
        var b = make('button', className, label);
        b.type = 'button';
        b.title = tip || label;
        b.addEventListener('click', onClick);
        return b;
    }

    function shell() {
        return document.querySelector('.shell');
    }

    function lit(selector) {
        var element = document.querySelector(selector);
        if (!element) return null;
        var box = element.getBoundingClientRect();
        var style = getComputedStyle(element);
        return box.width > 0 && box.height > 0 && style.visibility !== 'hidden' ? element : null;
    }

    function speakOn() {
        return recall(SPEAK) === 'on';
    }

    function tell(method, text) {
        if (!tour || !tour.ref) return;
        try {
            var call = text === undefined ? tour.ref.invokeMethodAsync(method) : tour.ref.invokeMethodAsync(method, text);
            if (call && call.catch) call.catch(function () { });
        } catch (e) { /* the connection to the server is gone */ }
    }

    function close() {
        removeOffer();
        if (!tour) return;
        var done = tour;
        tour = null;
        document.removeEventListener('keydown', done.keys, true);
        window.removeEventListener('resize', done.again);
        window.removeEventListener('scroll', done.again, true);
        if (speakOn() && done.ref) {
            try { done.ref.invokeMethodAsync('Silence').catch(function () { }); } catch (e) { }
        }
        done.root.remove();
        if (shell()) shell().inert = false;
        if (done.before && done.before.focus && document.contains(done.before)) done.before.focus();
    }

    function removeOffer() {
        if (offerBox) offerBox.remove();
        offerBox = null;
    }

    // The card goes below the lit part, or above it, or beside it, whichever has room; failing all of those, over its
    // lower corner. Always wholly within the window.
    function place() {
        if (!tour) return;
        var step = tour.steps[tour.index];
        var element = lit(step.selector);
        if (!element) return;
        var pad = 6, gap = 12, margin = 10;
        var box = element.getBoundingClientRect();
        var spot = tour.spot.style;
        spot.left = (box.left - pad) + 'px';
        spot.top = (box.top - pad) + 'px';
        spot.width = (box.width + 2 * pad) + 'px';
        spot.height = (box.height + 2 * pad) + 'px';

        var card = tour.card;
        card.style.width = Math.min(380, window.innerWidth - 2 * margin) + 'px';
        var w = card.offsetWidth, h = card.offsetHeight;
        var vw = window.innerWidth, vh = window.innerHeight;
        function clamp(v, low, high) { return Math.max(low, Math.min(v, Math.max(low, high))); }
        var left = clamp(box.left, margin, vw - w - margin), top;
        if (box.bottom + pad + gap + h <= vh - margin) {
            top = box.bottom + pad + gap;
        } else if (box.top - pad - gap - h >= margin) {
            top = box.top - pad - gap - h;
        } else if (box.right + pad + gap + w <= vw - margin) {
            left = box.right + pad + gap;
            top = clamp(box.top, margin, vh - h - margin);
        } else if (box.left - pad - gap - w >= margin) {
            left = box.left - pad - gap - w;
            top = clamp(box.top, margin, vh - h - margin);
        } else {
            left = clamp(box.right - w - gap, margin, vw - w - margin);
            top = clamp(box.bottom - h - gap, margin, vh - h - margin);
        }
        card.style.left = left + 'px';
        card.style.top = top + 'px';
    }

    // A step whose part is not on the page is passed over, in the direction going.
    function show(index, direction) {
        var steps = tour.steps;
        while (index >= 0 && index < steps.length && !lit(steps[index].selector)) index += direction;
        if (index < 0 || index >= steps.length) {
            if (direction > 0 && tour.shown) close();
            return;
        }
        tour.index = index;
        tour.shown = true;
        var step = steps[index];
        var element = lit(step.selector);
        element.scrollIntoView({ block: 'center', inline: 'nearest' });

        var count = steps.filter(function (s) { return lit(s.selector); });
        var number = count.indexOf(step) + 1;
        tour.count.textContent = tour.labels.stepOf.replace('{0}', number).replace('{1}', count.length);
        tour.title.textContent = step.title;
        tour.body.textContent = step.body;
        tour.back.disabled = number <= 1;
        var last = number >= count.length;
        tour.next.textContent = last ? tour.labels.finish : tour.labels.next;
        tour.next.title = tour.next.textContent;
        place();
        tour.next.focus({ preventScroll: true });
        if (speakOn()) tell('Say', step.title + '. ' + step.body);
    }

    function start(steps, labels, ref) {
        close();
        if (!steps || !steps.length) return;
        var before = document.activeElement;
        var root = make('div', 'tour-root');
        var spot = make('div', 'tour-spot');
        spot.setAttribute('aria-hidden', 'true');
        var card = make('div', 'tour-card');
        card.setAttribute('role', 'dialog');
        card.setAttribute('aria-modal', 'true');
        card.setAttribute('aria-labelledby', 'tour-title');
        card.setAttribute('aria-describedby', 'tour-body');

        var head = make('div', 'tour-head');
        var count = make('span', 'tour-count');
        count.setAttribute('aria-live', 'polite');
        var aloud = button(labels.readAloud, 'tour-aloud', labels.readAloudTip, function () {
            var on = !speakOn();
            remember(SPEAK, on ? 'on' : 'off');
            aloud.setAttribute('aria-pressed', on ? 'true' : 'false');
            if (on) tell('Say', steps[tour.index].title + '. ' + steps[tour.index].body);
            else tell('Silence');
        });
        aloud.setAttribute('aria-pressed', speakOn() ? 'true' : 'false');
        head.append(count, aloud);

        var title = make('h2', 'tour-title');
        title.id = 'tour-title';
        var body = make('p', 'tour-body');
        body.id = 'tour-body';

        var foot = make('div', 'tour-foot');
        var skip = button(labels.skip, 'tour-skip', labels.skip, close);
        var back = button(labels.back, 'tour-back', labels.back, function () { show(tour.index - 1, -1); });
        var next = button(labels.next, 'tour-next', labels.next, function () { show(tour.index + 1, 1); });
        var pair = make('span', 'tour-pair');
        pair.append(back, next);
        foot.append(skip, pair);
        card.append(head, title, body, foot);
        root.append(spot, card);

        // Clicks anywhere on the dimmed page go nowhere.
        root.addEventListener('click', function (e) { e.stopPropagation(); });

        function keys(e) {
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); return; }
            if (e.key === 'ArrowRight') { e.preventDefault(); show(tour.index + 1, 1); return; }
            if (e.key === 'ArrowLeft') { e.preventDefault(); show(tour.index - 1, -1); return; }
            if (e.key !== 'Tab') return;
            var order = Array.prototype.filter.call(card.querySelectorAll('button'), function (b) { return !b.disabled; });
            if (!order.length) return;
            var first = order[0], end = order[order.length - 1];
            if (e.shiftKey && (document.activeElement === first || !card.contains(document.activeElement))) {
                e.preventDefault(); end.focus();
            } else if (!e.shiftKey && (document.activeElement === end || !card.contains(document.activeElement))) {
                e.preventDefault(); first.focus();
            }
        }

        var frame = 0;
        function again() {
            cancelAnimationFrame(frame);
            frame = requestAnimationFrame(place);
        }

        removeOffer();
        tour = {
            steps: steps, labels: labels, ref: ref, index: 0, root: root, spot: spot, card: card, count: count,
            title: title, body: body, back: back, next: next, keys: keys, again: again, before: before, shown: false
        };
        document.body.appendChild(root);
        if (shell()) shell().inert = true;
        document.addEventListener('keydown', keys, true);
        window.addEventListener('resize', again);
        window.addEventListener('scroll', again, true);
        show(0, 1);
        if (!tour || !tour.shown) close();
    }

    // Asked once, the first time a page is opened in this browser, and never again on any page whatever the answer.
    // The Tour button is always there after that.
    function offer(name, labels, ref) {
        removeOffer();
        if (tour || recall(OFFERED)) return;
        var anchor = document.querySelector('.tour-button');
        if (!anchor) return;
        remember(OFFERED, 'yes');
        var box = make('div', 'tour-offer');
        box.setAttribute('role', 'region');
        box.setAttribute('aria-label', labels.tour);
        var yes = button(labels.offerYes, 'tour-next', labels.offerYes, function () {
            removeOffer();
            try { ref.invokeMethodAsync('StartTour').catch(function () { }); } catch (e) { }
        });
        var no = button(labels.offerNo, 'tour-skip', labels.offerNo, removeOffer);
        var row = make('div', 'tour-foot');
        row.append(no, yes);
        box.append(make('p', 'tour-body', labels.offerQuestion), row);
        document.body.appendChild(box);
        var at = anchor.getBoundingClientRect();
        box.style.top = (at.bottom + 8) + 'px';
        box.style.right = Math.max(8, window.innerWidth - at.right) + 'px';
        offerBox = box;
    }

    window.gsmTour = { start: start, offer: offer, close: close };
})();
