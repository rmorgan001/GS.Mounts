/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */

// Puts the keyboard's focus on the first thing in a turned-over card that can take it, once the card has turned.
(function () {
    var focusable = 'input:not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled]), [href], [tabindex]:not([tabindex="-1"])';

    window.gsmFlipCard = {
        focusFirst: function (face) {
            if (!face) return;
            var first = face.querySelector(focusable);
            if (first) first.focus({ preventScroll: true });
        }
    };
})();
