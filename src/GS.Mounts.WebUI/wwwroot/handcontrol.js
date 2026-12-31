// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// The hand control page's touch input. It owns the pointer events and the heartbeat, so that neither waits on the page
// being drawn: a button held sends a heartbeat every 100 ms for its axis, and the server lets go of an axis that has
// been quiet for 300 ms. Anything that is not a finger on a button releases it.
(function () {
    var HEARTBEAT = 100;
    var dotnet = null;
    var held = new Map();      // pointerId -> { axis, sign, button }
    var beat = null;
    var ping = null;
    var lost = false;

    function setting(key, fallback) {
        try { var v = localStorage.getItem(key); return v === null ? fallback : v; } catch (e) { return fallback; }
    }
    function keep(key, value) {
        try { localStorage.setItem(key, value); } catch (e) { }
    }
    function buzz(ms) {
        if (navigator.vibrate) navigator.vibrate(ms);
    }
    function banner(show) {
        var b = document.getElementById('hc-lost');
        if (b) b.hidden = !show;
    }
    // An invocation that cannot be made means that the server is not there: what is held is released here too.
    function failed() {
        lost = true;
        banner(true);
        releaseAll(false);
    }
    function call(method) {
        var args = Array.prototype.slice.call(arguments, 1);
        if (!dotnet) return Promise.resolve();
        return dotnet.invokeMethodAsync.apply(dotnet, [method].concat(args)).catch(failed);
    }

    function axisHeld(axis) {
        var any = false;
        held.forEach(function (h) { if (h.axis === axis) any = true; });
        return any;
    }
    function startBeat() {
        if (beat) return;
        beat = setInterval(function () {
            var axes = {};
            held.forEach(function (h) { axes[h.axis] = true; });
            Object.keys(axes).forEach(function (a) { call('Heartbeat', Number(a)); });
        }, HEARTBEAT);
    }
    function stopBeat() {
        if (!beat || held.size > 0) return;
        clearInterval(beat);
        beat = null;
    }

    function reversed(axis) {
        return setting(axis === 2 ? 'gs-hc-rev-ns' : 'gs-hc-rev-ew', '0') === '1';
    }

    function down(e) {
        var b = e.currentTarget;
        if (b.disabled || e.button > 0) return;
        e.preventDefault();
        var axis = Number(b.getAttribute('data-axis'));
        var sign = Number(b.getAttribute('data-sign')) * (reversed(axis) ? -1 : 1);
        try { b.setPointerCapture(e.pointerId); } catch (x) { }
        // Two opposite buttons on one axis together are a stop of it.
        var opposite = null;
        held.forEach(function (h, id) { if (h.axis === axis && h.sign !== sign) opposite = id; });
        if (opposite !== null) {
            var o = held.get(opposite);
            held.delete(opposite);
            o.button.removeAttribute('data-down');
            held.set(e.pointerId, { axis: axis, sign: 0, button: b, silent: true });
            b.setAttribute('data-down', '');
            call('Release', axis);
            return;
        }
        held.set(e.pointerId, { axis: axis, sign: sign, button: b });
        b.setAttribute('data-down', '');
        buzz(20);
        startBeat();
        call('Hold', axis, sign);
    }
    function up(e) {
        var h = held.get(e.pointerId);
        if (!h) return;
        held.delete(e.pointerId);
        h.button.removeAttribute('data-down');
        if (!h.silent && !axisHeld(h.axis)) call('Release', h.axis);
        stopBeat();
    }
    // A button greyed out, or taken off the page, under a finger may never say that the finger came up.
    function releaseGreyed() {
        var gone = [];
        held.forEach(function (h, id) {
            if (h.button.disabled) gone.push(id);
            else if (!h.button.isConnected) gone.push(id);
        });
        gone.forEach(function (id) { up({ pointerId: id }); });
    }
    function releaseAll(tell) {
        held.forEach(function (h) { h.button.removeAttribute('data-down'); });
        held.clear();
        stopBeat();
        if (tell !== false) call('ReleaseAll');
    }

    function bindPad(root) {
        root.querySelectorAll('[data-axis]').forEach(function (b) {
            if (b.__hc) return;
            b.__hc = true;
            b.addEventListener('pointerdown', down);
            b.addEventListener('pointerup', up);
            b.addEventListener('pointercancel', up);
            b.addEventListener('lostpointercapture', up);
            b.addEventListener('contextmenu', function (e) { e.preventDefault(); });
        });
    }

    // A button that acts as it is pressed (Stop), and one that is held for a time or tapped (Park).
    function bindActions(root) {
        root.querySelectorAll('[data-hc-now]').forEach(function (b) {
            if (b.__hc) return;
            b.__hc = true;
            b.addEventListener('pointerdown', function (e) {
                if (e.button > 0) return;
                e.preventDefault();
                buzz(60);
                call(b.getAttribute('data-hc-now'));
            });
            // Pressed from a keyboard there is no touch: the press itself is the only thing to act on.
            b.addEventListener('click', function (e) {
                if (e.detail === 0) call(b.getAttribute('data-hc-now'));
            });
        });
        root.querySelectorAll('[data-hc-hold]').forEach(function (b) {
            // Apart from the other flag, so that a button may have both.
            if (b.__hch) return;
            b.__hch = true;
            var ms = Number(b.getAttribute('data-hc-ms')) || 1000;
            var timer = null;
            var done = false;
            function cancel() {
                clearTimeout(timer);
                timer = null;
                b.style.setProperty('--ring', '0');
                b.removeAttribute('data-filling');
            }
            b.addEventListener('pointerdown', function (e) {
                if (e.button > 0 || b.disabled) return;
                e.preventDefault();
                done = false;
                try { b.setPointerCapture(e.pointerId); } catch (x) { }
                b.setAttribute('data-filling', '');
                b.style.setProperty('--ring', '1');
                timer = setTimeout(function () {
                    done = true;
                    cancel();
                    buzz(80);
                    call(b.getAttribute('data-hc-hold'));
                }, ms);
            });
            b.addEventListener('pointerup', function () {
                var was = timer !== null;
                cancel();
                // Lifted before the time: a tap.
                if (was && !done && b.hasAttribute('data-hc-tap')) call(b.getAttribute('data-hc-tap'));
            });
            b.addEventListener('pointercancel', cancel);
            b.addEventListener('lostpointercapture', function () { if (timer) cancel(); });
            b.addEventListener('contextmenu', function (e) { e.preventDefault(); });
        });
    }

    // The screen is kept awake while the page is shown, where the phone allows it: only over a secure address.
    var wake = null;
    function keepAwake() {
        if (!('wakeLock' in navigator) || document.hidden || wake) return;
        navigator.wakeLock.request('screen').then(function (lock) {
            wake = lock;
            lock.addEventListener('release', function () { if (wake === lock) wake = null; });
        }).catch(function () { wake = null; });
    }
    function letSleep() {
        var lock = wake;
        wake = null;
        if (lock) lock.release().catch(function () { });
    }

    // Blazor says at once that the connection is lost. A ping made then is neither answered nor refused, and is only
    // given up after some seconds, in which the page would look as if it worked.
    document.addEventListener('components-reconnect-state-changed', function (e) {
        if (e.detail.state === 'show') failed();
    }, true);

    // The server is asked after once a second, so that a connection that has gone is seen when nothing is held. A ping
    // with no answer is as good as a failed one: a Wi-Fi that has silently gone fails nothing for half a minute. Such a
    // ping is given up after 3 s and another is sent, since the answer to one written to a dead socket may never come,
    // nor a refusal of it: only a later ping that is answered can say that the server is back. The pings are numbered,
    // so that a late answer to one given up is not taken for the answer to the one now waited for.
    var PING_WAIT = 3000;
    var asked = 0;      // when the ping now waited for was sent; 0 when none is
    var pingNumber = 0; // the ping now waited for
    function startPing() {
        clearInterval(ping);
        asked = 0;
        pingNumber++;
        ping = setInterval(function () {
            if (!dotnet) return;
            // Nothing stays held while the server is not known to be there.
            if (lost && held.size > 0) releaseAll(false);
            if (asked) {
                if (Date.now() - asked <= PING_WAIT) return;
                failed();
            }
            asked = Date.now();
            var mine = ++pingNumber;
            dotnet.invokeMethodAsync('Ping').then(function (ok) {
                if (mine !== pingNumber) return;
                asked = 0;
                // The mount has been switched off for phones, or the PIN changed: back to the list.
                if (ok === false) { releaseAll(false); location.replace('/hc?choose'); return; }
                if (lost) { lost = false; banner(false); }
            }).catch(function () {
                if (mine !== pingNumber) return;
                asked = 0;
                failed();
            });
        }, 1000);
    }

    // Before the page is drawn, so that it never flashes: the red mode this device chose.
    if (setting('gs-hc-red', '0') === '1') document.documentElement.classList.add('hc-red');

    window.gsmHc = {
        // Binds the page's buttons. Called again after a drawing that adds some; what is bound is left alone.
        bind: function () {
            releaseGreyed();
            bindPad(document);
            bindActions(document);
        },
        init: function (reference) {
            dotnet = reference;
            lost = false;
            banner(false);
            var meta = document.querySelector('meta[name=viewport]');
            if (meta) meta.setAttribute('content', 'width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no');
            gsmHc.bind();
            keepAwake();
            // The lift is heard wherever it lands, should the button not get it.
            document.addEventListener('pointerup', up, true);
            document.addEventListener('pointercancel', up, true);
            document.addEventListener('visibilitychange', function () {
                if (document.hidden) releaseAll(true); else keepAwake();
            });
            window.addEventListener('pagehide', function () { releaseAll(true); });
            window.addEventListener('blur', function () { releaseAll(true); });
            window.addEventListener('offline', failed);
            // Space or Esc is Stop, as the button is.
            document.addEventListener('keydown', function (e) {
                if (e.repeat) return;
                if (e.key === ' ' || e.key === 'Escape') {
                    e.preventDefault();
                    call('StopNow');
                }
            });
            startPing();
        },
        // For a page with no pad: the watch on the server, and its Stop, which acts as it is touched.
        watch: function (reference) {
            dotnet = reference;
            lost = false;
            banner(false);
            bindActions(document);
            window.addEventListener('offline', failed);
            startPing();
        },
        dispose: function () {
            letSleep();
            releaseAll(false);
            clearInterval(ping);
            pingNumber++;
            dotnet = null;
        },
        get: setting,
        set: keep,
        red: function (on) { document.documentElement.classList.toggle('hc-red', !!on); keep('gs-hc-red', on ? '1' : '0'); },
        redOn: function () { return setting('gs-hc-red', '0') === '1'; }
    };
})();
