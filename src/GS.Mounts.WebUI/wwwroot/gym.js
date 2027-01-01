// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Tells the Gym tab once a second that somebody has the page open, and at once when it is hidden or seen again. Only the
// browser can say so: the page's own timers run on the server and go on without it. Escape is passed on from anywhere.
window.gsmGym = (function () {
    var page = null, timer = 0;

    function say() {
        if (page) page.invokeMethodAsync('Here', !document.hidden).catch(function () { });
    }

    function key(e) {
        if (e.key === 'Escape' && page && !e.repeat) page.invokeMethodAsync('Escape').catch(function () { });
    }

    function leave() {
        clearInterval(timer);
        document.removeEventListener('visibilitychange', say);
        document.removeEventListener('keydown', key, true);
        page = null;
    }

    return {
        open: function (tab) {
            leave();
            page = tab;
            timer = setInterval(say, 1000);
            document.addEventListener('visibilitychange', say);
            document.addEventListener('keydown', key, true);
            say();
        },
        close: leave
    };
})();
