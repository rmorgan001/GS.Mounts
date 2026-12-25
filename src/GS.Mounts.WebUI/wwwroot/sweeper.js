// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Comet Sweeper: a small saucer breaks up the comets before they break it. On the phone's hand control, hold the View
// button for five seconds and the game is listed in that menu, and hold it again to take it off; on the program's pages, tap five times on the little
// crescent moon at the top left of a phone or tablet. Made to be played beside a telescope: quiet sounds with a button to silence
// them, red at night, and lifting the thumb stops everything. On the program's pages it opens under the top bar, so that STOP ALL stays in reach. On the
// phone's hand control it has the whole screen, Stop included, and puts itself away when the mount needs its owner.
// On the program's pages a computer has Cloud Busters instead. In English only, for fun. Nothing here talks to the server or a mount.
(function () {
    var BEST = 'gsm-sweeper-best';
    // Comets by size, 1 to 3: how wide, and what breaking one is worth.
    var SIZE = [0, 12, 22, 34], WORTH = [0, 100, 50, 20];

    var box = null, canvas, draw, game, colours, frame = 0, last = 0, wide = 0, high = 0;
    // The thumb on the screen: where it came down, and where it is now.
    var thumb = null;
    // The hand control: how long its View button is held before the game is listed, and where that is remembered.
    var HOLD = 5000, SHOWN = 'gsm-sweeper-shown';
    // Where it was opened, and what trouble the hand control was showing then and still is.
    var from = '', trouble = [];
    // The best score: read when the game opens and when it is beaten, not at every frame.
    var record = 0;
    var sound = null;

    // Heard through eggsound.js, where that is loaded.
    function play(what, after) { if (sound) sound.play(what, after); }

    var style = [
        '.sweeper { position: fixed; top: var(--header-now, var(--header-height)); right: 0; bottom: 0; left: 0; z-index: 48; overflow: hidden; background: #000; color: var(--yellow); font-family: var(--font-code, monospace); touch-action: none; user-select: none; -webkit-user-select: none; -webkit-touch-callout: none; }',
        ':root[data-theme="day"] .sweeper { --moon: #e8e6df; --mare: #9aa4a6; --green: #52b788; --yellow: #f2c84b; --red: #ef6461; }',
        '.sweeper canvas { position: absolute; inset: 0; width: 100%; height: 100%; touch-action: none; }',
        '.sweeper .cs-hud { position: absolute; top: 10px; left: 12px; right: 150px; display: flex; flex-wrap: wrap; gap: 0 1rem; pointer-events: none; }',
        '.sweeper .cs-hud strong { flex-basis: 100%; }',
        '.sweeper .cs-message { position: absolute; top: 62%; left: 12px; right: 12px; text-align: center; font-size: 1.15rem; white-space: pre-line; pointer-events: none; }',
        '.sweeper button { position: absolute; top: 8px; right: 8px; background: transparent; border: 1px solid var(--mare); color: var(--mare); border-radius: 6px; font-size: 1.3rem; line-height: 1; padding: .5rem .8rem; }',
        '.sweeper button.cs-sound { right: 60px; font-size: .8rem; padding: .75rem .6rem; }'
    ].join('\n');

    function best() {
        try { return +localStorage.getItem(BEST) || 0; } catch (e) { return 0; }
    }

    function keepBest(score) {
        try { if (score > best()) localStorage.setItem(BEST, score); } catch (e) { /* no storage: no best score */ }
        record = Math.max(record, score);
    }

    // ---- A game ----------------------------------------------------------------------------------------

    function newGame() {
        game = { score: 0, lives: 3, wave: 1, shots: [], comets: [], reload: 0, over: false, begun: false };
        newSaucer();
        game.safe = 0;
        newWave();
    }

    function newSaucer() {
        game.saucer = { x: wide / 2, y: high / 2, vx: 0, vy: 0, heading: -Math.PI / 2 };
        game.safe = 2.5;
    }

    function comet(x, y, size, way) {
        var speed = (20 + Math.random() * 30 + game.wave * 4) * (4 - size) * 0.7;
        var shape = [];
        for (var i = 0; i < 9; i++) shape.push(0.7 + Math.random() * 0.4);
        return { x: x, y: y, size: size, vx: Math.cos(way) * speed, vy: Math.sin(way) * speed, shape: shape };
    }

    // New comets come in from the edges, heading roughly for the saucer.
    function newWave() {
        game.shots = [];
        for (var i = 0; i < Math.min(2 + game.wave, 8); i++) {
            var across = Math.random() < 0.5;
            var x = across ? Math.random() * wide : (Math.random() < 0.5 ? 0 : wide);
            var y = across ? (Math.random() < 0.5 ? 0 : high) : Math.random() * high;
            var way = Math.atan2(game.saucer.y - y, game.saucer.x - x) + (Math.random() - 0.5) * 0.9;
            game.comets.push(comet(x, y, 3, way));
        }
    }

    // What leaves one side comes back at the other.
    function drift(p, t) {
        p.x = (p.x + p.vx * t + wide) % wide;
        p.y = (p.y + p.vy * t + high) % high;
    }

    function near(a, b, within) {
        return Math.hypot(a.x - b.x, a.y - b.y) < within;
    }

    function steer(t) {
        var s = game.saucer;
        var dx = thumb.x - thumb.fromX, dy = thumb.y - thumb.fromY;
        var pull = Math.hypot(dx, dy);
        // A small drag turns the saucer; a longer one flies it too.
        if (pull > 6) s.heading = Math.atan2(dy, dx);
        if (pull > 30) {
            var push = Math.min((pull - 30) / 50, 1) * 260;
            s.vx += Math.cos(s.heading) * push * t;
            s.vy += Math.sin(s.heading) * push * t;
        }
        var slow = Math.pow(0.6, t), fast = Math.hypot(s.vx, s.vy);
        if (fast > 220) slow *= 220 / fast;
        s.vx *= slow;
        s.vy *= slow;
        drift(s, t);
    }

    function step(t) {
        var g = game, s = g.saucer;
        steer(t);
        g.safe = Math.max(0, g.safe - t);
        g.reload -= t;
        if (g.reload <= 0) {
            g.shots.push({ x: s.x, y: s.y, vx: Math.cos(s.heading) * 420, vy: Math.sin(s.heading) * 420, left: 0.8 });
            g.reload = 0.35;
            play('fire');
        }
        g.comets.forEach(function (c) { drift(c, t); });

        var broken = [];
        g.shots = g.shots.filter(function (p) {
            drift(p, t);
            p.left -= t;
            if (p.left <= 0) return false;
            var at = g.comets.findIndex(function (c) { return near(p, c, SIZE[c.size]); });
            if (at < 0) return true;
            var c = g.comets.splice(at, 1)[0];
            play('comet' + c.size);
            g.score += WORTH[c.size];
            if (c.size > 1)
                for (var i = 0; i < 2; i++) broken.push(comet(c.x, c.y, c.size - 1, Math.random() * Math.PI * 2));
            return false;
        });
        g.comets = g.comets.concat(broken);

        if (!g.safe && g.comets.some(function (c) { return near(s, c, SIZE[c.size] + 9); })) {
            g.lives--;
            play('hit');
            if (g.lives > 0) newSaucer();
            else {
                g.over = true;
                play('over', 0.6);
                keepBest(g.score);
            }
        }
        if (!g.over && !g.comets.length) {
            g.wave++;
            play('wave');
            newWave();
        }
    }

    // ---- Drawing ---------------------------------------------------------------------------------------

    function line(points, colour) {
        draw.strokeStyle = colour;
        draw.lineWidth = 2;
        draw.beginPath();
        points.forEach(function (p, i) { draw[i ? 'lineTo' : 'moveTo'](p[0], p[1]); });
        draw.stroke();
    }

    function paintComet(c) {
        var r = SIZE[c.size], fast = Math.hypot(c.vx, c.vy) || 1;
        var ux = c.vx / fast, uy = c.vy / fast;
        // Its tail streams out behind.
        draw.globalAlpha = 0.45;
        [-0.6, 0, 0.6].forEach(function (side) {
            var x = c.x - uy * r * side, y = c.y + ux * r * side;
            var long = r * (side ? 1.8 : 2.6);
            line([[x - ux * r * 0.9, y - uy * r * 0.9], [x - ux * long, y - uy * long]], colours.mare);
        });
        draw.globalAlpha = 1;
        var points = c.shape.map(function (bump, i) {
            var a = i / c.shape.length * Math.PI * 2;
            return [c.x + Math.cos(a) * r * bump, c.y + Math.sin(a) * r * bump];
        });
        points.push(points[0]);
        line(points, colours.moon);
    }

    function paintSaucer() {
        var s = game.saucer;
        // Fades in and out while nothing can harm it: no flashing.
        draw.globalAlpha = game.safe ? 0.55 + 0.35 * Math.sin(game.safe * 6) : 1;
        draw.fillStyle = colours.green;
        draw.beginPath();
        draw.ellipse(s.x, s.y + 2, 14, 5.5, 0, 0, Math.PI * 2);
        draw.fill();
        draw.fillStyle = colours.moon;
        draw.beginPath();
        draw.arc(s.x, s.y - 1, 6, Math.PI, 0);
        draw.fill();
        // The little barrel shows which way it fires.
        line([[s.x + Math.cos(s.heading) * 14, s.y + Math.sin(s.heading) * 14],
            [s.x + Math.cos(s.heading) * 21, s.y + Math.sin(s.heading) * 21]], colours.yellow);
        draw.globalAlpha = 1;
    }

    function paint() {
        draw.setTransform(1, 0, 0, 1, 0, 0);
        draw.clearRect(0, 0, canvas.width, canvas.height);
        draw.setTransform(canvas.width / wide, 0, 0, canvas.height / high, 0, 0);
        game.comets.forEach(paintComet);
        draw.fillStyle = colours.yellow;
        game.shots.forEach(function (p) { draw.fillRect(p.x - 2, p.y - 2, 4, 4); });
        if (!game.over) paintSaucer();
    }

    // Only what has changed is written, so that the words are not redrawn sixty times a second.
    function say(part, words) {
        var at = box.querySelector('.cs-' + part);
        if (at.textContent !== words) at.textContent = words;
    }

    function words() {
        if (sound) say('sound', sound.muted() ? 'Unmute' : 'Mute');
        say('score', 'Score ' + game.score);
        say('wave', 'Wave ' + game.wave);
        say('lives', 'Saucers ' + Math.max(game.lives, 0));
        say('best', 'Best ' + Math.max(record, game.score));
        say('message', game.over ? 'THE COMETS WIN\nTouch to play again'
            : thumb ? ''
                : game.begun ? 'PAUSED\nTouch to carry on'
                    : 'Touch and drag to fly\nThe saucer fires by itself\nLift your thumb to pause');
    }

    function troubles() {
        return Array.prototype.map.call(document.querySelectorAll('.hc-message.bad, .hc-state.bad'), function (said) {
            return said.textContent.trim();
        });
    }

    // Whether the hand control shows trouble it was not showing before. What has cleared is forgotten, so that the
    // same trouble coming back is new again.
    function worse() {
        var now = troubles();
        var isNew = now.some(function (said) { return trouble.indexOf(said) < 0; });
        trouble = trouble.filter(function (said) { return now.indexOf(said) >= 0; });
        return isNew;
    }

    // A question, a warning, a lost link or new trouble on the hand control, or another screen, has the game put away.
    function needed() {
        return location.href !== from || worse()
            || !!document.querySelector('.hc-sheet, .hc-emergency, .hc-watchdog, #hc-lost:not([hidden])');
    }

    function loop(now) {
        if (!box) return;
        if (needed()) { close(); return; }
        // A long gap, as when the phone was asleep, is not played through.
        var t = Math.min((now - (last || now)) / 1000, 0.05);
        last = now;
        // Time passes only under a thumb, and not while a dialog is over the game.
        var flying = !!thumb && !game.over && !document.querySelector('.confirm-backdrop:not(.closed)');
        if (flying) step(t);
        if (sound) sound.hum(flying && !game.over && !sound.muted());
        paint();
        words();
        frame = requestAnimationFrame(loop);
    }

    // ---- The thumb -------------------------------------------------------------------------------------

    // Whether the thumb that came down is still there: its drag is held for as long as it is.
    function there() {
        try { return canvas.hasPointerCapture(thumb.id); } catch (ignored) { return false; }
    }

    function down(e) {
        e.preventDefault();
        // A second finger is not the thumb. A thumb whose lift was never heard of gives way to the next touch.
        if (thumb && e.pointerId !== thumb.id && there()) return;
        if (game.over) newGame();
        if (sound) sound.wake();
        game.begun = true;
        thumb = { id: e.pointerId, fromX: e.clientX, fromY: e.clientY, x: e.clientX, y: e.clientY };
        // The drag is still ours when the thumb strays over the top bar.
        try { canvas.setPointerCapture(e.pointerId); } catch (ignored) { /* no such pointer to hold */ }
    }

    function move(e) {
        if (!thumb || e.pointerId !== thumb.id) return;
        thumb.x = e.clientX;
        thumb.y = e.clientY;
    }

    function lift(e) {
        if (thumb && e.pointerId === thumb.id) thumb = null;
    }

    // ---- Opening and closing ---------------------------------------------------------------------------

    function fit() {
        var sharp = window.devicePixelRatio || 1;
        wide = canvas.clientWidth || 1;
        high = canvas.clientHeight || 1;
        canvas.width = Math.round(wide * sharp);
        canvas.height = Math.round(high * sharp);
    }

    function addStyle(id, css) {
        if (document.getElementById(id)) return;
        var sheet = document.createElement('style');
        sheet.id = id;
        sheet.textContent = css;
        document.head.appendChild(sheet);
    }

    function open() {
        addStyle('sweeper-style', style);
        box = document.createElement('div');
        box.className = 'sweeper';
        box.setAttribute('role', 'dialog');
        box.setAttribute('aria-label', 'Comet Sweeper');
        box.innerHTML = '<canvas></canvas><div class="cs-hud"><strong>COMET SWEEPER</strong><span class="cs-score"></span>'
            + '<span class="cs-wave"></span><span class="cs-lives"></span><span class="cs-best"></span></div>'
            + '<div class="cs-message"></div><button type="button" aria-label="Close" title="Close">\u00d7</button>'
            + '<button type="button" class="cs-sound" title="Turn the game\u2019s sounds on or off"></button>';
        document.body.appendChild(box);
        // The hand control has colours of its own, and a red mode: the game takes them, and the whole screen.
        var hand = document.querySelector('.hc-page');
        if (hand) {
            var its = getComputedStyle(hand);
            box.style.top = '0';
            [['moon', 'fg'], ['mare', 'dim'], ['green', 'warn'], ['yellow', 'fg']].forEach(function (pair) {
                box.style.setProperty('--' + pair[0], its.getPropertyValue('--' + pair[1]).trim());
            });
        }
        from = location.href;
        trouble = troubles();
        canvas = box.querySelector('canvas');
        draw = canvas.getContext('2d');
        // The theme's colours, so that a night screen stays red.
        var theme = getComputedStyle(box);
        colours = {};
        ['moon', 'mare', 'green', 'yellow'].forEach(function (name) {
            colours[name] = theme.getPropertyValue('--' + name).trim();
        });
        canvas.addEventListener('pointerdown', down);
        canvas.addEventListener('pointermove', move);
        canvas.addEventListener('pointerup', lift);
        canvas.addEventListener('pointercancel', lift);
        canvas.addEventListener('lostpointercapture', lift);
        fit();
        sound = window.GsmSound ? window.GsmSound.open('sweeper') : null;
        var quiet = box.querySelector('.cs-sound');
        quiet.hidden = !sound;
        quiet.addEventListener('click', function () {
            if (!sound) return;
            sound.mute(!sound.muted());
            words();
        });
        thumb = null;
        last = 0;
        record = best();
        newGame();
        words();
        frame = requestAnimationFrame(loop);
    }

    function close() {
        if (!box) return;
        if (sound) sound.close();
        sound = null;
        keepBest(game.score);
        cancelAnimationFrame(frame);
        run = 0;
        thumb = null;
        box.remove();
        box = null;
    }

    // How many taps have come in a row at one spot, each soon after the one before it, the first of them on the crescent.
    var run = 0, latest = null;
    function count(e) {
        var more = run && e.timeStamp - latest.timeStamp < 600
            && Math.hypot(e.clientX - latest.clientX, e.clientY - latest.clientY) < 30;
        run = more ? run + 1 : e.target.closest && e.target.closest('header .brand-mark') ? 1 : 0;
        latest = e;
        return run;
    }

    // The fifth tap on the crescent opens the game, and any more in the same run are not for it. After that a tap
    // anywhere else, such as on the top bar, puts the game away and does its own work.
    document.addEventListener('click', function (e) {
        var taps = count(e);
        if (!box && e.target.closest && e.target.closest('.hc-game')) {
            open();
            return;
        }
        if (!box) {
            if (taps !== 5 || matchMedia('(hover: hover) and (pointer: fine)').matches) return;
            open();
            return;
        }
        if (taps > 5 && e.target.closest && e.target.closest('header .brand-mark')) return;
        if (!box.contains(e.target) || e.target.closest('button:not(.cs-sound)')) {
            close();
            run = taps;
        }
    }, true);

    window.addEventListener('resize', function () { if (box) fit(); });

    // ---- The hand control's View button, held down -----------------------------------------------------

    var holding = 0, start = null, swallow = null;

    function list(on) {
        document.documentElement.classList.toggle('hc-game-shown', on);
    }

    function letGo() {
        clearTimeout(holding);
        holding = 0;
    }

    document.addEventListener('pointerdown', function (e) {
        var button = e.target.closest && e.target.closest('.hc-view-open');
        letGo();
        swallow = null;
        if (!button) return;
        start = e;
        holding = setTimeout(function () {
            holding = 0;
            var on = !document.documentElement.classList.contains('hc-game-shown');
            list(on);
            // Listed, once asked for, for as long as the program stays open on this phone.
            try {
                if (on) sessionStorage.setItem(SHOWN, '1');
                else sessionStorage.removeItem(SHOWN);
            } catch (ignored) { /* no storage: until the page is loaded again */ }
            // The menu is opened by the button's own click, which a long press does not always give.
            if (!button.parentElement.open) button.click();
            // Where lifting the finger does give one, it must not shut the menu again.
            swallow = button;
        }, HOLD);
    }, true);
    document.addEventListener('pointerup', letGo, true);
    document.addEventListener('pointercancel', letGo, true);
    document.addEventListener('pointermove', function (e) {
        if (holding && Math.hypot(e.clientX - start.clientX, e.clientY - start.clientY) > 30) letGo();
    }, true);
    // On the window, so that the page's own menu never hears of the click.
    window.addEventListener('click', function (e) {
        if (swallow && swallow.contains(e.target)) {
            e.stopPropagation();
            e.preventDefault();
        }
        swallow = null;
    }, true);
    window.addEventListener('contextmenu', function (e) {
        if (e.target.closest && e.target.closest('.hc-view-open')) e.preventDefault();
    }, true);
    try { if (sessionStorage.getItem(SHOWN)) list(true); } catch (ignored) { /* no storage */ }

    // A thumb on a phone needs more than the little crescent to aim at, and quick taps must not zoom the page.
    addStyle('sweeper-mark-style', '@media (hover: none), (pointer: coarse) { header .brand-mark { position: relative; touch-action: manipulation; } header .brand-mark::after { content: ""; position: absolute; inset: -10px -6px -10px -10px; } }');
})();
