// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// The sounds of the easter eggs: the two games behind the little crescent (busters.js and sweeper.js) and the music of
// the story behind the moon (moon.js). The browser makes them all, so there are no sound files. Silenced by the button
// in any of them, and that is remembered. Nothing here talks to the server.
(function () {
    'use strict';
    var QUIET = 'gsm-eggs-muted';
    var NOTE = { C: 0, D: 2, E: 4, F: 5, G: 7, A: 9, B: 11 };

    function hz(name) {
        var m = /^([A-G])([#b]?)(\d)$/.exec(name);
        var semi = NOTE[m[1]] + (m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0) + (Number(m[3]) + 1) * 12;
        return 440 * Math.pow(2, (semi - 69) / 12);
    }

    // One tone with its own shape: a rise, a hold and a fade, so that nothing clicks.
    function tone(ctx, out, o) {
        var osc = ctx.createOscillator(), gain = ctx.createGain(), last = gain;
        var at = o.at, attack = o.attack || 0.008, release = o.release || 0.08, hold = Math.max(o.length - release, attack);
        osc.type = o.type || 'sine';
        osc.frequency.setValueAtTime(o.from, at);
        if (o.to) osc.frequency.exponentialRampToValueAtTime(o.to, at + o.length);
        if (o.detune) osc.detune.value = o.detune;
        gain.gain.setValueAtTime(0, at);
        gain.gain.linearRampToValueAtTime(o.level, at + attack);
        gain.gain.setValueAtTime(o.level * (o.sag || 1), at + hold);
        gain.gain.linearRampToValueAtTime(0, at + hold + release);
        osc.connect(gain);
        if (o.cut) {
            var filter = ctx.createBiquadFilter();
            filter.type = 'lowpass';
            filter.frequency.value = o.cut;
            last.connect(filter);
            last = filter;
        }
        last.connect(out);
        osc.start(at);
        osc.stop(at + hold + release + 0.02);
    }

    function noise(ctx, out, o) {
        var length = Math.ceil(ctx.sampleRate * o.length), buffer = ctx.createBuffer(1, length, ctx.sampleRate);
        var data = buffer.getChannelData(0), seed = 7;
        for (var i = 0; i < length; i++) {
            seed = (seed * 16807) % 2147483647;
            data[i] = (seed / 1073741823.5 - 1) * Math.pow(1 - i / length, o.fall || 2);
        }
        var source = ctx.createBufferSource(), filter = ctx.createBiquadFilter(), gain = ctx.createGain();
        source.buffer = buffer;
        filter.type = o.kind || 'lowpass';
        filter.frequency.value = o.cut;
        gain.gain.value = o.level;
        source.connect(filter).connect(gain).connect(out);
        source.start(o.at);
    }

    // A tune is "note:beats" words; "-" rests. Notes joined by "+" sound together.
    function tune(ctx, out, at, beat, words, voice) {
        var t = at;
        words.trim().split(/\s+/).forEach(function (word) {
            var parts = word.split(':'), length = Number(parts[1]) * beat;
            if (parts[0] !== '-') parts[0].split('+').forEach(function (name) { voice(ctx, out, hz(name), t, length); });
            t += length;
        });
        return t - at;
    }

    // ---- The story's music: Wagner's Ride of the Valkyries (the composition is public domain), arranged here ------------

    var BEAT = 0.66; // one dotted quarter of the 9/8 bar

    // The notes of the whole ride, in the order they sound, and how long it lasts.
    function ride() {
        var notes = [], bar = 0;

        function add(beat, kind, f, beats, level) { notes.push({ at: beat * BEAT, kind: kind, f: f, len: beats * BEAT, level: level }); }

        // "note:beats" words from a beat on.
        function line(from, words, kind, level, shift) {
            var b = from;
            words.trim().split(/\s+/).forEach(function (word) {
                var parts = word.split(':'), length = Number(parts[1]);
                add(b, kind, hz(parts[0]) * Math.pow(2, (shift || 0) / 12), length, level);
                b += length;
            });
        }

        // The four bars of the theme; the first note leads in from the bar before.
        function figure(a, b) { return a + ':.5 ' + b + ':.1667 ' + a + ':.3333 '; }
        var MINOR = 'F#3:.3333 ' + figure('B3', 'F#3') + 'D4:1 B3:1 ' + figure('D4', 'B3') + 'F#4:1 D4:1 ' + figure('F#4', 'D4') + 'A4:1 A3:1 ' + figure('D4', 'A3') + 'F#4:2';
        var MAJOR = 'A3:.3333 ' + figure('D4', 'A3') + 'F#4:1 D4:1 ' + figure('F#4', 'D4') + 'A4:1 F#4:1 ' + figure('A4', 'F#4') + 'C#5:1 C#4:1 ' + figure('F#4', 'C#4') + 'A4:2';
        var GLORY = 'F#3:.3333 ' + figure('B3', 'F#3') + 'D#4:1 B3:1 ' + figure('D#4', 'B3') + 'F#4:1 D#4:1 ' + figure('F#4', 'D#4') + 'B4:1 B3:1 ' + figure('D#4', 'B3') + 'F#4:2';

        var CHORD = {
            Bm: ['B2', 'D3', 'F#3'], B: ['B2', 'D#3', 'F#3'], D: ['D3', 'F#3', 'A3'], A: ['A2', 'C#3', 'E3'],
            'F#m': ['F#2', 'A2', 'C#3'], G: ['G2', 'B2', 'D3'], 'F#': ['F#2', 'A#2', 'C#3'], E: ['E3', 'G#3', 'B3']
        };

        function pad(at, chord, level) {
            CHORD[chord].forEach(function (n) { add(at * 3, 'pad', hz(n), 3, level); });
        }
        // The horses: long, short, short, three times a bar.
        function gallop(at, chord, level) {
            var f = hz(CHORD[chord][0]);
            for (var i = 0; i < 3; i++) {
                add(at * 3 + i, 'low', f, 0.42, level);
                add(at * 3 + i + 0.5, 'low', f, 0.15, level * 0.7);
                add(at * 3 + i + 0.6667, 'low', f, 0.3, level * 0.85);
            }
        }
        // The wind: strings rushing up through the chord, once a beat.
        function rush(at, chord, level) {
            var up = CHORD[chord].map(hz);
            for (var i = 0; i < 3; i++)
                for (var k = 0; k < 6; k++) add(at * 3 + i + k / 6, 'run', up[k % 3] * (k < 3 ? 4 : 8), 0.2, level * (0.5 + k / 10));
        }
        function trill(at, note, level) {
            for (var k = 0; k < 24; k++) add(at * 3 + k / 8, 'flute', hz(note) * (k % 2 ? Math.pow(2, 1 / 12) : 1), 0.14, level);
        }
        function crash(beat, level) { add(beat, 'crash', 0, 2.5, level); add(beat, 'drum', hz('B1'), 1, level); }

        function theme(tune, chords, o) {
            var from = bar * 3 - 0.3333;
            line(Math.max(from, 0), tune, 'horn', o.level, o.shift);
            if (o.low) line(Math.max(from, 0), tune, 'horn', o.level * 0.7, (o.shift || 0) - 12);
            if (o.high) line(Math.max(from, 0), tune, 'trumpet', o.level * 0.55, (o.shift || 0) + 12);
            chords.forEach(function (chord, i) {
                pad(bar + i, chord, o.level * 0.45);
                gallop(bar + i, chord, o.level * 1.1);
                rush(bar + i, chord, o.level * 0.35);
            });
            if (o.crash) crash(bar * 3, o.level * 6);
            bar += chords.length;
        }
        // The riders' call: a shout that leaps, answered higher.
        function cries(chords, calls, level) {
            chords.forEach(function (chord, i) {
                pad(bar + i, chord, level * 0.6);
                rush(bar + i, chord, level * 0.4);
                if (i % 2 === 0) gallop(bar + i, chord, level);
            });
            calls.forEach(function (call, i) {
                line((bar + i * 2) * 3, call[0] + ':.5 ' + call[0] + ':.1667 ' + call[0] + ':.3333 ' + call[1] + ':2', 'trumpet', level, 0);
                line((bar + i * 2 + 1) * 3, call[1] + ':.5 ' + call[0] + ':.1667 ' + call[1] + ':.3333 ' + call[2] + ':2', 'horn', level, 0);
            });
            bar += chords.length;
        }
        function storm(bars, level) {
            for (var i = 0; i < bars; i++) {
                var grow = level * (0.45 + 0.55 * i / bars), chord = i % 4 < 2 ? 'Bm' : 'F#m';
                trill(bar + i, i % 2 ? 'B5' : 'F#5', grow * 0.5);
                rush(bar + i, chord, grow * 0.45);
                if (i >= 2) { gallop(bar + i, chord, grow); pad(bar + i, chord, grow * 0.4); }
            }
            bar += bars;
        }

        var BM = ['Bm', 'Bm', 'D', 'D'], DM = ['D', 'D', 'A', 'F#m'], FSM = ['F#m', 'F#m', 'A', 'A'], BMAJ = ['B', 'B', 'B', 'B'];

        storm(8, 0.05);
        theme(MINOR, BM, { level: 0.045 });
        theme(MAJOR, DM, { level: 0.048 });
        theme(MINOR, BM, { level: 0.055, low: true, crash: true });
        theme(MAJOR, DM, { level: 0.055, low: true });
        cries(['Bm', 'Bm', 'D', 'D', 'G', 'G', 'F#', 'F#'], [['F#4', 'B4', 'D5'], ['A4', 'D5', 'F#5'], ['B4', 'D5', 'G5'], ['A#4', 'C#5', 'F#5']], 0.045);
        theme(MINOR, FSM, { level: 0.05, shift: -5, low: true });
        theme(MINOR, FSM, { level: 0.045, shift: 7 });
        storm(8, 0.045);
        theme(MINOR, BM, { level: 0.035 });
        theme(MAJOR, DM, { level: 0.042 });
        cries(['D', 'D', 'G', 'G', 'Bm', 'Bm', 'F#', 'F#'], [['A4', 'D5', 'F#5'], ['B4', 'D5', 'G5'], ['F#4', 'B4', 'D5'], ['A#4', 'C#5', 'F#5']], 0.05);
        storm(8, 0.06);
        theme(MINOR, BM, { level: 0.058, low: true, crash: true });
        theme(MAJOR, DM, { level: 0.058, low: true, high: true });
        theme(GLORY, BMAJ, { level: 0.06, low: true, crash: true });
        theme(GLORY, BMAJ, { level: 0.058, low: true, high: true });
        cries(['B', 'B', 'E', 'E', 'B', 'B', 'F#', 'F#'], [['F#4', 'B4', 'D#5'], ['G#4', 'B4', 'E5'], ['B4', 'D#5', 'F#5'], ['A#4', 'C#5', 'F#5']], 0.05);
        theme(GLORY, BMAJ, { level: 0.065, low: true, high: true, crash: true });

        // The end: the wind falls away down the scale, then three blows and the long last chord.
        var down = ['B5', 'A#5', 'G#5', 'F#5', 'E5', 'D#5', 'C#5', 'B4', 'A#4', 'G#4', 'F#4', 'E4', 'D#4', 'C#4', 'B3', 'A#3', 'G#3', 'F#3'];
        for (var i = 0; i < 36; i++) add(bar * 3 + i / 6, 'run', hz(down[i % down.length]), 0.2, 0.03);
        pad(bar, 'B', 0.03);
        pad(bar + 1, 'F#', 0.03);
        gallop(bar, 'B', 0.06);
        gallop(bar + 1, 'F#', 0.07);
        bar += 2;
        [0, 1, 2].forEach(function (k) {
            crash(bar * 3 + k, 0.35);
            ['B2', 'F#3', 'B3', 'D#4', 'F#4', 'B4'].forEach(function (n) { add(bar * 3 + k, 'horn', hz(n), 0.6, 0.04); });
        });
        bar += 1;
        crash(bar * 3, 0.45);
        ['B1', 'B2', 'F#3', 'B3', 'D#4', 'F#4', 'B4'].forEach(function (n) { add(bar * 3, 'horn', hz(n), 7, 0.04); });
        for (var r = 0; r < 42; r++) add(bar * 3 + r / 6, 'drum', hz('B1'), 0.2, 0.12 + r / 300);
        bar += 3;

        notes.sort(function (a, b) { return a.at - b.at; });
        return { notes: notes, lasts: bar * 3 * BEAT };
    }

    // One note of it, on its instrument.
    function sing(ctx, out, note, from) {
        var at = from + note.at, f = note.f, v = note.level;
        function saws(detunes, o) {
            detunes.forEach(function (detune) {
                tone(ctx, out, { type: o.type || 'sawtooth', from: f, detune: detune, at: at, length: o.length, level: o.level, attack: o.attack, release: o.release, cut: o.cut, sag: 0.85 });
            });
        }
        if (note.kind === 'horn') saws([-7, 7], { length: note.len * 0.96, level: v, attack: 0.03, release: 0.09, cut: Math.min(f * 6, 4200) });
        else if (note.kind === 'trumpet') saws([-4, 4], { type: 'square', length: note.len * 0.95, level: v * 0.6, attack: 0.02, release: 0.08, cut: Math.min(f * 5, 5200) });
        else if (note.kind === 'pad') saws([-10, 10], { length: note.len, level: v * 0.7, attack: 0.15, release: 0.25, cut: Math.min(f * 4, 2200) });
        else if (note.kind === 'low') saws([0], { length: note.len, level: v, attack: 0.012, release: 0.05, cut: 900 });
        else if (note.kind === 'run') saws([0], { length: note.len, level: v * 0.75, attack: 0.01, release: 0.08, cut: 5000 });
        else if (note.kind === 'flute') saws([0], { type: 'triangle', length: note.len, level: v, attack: 0.01, release: 0.04 });
        else if (note.kind === 'drum') tone(ctx, out, { from: f * 1.6, to: f, at: at, length: Math.min(note.len, 0.5), level: v, release: 0.2 });
        else noise(ctx, out, { at: at, length: 2, kind: 'highpass', cut: 5000, level: v * 0.5, fall: 3 });
    }

    // A piece too long to hand the browser at once: its notes, and how loud it is beside the games.
    // The notes are made the first time they are asked for, not when the page loads.
    function piece(make, gain) {
        var made = null;
        function get() { return made || (made = make()); }
        var play = function (ctx, to, at) {
            var out = level(ctx, to, gain);
            get().notes.forEach(function (note) { sing(ctx, out, note, at); });
            return get().lasts;
        };
        Object.defineProperty(play, 'notes', { get: function () { return get().notes; } });
        Object.defineProperty(play, 'lasts', { get: function () { return get().lasts; } });
        play.long = true;
        play.gain = gain;
        return play;
    }

    function level(ctx, to, gain) {
        var out = ctx.createGain();
        out.gain.value = gain;
        out.connect(to);
        return out;
    }

    // Each makes its sound from a moment on and says how long it lasts.
    var SOUNDS = {
        busters: {
            fire: function (ctx, out, at) {
                tone(ctx, out, { type: 'square', from: 900, to: 260, at: at, length: 0.12, level: 0.12, cut: 2500 });
                return 0.12;
            },
            cloud: function (ctx, out, at) {
                noise(ctx, out, { at: at, length: 0.3, cut: 700, level: 0.6 });
                return 0.3;
            },
            moth: function (ctx, out, at) {
                for (var i = 0; i < 7; i++) {
                    tone(ctx, out, { type: 'triangle', from: 620 - i * 30, at: at + i * 0.035, length: 0.03, level: 0.25, release: 0.015 });
                }
                return 0.25;
            },
            lamp: function (ctx, out, at) {
                tone(ctx, out, { from: 1760, at: at, length: 0.45, level: 0.2, release: 0.4 });
                tone(ctx, out, { from: 2637, at: at, length: 0.35, level: 0.1, release: 0.3 });
                return 0.45;
            },
            hit: function (ctx, out, at) {
                tone(ctx, out, { from: 160, to: 60, at: at, length: 0.4, level: 0.6 });
                noise(ctx, out, { at: at, length: 0.2, cut: 400, level: 0.5 });
                return 0.4;
            },
            wave: function (ctx, out, at) { return chime(ctx, out, at); },
            over: function (ctx, out, at) { return over(ctx, out, at); },
            // One step of the march: four notes, going down.
            march: function (ctx, out, at, n) {
                tone(ctx, out, { type: 'square', from: hz(['E3', 'D3', 'C3', 'B2'][n % 4]), at: at, length: 0.1, level: 0.22, cut: 700 });
                return 0.1;
            }
        },
        story: {
            valkyries: piece(ride, 2.15)
        },
        sweeper: {
            fire: function (ctx, out, at) {
                tone(ctx, out, { type: 'triangle', from: 1500, to: 900, at: at, length: 0.03, level: 0.07, release: 0.02 });
                return 0.03;
            },
            comet1: function (ctx, out, at) {
                noise(ctx, out, { at: at, length: 0.15, cut: 2600, level: 0.35 });
                return 0.15;
            },
            comet2: function (ctx, out, at) {
                noise(ctx, out, { at: at, length: 0.28, cut: 1300, level: 0.45 });
                return 0.28;
            },
            comet3: function (ctx, out, at) {
                noise(ctx, out, { at: at, length: 0.5, cut: 650, level: 0.7 });
                tone(ctx, out, { from: 140, to: 70, at: at, length: 0.35, level: 0.3 });
                return 0.5;
            },
            hit: function (ctx, out, at) {
                tone(ctx, out, { type: 'sawtooth', from: 440, to: 90, at: at, length: 0.55, level: 0.22, cut: 1800 });
                return 0.55;
            },
            wave: function (ctx, out, at) { return chime(ctx, out, at); },
            over: function (ctx, out, at) { return over(ctx, out, at); }
        }
    };

    function chime(ctx, out, at) {
        return tune(ctx, out, at, 0.12, 'C5:1 E5:1 G5:3', function (c, o, f, t, length) {
            tone(c, o, { type: 'triangle', from: f, at: t, length: length, level: 0.3, release: length * 0.6 });
        });
    }

    function over(ctx, out, at) {
        return tune(ctx, out, at, 0.34, 'G4:1 Eb4:1 C4:1 G3:3', function (c, o, f, t, length) {
            tone(c, o, { type: 'triangle', from: f, at: t, length: length * 0.95, level: 0.35, release: 0.25 });
        });
    }


    // ---- One game's sounds, while it is open -----------------------------------------------------------

    function muted() {
        try { return localStorage.getItem(QUIET) === '1'; } catch (e) { return false; }
    }

    function open(game) {
        var ctx = null, out = null, drone = null, silent = muted(), humming = false, closed = false;
        var held = false, until = 0, long = null, feeder = 0;

        // Made, and woken, only from a click or a touch, as browsers ask. Where there is no sound to be had, none is.
        function ready() {
            if (closed) return false;
            try {
                if (!ctx) {
                    var Audio = window.AudioContext || window.webkitAudioContext;
                    ctx = new Audio();
                    out = ctx.createGain();
                    out.gain.value = silent ? 0 : 0.7;
                    var limit = ctx.createDynamicsCompressor();
                    out.connect(limit);
                    limit.connect(ctx.destination);
                }
                if (ctx.state === 'suspended' && !document.hidden && !held) ctx.resume();
                return true;
            } catch (e) {
                return false;
            }
        }

        // The quiet drone under a game being flown. It is made once, and faded in and out.
        function makeDrone() {
            drone = ctx.createGain();
            drone.gain.value = 0;
            drone.connect(out);
            [[110, 0.07], [110.6, 0.07], [165, 0.045], [220.4, 0.025]].forEach(function (part) {
                var osc = ctx.createOscillator(), level = ctx.createGain();
                osc.frequency.value = part[0];
                level.gain.value = part[1];
                osc.connect(level);
                level.connect(drone);
                osc.start();
            });
        }

        // Nothing goes on sounding from a window that cannot be seen.
        function seen() {
            if (!ctx || closed) return;
            if (document.hidden) ctx.suspend();
            else if (!held) ctx.resume();
        }

        document.addEventListener('visibilitychange', seen);
        ready();

        // The long piece's notes that are about to be heard. Muted, its place is kept and no note is made: only the
        // notes whose moment has gone are passed over, so that unmuting is heard at once, from where the piece would
        // have been. A note whose moment has gone is not made late.
        function feed() {
            if (!long) return;
            var now = ctx.currentTime, gone = now - 0.05, to = silent ? gone : now + 1.5;
            while (long.next < long.notes.length && long.from + long.notes[long.next].at < to) {
                var note = long.notes[long.next++];
                if (!silent && long.from + note.at >= gone) sing(ctx, long.to, note, long.from);
            }
        }

        function play(name, after, n) {
            var sound = SOUNDS[game][name];
            // Muted, a game's sound is not made at all. The long piece is still begun, to keep its place.
            if ((silent && !sound.long) || !ready()) return;
            var at = ctx.currentTime + 0.01 + (after || 0);
            if (!sound.long) {
                until = at + sound(ctx, out, at, n || 0);
                return;
            }
            long = { notes: sound.notes, next: 0, from: at, to: level(ctx, out, sound.gain) };
            until = at + sound.lasts;
            feed();
            if (!feeder) feeder = setInterval(feed, 200);
        }

        return {
            play: play,
            // Plays it again once the last has ended and so many seconds have gone by.
            again: function (name, rest) {
                if (ctx && !held && ctx.currentTime >= until + rest) play(name);
            },
            // Stops where it is, to carry on from there.
            hold: function (on) {
                held = on;
                if (!ctx || closed) return;
                if (on) ctx.suspend();
                else ready();
            },
            hum: function (on) {
                if (on === humming || !ready()) return;
                humming = on;
                if (!drone) makeDrone();
                drone.gain.setTargetAtTime(on ? 1 : 0, ctx.currentTime, on ? 0.5 : 0.08);
            },
            wake: function () { ready(); },
            muted: function () { return silent; },
            mute: function (on) {
                silent = on;
                try { localStorage.setItem(QUIET, on ? '1' : '0'); } catch (e) { /* no storage: for this game only */ }
                if (!ready()) return;
                out.gain.value = on ? 0 : 0.7;
                // The long piece carries on now, not at the feeder's next turn.
                if (!on) feed();
            },
            close: function () {
                if (closed) return;
                closed = true;
                clearInterval(feeder);
                document.removeEventListener('visibilitychange', seen);
                if (ctx) ctx.close();
            }
        };
    }

    window.GsmSound = {
        open: open,
        names: function (game) { return Object.keys(SOUNDS[game]); },
        // Makes a sound into any sound context, so that it can be measured without being heard.
        render: function (game, name, ctx, to, at) { return SOUNDS[game][name](ctx, to, at, 0); }
    };
})();
