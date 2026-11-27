// The night theme keeps the screen dim and red to spare dark-adapted eyes. The choice is kept per browser.
(function () {
    var key = 'gsm-night';

    function apply(night) {
        document.documentElement.classList.toggle('night', night);
    }

    apply(localStorage.getItem(key) === 'true');

    window.gsmToggleNight = function () {
        var night = !document.documentElement.classList.contains('night');
        localStorage.setItem(key, night);
        apply(night);
    };
})();
