// The night theme keeps the screen dim and red to spare dark-adapted eyes. The choice is kept per browser.
(function () {
    var key = 'gsm-night';

    function apply(night) {
        document.documentElement.classList.toggle('night', night);
    }

    apply(localStorage.getItem(key) === 'true');

    // The menu folded to its pictures, also kept per browser and applied before anything is drawn.
    var menuKey = 'gsm-menu-collapsed';

    function fold(folded) {
        document.documentElement.classList.toggle('menu-collapsed', folded);
    }

    fold(localStorage.getItem(menuKey) === 'true');

    window.gsmToggleMenu = function () {
        var folded = !document.documentElement.classList.contains('menu-collapsed');
        localStorage.setItem(menuKey, folded);
        fold(folded);
    };

    window.gsmToggleNight = function () {
        var night = !document.documentElement.classList.contains('night');
        localStorage.setItem(key, night);
        apply(night);
    };
})();
