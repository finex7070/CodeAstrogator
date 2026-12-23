/* The stage above the composer: the rocket and the Code Astrogator (see NOTES "Rocket stage").
   Nothing runs → landed on the composer's border, the astronaut beside it. A turn runs → he jumps behind the rocket, shows up in
   its window and flies. A question is open → he looks puzzled. Afterwards the rocket lands and he jumps out again.
   app.js only reports the state of the chat on screen (set); everything that moves lives here and in app.css (.stage).
   On certain days it is decorated (seasons.js); on all others nothing here differs. */
(() => {
  "use strict";
  const SVG = "http://www.w3.org/2000/svg";
  const HOP = 640, IGNITE = 280, LIFT = 850, DUST = 220; // ms per step of the way in and out
  const LAND_DELAY = 600;      // a queued prompt or follow-up turn starts right after the last one — don't land for that
  const PHRASE_MIN = 5000;     // while working: new content brings a new line, but not faster than this
  const IDLE_PHRASE = 16000;

  const div = (cls, parent) => { const d = document.createElement("div"); d.className = cls; if (parent) parent.appendChild(d); return d; };
  const draw = (cls, viewBox, inner, parent) => {
    const s = document.createElementNS(SVG, "svg");
    s.setAttribute("class", cls); s.setAttribute("viewBox", viewBox); s.innerHTML = inner;
    parent.appendChild(s); return s;
  };

  // Drawn over the logo's face, in its coordinates (256×256): eyes that can look around and blink, and a mouth per mood.
  const EYE_L = 109.2, EYE_R = 147.4, EYE_Y = 59.6;
  const eye = (x) => '<circle cx="' + x + '" cy="' + EYE_Y + '" r="11.8" fill="#112542"/>';
  const glow = (x) => '<circle cx="' + x + '" cy="' + EYE_Y + '" r="7.6" fill="#1f7f9e" opacity=".55"/><circle cx="' + x + '" cy="' + EYE_Y + '" r="4.6" fill="#6ff0f5"/>';
  const lid = (x) => '<circle cx="' + x + '" cy="' + EYE_Y + '" r="12.6" fill="#a9bcc7"/><path d="M' + (x - 9.5) + " " + (EYE_Y + 1) + 'q9.5 6 19 0" fill="none"/>';
  const FACE = eye(EYE_L) + eye(EYE_R) + '<g class="sg-gaze">' + glow(EYE_L) + glow(EYE_R) + "</g>"
    + '<g stroke="#12233d" stroke-width="3.4" stroke-linecap="round" fill="none"><g class="sg-lids">' + lid(EYE_L) + lid(EYE_R) + "</g>"
    + '<g class="sg-odd"><path d="M110 74h38v14h-38z" fill="#a9bcc7" stroke="none"/>'
    + '<path class="m-ask" d="M116 82q6-6 12 0t13-1.500M97 44l19 1.500M138 41q11-7 21 0"/>'
    + '<path class="m-worry" d="M116 85q12-9 25 0M98 46l17-6M142 40l17 6"/></g></g>';

  const ROCKET = '<defs><clipPath id="sg-hull"><path d="M30 2C43 14 49 34 46 65H14C11 34 17 14 30 2z"/></clipPath></defs>'
    + '<path fill="#f2405f" d="M16 46 5 60 3 82l14-13z"/><path fill="#c9203f" d="M44 46l11 14 2 22-14-13z"/><path fill="#4a3a63" d="M22 64h16l2 6H20z"/>'
    + '<g clip-path="url(#sg-hull)"><path fill="#ea2d4d" d="M10 0h40v66H10z"/><path fill="#c9203f" d="M10 0h10c-5 22-5 44-3 66h-7z"/>'
    + '<path fill="#fb5a74" d="M32 0c8 20 10 44 8 66h5C50 42 47 18 32 0z"/><path fill="#a81635" d="M10 60h40v2.500H10z"/></g>'
    + '<circle cx="30" cy="35" r="14" fill="#7d0f3a"/><circle cx="30" cy="35" r="11.8" fill="#232047"/>';

  const list = (v, fallback) => {
    const clean = Array.isArray(v) ? v.filter((p) => typeof p === "string" && p.trim()) : [];
    return clean.length ? clean : fallback;
  };

  function create(root, opts) {
    const cfg = opts.config || {}, seasons = window.AstroSeasons;
    const phrases = {
      work: list(cfg.workingPhrases, ["Working…"]),
      idle: list(cfg.idlePhrases, ["Where to next, captain?"]),
      ask: list(cfg.askingPhrases, ["Captain, I need a decision from you."]),
      done: list(cfg.landedPhrases, ["Touchdown!"]),
      stopped: list(cfg.stoppedPhrases, ["Engines stopped."]),
      error: list(cfg.errorPhrases, ["We hit some turbulence, captain."]),
    };
    const calm = window.matchMedia("(prefers-reduced-motion: reduce)");
    const low = window.matchMedia("(max-height: 400px)"); // too low a panel for the scene → the plain line

    // ── the scene ──
    const art = div("sg-art", root);
    art.setAttribute("aria-hidden", "true");
    const sky = div("sg-sky", art);
    ["sg-stars far", "sg-stars mid", "sg-stars near", "sg-planet", "sg-meteor"].forEach((c) => div(c, sky));
    const deco = div("sg-deco", art); // empty outside the seasonal events
    const astro = div("sg-astro", art);
    div("sg-part sg-body", astro);
    const head = div("sg-part sg-head", astro);
    draw("sg-face", "0 0 256 256", FACE, head);
    const arm = div("sg-part sg-arm", astro);
    const ship = div("sg-ship", art);
    draw("sg-flame", "0 0 22 24", '<path fill="#fff" d="M3 0h16q0 13-8 24Q3 13 3 0z"/><path fill="#ffc861" d="M6.500 0h9q0 8-4.500 15Q6.500 8 6.500 0z"/>', ship);
    draw("sg-rocket", "0 0 60 84", ROCKET, ship);
    const pilot = div("sg-pilot", div("sg-port", ship));
    draw("sg-face", "0 0 256 256", FACE, pilot);
    div("sg-glass", ship);
    const smoke = div("sg-smoke", art);
    [-26, -15, -5, 6, 16, 27].forEach((x, i) => { const p = div("sg-puff", smoke); p.style.setProperty("--x", x + "px"); p.style.setProperty("--s", [9, 13, 15, 14, 12, 9][i] + "px"); });
    const marks = div("sg-marks", art);
    ["?", "?"].forEach((m) => { div("", marks).textContent = m; });

    const bubble = div("sg-bubble", root);
    const line = document.createElement("span");
    bubble.appendChild(line);
    const stop = document.createElement("button");
    stop.type = "button";
    stop.className = "sg-stop";
    stop.innerHTML = '<svg viewBox="0 0 24 24" width="10" height="10" fill="currentColor" aria-hidden="true"><rect x="6" y="6" width="12" height="12" rx="2"/></svg><span>Stop</span>';
    stop.addEventListener("click", () => opts.onStop());
    root.appendChild(stop);

    // ── state ──
    let chat = null, status = "idle"; // what app.js reported: idle | work | ask | error
    let pos = 0, goal = 0;            // 0 beside the rocket · 1 aboard, on the ground · 2 in the air
    let step = 0, landing = 0, talk = 0, act = 0, swap = 0; // timers
    let said = 0, last = "";
    let season = "", fest = null, show = 0, dressed = [], festive = true; // seasonal event
    let wanted = true;

    const still = () => calm.matches || document.hidden || root.classList.contains("plain");
    const mark = () => {
      const moved = root.dataset.pos !== String(pos);
      root.dataset.pos = pos; root.dataset.aboard = pos > 0 || goal > 0 ? "1" : "0";
      if (moved) nextShow(true);
    };

    // ── seasonal events (seasons.js) ──
    /** Puts today's decoration up or takes it down; checked with every new line, so it also changes in an open panel. */
    function dress() {
      const id = seasons && festive && wanted ? seasons.current() : "";
      if (id === season) return;
      season = id; fest = id ? seasons.list[id] : null;
      dressed.forEach((el) => el.remove());
      dressed = []; clearGuests();
      if (!fest) { delete root.dataset.season; clearTimeout(show); return; }
      root.dataset.season = id;
      const put = (cls, view, inner, parent) => { const el = draw(cls, view, inner, parent); dressed.push(el); return el; };
      put("sg-hat", "0 0 256 256", fest.hat, astro);
      if (fest.prop) put("sg-prop", "0 0 256 256", fest.prop, astro);
      put("sg-cap", "0 0 256 256", fest.hat, pilot);
      ship.insertBefore(put("sg-trim", "0 0 60 84", fest.trim, ship), ship.querySelector(".sg-port"));
      if (fest.planet) put("sg-moon", "0 0 42 38", fest.planet, sky.querySelector(".sg-planet"));
      fest.items.forEach(([inner, view, w, x, cls]) => {
        const el = document.createElement("div"), box = view.split(" ");
        el.className = "sg-item " + cls; el.style.width = w + "px"; el.style.height = w * box[3] / box[2] + "px"; el.style.setProperty("--x", x - w / 2 + "px");
        draw("", view, inner, el);
        deco.appendChild(el); dressed.push(el);
      });
      nextShow(true);
    }
    function clearGuests() { root.querySelectorAll(".sg-guest").forEach((el) => el.remove()); }
    function nextShow(soon) {
      clearTimeout(show);
      if (!fest) return;
      const air = pos === 2, [min, max] = air ? fest.airEvery : fest.groundEvery;
      show = setTimeout(() => {
        if (!still() && !step && pos !== 1) perform(air ? fest.air : fest.ground);
        nextShow();
      }, 1000 * (soon ? 2 + Math.random() * 3 : min + Math.random() * (max - min)));
    }
    function perform(shows, n) {
      let r = Math.random() * shows.reduce((sum, [share]) => sum + share, 0);
      (n === undefined ? shows.find(([share]) => (r -= share) <= 0) || shows[0] : shows[n])[1]({ sky, deco, play, all, wave });
    }
    /** A line of the event now and then, among the usual ones. */
    function linesFor(kind) {
      const own = fest && cfg.seasonPhrases && cfg.seasonPhrases[season] ? list(cfg.seasonPhrases[season][kind], []) : [];
      return own.length && Math.random() < (kind === "work" ? 0.35 : 0.5) ? own : phrases[kind];
    }

    function say(kind, atOnce) {
      dress();
      const lines = linesFor(kind);
      let text;
      do { text = lines[Math.floor(Math.random() * lines.length)]; } while (lines.length > 1 && text === last);
      last = text;
      said = Date.now();
      clearTimeout(swap);
      const write = () => { line.textContent = bubble.title = text; root.classList.remove("hush"); };
      if (atOnce || still() || !line.textContent) write();
      else { root.classList.add("hush"); swap = setTimeout(write, 150); }
      clearTimeout(talk);
      if (status === "idle" || status === "error") talk = setTimeout(chatter, IDLE_PHRASE);
    }
    function chatter() {
      if (document.hidden) { talk = setTimeout(chatter, IDLE_PHRASE); return; }
      root.dataset.mood = "smile"; // the trouble is told; back to normal
      say("idle");
    }

    function jump(out) {
      const dx = -parseFloat(getComputedStyle(root).getPropertyValue("--aside"));
      // up in an arc, then down behind the rocket, getting smaller — its hull is narrower than he is
      const way = [
        { transform: "none", easing: "ease-out" },
        { transform: "scale(1.07, .88)", offset: .16, easing: "cubic-bezier(.2,.7,.4,1)" },
        { transform: "translate(" + dx * .5 + "px, -36px) scale(.93, 1)", offset: .5, easing: "ease-in" },
        { transform: "translate(" + dx * .93 + "px, -33px) scale(.56)", offset: .76, easing: "ease-in" },
        { transform: "translate(" + dx + "px, -14px) scale(.34)" },
      ];
      astro.animate(way, { duration: HOP, direction: out ? "reverse" : "normal", fill: "backwards" });
    }

    function after(ms, next) { step = setTimeout(() => { step = 0; next(); walk(); }, ms); }
    /** One step towards the goal; a new goal takes effect after the current step (at most about a second). */
    function walk() {
      if (step || pos === goal) return;
      if (still()) { place(); return; }
      if (goal > pos) {
        if (pos === 0) { root.dataset.move = "in"; jump(false); mark(); after(HOP - 20, () => { pos = 1; delete root.dataset.move; mark(); }); }
        else { root.dataset.move = "ignite"; after(IGNITE, () => { pos = 2; root.dataset.move = "lift"; mark(); after(LIFT, () => { delete root.dataset.move; }); }); }
      } else if (pos === 2) {
        pos = 1; root.dataset.move = "land"; mark();
        after(LIFT, () => { root.dataset.move = "dust"; after(DUST, () => { delete root.dataset.move; }); });
      } else { pos = 0; root.dataset.move = "out"; jump(true); mark(); after(HOP, () => { delete root.dataset.move; }); }
    }
    /** Straight to the goal, without the show (another chat, reduced motion, hidden page). */
    function place() {
      clearTimeout(step); step = 0;
      astro.getAnimations().forEach((a) => a.cancel());
      clearGuests();
      root.classList.add("snap");
      delete root.dataset.move;
      pos = goal; mark();
      void root.offsetWidth;
      root.classList.remove("snap");
    }

    // ── little things he does by himself ──
    const play = (els, frames, ms) => els.forEach((e) => e && e.animate(frames, { duration: ms, easing: "ease-in-out" }));
    const all = (sel) => Array.from(root.querySelectorAll(sel));
    const blink = () => play(all(".sg-lids"), [{ opacity: 1 }, { opacity: 1 }], 140);
    const look = () => play(all(".sg-gaze"), [{ transform: "none" }, { transform: "translateX(-5px)", offset: .15 }, { transform: "translateX(-5px)", offset: .4 },
      { transform: "translateX(5px)", offset: .55 }, { transform: "translateX(5px)", offset: .85 }, { transform: "none" }], 2400);
    const wave = () => play([arm, ...all(".sg-prop")], [0, -16, 12, -16, 12, -16, 0].map((d) => ({ transform: "rotate(" + d + "deg)" })), 1900);
    const tilt = () => play([head, ...all(".sg-hat")], [{ transform: "none" }, { transform: "rotate(-5deg)", offset: .25 }, { transform: "rotate(-5deg)", offset: .75 }, { transform: "none" }], 1700);
    const bounce = () => play([astro], [{ transform: "none" }, { transform: "scale(1.05,.92)", offset: .2 }, { transform: "translateY(-9px)", offset: .5 },
      { transform: "scale(1.05,.94)", offset: .8 }, { transform: "none" }], 620);
    function fidget() {
      act = setTimeout(fidget, 2600 + Math.random() * 3200);
      if (still() || step) return;
      const r = Math.random();
      if (pos !== 0) { if (r < .6) blink(); else look(); return; }
      if (r < .4) blink(); else if (r < .65) wave(); else if (r < .8) look(); else if (r < .92) tilt(); else bounce();
    }

    function setPlain() {
      const plain = !wanted || low.matches;
      root.classList.toggle("plain", plain);
      document.documentElement.classList.toggle("has-stage", !plain);
      place();
    }
    low.addEventListener("change", setPlain);
    document.addEventListener("visibilitychange", () => { if (document.hidden) place(); });

    root.dataset.mood = "smile"; root.dataset.status = "idle";
    mark(); setPlain(); say("idle"); fidget();

    return {
      /** The state of the chat on screen. `how` it ended: "done" | "stopped". Another chat than before → shown at once. */
      set(id, next, how) {
        const other = id !== chat, before = status;
        if (!other && next === before) return;
        chat = id; status = next;
        const flies = next === "work" || next === "ask";
        root.dataset.status = next;
        clearTimeout(landing); landing = 0; clearTimeout(talk);
        const settle = () => {
          landing = 0;
          goal = flies ? 2 : 0;
          root.dataset.mood = next === "ask" ? "ask" : next === "error" ? "worry" : "smile";
          mark();
          say(other || flies || next === "error" || before === "error" ? next : how || "idle", other);
          if (other) place(); else walk();
        };
        if (!other && !flies && goal === 2) landing = setTimeout(settle, LAND_DELAY); else settle();
      },
      /** New content in the chat → a new line. */
      news() { if (status === "work" && Date.now() - said > PHRASE_MIN) say("work"); },
      show(on) { if (wanted !== on) { wanted = on; dress(); setPlain(); } },
      /** Seasonal events on/off; what he is just saying may belong to one, so he says something new. */
      seasons(on) { if (festive !== on) { festive = on; dress(); if (status === "idle" || status === "work") say(status, true); } },
      stopTitle(t) { stop.title = t; },
      // for the mock and for tests in the browser
      acts: { wave, look, tilt, blink, bounce, show: (n) => fest && perform(pos === 2 ? fest.air : fest.ground, n) },
    };
  }

  window.AstroStage = { create };
})();
