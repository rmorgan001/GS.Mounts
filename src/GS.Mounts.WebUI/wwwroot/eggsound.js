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

    function brass(level) {
        return function (ctx, out, f, at, length) {
            [-6, 6].forEach(function (detune) {
                tone(ctx, out, { type: 'sawtooth', from: f, detune: detune, at: at, length: length * 0.98, level: level, attack: 0.05, release: 0.12, cut: Math.min(f * 6, 5000), sag: 0.8 });
            });
        };
    }

    function strings(level) {
        return function (ctx, out, f, at, length) {
            [-9, 0, 9].forEach(function (detune) {
                tone(ctx, out, { type: 'sawtooth', from: f, detune: detune, at: at, length: length * 1.05, level: level, attack: 0.18, release: 0.3, cut: Math.min(f * 3.5, 3200) });
            });
        };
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
        // Holst, The Planets (the composition is public domain).
        jupiter: function (ctx, to, at) {
            var beat = 0.72, t = at, out = ctx.createGain();
            // As loud as the games are.
            out.gain.value = 2.4;
            out.connect(to);
            var melody = 'E4:0.5 G4:0.5 A4:1.5 C5:0.5 B4:0.75 G4:0.25 C5:0.5 D5:0.5 C5:1 B4:1 A4:0.5 B4:0.5 A4:1 G4:1 E4:2 E4:0.5 G4:0.5 A4:1.5 C5:0.5 B4:0.75 G4:0.25 C5:0.5 D5:0.5 E5:1 E5:1 E5:0.5 D5:0.5 C5:1 D5:1 C5:3';
            tune(ctx, out, t, beat, '-:1 A2+E3:3 C3+G3:2 G2+D3:1 F2+C3:2 G2+D3:1 C3+G3:3 A2+E3:3 C3+G3:3 C3+G3:1 F2+C3:1 G2+D3:1 C3+E3+G3:3', strings(0.028));
            tune(ctx, out, t, beat, melody, brass(0.04));
            return tune(ctx, out, t, beat, melody, strings(0.035));
        }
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
        var held = false, until = 0;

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

        function play(name, after, n) {
            if (silent || !ready()) return;
            var at = ctx.currentTime + 0.01 + (after || 0);
            until = at + SOUNDS[game][name](ctx, out, at, n || 0);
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
                if (ready()) out.gain.value = on ? 0 : 0.7;
            },
            close: function () {
                if (closed) return;
                closed = true;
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
