// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Pip, the little telescope of the story behind the moon (moon.js), drawn in three dimensions: across the front of the
// words from left to right, and home again behind them. Only drawn; nothing here talks to the server.
(function () {
    'use strict';
    var SIDES = 18;

    // The colour as the theme has it: in the red and amber themes only how bright it is stays, so that night vision does.
    var tint = null;
    function paint(rgb, alpha) {
        var c = rgb;
        if (tint) {
            var bright = (rgb[0] * .3 + rgb[1] * .59 + rgb[2] * .11) * .85;
            c = [bright * tint[0], bright * tint[1], bright * tint[2]];
        }
        return 'rgba(' + c.map(function (v) { return Math.min(255, Math.round(v)); }).join(',') + ',' + (alpha === undefined ? 1 : alpha) + ')';
    }

    function sub(a, b) { return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]; }
    function dot(a, b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
    function cross(a, b) { return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]; }
    function unit(a) { var n = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / n, a[1] / n, a[2] / n]; }

    var faces = [];
    // A round part along the way he looks: back to front, how thick, what colour, and how high above the middle.
    function part(z0, z1, r0, r1, colour, lift, caps) {
        lift = lift || 0;
        for (var i = 0; i < SIDES; i++) {
            var a = i / SIDES * 2 * Math.PI, b = (i + 1) / SIDES * 2 * Math.PI, m = (a + b) / 2;
            faces.push({ p: [[Math.cos(a) * r0, Math.sin(a) * r0 + lift, z0], [Math.cos(b) * r0, Math.sin(b) * r0 + lift, z0],
                [Math.cos(b) * r1, Math.sin(b) * r1 + lift, z1], [Math.cos(a) * r1, Math.sin(a) * r1 + lift, z1]],
                n: unit([Math.cos(m), Math.sin(m), (r0 - r1) / (z1 - z0)]), c: colour });
            if (caps !== false) {
                faces.push({ p: [[0, lift, z1], [Math.cos(a) * r1, Math.sin(a) * r1 + lift, z1], [Math.cos(b) * r1, Math.sin(b) * r1 + lift, z1]], n: [0, 0, 1], c: colour });
                faces.push({ p: [[0, lift, z0], [Math.cos(b) * r0, Math.sin(b) * r0 + lift, z0], [Math.cos(a) * r0, Math.sin(a) * r0 + lift, z0]], n: [0, 0, -1], c: colour });
            }
        }
    }
    var WHITE = [238, 236, 226], GOLD = [240, 182, 52], BLUE = [44, 78, 150], DARK = [40, 44, 56], GREY = [140, 148, 165];
    part(-1.75, -1.45, .19, .15, DARK);        // eyepiece
    part(-1.45, -1.12, .24, .24, GREY);        // focuser
    part(-1.12, -.95, .34, .48, GOLD);         // back of the tube
    part(-.95, -.45, .46, .46, WHITE, 0, false);
    part(-.45, -.3, .49, .49, GOLD, 0, false);
    part(-.3, .45, .46, .46, WHITE, 0, false);
    part(.45, .6, .49, .49, GOLD, 0, false);
    part(.6, .8, .46, .46, WHITE, 0, false);
    part(.8, 1.4, .55, .58, BLUE);             // dew shield
    part(-.75, .35, .12, .12, BLUE, .7);       // finder
    part(.35, .45, .15, .15, GOLD, .7);
    part(-.35, -.2, .06, .06, DARK, .52);

    var LIGHT = unit([-.45, .7, .55]);

    function draw(g, pose, t) {
        var F = pose.f, R = unit(cross([Math.sin(pose.roll), Math.cos(pose.roll), 0], F)), U = cross(F, R);
        var size = pose.size;
        function turn(v) { return [R[0] * v[0] + U[0] * v[1] + F[0] * v[2], R[1] * v[0] + U[1] * v[1] + F[1] * v[2], R[2] * v[0] + U[2] * v[1] + F[2] * v[2]]; }
        function screen(w) {
            var k = pose.near * (1 + w[2] * .07);
            return [pose.x + w[0] * size * k, pose.y - w[1] * size * k];
        }
        function path(points) {
            g.beginPath();
            points.forEach(function (p, i) { if (i) g.lineTo(p[0], p[1]); else g.moveTo(p[0], p[1]); });
            g.closePath();
        }

        // His legs hang from the middle of him and swing behind.
        g.lineCap = 'round';
        [-1, 0, 1].forEach(function (leg) {
            var hip = turn([leg * .24, -.38, leg ? -.15 : .2]);
            var swing = Math.sin(t * 6 + leg * 2) * .16 - pose.drift * .5;
            var knee = [hip[0] + leg * .18 + swing * .5, hip[1] - .42, hip[2]];
            var foot = [knee[0] + leg * .14 + swing, knee[1] - .42, knee[2]];
            var a = screen(hip), b = screen(knee), c = screen(foot);
            g.strokeStyle = paint([201, 144, 42]);
            g.lineWidth = size * pose.near * .11;
            g.beginPath(); g.moveTo(a[0], a[1]); g.lineTo(b[0], b[1]); g.lineTo(c[0], c[1]); g.stroke();
            g.fillStyle = paint(BLUE);
            g.beginPath(); g.arc(c[0], c[1], size * pose.near * .11, 0, 7); g.fill();
        });

        faces.map(function (face) {
            var n = turn(face.n), points = face.p.map(turn);
            return { n: n, points: points, c: face.c, z: points.reduce(function (s, p) { return s + p[2]; }, 0) / points.length };
        }).filter(function (face) { return face.n[2] > -.02; })
            .sort(function (a, b) { return a.z - b.z; })
            .forEach(function (face) {
                var lit = .42 + .62 * Math.max(0, dot(face.n, LIGHT)), shine = Math.pow(Math.max(0, dot(face.n, unit([LIGHT[0], LIGHT[1], LIGHT[2] + 1]))), 24) * 110;
                var colour = paint(face.c.map(function (v) { return v * lit + shine; }));
                g.fillStyle = g.strokeStyle = colour;
                g.lineWidth = 1;
                path(face.points.map(screen));
                g.fill(); g.stroke();
            });

        // His face is the glass at the front.
        if (F[2] > .12) {
            var on = function (cx, cy, rx, ry, z) {
                var points = [];
                for (var i = 0; i < 24; i++) {
                    var a = i / 24 * 2 * Math.PI;
                    points.push(screen(turn([cx + Math.cos(a) * rx, cy + Math.sin(a) * ry, z])));
                }
                path(points);
                g.fill();
            };
            g.fillStyle = paint([18, 32, 63]); on(0, 0, .52, .52, 1.41);
            g.fillStyle = paint([47, 111, 208]); on(0, 0, .47, .47, 1.42);
            var blink = (t % 3.7) < .14 ? .12 : 1, look = Math.sin(t * .9) * .04;
            [-.19, .19].forEach(function (x) {
                g.fillStyle = paint([255, 255, 255]); on(x, .08, .14, .17 * blink, 1.44);
                g.fillStyle = paint([10, 15, 30]); on(x + look, .07, .075, .095 * blink, 1.46);
                g.fillStyle = paint([255, 255, 255]); on(x + look + .03, .11, .025, .028 * blink, 1.48);
            });
            g.strokeStyle = paint([255, 255, 255]);
            g.lineWidth = size * pose.near * .055;
            g.beginPath();
            for (var i = 0; i <= 10; i++) {
                var x = -.17 + i * .034, p = screen(turn([x, -.2 - .09 * (1 - x * x / .0289), 1.45]));
                if (i) g.lineTo(p[0], p[1]); else g.moveTo(p[0], p[1]);
            }
            g.stroke();
            g.fillStyle = paint([255, 255, 255], .28); on(-.2, .26, .13, .07, 1.47);
        }
    }

    var story = null, back, front, t = 0, last = 0, sparks = [], going = 0;

    // Where he is: across the front from left to right, and home again behind the words.
    function where(t, w, h) {
        var a = t * 2 * Math.PI / 15;
        return {
            x: w / 2 + Math.sin(a) * w * .4,
            y: h * .46 + Math.sin(a * 2 + .7) * h * .2 + Math.sin(a * 5) * h * .025,
            d: Math.cos(a)
        };
    }

    function frame(now) {
        // The story closed takes him with it.
        if (!story || !story.isConnected) { story = null; going = 0; return; }
        going = requestAnimationFrame(frame);
        var words = story.querySelector('.words'), paused = words.style.animationPlayState === 'paused';
        var dt = last ? Math.min((now - last) / 1000, .05) : 0;
        last = now;
        if (!paused) t += dt;

        var theme = document.documentElement.dataset.theme;
        tint = theme === 'night' ? [1, 0, 0] : theme === 'dusk' ? [1, .69, .4] : null;
        var w = back.clientWidth, h = back.clientHeight, fine = window.devicePixelRatio || 1;
        [back, front].forEach(function (c) {
            if (c.width !== Math.round(w * fine) || c.height !== Math.round(h * fine)) { c.width = Math.round(w * fine); c.height = Math.round(h * fine); }
            var g = c.getContext('2d');
            g.setTransform(fine, 0, 0, fine, 0, 0);
            g.clearRect(0, 0, w, h);
        });

        var p = where(t, w, h), q = where(t + .08, w, h);
        var vx = (q.x - p.x) / w, vy = -(q.y - p.y) / h, vd = q.d - p.d;
        var speed = Math.hypot(vx, vy) + 1e-6;
        // He looks where he is going, but turns his face to whoever is watching.
        var f = unit([vx / speed * .9, vy / speed * .55, p.d > 0 ? .75 : .15 + vd]);
        var turnAt = t % 19, roll = -vx * 14 + Math.sin(t * 2.3) * .08 + (turnAt > 17.6 ? (turnAt - 17.6) / 1.4 * 2 * Math.PI : 0);
        var pose = { x: p.x, y: p.y, f: f, roll: roll, drift: vx * 25, near: 1 + p.d * .42, size: Math.min(w, h) * .062 };

        if (!paused && Math.random() < .7) {
            var tail = [pose.x - f[0] * pose.size * 1.8 * pose.near, pose.y + f[1] * pose.size * 1.8 * pose.near];
            sparks.push({ x: tail[0] + (Math.random() - .5) * 8, y: tail[1] + (Math.random() - .5) * 8, age: 0, front: p.d > 0, s: 2 + Math.random() * 3 * pose.near });
        }
        sparks = sparks.filter(function (s) { if (!paused) { s.age += dt; s.y += dt * 14; } return s.age < 1.3; });
        sparks.forEach(function (s) {
            var g = (s.front ? front : back).getContext('2d'), r = s.s * (1 - s.age / 1.3);
            g.fillStyle = paint([255, 224, 130], 1 - s.age / 1.3);
            g.beginPath();
            g.moveTo(s.x, s.y - r * 2); g.lineTo(s.x + r * .5, s.y - r * .5); g.lineTo(s.x + r * 2, s.y); g.lineTo(s.x + r * .5, s.y + r * .5);
            g.lineTo(s.x, s.y + r * 2); g.lineTo(s.x - r * .5, s.y + r * .5); g.lineTo(s.x - r * 2, s.y); g.lineTo(s.x - r * .5, s.y - r * .5);
            g.fill();
        });

        var g = (p.d > 0 ? front : back).getContext('2d');
        // Farther off, behind the words, he is dimmer.
        g.globalAlpha = p.d > 0 ? 1 : .8;
        draw(g, pose, t);
        g.globalAlpha = 1;
    }

    function join(over) {
        story = over;
        back = document.createElement('canvas');
        front = document.createElement('canvas');
        back.className = front.className = 'pip';
        var view = story.querySelector('.view');
        story.insertBefore(back, view);
        story.insertBefore(front, view.nextSibling);
        t = 0;
        last = 0;
        sparks = [];
        if (!going) going = requestAnimationFrame(frame);
    }

    window.GsmPip = { join: join };
})();
