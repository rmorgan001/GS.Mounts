// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
// Click five times on the moon that a mount not connected shows, and a story climbs away into the stars, in the moon's own
// space, over the moon itself: the rest of the page stays as it was. Connecting the mount or leaving the page puts it away. In English only,
// for fun.
(function () {
    var SPEED = 45;   // pixels a second; bigger is faster
    var story = null, area = null, from = '', watch = 0, sound = null;
    // Seconds of quiet before the music starts over.
    var REST = 3;

    var words = `
<h1>GREEN SWAMP MOUNTS</h1>
<h2>EPISODE ONE<br>A NEW SCOPE</h2>
<p>It is a time of clouds. The Grand Overcast, ruler of all bad weather, has built the GLARE: a floodlight as big as a moon, bright enough to wash every star out of the sky.</p>
<p>A few brave stargazers have stolen its plans. Their leader, Lyra, keeper of the old star charts, hid them inside a little hand controller and dropped it, moments before the fog took her....</p>
<h2>THE SWAMP</h2>
<p>Far out in the green swamp lived Pip, a small white telescope on a second-hand mount. Pip swept dew off the porch, counted frogs, and longed to see something farther away than the neighbor's shed.</p>
<p>One night the hand controller landed in the reeds with a splash. It beeped twice, lit its red buttons and played a shaky message: "Help us, Pip. You're the only scope still polar aligned."</p>
<h2>THE OLD REFRACTOR</h2>
<p>Pip carried the message to Bramwell, an ancient brass refractor who lived alone at the far end of the boardwalk. Some said he was odd. Some said he had once seen the Horsehead with his own lens.</p>
<p>"There is a way of looking," said Bramwell softly, "that the Glare cannot touch. Let your eye adjust. Be patient. And never, ever trip over your own power cable."</p>
<h2>THE STAR PARTY</h2>
<p>To reach the Glare they needed a ride. At a crowded star party, among squabbling eyepieces and a suspicious pair of binoculars, they found Dusty, a battered old Dobsonian with a dented tube and a very high opinion of himself.</p>
<p>His partner was Mopsy, a large orange cat who slept on the warm battery and spoke only in complaints. "She's not pretty," said Dusty, slapping his rusty wagon, "but she's made it up Kettle Hill in under twelve minutes."</p>
<h2>INSIDE THE GLARE</h2>
<p>The wagon rattled straight into the white blaze. Pip could see nothing at all. Then the hand controller chirped, the mount slewed, and there in a dark corner sat Lyra, her charts across her knees.</p>
<p>"Aren't you a little short for a rescue telescope?" she asked. There was no time to answer. Fog was pouring down the corridors, and Dusty was arguing with a door.</p>
<p>Bramwell stayed behind to hold it back. "Go!" he cried, as the mist closed over his brass. "A fogged lens clears, Pip. A wasted night does not!" And then he was gone.</p>
<h2>THE LAST SHOT</h2>
<p>The plans showed one weakness: a tiny off switch, no wider than a moth, at the end of a long narrow trench. To hit it, a telescope would have to track it perfectly for one full minute.</p>
<p>Bigger scopes tried first. One drifted. One was bumped. One forgot to remove its lens cap, which nobody has mentioned since.</p>
<p>Then Pip went in. The wind rose and the dew crept down. Three wicked moths dropped in close behind, until Dusty came roaring back out of the dark with Mopsy on the roof, yowling, and scattered them.</p>
<p>"Trust your tracking, Pip," whispered a voice like old brass. Pip switched off the hand controller, took a long steady breath, and held the switch dead center. Ten seconds. Thirty. Sixty. CLICK.</p>
<h2>THE DARK RETURNS</h2>
<p>The Glare flickered, hummed and went out. Ten thousand stars came back at once, and across the swamp every porch, frog and telescope looked up.</p>
<p>Lyra hung a medal around Pip's tube. Dusty pretended not to care. Mopsy sat on the medal. And the Grand Overcast, grumbling behind the horizon, began to plan his return....</p>
<h2>PIP'S FRIENDS<br>More from Green Swamp</h2>
<h3>GS Server</h3>
<p>The ASCOM driver for SkyWatcher and Orion mounts: GoTo, tracking, guiding, PEC, park positions, gamepad control and a built-in simulator.</p>
<h3>Point3DNina</h3>
<p>A live 3D model of your telescope and mount inside NINA's Imaging tab.</p>
<h3>Point3DWeb</h3>
<p>Live 3D models of up to four mounts in any web browser, on Windows, Linux or macOS.</p>
<h3>Point3D</h3>
<p>A 3D model in a Windows program, showing where a German equatorial mount is pointing.</p>
<h3>Log Analysis</h3>
<p>A companion website for looking into your logs after a night out.</p>
<h2>greenswamp.org<br>CLEAR SKIES</h2>
`;

    // Gold over the moon, its disc dimmed and the letters edged in black so that they read; white stars round it. The theme's own
    // colour where the screen must not spoil night vision.
    var style = `
.moon-story { --ink: #ffd54a; --star: #ffffff; position: absolute; z-index: 44; overflow: hidden; container-type: size; cursor: pointer; font-family: "Franklin Gothic Medium", "Arial Narrow", Arial, sans-serif; }
:root[data-theme="dusk"] .moon-story, :root[data-theme="night"] .moon-story { --ink: var(--yellow); --star: var(--moon); }
.moon-story .shade { position: absolute; inset: 0; background-image: radial-gradient(circle closest-side, rgba(0, 0, 0, .55) 80%, transparent 100%); }
.moon-story canvas { position: absolute; inset: 0; }
.moon-story canvas.pip { width: 100%; height: 100%; pointer-events: none; }
.moon-story .view { position: absolute; inset: 0; perspective: 350px; -webkit-mask-image: linear-gradient(transparent, #000 45%); mask-image: linear-gradient(transparent, #000 45%); }
.moon-story .floor { position: absolute; bottom: 0; left: 50%; width: min(92%, 720px); height: 180%; transform: translateX(-50%) rotateX(25deg); transform-origin: 50% 100%; }
.moon-story .words { position: absolute; top: 100%; width: 100%; color: var(--ink); opacity: .9; text-shadow: 0 0 4px #000, 0 0 10px #000; font-size: clamp(15px, 4.6cqw, 40px); font-weight: 700; line-height: 1.5; animation: moon-story-up linear infinite; }
.moon-story .words * { color: inherit; font-family: inherit; text-transform: none; }
.moon-story .words h1, .moon-story .words h2 { text-align: center; margin: 0 0 .3em; font-size: 1.6em; letter-spacing: .08em; }
.moon-story .words h2 { margin-bottom: 1.2em; font-size: 1.4em; }
.moon-story .words h3 { text-align: center; margin: 0 0 .2em; font-size: 1.15em; letter-spacing: .06em; }
.moon-story .words p { text-align: justify; margin: 0 0 1.2em; }
@keyframes moon-story-up { from { transform: translateY(0); } to { transform: translateY(calc(-100% - var(--tall) * 1.8)); } }
.moon-story button { position: absolute; top: 8px; right: 12px; background: transparent; border: 1px solid #555; color: #ccc; text-shadow: 0 0 4px #000; border-radius: 6px; font-size: 1.1rem; line-height: 1; padding: .3rem .6rem; }
.moon-story button.ms-sound { right: 56px; font-size: 12px; padding: .42rem .6rem; }
.moon-story .hint { position: absolute; right: 12px; bottom: 8px; margin: 0; color: #ccc; text-shadow: 0 0 4px #000; font-size: 13px; }
`;

    // The round moon drawn in the middle of the area, not the area round it.
    function onMoon(e) {
        var area = e.target;
        if (!area.matches || !area.matches('.cards.dash.offline')) return false;
        var box = area.getBoundingClientRect();
        var fromMiddle = Math.hypot(e.clientX - (box.left + box.width / 2), e.clientY - (box.top + box.height / 2));
        return fromMiddle <= Math.min(box.width, box.height) / 2;
    }

    function stars(canvas) {
        canvas.width = canvas.clientWidth;
        canvas.height = canvas.clientHeight;
        var g = canvas.getContext('2d');
        g.fillStyle = getComputedStyle(story).getPropertyValue('--star').trim();
        for (var i = 0; i < canvas.width * canvas.height / 2500; i++) {
            g.globalAlpha = (Math.random() * 0.8 + 0.2) * 0.35;
            var size = Math.random() < 0.97 ? 1 : 2;
            var x = Math.random() * canvas.width, y = Math.random() * canvas.height;
            if (Math.hypot(x - canvas.width / 2, y - canvas.height / 2) > Math.min(canvas.width, canvas.height) / 2)
                g.fillRect(x, y, size, size);
        }
    }

    // Over the moon's space, wherever the page has put it. Drawn again only when its size has changed.
    function place() {
        var at = area.getBoundingClientRect();
        story.style.left = at.left + scrollX + 'px';
        story.style.top = at.top + scrollY + 'px';
        var size = at.width + 'x' + at.height;
        if (story.dataset.size === size) return;
        story.dataset.size = size;
        story.style.width = at.width + 'px';
        story.style.height = at.height + 'px';
        story.style.setProperty('--tall', at.height + 'px');
        stars(story.querySelector('canvas'));
        var climbing = story.querySelector('.words');
        // The same speed however long the story is.
        climbing.style.animationDuration = (climbing.offsetHeight + 1.8 * at.height) / SPEED + 's';
    }

    // The moon gone, as when the mount connects or another page is shown, takes its story with it.
    function keep() {
        if (!area.isConnected || !area.matches('.cards.dash.offline') || location.href !== from) { close(); return; }
        place();
        // Music for as long as the story climbs.
        if (sound) sound.again('valkyries', REST);
    }

    function open(moon) {
        if (!document.getElementById('moon-story-style')) {
            var sheet = document.createElement('style');
            sheet.id = 'moon-story-style';
            sheet.textContent = style;
            document.head.appendChild(sheet);
        }
        story = document.createElement('div');
        story.className = 'moon-story';
        story.setAttribute('role', 'dialog');
        story.setAttribute('aria-label', 'Green Swamp Mounts');
        story.innerHTML = '<div class="shade"></div><canvas></canvas>'
            + '<div class="view"><div class="floor"><div class="words">' + words + '</div></div></div>'
            + '<button type="button" aria-label="Close" title="Close">\u00d7</button>'
            + '<button type="button" class="ms-sound" title="Turn the music on or off"></button>'
            + '<p class="hint">Click to pause \u00b7 Esc to close</p>';
        document.body.appendChild(story);
        area = moon;
        from = location.href;
        place();
        // Pip flies round the words, where pip.js is loaded.
        if (window.GsmPip) window.GsmPip.join(story);
        // Wagner's Ride of the Valkyries, through eggsound.js where that is loaded.
        sound = window.GsmSound ? window.GsmSound.open('story') : null;
        story.querySelector('.ms-sound').hidden = !sound;
        if (sound) sound.play('valkyries');
        label();
        watch = setInterval(keep, 200);
        story.querySelector('button').focus({ preventScroll: true });
    }

    function label() {
        if (sound) story.querySelector('.ms-sound').textContent = sound.muted() ? 'Unmute' : 'Mute';
    }

    function close() {
        if (!story) return;
        if (sound) sound.close();
        sound = null;
        clearInterval(watch);
        run = 0;
        story.remove();
        story = area = null;
    }

    // How many clicks have come in a row at one spot, each soon after the one before it, the first of them on the moon.
    var run = 0, latest = null;
    function count(e) {
        var more = run && e.timeStamp - latest.timeStamp < 600
            && Math.hypot(e.clientX - latest.clientX, e.clientY - latest.clientY) < 30;
        run = more ? run + 1 : onMoon(e) ? 1 : 0;
        latest = e;
        return run;
    }

    // The fifth click on the moon opens the story, and any more in the same run are not for it. After that a click in the
    // story pauses it; one anywhere else, such as on the top bar, puts it away and does its own work.
    document.addEventListener('click', function (e) {
        var clicks = count(e);
        if (!story) {
            if (clicks !== 5 || !onMoon(e)) return;
            getSelection().removeAllRanges();
            open(e.target);
            return;
        }
        if (clicks > 5) return;
        if (story.contains(e.target) && e.target.closest('.ms-sound')) {
            if (sound) sound.mute(!sound.muted());
            label();
            return;
        }
        if (!story.contains(e.target) || e.target.closest('button')) { close(); return; }
        var climbing = story.querySelector('.words');
        var paused = climbing.style.animationPlayState !== 'paused';
        climbing.style.animationPlayState = paused ? 'paused' : 'running';
        if (sound) sound.hold(paused);
    }, true);

    // A dialog over the story has Escape first.
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape' || !story || (e.target.closest && e.target.closest('.confirm-backdrop'))) return;
        close();
    });
})();
