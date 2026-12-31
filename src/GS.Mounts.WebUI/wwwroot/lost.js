// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// The bar of a lost connection (LostBar.razor) stands in for Blazor's own pop-up, and so does what that did besides:
// a server that no longer knows the page, as after it was started again, has the page loaded afresh, and a page that
// gave up trying tries once more when it is looked at again.
(function () {
    var bar = document.getElementById('components-reconnect-modal');
    if (!bar) return;
    function wait() { document.addEventListener('visibilitychange', again); }
    function again() {
        if (document.hidden) return;
        document.removeEventListener('visibilitychange', again);
        Blazor.reconnect().then(function (known) { if (!known) location.reload(); }).catch(wait);
    }
    bar.addEventListener('components-reconnect-state-changed', function (e) {
        if (e.detail.state === 'rejected') location.reload();
        else if (e.detail.state === 'failed') wait();
    });
})();
