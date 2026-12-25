// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Cloud Busters: click five times on the little crescent moon at the top left, and the telescope fires photons at the clouds,
// moths and porch lights that mean to spoil the night. It opens under the top bar, so that STOP ALL stays in reach,
// and behind dialogs and pop-up notices. For a computer, with a mouse and keyboard: a phone or tablet gets no game.
// In English only, for fun. Nothing here talks to the server or a mount.
(function () {
    // The game is played on a board of this size, drawn as large as the space allows.
    var WIDE = 800, HIGH = 600;
    var SHIP = 560, GROUND = 525;
    var BEST = 'gsm-busters-best';
    var KEYS = ['ArrowLeft', 'ArrowRight', 'a', 'd', ' ', 'p', 'm', 'Enter', 'Escape'];

    var box = null, canvas, draw, game, held = {}, frame = 0, last = 0, colours, sound = null;
    // Where it was opened, and the best score: read when the game opens and when it is beaten, not at every frame.
    var from = '', record = 0;

    // Heard through eggsound.js, where that is loaded.
    function play(what, after, n) { if (sound) sound.play(what, after, n); }

    var style = [
        '.busters { position: fixed; top: var(--header-now, var(--header-height)); right: 0; bottom: 0; left: 0; z-index: 48; background: #000; color: var(--yellow); font-family: var(--font-code, monospace); outline: none; }',
        ':root[data-theme="day"] .busters { --moon: #e8e6df; --mare: #9aa4a6; --green: #52b788; --yellow: #f2c84b; --red: #ef6461; }',
        '.busters canvas { display: block; width: 100%; height: 100%; }',
        '.busters .bb-hud { position: absolute; top: 8px; left: 12px; right: 160px; display: flex; gap: 1.5rem; }',
        '.busters .bb-message { position: absolute; top: 45%; left: 0; right: 0; text-align: center; font-size: 1.6rem; white-space: pre-line; pointer-events: none; }',
        '.busters .bb-hint { position: absolute; left: 12px; bottom: 6px; margin: 0; color: var(--mare); font-size: 12px; }',
        '.busters button { position: absolute; top: 8px; right: 12px; background: transparent; border: 1px solid var(--mare); color: var(--mare); border-radius: 6px; font-size: 1.1rem; line-height: 1; padding: .3rem .6rem; }',
        '.busters button.bb-sound { right: 56px; font-size: 12px; padding: .42rem .6rem; }'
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
        game = { score: 0, lives: 3, wave: 1, x: WIDE / 2, reload: 0, shots: [], drops: [], over: false, paused: false, hit: 0, beat: 0, note: 0 };
        newWave();
    }

    function newWave() {
        var rows = ['lamp', 'moth', 'moth', 'cloud', 'cloud'];
        var lower = Math.min(game.wave - 1, 5) * 24;
        game.foes = [];
        rows.forEach(function (kind, r) {
            for (var c = 0; c < 9; c++)
                game.foes.push({ kind: kind, x: 150 + c * 62, y: 70 + lower + r * 40 });
        });
        game.way = 1;
        game.shots = [];
        game.drops = [];
        game.rain = 2;
        // Dew shields: little blocks that wear away, from either side.
        game.shields = [];
        for (var s = 0; s < 4; s++)
            for (var i = 0; i < 8; i++)
                for (var j = 0; j < 4; j++)
                    if (!(j === 3 && i > 1 && i < 6))
                        game.shields.push({ x: 115 + s * 170 + i * 9, y: 468 + j * 9 });
    }

    function shieldHit(p) {
        var at = game.shields.findIndex(function (b) {
            return p.x >= b.x - 1 && p.x <= b.x + 9 && p.y >= b.y && p.y <= b.y + 9;
        });
        if (at < 0) return false;
        game.shields.splice(at, 1);
        return true;
    }

    function step(t) {
        var g = game;
        if (g.over || g.paused) return;
        var move = (held.ArrowRight || held.d ? 1 : 0) - (held.ArrowLeft || held.a ? 1 : 0);
        g.x = Math.max(28, Math.min(WIDE - 28, g.x + move * 360 * t));
        g.hit = Math.max(0, g.hit - t);
        g.reload -= t;
        if (held[' '] && g.reload <= 0) {
            g.shots.push({ x: g.x, y: SHIP - 30 });
            g.reload = 0.35;
            play('fire');
        }

        // The weather marches: faster as it thins out and with each wave, and lower at each side of the sky.
        var pace = (18 + (45 - g.foes.length) * 2.2 + g.wave * 8) * g.way;
        var edge = false;
        g.foes.forEach(function (f) {
            f.x += pace * t;
            if ((g.way > 0 && f.x > WIDE - 35) || (g.way < 0 && f.x < 35)) edge = true;
        });
        if (edge) {
            g.way = -g.way;
            g.foes.forEach(function (f) { f.y += 18; });
        }

        // The march quickens as the sky thins out and with each wave.
        g.beat -= t;
        if (g.beat <= 0) {
            play('march', 0, g.note++);
            g.beat = Math.max(0.16, 0.14 + 0.48 * g.foes.length / 45 - (g.wave - 1) * 0.03);
        }

        g.rain -= t;
        if (g.rain <= 0 && g.foes.length) {
            var from = g.foes[Math.floor(Math.random() * g.foes.length)];
            // The lowest of that column drops it.
            g.foes.forEach(function (f) { if (Math.abs(f.x - from.x) < 30 && f.y > from.y) from = f; });
            g.drops.push({ x: from.x, y: from.y + 14 });
            g.rain = Math.max(0.35, 1.3 - g.wave * 0.12);
        }

        g.shots = g.shots.filter(function (s) {
            s.y -= 520 * t;
            if (s.y < 30 || shieldHit(s)) return false;
            var at = g.foes.findIndex(function (f) { return Math.abs(f.x - s.x) < 20 && Math.abs(f.y - s.y) < 15; });
            if (at < 0) return true;
            g.score += { lamp: 30, moth: 20, cloud: 10 }[g.foes[at].kind];
            play(g.foes[at].kind);
            g.foes.splice(at, 1);
            return false;
        });

        g.drops = g.drops.filter(function (d) {
            d.y += (190 + g.wave * 15) * t;
            if (d.y > HIGH || shieldHit(d)) return false;
            if (g.hit > 0 || Math.abs(d.x - g.x) > 22 || d.y < SHIP - 25 || d.y > SHIP + 18) return true;
            g.lives--;
            g.hit = 1.5;
            play('hit');
            return false;
        });

        if (g.lives <= 0 || g.foes.some(function (f) { return f.y >= GROUND - 20; })) {
            g.over = true;
            // After the thud, if it was a drop that ended it.
            play('over', g.hit > 0 ? 0.45 : 0);
            keepBest(g.score);
        } else if (!g.foes.length) {
            g.wave++;
            play('wave');
            newWave();
        }
    }

    // ---- Drawing ---------------------------------------------------------------------------------------

    function circle(x, y, r) {
        draw.beginPath();
        draw.arc(x, y, r, 0, Math.PI * 2);
        draw.fill();
    }

    function cloud(f) {
        draw.fillStyle = colours.mare;
        circle(f.x - 10, f.y + 2, 8);
        circle(f.x, f.y - 4, 11);
        circle(f.x + 11, f.y + 2, 8);
        draw.fillRect(f.x - 10, f.y + 2, 21, 8);
    }

    function moth(f) {
        var flap = Math.sin(last / 90 + f.x) * 5;
        draw.fillStyle = colours.green;
        [-1, 1].forEach(function (side) {
            draw.beginPath();
            draw.moveTo(f.x, f.y);
            draw.lineTo(f.x + side * 18, f.y - 10 + flap);
            draw.lineTo(f.x + side * 12, f.y + 9);
            draw.fill();
        });
        draw.fillRect(f.x - 2, f.y - 9, 4, 18);
    }

    function lamp(f) {
        draw.fillStyle = colours.yellow;
        circle(f.x, f.y, 8);
        draw.fillRect(f.x - 9, f.y - 14, 18, 5);
        draw.strokeStyle = colours.yellow;
        draw.lineWidth = 2;
        for (var a = 0.2; a < 3; a += 0.68) {
            draw.beginPath();
            draw.moveTo(f.x + Math.cos(a) * 11, f.y + Math.sin(a) * 11);
            draw.lineTo(f.x + Math.cos(a) * 17, f.y + Math.sin(a) * 17);
            draw.stroke();
        }
    }

    function telescope(x) {
        // Blinks for a moment after a raindrop finds it.
        if (game.hit > 0 && Math.floor(game.hit * 10) % 2) return;
        draw.strokeStyle = colours.mare;
        draw.lineWidth = 3;
        draw.beginPath();
        draw.moveTo(x, SHIP);
        draw.lineTo(x - 18, SHIP + 20);
        draw.moveTo(x, SHIP);
        draw.lineTo(x + 18, SHIP + 20);
        draw.moveTo(x, SHIP);
        draw.lineTo(x, SHIP + 20);
        draw.stroke();
        draw.fillStyle = colours.moon;
        draw.fillRect(x - 8, SHIP - 28, 16, 30);
        draw.fillRect(x - 11, SHIP - 32, 22, 6);
    }

    function paint() {
        var s = Math.min(canvas.width / WIDE, canvas.height / HIGH);
        draw.setTransform(1, 0, 0, 1, 0, 0);
        draw.clearRect(0, 0, canvas.width, canvas.height);
        draw.setTransform(s, 0, 0, s, (canvas.width - WIDE * s) / 2, (canvas.height - HIGH * s) / 2);
        var kinds = { cloud: cloud, moth: moth, lamp: lamp };
        game.foes.forEach(function (f) { kinds[f.kind](f); });
        draw.fillStyle = colours.green;
        game.shields.forEach(function (b) { draw.fillRect(b.x, b.y, 8, 8); });
        draw.fillStyle = colours.yellow;
        game.shots.forEach(function (p) { draw.fillRect(p.x - 1.5, p.y - 8, 3, 12); });
        draw.fillStyle = colours.moon;
        game.drops.forEach(function (d) { circle(d.x, d.y, 3.5); });
        telescope(game.x);
    }

    // Only what has changed is written, so that the words are not redrawn sixty times a second.
    function say(part, words) {
        var at = box.querySelector('.bb-' + part);
        if (at.textContent !== words) at.textContent = words;
    }

    function words() {
        if (sound) say('sound', sound.muted() ? 'Unmute' : 'Mute');
        say('score', 'Score ' + game.score);
        say('wave', 'Wave ' + game.wave);
        say('lives', 'Scopes ' + Math.max(game.lives, 0));
        say('best', 'Best ' + Math.max(record, game.score));
        say('message', game.over ? 'THE OVERCAST WINS\nEnter to play again' : game.paused ? 'PAUSED' : '');
    }

    function loop(now) {
        if (!box) return;
        // Another page shown underneath, as by the browser's Back, has the game put away.
        if (location.href !== from) { close(); return; }
        // A dialog over the game stops it. A long gap, as when the window was out of sight, is not played through.
        var t = Math.min((now - (last || now)) / 1000, 0.05);
        last = now;
        if (!document.querySelector('.confirm-backdrop:not(.closed)')) step(t);
        paint();
        words();
        frame = requestAnimationFrame(loop);
    }

    // ---- Opening, closing and the player --------------------------------------------------------------

    function fit() {
        canvas.width = canvas.clientWidth;
        canvas.height = canvas.clientHeight;
    }

    function open() {
        atOpen = document.activeElement;
        if (!document.getElementById('busters-style')) {
            var sheet = document.createElement('style');
            sheet.id = 'busters-style';
            sheet.textContent = style;
            document.head.appendChild(sheet);
        }
        box = document.createElement('div');
        box.className = 'busters';
        box.tabIndex = -1;
        box.setAttribute('role', 'dialog');
        box.setAttribute('aria-label', 'Cloud Busters');
        box.innerHTML = '<canvas></canvas><div class="bb-hud"><strong>CLOUD BUSTERS</strong><span class="bb-score"></span>'
            + '<span class="bb-wave"></span><span class="bb-lives"></span><span class="bb-best"></span></div>'
            + '<div class="bb-message"></div><button type="button" aria-label="Close" title="Close">\u00d7</button>'
            + '<button type="button" class="bb-sound" title="Turn the game\u2019s sounds on or off (M)"></button>'
            + '<p class="bb-hint">\u2190 \u2192 or A D move \u00b7 Space fire \u00b7 P pause \u00b7 M sound \u00b7 Esc close</p>';
        document.body.appendChild(box);
        canvas = box.querySelector('canvas');
        draw = canvas.getContext('2d');
        // The theme's colours, so that a night screen stays red.
        var theme = getComputedStyle(box);
        colours = {};
        ['moon', 'mare', 'green', 'yellow'].forEach(function (name) {
            colours[name] = theme.getPropertyValue('--' + name).trim();
        });
        fit();
        sound = window.GsmSound ? window.GsmSound.open('busters') : null;
        box.querySelector('.bb-sound').hidden = !sound;
        box.querySelector('.bb-sound').addEventListener('click', quieten);
        held = {};
        last = 0;
        from = location.href;
        record = best();
        newGame();
        words();
        box.focus();

        frame = requestAnimationFrame(loop);
    }

    function quieten() {
        if (!sound) return;
        sound.mute(!sound.muted());
        // The keys stay the game's, and Space does not press the button.
        box.focus();
        words();
    }

    function close() {
        if (!box) return;
        if (sound) sound.close();
        sound = null;
        keepBest(game.score);
        cancelAnimationFrame(frame);
        run = 0;
        box.remove();
        box = null;
    }

    // Some key events, such as a browser's own when it fills a box in, carry no key.
    function name(e) {
        var key = e.key || '';
        return key.length === 1 ? key.toLowerCase() : key;
    }

    // What had the keyboard when the game opened, and whether the keyboard has been moved since to something outside
    // the game: such as STOP ALL, a menu or a box to type in, reached with Tab. It goes by where the keyboard is and
    // not by the kind of thing that has it, as a list of kinds leaves some out.
    var atOpen = null;
    function aside(target) {
        return target && target.nodeType === 1 && target !== atOpen && target !== document.body
            && target !== document.documentElement && !box.contains(target);
    }

    // How many clicks have come in a row at one spot, each soon after the one before it, the first of them on the crescent.
    var run = 0, latest = null;
    function count(e) {
        var more = run && e.timeStamp - latest.timeStamp < 600
            && Math.hypot(e.clientX - latest.clientX, e.clientY - latest.clientY) < 30;
        run = more ? run + 1 : e.target.closest && e.target.closest('header .brand-mark') ? 1 : 0;
        latest = e;
        return run;
    }

    // The fifth click on the crescent opens the game, and any more in the same run are not for it. After that a click
    // anywhere else, such as on the top bar, puts the game away and does its own work.
    document.addEventListener('click', function (e) {
        var clicks = count(e);
        if (!box) {
            if (clicks !== 5 || !matchMedia('(hover: hover) and (pointer: fine)').matches) return;
            getSelection().removeAllRanges();
            open();
            return;
        }
        if (clicks > 5 && e.target.closest && e.target.closest('header .brand-mark')) return;
        if (box && (!box.contains(e.target) || e.target.closest('button:not(.bb-sound)'))) {
            close();
            run = clicks;
        }
    }, true);

    // The game takes its keys before the page does, so that Space does not press a button left behind it.
    window.addEventListener('keydown', function (e) {
        var key = name(e);
        if (!box || KEYS.indexOf(key) < 0 || e.ctrlKey || e.altKey || e.metaKey) return;
        if (e.target.closest && e.target.closest('.confirm-backdrop')) return;
        // What the keyboard was moved to is meant, whichever of the game's keys it is: the game is put away and the key
        // does its work there, as a click there would.
        if (aside(e.target)) { close(); return; }
        e.preventDefault();
        e.stopPropagation();
        if (key === 'Escape') { close(); return; }
        if (key === 'p') { if (!e.repeat) game.paused = !game.paused; }
        else if (key === 'm') { if (!e.repeat) quieten(); }
        else if (key === 'Enter') { if (game.over) newGame(); }
        else held[key] = true;
        words();
    }, true);
    window.addEventListener('keyup', function (e) { held[name(e)] = false; }, true);
    window.addEventListener('blur', function () { held = {}; });
    window.addEventListener('resize', function () { if (box) fit(); });
})();
