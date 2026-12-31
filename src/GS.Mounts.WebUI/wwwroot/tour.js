// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// The guided tours: the page dimmed, one part of it lit, and a card that says what that part is for. The steps come from
// the server, already in the page's language. While a tour is open the page underneath is inert: nothing in it can be
// pressed, tabbed to or read out, so a tour can never connect or move a mount.
(function () {
    var OFFERED = 'gsm-tour-offered';
    var SPEAK = 'gsm-tour-speak';
    var tour = null;
    var offerBox = null;
    var menuBox = null;
    var coachBox = null;
    var coachRing = null;
    var coachRef = null;
    var coachHidden = false;
    // Round the lit part, between it and its card, and between the card and the window's edge.
    var PAD = 6, GAP = 12, MARGIN = 10;
    // A card beside its part is made no narrower than this; one above or below may be made as wide as that, and lower.
    var NARROWEST = 280, WIDEST = 640;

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

    // What the tour holds still while it is open: the page's shell, or the hand control page, which has none.
    function shell() {
        return document.querySelector('.shell') || document.querySelector('.hc-page');
    }

    function lit(selector) {
        if (!selector) return null;
        var element = document.querySelector(selector);
        if (!element) return null;
        var box = element.getBoundingClientRect();
        var style = getComputedStyle(element);
        return box.width > 0 && box.height > 0 && style.visibility !== 'hidden' ? element : null;
    }

    // The folded card that holds a part, or null: the part is on the page, but not to be seen until the card is opened.
    // A step about the card itself lights its heading, folded or not.
    function foldedCard(selector) {
        var element = selector ? document.querySelector(selector) : null;
        return element && element.parentElement ? element.parentElement.closest('[data-card][data-collapsed]') : null;
    }

    // Opens the folded card that holds a step's part. It stays open, and is remembered as if its heading were clicked.
    function unfold(step) {
        if (step.passed || elsewhere(step)) return;
        var card = foldedCard(step.selector);
        if (card && window.gsmCards) window.gsmCards.open(card);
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
        removeMenu();
        if (!tour) return;
        var done = tour;
        tour = null;
        document.removeEventListener('keydown', done.keys, true);
        window.removeEventListener('resize', done.resized);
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

    // The card goes below the lit part, or above it, or beside it, made narrower or wider if that is what it takes;
    // failing all of those, at the foot of the window, on the side where it covers less. Always wholly within the
    // window. Answers whether the card is clear of the part.
    function place() {
        if (!tour) return true;
        var step = tour.steps[tour.index];
        if (floating(step)) { centre(); return true; }
        var element = lit(step.selector);
        if (!element) return true;
        tour.spot.style.outline = '';
        var box = element.getBoundingClientRect();
        var spot = tour.spot.style;
        spot.left = (box.left - PAD) + 'px';
        spot.top = (box.top - PAD) + 'px';
        spot.width = (box.width + 2 * PAD) + 'px';
        spot.height = (box.height + 2 * PAD) + 'px';

        var card = tour.card;
        var vw = window.innerWidth, vh = window.innerHeight;
        var widest = Math.min(380, vw - 2 * MARGIN), w, h;
        // The browser keeps a scrollbar it once drew, and the text then wraps as if it still needed it: so the card is
        // measured without one first.
        function size(width) {
            card.style.width = width + 'px';
            card.style.overflowY = 'hidden';
            w = card.offsetWidth;
            h = card.offsetHeight;
            card.style.overflowY = '';
            w = card.offsetWidth;
            h = card.offsetHeight;
        }
        function clamp(v, low, high) { return Math.max(low, Math.min(v, Math.max(low, high))); }
        function put(left, top) { card.style.left = left + 'px'; card.style.top = top + 'px'; }

        // Below the part, or above it, with this much between them.
        function clear(gap) {
            var left = clamp(box.left, MARGIN, vw - w - MARGIN);
            if (box.bottom + PAD + gap + h <= vh - MARGIN) { put(left, box.bottom + PAD + gap); return true; }
            if (box.top - PAD - gap - h >= MARGIN) { put(left, box.top - PAD - gap - h); return true; }
            return false;
        }

        size(widest);
        if (clear(GAP)) return true;
        var onRight = vw - MARGIN - (box.right + PAD + GAP), onLeft = box.left - PAD - GAP - MARGIN;
        var room = Math.max(onRight, onLeft);
        if (room >= Math.min(NARROWEST, widest)) {
            size(Math.min(widest, room));
            // Narrower is higher: not so high that the card would have to be scrolled.
            if (room >= widest || card.scrollHeight <= card.clientHeight) {
                // By the room, not by the card's own width, which the browser gives as a whole number: half a pixel more
                // than there was put the card on the side without room.
                var beside = onRight >= Math.min(widest, room) ? box.right + PAD + GAP : box.left - PAD - GAP - w;
                put(beside, clamp(box.top, MARGIN, vh - h - MARGIN));
                return true;
            }
        }
        // Wider is lower, for a part that leaves too little room in a low window.
        size(Math.min(WIDEST, vw - 2 * MARGIN));
        if (clear(GAP)) return true;
        // Short of room by less than the gap: the card goes to the window's edge.
        size(widest);
        var left = clamp(box.left, MARGIN, vw - w - MARGIN);
        if (box.bottom + PAD + h <= vh - MARGIN) { put(left, vh - MARGIN - h); return true; }
        if (box.top - PAD - h >= MARGIN) { put(left, MARGIN); return true; }
        function over(x) { return Math.max(0, Math.min(x + w, box.right) - Math.max(x, box.left)); }
        var last = vw - w - MARGIN;
        put(over(MARGIN) <= over(last) ? MARGIN : last, Math.max(MARGIN, vh - h - MARGIN));
        return false;
    }

    // How much of the window the page's header, or its foot, keeps for itself.
    function stuck(selector) {
        var bar = document.querySelector(selector);
        return bar ? bar.getBoundingClientRect().height : 0;
    }

    // Scrolls the part to one end of the window, clear of the page's header or of its foot, which stay where they are.
    function bring(element, end) {
        element.scrollIntoView({ block: end, inline: 'nearest' });
        // The window is then moved by what the bar hides. Not by a scroll margin on the part: the page is drawn
        // smaller than the window's own measure, and a margin with it.
        var box = element.getBoundingClientRect();
        var wanted = end === 'start'
            ? stuck('.shell > header') + PAD + MARGIN
            : window.innerHeight - stuck('.page-foot') - PAD - MARGIN - box.height;
        window.scrollBy(0, box.top - wanted);
    }

    // Puts the card, and where it would lie on the part, scrolls the part out of its way: to under the header, so that
    // the card goes below, or else to the foot of the window, so that it goes above. A part too high for either stays
    // under the header, where its heading is seen.
    function arrange() {
        var step = tour.steps[tour.index];
        var element = floating(step) ? null : lit(step.selector);
        // One higher than the window is shown from its heading.
        if (element && element.getBoundingClientRect().height > window.innerHeight - stuck('.shell > header'))
            bring(element, 'start');
        if (place()) return;
        bring(element, 'start');
        if (place()) return;
        bring(element, 'end');
        if (place()) return;
        bring(element, 'start');
        place();
    }

    // An example notice, drawn from the words the Notices page uses, so that there is one to read even with none in the list.
    function showSample(sample) {
        var box = tour.sample;
        box.textContent = '';
        box.hidden = !sample;
        if (!sample) return;
        var line = make('div', 'tour-sample-line');
        box.className = 'tour-sample ' + sample.level;
        line.append(make('span', 'tour-sample-tag', sample.example), make('strong', 'tour-sample-severity', sample.severity),
            make('time', null, sample.time));
        if (sample.count) line.append(make('span', null, sample.count));
        if (sample.ended) line.append(make('span', 'tour-sample-ended', sample.ended));
        var actions = make('div', 'tour-sample-actions');
        sample.actions.forEach(function (label) { actions.appendChild(make('span', null, label)); });
        box.append(line, make('p', 'tour-sample-message', sample.message), actions);
    }

    // A drawing is put in the page by <use>, as the help does, so that it takes the theme's colours, which an <img>
    // would not.
    function showPicture(step) {
        var drawn = !!step.image && /\.svg$/.test(step.image);
        tour.image.hidden = !step.image || drawn;
        if (step.image && !drawn) tour.image.src = step.image;
        tour.drawing.toggleAttribute('hidden', !drawn);
        if (!drawn) return;
        tour.drawing.setAttribute('aria-label', step.imageText || '');
        tour.drawing.firstChild.setAttribute('href', step.image + '#drawing');
    }

    // A step with no part to light is a card in the middle of the dimmed page: what it tells of is not on the page.
    function floating(step) {
        return !step.selector;
    }

    function centre() {
        var margin = 10, vw = window.innerWidth, vh = window.innerHeight;
        var spot = tour.spot.style;
        // A point at the middle: its shadow dims the whole page, and it has no ring.
        spot.left = (vw / 2) + 'px';
        spot.top = (vh / 2) + 'px';
        spot.width = '0px';
        spot.height = '0px';
        spot.outline = 'none';
        var card = tour.card;
        card.style.width = Math.min(420, vw - 2 * margin) + 'px';
        var w = card.offsetWidth, h = card.offsetHeight;
        card.style.left = Math.max(margin, (vw - w) / 2) + 'px';
        card.style.top = Math.max(margin, (vh - h) / 2) + 'px';
    }

    // A step of a topic may be on another page. It is taken to be there until the page has been reached.
    function elsewhere(step) {
        return !!step.page && step.page !== tour.here;
    }

    // A step passed over is not counted again: "step 2 of 4" must not count what was never shown.
    function available(step) {
        return !step.passed && (floating(step) || elsewhere(step) || !!lit(step.selector));
    }

    // One that will be shown when its turn comes: its part may still be in a folded card.
    function counted(step) {
        return available(step) || (!step.passed && !!foldedCard(step.selector));
    }

    // A step whose part is not on the page is passed over, in the direction going.
    function show(index, direction) {
        if (tour.going) return;
        var steps = tour.steps;
        while (index >= 0 && index < steps.length) {
            unfold(steps[index]);
            if (available(steps[index])) break;
            steps[index].passed = true;
            index += direction;
        }
        if (index < 0 || index >= steps.length) {
            if (direction > 0 && tour.shown) close();
            return;
        }
        tour.index = index;
        tour.shown = true;
        var step = steps[index];
        if (elsewhere(step)) {
            // Go there; arrive() carries on when the page is drawn. If it never is, the tour is not left stuck.
            tour.going = true;
            tour.direction = direction;
            tour.rescue = setTimeout(function () { if (tour) tour.going = false; }, 6000);
            tell('Go', step.go);
            return;
        }
        var element = lit(step.selector);
        if (element) element.scrollIntoView({ block: 'center', inline: 'nearest' });

        var count = steps.filter(counted);
        var number = count.indexOf(step) + 1;
        tour.count.textContent = tour.labels.stepOf.replace('{0}', number).replace('{1}', count.length);
        tour.title.textContent = step.title;
        tour.body.textContent = step.body;
        showSample(step.sample);
        showPicture(step);
        tour.back.disabled = number <= 1;
        var last = number >= count.length;
        tour.next.textContent = last ? tour.labels.finish : tour.labels.next;
        tour.next.title = tour.next.textContent;
        arrange();
        tour.next.focus({ preventScroll: true });
        if (speakOn()) tell('Say', step.title + '. ' + step.body);
    }

    // The page a topic was taken to has been drawn: wait a little for the part it is about, then show that step.
    function arrive(here) {
        if (!tour) return;
        clearTimeout(tour.rescue);
        tour.here = here;
        if (tour.arriving) return;
        tour.arriving = true;
        var waited = 0;
        (function wait() {
            if (!tour) return;
            unfold(tour.steps[tour.index]);
            if (floating(tour.steps[tour.index]) || lit(tour.steps[tour.index].selector) || waited >= 3000) {
                tour.going = false;
                tour.arriving = false;
                // The new page has its own shell: it is held still too.
                if (shell()) shell().inert = true;
                show(tour.index, tour.direction || 1);
                if (tour && !tour.going) place();
                return;
            }
            waited += 100;
            setTimeout(wait, 100);
        })();
    }

    // A tour that is on its way to a page of another layout is taken over by the button that page has.
    function resume(ref, here) {
        if (!tour || !tour.going) return;
        tour.ref = ref;
        arrive(here);
    }

    function start(steps, labels, ref, here) {
        close();
        removeCoach();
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
        var image = make('img', 'tour-image');
        image.alt = '';
        image.hidden = true;
        // The card is placed before the picture has come, so it is placed again when it has: else it grows past the window.
        image.addEventListener('load', function () { if (tour) arrange(); });
        // Every drawing is made to this size.
        var drawing = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        drawing.setAttribute('class', 'tour-image');
        drawing.setAttribute('viewBox', '0 0 480 300');
        drawing.setAttribute('role', 'img');
        drawing.setAttribute('hidden', '');
        drawing.appendChild(document.createElementNS('http://www.w3.org/2000/svg', 'use'));
        var sample = make('div', 'tour-sample');
        sample.hidden = true;
        var body = make('p', 'tour-body');
        body.id = 'tour-body';

        var foot = make('div', 'tour-foot');
        var skip = button(labels.skip, 'tour-skip', labels.skip, close);
        var back = button(labels.back, 'tour-back', labels.back, function () { show(tour.index - 1, -1); });
        var next = button(labels.next, 'tour-next', labels.next, function () { show(tour.index + 1, 1); });
        var pair = make('span', 'tour-pair');
        pair.append(back, next);
        foot.append(skip, pair);
        card.append(head, title, image, drawing, sample, body, foot);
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

        // Scrolling only moves the card with its part; a window of another size may need the part moved too.
        var frame = 0, sized = 0;
        function again() {
            cancelAnimationFrame(frame);
            frame = requestAnimationFrame(place);
        }
        function resized() {
            cancelAnimationFrame(sized);
            sized = requestAnimationFrame(function () { if (tour) arrange(); });
        }

        removeOffer();
        tour = {
            steps: steps, labels: labels, ref: ref, here: here, going: false, direction: 1, rescue: 0, index: 0, root: root, spot: spot, card: card, count: count,
            title: title, body: body, image: image, drawing: drawing, sample: sample,
            back: back, next: next, keys: keys, again: again, resized: resized, before: before, shown: false
        };
        document.body.appendChild(root);
        if (shell()) shell().inert = true;
        document.addEventListener('keydown', keys, true);
        window.addEventListener('resize', resized);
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

    function removeMenu() {
        if (!menuBox) return;
        menuBox.remove();
        menuBox = null;
        document.removeEventListener('keydown', menuKeys, true);
        document.removeEventListener('click', menuOutside, true);
    }

    function menuKeys(e) {
        if (e.key !== 'Escape') return;
        e.preventDefault();
        e.stopPropagation();
        var anchor = document.querySelector('.tour-button');
        removeMenu();
        if (anchor) anchor.focus();
    }

    // A click anywhere else puts the menu away; the Tour button itself toggles it.
    function menuOutside(e) {
        if (menuBox && !menuBox.contains(e.target) && !e.target.closest('.tour-button')) removeMenu();
    }

    // The Tour button: this page's tour, and each topic. Choosing one asks the server to start it.
    function menu(choices, labels, ref) {
        if (menuBox) { removeMenu(); return; }
        close();
        var anchor = document.querySelector('.tour-button');
        if (!anchor || !choices || !choices.length) return;
        var box = make('div', 'tour-menu');
        box.setAttribute('role', 'group');
        box.setAttribute('aria-label', labels.tour);
        choices.forEach(function (choice) {
            box.appendChild(button(choice.label, 'tour-menu-item', choice.label, function () {
                removeMenu();
                try { ref.invokeMethodAsync('Pick', choice.id).catch(function () { }); } catch (e) { }
            }));
        });
        document.body.appendChild(box);
        var at = anchor.getBoundingClientRect();
        box.style.top = (at.bottom + 8) + 'px';
        box.style.right = Math.max(8, window.innerWidth - at.right) + 'px';
        menuBox = box;
        document.addEventListener('keydown', menuKeys, true);
        document.addEventListener('click', menuOutside, true);
        box.firstChild.focus();
    }

    // The wizard's guide: unlike a tour it dims nothing and holds nothing still, because the page is being filled in.
    // One card for the step shown, beside the page, with the step's part ringed. "Got it" puts it away until the next
    // step; "Hide guide" until the wizard is left.
    function removeCoach() {
        if (coachBox) coachBox.remove();
        coachBox = null;
        if (coachRing) coachRing.classList.remove('tour-coach-ring');
        coachRing = null;
    }

    function coach(card, ref) {
        removeCoach();
        coachRef = ref;
        if (coachHidden || tour || !card) return;
        var box = make('div', 'tour-coach');
        box.setAttribute('role', 'region');
        box.setAttribute('aria-label', card.label);
        // The same switch as the tours have, and the same choice: what is said is the tours' voice.
        var head = make('div', 'tour-head');
        var aloud = button(card.readAloud, 'tour-aloud', card.readAloudTip, function () {
            var on = !speakOn();
            remember(SPEAK, on ? 'on' : 'off');
            aloud.setAttribute('aria-pressed', on ? 'true' : 'false');
            if (on) callCoach('Say', card.title + '. ' + card.body);
            else callCoach('Silence');
        });
        aloud.setAttribute('aria-pressed', speakOn() ? 'true' : 'false');
        head.appendChild(aloud);
        var title = make('h2', 'tour-title', card.title);
        var body = make('p', 'tour-body', card.body);
        var foot = make('div', 'tour-foot');
        var hide = button(card.hide, 'tour-skip', card.hide, function () { coachHidden = true; removeCoach(); silenceCoach(); });
        var got = button(card.gotIt, 'tour-next', card.gotIt, function () { removeCoach(); silenceCoach(); });
        foot.append(hide, got);
        box.append(head, title, body, foot);
        document.body.appendChild(box);
        coachBox = box;
        var part = card.selector ? document.querySelector(card.selector) : null;
        if (part) {
            part.classList.add('tour-coach-ring');
            coachRing = part;
        }
        if (speakOn()) callCoach('Say', card.title + '. ' + card.body);
    }

    function callCoach(method, text) {
        if (!coachRef) return;
        try {
            var call = text === undefined ? coachRef.invokeMethodAsync(method) : coachRef.invokeMethodAsync(method, text);
            if (call && call.catch) call.catch(function () { });
        } catch (e) { /* the connection to the server is gone */ }
    }

    function silenceCoach() {
        if (speakOn()) callCoach('Silence');
    }


    // The wizard has been left: the card goes, and the next wizard starts with its guide shown again.
    function coachClose() {
        removeCoach();
        silenceCoach();
        coachRef = null;
        coachHidden = false;
    }

    window.gsmTour = { start: start, offer: offer, close: close, menu: menu, arrive: arrive, resume: resume, coach: coach, coachClose: coachClose };
})();
