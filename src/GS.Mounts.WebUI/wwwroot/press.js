// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Shows a direction button going down and coming up, at once and here in the browser, whatever the mount is doing.
// The buttons are marked with data-press, which the page's redrawing leaves alone.
(function () {
    var held = new Map();
    var fading = new WeakMap();

    function button(target) {
        return target && target.closest ? target.closest('.pad button') : null;
    }

    function down(e) {
        var b = button(e.target);
        // A button greyed at a limit hears the press, but starts nothing and is not lit for it.
        if (!b || b.disabled || b.getAttribute('aria-disabled') === 'true' || e.button !== 0) return;
        up(e);
        clearTimeout(fading.get(b));
        held.set(e.pointerId, b);
        b.setAttribute('data-press', 'down');
    }

    function up(e) {
        var b = held.get(e.pointerId);
        if (!b) return;
        held.delete(e.pointerId);
        b.setAttribute('data-press', 'up');
        // As long as the ring in app.css takes.
        fading.set(b, setTimeout(function () { b.removeAttribute('data-press'); }, 500));
    }

    // Sliding off a button lets go of it, as the mount does.
    function off(e) {
        var b = held.get(e.pointerId);
        if (b && !b.contains(e.relatedTarget)) up(e);
    }

    document.addEventListener('pointerdown', down, true);
    document.addEventListener('pointerup', up, true);
    document.addEventListener('pointercancel', up, true);
    document.addEventListener('pointerout', off, true);
})();
