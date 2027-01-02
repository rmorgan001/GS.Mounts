// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Tells the server once a second that somebody has the program open, and at once when it is hidden or seen again. Only the
// browser can say so: the page's own timers run on the server and go on without it. It goes on after the Gym tab is left,
// for as long as a run does. On the tab Escape is passed on from anywhere.
window.gsmGym = (function () {
    var page = null, keeper = null, timer = 0;

    function rest() {
        clearInterval(timer);
        timer = 0;
        document.removeEventListener('visibilitychange', say);
    }

    function say() {
        if (!keeper) return;
        keeper.invokeMethodAsync('Here', !document.hidden).then(function (runs) {
            if (!runs && !page) rest();
        }).catch(function () { });
    }

    function key(e) {
        if (e.key === 'Escape' && page && !e.repeat) page.invokeMethodAsync('Escape').catch(function () { });
    }

    function leave() {
        document.removeEventListener('keydown', key, true);
        page = null;
    }

    return {
        open: function (tab, whole) {
            leave();
            rest();
            page = tab;
            keeper = whole;
            timer = setInterval(say, 1000);
            document.addEventListener('visibilitychange', say);
            document.addEventListener('keydown', key, true);
            say();
        },
        close: leave
    };
})();
