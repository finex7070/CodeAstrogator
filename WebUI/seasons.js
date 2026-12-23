/* Seasonal events of the rocket stage (stage.js; see NOTES "Seasonal events"): calendar, pictures and the little shows.
   Outside the events stage.js uses nothing from here and looks as always. What he says comes from config.js (seasonPhrases).
   No dates or years in pictures and lines (user decision).
   Preview at any time in the browser: index.html?season=winter | newyear | valentine | april | easter | birthday | halloween | none */
(() => {
  "use strict";
  const SVG = "http://www.w3.org/2000/svg";

  // ── calendar (local time) ──
  /** Easter Sunday (Gregorian calendar, Meeus/Jones/Butcher). */
  function easterSunday(y) {
    const a = y % 19, b = Math.floor(y / 100), c = y % 100, d = Math.floor(b / 4), e = b % 4;
    const g = Math.floor((8 * b + 13) / 25), h = (19 * a + b - d - g + 15) % 30, i = Math.floor(c / 4), k = c % 4;
    const l = (32 + 2 * e + 2 * i - h - k) % 7, m = Math.floor((a + 11 * h + 19 * l) / 433);
    const month = Math.floor((h + l - 7 * m + 90) / 25);
    return new Date(y, month - 1, (h + l - 7 * m + 33 * month + 19) % 32);
  }
  /** The event on that day, or "". */
  function at(date) {
    const y = date.getFullYear(), m = date.getMonth() + 1, d = date.getDate();
    if (m === 12) return d === 31 ? "newyear" : "winter";
    if (m === 1 && d === 1) return "newyear";
    if (m === 2 && d === 14) return "valentine";
    if (m === 4 && d === 1) return "april"; // also within the Easter days
    if (m === 6 && d === 16) return "birthday"; // the day Code Astrogator went public on GitHub
    if ((m === 10 && d >= 28) || (m === 11 && d === 1)) return "halloween";
    // the Monday before Easter up to and including Easter Monday
    const day = new Date(y, m - 1, d), e = easterSunday(y);
    if (day >= new Date(y, e.getMonth(), e.getDate() - 6) && day <= new Date(y, e.getMonth(), e.getDate() + 1)) return "easter";
    return "";
  }
  const forced = new URLSearchParams(window.location.search).get("season");
  function current() { return forced ? (list[forced] ? forced : "") : at(new Date()); }

  // ── drawing helpers ──
  const c = (x, y, r, fill, more) => '<circle cx="' + x + '" cy="' + y + '" r="' + r + '" fill="' + fill + '" ' + (more || "") + "/>";
  const e = (x, y, rx, ry, fill, more) => '<ellipse cx="' + x + '" cy="' + y + '" rx="' + rx + '" ry="' + ry + '" fill="' + fill + '" ' + (more || "") + "/>";
  const p = (fill, d, more) => '<path fill="' + fill + '" d="' + d + '" ' + (more || "") + "/>";
  const s = (stroke, width, d, more) => '<path fill="none" stroke="' + stroke + '" stroke-width="' + width + '" stroke-linecap="round" stroke-linejoin="round" d="' + d + '" ' + (more || "") + "/>";
  const g = (transform, inner) => '<g transform="' + transform + '">' + inner + "</g>";
  const LIGHT = 'class="sg-lit"'; // blinks in the shows

  // ── winter ──
  const TREE = p("#7a4a2a", "M20 58h6v7h-6z") + p("#c9203f", "M14 63h18l-2 7H16z") + p("#8f1530", "M14 63h18v2H14z")
    + p("#1f7541", "M23 32 44 59q-21 6-42 0z") + p("#27894d", "M23 19 39 42q-16 5-32 0z") + p("#2f9e5a", "M23 8 34 26q-11 4-22 0z")
    + s("#ecf7ff", 1.8, "M3 58.500q5 2 9 2M31 61q7-.5 11-2.500M8.500 41.500q4 1.500 7 1.700M31 43q4-.4 6.500-1.300M13 25.800q3 1 6 1.200")
    + s("#f3c64c", .9, "M15 23q8 3 14-3M11 37q14 3 23-5M7 54q18 2 31-7")
    + [[19, 17, "#ff5470"], [27, 22, "#ffd54a"], [16, 32, "#6fd3ff"], [25, 34, "#ff5470"], [32, 38, "#ffd54a"], [12, 50, "#ffd54a"], [22, 47, "#d58bff"], [31, 51, "#6fd3ff"], [38, 56, "#ff5470"]]
      .map(([x, y, f]) => c(x, y, 2.1, f, LIGHT)).join("")
    + p("#ffd54a", "M23 0l2 4.700 5 .4-3.800 3.300 1.200 4.900L23 10.700l-4.400 2.600 1.200-4.900L16 5.100l5-.4z");
  const SNOWMAN = s("#a8794f", 1.5, "M6 27l-5-6M2.500 23l-2.500.5M24 27l5-5M27.500 23.500l2 1.500")
    + c(15, 33, 11, "#f3f8fd", 'stroke="#a9bfd4" stroke-width=".9"') + c(15, 16, 8, "#f3f8fd", 'stroke="#a9bfd4" stroke-width=".9"')
    + p("#e23a55", "M8 21q7 4 14 0v3.500q-7 3.500-14 0z") + p("#c9203f", "M18 23.500h4V32h-4z")
    + p("#4c5f86", "M9.500 1h11v8h-11z") + p("#3b4a6b", "M6.500 8.500h17v2h-17z") + p("#e23a55", "M9.500 6.500h11v2h-11z")
    + c(12, 14.5, 1.1, "#24344f") + c(18, 14.5, 1.1, "#24344f") + p("#f58a2a", "M15 16l6.500 1.800L15 19z") + c(15, 30, 1.1, "#24344f") + c(15, 35, 1.1, "#24344f");
  const GIFTS = p("#3f7ee8", "M1 10h17v13H1z") + p("#2f62bd", "M0 8h19v3.500H0z") + p("#eef4ff", "M8 8h3.200v15H8z") + s("#eef4ff", 1.6, "M9.500 8q-5-6-6-2.500T9.500 8q5-6 6-2.500T9.500 8")
    + p("#8e4fd0", "M20 14h13v9H20z") + p("#7139ad", "M19 12.500h15V16H19z") + p("#ffd54a", "M25.300 12.500h2.600V23h-2.600z") + s("#ffd54a", 1.4, "M26.600 12.500q-4-5-4.800-2t4.800 2q4-5 4.800-2t-4.800 2");
  const fir = (x, k) => g("translate(" + x + " " + (46 - 46 * k) + ") scale(" + k + ")", p("#7a4a2a", "M11 40h5v6h-5z") + p("#1f7541", "M13.500 16 27 41q-13.500 4-27 0z") + p("#2f9e5a", "M13.500 1 23 24q-9.500 3-19 0z")
    + p("#ecf7ff", "M13.500 1l4 9.500-2.500-1-1.500 2.500-1.500-2.500-2.500 1zM4 24q4 1.300 7 1.500L4.500 32zM27 41q-5 1.500-9 1.800l6-8z"));
  const FIRS = fir(0, .72) + fir(17, 1);
  const deer = (x, nose) => g("translate(" + x + ")", s("#8f5a34", 1.9, "M4 23l-5 5M7 24l-3 7M14 24l5 5M17 22l7 3") + e(10, 20, 9, 4.6, "#b4774a") + p("#b4774a", "M14 18l6-9 5 3-5 10z") + e(24, 10.5, 4.6, 2.8, "#b4774a")
    + s("#e0bd97", 1.2, "M21.500 8l-3-6M20.200 5l-3.200-.5M24 7.500l1.500-6M24.800 4.500l3-1.500") + c(28.4, 11, nose === "#ff4040" ? 1.9 : 1.2, nose) + c(24.5, 9.8, .7, "#2a1a10") + p("#f0dcc4", "M1 17l-3-1.500.5 3.500z"));
  const SANTA = [[-26, 24, 1.3], [-18, 14, .9], [-14, 28, 1.6], [-8, 19, 1.2], [-3, 9, .9], [-21, 32, .8], [-5, 31, 1]].map(([x, y, r]) => c(x, y, r, "#ffd54a")).join("")
    + s("#e8c27a", .9, "M40 15q14 8 30 4M70 18q16 5 34-1") + deer(54, "#3a2416") + deer(87, "#ff4040")
    + e(15, 13, 8, 9, "#a9733f") + p("#8a5a2e", "M12 5l6 0 1.500-3h-9z")
    + e(31, 15, 7, 7.500, "#ea2d4d") + s("#fff", 1.7, "M36 14l5 1") + c(33, 6.5, 4.4, "#f6c9a3") + p("#fff", "M28.500 7.500q4.500 2 9 0-.5 7-4.500 7t-4.500-7z") + p("#ea2d4d", "M28.500 4.500Q30-3 37.500 4.500z") + s("#fff", 1.8, "M28.800 4.700h8.600") + c(28, 1.3, 1.6, "#fff") + c(35, 6.2, .7, "#2a1a10")
    + p("#d42a45", "M4 11c0 10 4 16 11 16h25c6 0 9-5 8-12l-6 .5c0 3-2 5-5 5H20c-6 0-8-4-9-10z") + s("#ffd54a", 1.3, "M4 11q3-2 7 .5M42 15.500q3-2 6-.5") + s("#ffd54a", 1.700, "M7 32h38q7 0 7-6M15 27v5M36 27v5");
  const SANTA_HAT = p("#e0304c", "M88 25C90-12 116-36 146-31c26 4 40 22 42 42-9-9-19-11-27-6 5 7 8 13 9 21z") + p("#b51d3b", "M161 5c-8-10-18-14-30-14 14 5 22 16 26 32l13 3c-1-8-4-14-9-21z")
    + s("#c5d3e2", 20, "M89 26q39-20 78 0") + s("#fff", 17, "M89 25q39-20 78 0") + c(187, 15, 12, "#fff", 'stroke="#c5d3e2" stroke-width="2"');
  const LIGHTS = s("#4a1330", 1.1, "M14 49q8 9 16 5t16 3") + [[17, 52, "#ffd54a"], [23, 55.5, "#7cf0a0"], [30, 54, "#6fd3ff"], [37, 54, "#ffd54a"], [43, 56, "#ffffff"]].map(([x, y, f]) => c(x, y, 1.9, f, LIGHT)).join("");

  // ── New Year's Eve ──
  const skyrocket = (x, y, fill) => s("#c79a62", 1.2, "M" + x + " " + (y + 9) + "v13") + p(fill, "M" + (x - 2.5) + " " + y + "h5v10h-5z") + p("#ffe08a", "M" + (x - 3.4) + " " + y + "l3.400-5.500 3.400 5.500z") + p("#ffffff", "M" + (x - 2.5) + " " + (y + 3.5) + "h5v2h-5z");
  const CRATE = skyrocket(10, 9, "#e23a55") + skyrocket(20, 6, "#3f7ee8") + skyrocket(30, 9, "#8e4fd0") + p("#a9733f", "M3 22h34v14H3z") + p("#8a5a2e", "M3 26.300h34v1.200H3zM3 31h34v1.200H3z") + p("#c08a52", "M3 22h3.500v14H3zM33.500 22H37v14h-3.500z");
  const TOAST = p("#2f8f55", "M7 12q0-3 1.500-5V2h4v5Q14 9 14 12v15H7z") + p("#ffd54a", "M8 1h5v5H8zM7 15h7v7H7z") + ["M18 8h7q0 8-3.500 8.500T18 8z", "M28 8h7q0 8-3.500 8.500T28 8z"].map((d) => p("#ffe08a", d)).join("")
    + s("#c9d3e6", 1.1, "M17.600 6l.4 2q0 8 3.500 8.500T25 8l.4-2M21.500 16.500V26M18.500 26.500h6M27.600 6l.4 2q0 8 3.500 8.500T35 8l.4-2M31.500 16.500V26M28.500 26.500h6") + c(20.5, 10.5, .7, "#fff") + c(22.5, 12.5, .6, "#fff") + c(31, 10, .7, "#fff") + c(32.3, 13, .6, "#fff");
  const PARTY_HAT = p("#8e4fd0", "M98 20 136-52 160 16Q129 6 98 20z") + p("#ffd54a", "M107 3l5-10 42 6 3 9Q131 1 107 3zM121-24l5-10 18 3 3.500 10z") + s("#5fd0ff", 8, "M97 21Q129 7 161 17") + c(136, -54, 10, "#ff5470") + c(130, -58, 3.500, "#ffb3c0");
  const SPARKLER = s("#b9c3d6", 3.2, "M56 104 66 52") + g("translate(66 48)", '<g class="sg-spark">' + s("#ffd54a", 2.8, "M0-17V17M-17 0H17M-12-12 12 12M12-12-12 12") + c(0, 0, 6, "#fff6d0") + "</g>");
  const BUNTING = s("#4a1330", 1, "M14 50q16 9 32 0") + ["#ffd54a", "#6fd3ff", "#ffffff", "#7cf0a0"].map((f, i) => p(f, "M" + (16.5 + i * 7) + " " + [52, 54, 54, 52.4][i] + "h5.500l-2.700 5.500z")).join("");

  // ── Halloween ──
  const PUMPKIN = p("#4f8a3a", "M19 10q-1-6 4-9l3 2q-4 3-3 7z") + e(11, 24, 10.5, 12, "#d9640f") + e(31, 24, 10.5, 12, "#d9640f") + e(21, 23.5, 11.5, 13.500, "#f28524")
    + p("#5a2408", "M10 21l4.500-6 4 6zM23.500 21l4-6 4.500 6zM19.500 25l1.500-3 1.500 3zM8 27q3 1 4.500 0l1.500 3 3-2 2.500 3 2-2 3 2 2-3 2.500 2 1.500-3q2 1 4 0-3 9-13 9T8 27z")
    + p("#ffd35a", "M10 21l4.500-6 4 6zM23.500 21l4-6 4.500 6zM19.500 25l1.500-3 1.500 3zM8 27q3 1 4.500 0l1.500 3 3-2 2.500 3 2-2 3 2 2-3 2.500 2 1.500-3q2 1 4 0-3 9-13 9T8 27z", LIGHT);
  const GRAVE = p("#8b92a6", "M3 36V14a12 12 0 0 1 24 0v22z") + p("#6d7488", "M23 5q4 4 4 9v22h-3V14q0-5-1-9z") + '<g font-family="Segoe UI, sans-serif" font-weight="700" text-anchor="middle" fill="#3a4054"><text x="14" y="17" font-size="8">RIP</text><text x="14" y="25" font-size="7">bug</text></g>'
    + s("#4f8a3a", 1.5, "M1 36l-1-4M4 36v-5M7 36l1.500-4M23 36l-1-5M27 36l1-5M30 36l1-3");
  const DEAD_TREE = s("#83689a", 4.5, "M24 68q2-18-1-34") + s("#83689a", 2.6, "M23 40Q14 34 9 20M23.500 34q1-14 9-24M24 48q10-3 15-13") + s("#83689a", 1.5, "M12 28l-9-3M10 22l3-10M28 21l-5-9M31 13l8-3M36 40l8-1M39 35l1-8")
    + g("translate(3 26)", p("var(--bat)", "M4 0h2v3h2q3 5 0 9l-1.500-2L5 13l-1.500-3L2 12Q-1 8 2 3h2z"));
  const SMALL_PUMPKINS = p("#4f8a3a", "M10 6l1-4 2 .5-.6 3.500z") + e(6, 14, 6, 7, "#d9640f") + e(17, 14, 6, 7, "#d9640f") + e(11.5, 13.500, 6.500, 8, "#f28524") + p("#4f8a3a", "M28 11l1-3 1.500.4-.5 2.600z") + e(25.5, 16.500, 4, 5, "#c9560a") + e(33, 16.500, 4, 5, "#c9560a") + e(29.200, 16.200, 4.500, 5.500, "#e8751a");
  const GHOST = p("#f4f1fd", "M2 30V13a11 11 0 0 1 22 0v17l-4-3-3.500 4-3.500-4-3.500 4-3.500-4z", 'stroke="#a79fca" stroke-width=".9"') + e(9, 13, 1.7, 2.5, "#2c2547") + e(17, 13, 1.7, 2.5, "#2c2547") + e(13, 19.500, 2.2, 3, "#2c2547") + e(6.500, 17, 1.6, 1, "#f5b5cf") + e(19.500, 17, 1.6, 1, "#f5b5cf");
  const BAT = p("var(--bat)", "M9 4Q8.500 2 7 1l.3 3Q3.500 1 0 3.500q3.500.5 3.700 4 2.300-1.500 3.600.8L9 11l1.700-2.700q1.300-2.300 3.600-.8.2-3.500 3.700-4-3.500-2.500-7.300.5L11 1Q9.500 2 9 4z");
  const WITCH = s("#b98550", 2, "M8 26 68 20") + p("#dba64a", "M14 25.500Q6 19-2 20q3 3 0 4 3 1.500 0 4 3 .5 2 4 9 0 14-6z") + p("#8a5a2e", "M12 23.500h3v4.500h-3z")
    + p("#e8751a", "M41 9q-8 0-14 5 6-1 7 1 5-1 8-3z") + p("#7a52b8", "M27 25q3-14 13-15 6 5 7 13l5 5-3 1.500-6-5z") + p("#5b3b8c", "M27 25Q20 18 15 20q7-9 23-9-9 5-11 14z") + s("#8fca6a", 2, "M44 15l9 6")
    + c(44, 9, 4.6, "#8fca6a") + p("#8fca6a", "M47.500 8l4 2.500-4 1z") + c(46, 8, .8, "#22331a") + p("#7a52b8", "M37 5.500 41-6q5 0 8-2-3 4-2 11.500z") + s("#7a52b8", 1.9, "M35 6.500 53 3") + s("#e8751a", 1.6, "M38.500 3.500l8.500-1.700");
  const WITCH_HAT = p("#5b3b8c", "M92 14C104-12 108-36 126-58c12 5 26 3 36-1-6 8-18 11-19 22 1 20 9 36 20 48z") + p("#7a52b8", "M126-58c12 5 26 3 36-1-6 8-18 11-19 22 1 20 9 36 20 48h-14c-10-14-18-34-17-52z") + p("#f28524", "M97 3q29-10 60-2l6 11H92z") + e(128, 17, 64, 12, "#6b47a8") + e(128, 14.500, 64, 10, "#7a52b8") + p("#f28524", "M94 9q34-9 68 1v5q-34 7-68-1z") + s("#ffd54a", 3.500, "M121 5h13v9h-13z");
  const WEB = s("#ffffff", .8, "M30 2v24M30 2 17 24M30 2l13 22M25.500 9.500q4.500 3 9 0M22 16q8 5 16 0M19 21.500q11 6 22 0", 'opacity=".75"') + s("#ffffff", .6, "M41 24v24") + c(41, 49.500, 2, "#2c1640") + s("#2c1640", .7, "M39 48l-2.500-1.500M39 50l-3 .3M39.500 51l-2 2M43 48l2.500-1.500M43 50l3 .3M42.500 51l2 2");

  // ── Easter ──
  const egg = (x, y, k, fill, stripe) => g("translate(" + x + " " + y + ") scale(" + k + ")", p(fill, "M16 0C25 0 31 16 31 26a15 15 0 0 1-30 0C1 16 7 0 16 0z") + s(stripe, 3, "M4.500 18l4 4 4-4 4 4 4-4 4 4 3.500-4") + s(stripe, 2.200, "M4 31.500h24") + [[11, 10], [16, 7.5], [21, 10], [10, 27], [16, 27], [22, 27]].map(([a, b]) => c(a, b, 1.6, stripe)).join(""));
  const NEST = s("#4f9e46", 1.8, "M2 34l-1-9M5 34l1-12M43 34l1-9M40 34l-1-12M9 34V20M37 34V20") + egg(4.5, 4, .46, "#ff8fb1", "#fff") + egg(26.5, 4, .46, "#6fc7ff", "#fff") + egg(14.5, 0, .53, "#ffd54a", "#e8556f")
    + p("#a9733f", "M3 20q20 6 40 0-1 15-11 15H14Q4 35 3 20z") + s("#d9a867", 1.3, "M6 25q10 5 19 2M14 31q10 1 21-4M22 24.500q9 1 18-1M8 30l8-4M27 33l9-5");
  const tulip = (x, y, fill, shade) => s("#4f9e46", 1.9, "M" + x + " " + (y + 9) + "V40") + p("#4f9e46", "M" + x + " 38q-6-4-6-12 5 4 6 12z") + p(fill, "M" + (x - 5) + " " + y + "l2.500 3L" + x + " " + (y - 1) + "l2.500 4 2.500-3v6q0 5-5 5t-5-5z") + p(shade, "M" + (x - 1.8) + " " + (y + 11) + "q-2-5 1.800-10 3.800 5 1.800 10z");
  const TULIPS = tulip(8, 12, "#ff7096", "#e8456f") + tulip(26, 9, "#b98cff", "#935fe6") + tulip(17, 3, "#ffc93c", "#f0a51e");
  const BIG_EGG = s("#4f9e46", 1.800, "M3 44l-2-6M7 44l-1-8M28 44l1-8M32 44l2-6") + egg(1.5, 1, 1.02, "#8f6be0", "#ffe08a");
  const CHICK = c(10, 13, 7, "#ffd54a") + c(12, 6.5, 5, "#ffe07a") + p("#f58a2a", "M16.500 5.500l4 1.700-4 1.500z") + c(13.5, 5.8, .9, "#3a2c10") + p("#f0b429", "M4 11q6-1 7 3-5 3-7-3z") + s("#f58a2a", 1.200, "M8 19.500v2.500M12 19.500v2.500") + egg(23, 6.500, .4, "#6fd3a8", "#fff");
  const bunnyHead = p("#f6f2f4", "M6 14Q2 4 5 1q4 0 6 12z", 'stroke="#b9a9b8" stroke-width=".8"') + p("#f6f2f4", "M13 13Q14 2 18 1q4 3-1 13z", 'stroke="#b9a9b8" stroke-width=".8"') + p("#ffb3c8", "M7 12Q4.500 5 5.500 3.500 8 5 9 12zM14.700 12Q15.500 5 17.500 3.500 18.500 6 16 12z")
    + e(12, 19, 8.5, 7.5, "#f6f2f4", 'stroke="#b9a9b8" stroke-width=".8"') + c(9, 17.8, 1.2, "#3a2c38") + c(15, 17.8, 1.2, "#3a2c38") + p("#ff7096", "M10.800 20.300h2.400L12 21.800z") + e(6.700, 20.500, 1.600, 1, "#ffc4d4") + e(17.300, 20.500, 1.600, 1, "#ffc4d4");
  const BUNNY = e(12, 31, 8, 8, "#f6f2f4", 'stroke="#b9a9b8" stroke-width=".8"') + bunnyHead + e(6.5, 28, 2.2, 3.200, "#f6f2f4", 'stroke="#b9a9b8" stroke-width=".8"') + e(17.5, 28, 2.200, 3.200, "#f6f2f4", 'stroke="#b9a9b8" stroke-width=".8"');
  const CARROT_RIDE = p("#ffc861", "M9 24-10 20l5 4-6 4z") + p("#fff", "M9 24-2 22l3 2-3 2z") + s("#3aa655", 3, "M18 24 7 17M18 24 5 24M18 24 7 31") + p("#f58a2a", "M15 24q1-10 15-10 30 1 50 10-20 9-50 10-14 0-15-10z") + s("#d96c12", 1.4, "M28 15.500q3 4 1 8M42 16q3 3 2 6M36 32.500q-2-3-1-6M52 30q-2-2-1-5M60 19q2 2 1 4")
    + g("translate(28 -11)", e(12, 27, 7.500, 6.500, "#f6f2f4", 'stroke="#b9a9b8" stroke-width=".8"') + bunnyHead + e(20, 27, 3.200, 2, "#f6f2f4", 'stroke="#b9a9b8" stroke-width=".8"')) + c(32.5, 19, 2.8, "#fff", 'stroke="#b9a9b8" stroke-width=".7"');
  const BUNNY_EARS = p("#f6f2f4", "M98 20C80-10 80-46 92-58c16 6 26 36 28 74z", 'stroke="#a493ac" stroke-width="3"') + p("#ffb3c8", "M102 12C90-10 88-36 94-46c10 8 16 32 18 56z")
    + p("#f6f2f4", "M136 16c0-26 4-46 16-58 12 2 34 8 38 26-8 2-14 0-20-2-2 14-6 26-14 38z", 'stroke="#a493ac" stroke-width="3"') + p("#ffb3c8", "M144 12c0-20 4-36 11-44 6 1 10 4 12 8-2 14-8 26-14 38z") + s("#ff8fb1", 10, "M88 27Q128 5 168 27");
  const PAINT = p("#ffd54a", "M13.500 46h33.200v3H13.300z") + s("#ffffff", 2, "M14 55l4 -3.500 4 3.500 4-3.500 4 3.500 4-3.500 4 3.500 4-3.500 3.500 3") + [19, 26, 33, 40].map((x) => c(x, 57.500, 1.2, "#8fe0ff")).join("");

  // ── Valentine's Day ──
  const heart = (x, y, k, fill, more) => g("translate(" + x + " " + y + ") scale(" + k + ")", p(fill, "M0 8.500C-11.500 1-9.500-8-4.700-8-2.300-8-.7-6.600 0-4.800.7-6.600 2.300-8 4.700-8 9.500-8 11.500 1 0 8.500z", more) + s("#ffffff", 1.3, "M-6.300-2.500q.2-2.600 2-3", 'opacity=".7"'));
  const rose = (x, y) => c(x, y, 5.6, "#e0304c") + c(x, y - .4, 3.8, "#ff5470") + s("#a81635", 1.1, "M" + (x - 2.2) + " " + y + "q.3-2.700 2.700-2.400 2 .6 1.300 2.600-1 1.500-2.500.6M" + (x - 4.6) + " " + (y + 1.8) + "q4.600 4 9.200 0");
  const ROSES = s("#3f8f4a", 1.6, "M19 14v24M10 20l7 18M28 20l-7 18M14 26l3 12M25 26l-3 12") + p("#4f9e46", "M5 24q6-1 8 5-7 1-8-5zM33 24q-6-1-8 5 7 1 8-5zM16 14q-4-6-1-9 4 3 1 9z") + [[19, 9], [9, 15], [29, 15], [14, 22.500], [25, 22.500]].map(([x, y]) => rose(x, y)).join("")
    + p("#8fc7e8", "M10 33h18l-2.500 19h-13z") + p("#c4e4f5", "M13 35h3l1 15h-2.500z") + s("#ff5470", 2.400, "M10.800 39.500h16.400") + heart(19, 41, .42, "#ff5470");
  const envelope = p("#fdf3e3", "M0 0h16v11H0z", 'stroke="#d9b98f" stroke-width=".8"') + s("#d9b98f", .9, "M0 0l8 6 8-6") + heart(8, 5.500, .3, "#e0304c");
  const CHOCOLATES = heart(11, 13, 1.25, "#c9203f") + s("#ffd54a", 1.7, "M4 5.500l13 15") + s("#ffd54a", 1.3, "M10.500 13q-5-1-4-4t4 4q-1-5 2.500-4.500T10.500 13") + g("translate(21 12) rotate(4)", envelope);
  const MAILBOX = p("#8a5a34", "M13 22h5v26h-5z") + p("#4f79d6", "M2 24V14a8 8 0 0 1 8-8h11a8 8 0 0 1 8 8v10z") + p("#3a5fb5", "M2 24V14a7 8 0 0 1 14 0v10z") + g("translate(1 12) rotate(-10) scale(.8)", envelope) + s("#e0304c", 2, "M25 17V7") + p("#e0304c", "M24.200 6h7v5h-7z") + heart(9, 1.500, .45, "#ff5470", LIGHT);
  const HEART_BALLOONS = s("#9aa3b8", .9, "M20 64Q14 44 10 26M20 64Q24 40 30 22M20 64V42") + heart(10, 15, 1.1, "#ff5470") + heart(30, 11, 1.1, "#e0304c") + heart(20, 32, 1.1, "#ff8fb1") + p("#c9203f", "M15 62h10v5H15z");
  const HEART_BAND = s("#c9203f", 9, "M88 27Q128 5 168 27") + s("#ff8fb1", 4, "M104 14Q100-8 92-18M150 13q6-18 14-27") + heart(89, -32, 2.300, "#ff5470") + heart(168, -28, 2.300, "#ff5470");
  const ONE_ROSE = s("#3f8f4a", 5, "M55 106Q60 78 58 54") + p("#4f9e46", "M58 78q14-10 20-2-10 10-20 2z") + g("translate(58 42) scale(2.700)", rose(0, 0));
  const HEARTS = [[18, .34, "#ffffff"], [26, .4, "#ffc4d4"], [34, .4, "#ffffff"], [42, .34, "#ffc4d4"]].map(([x, k, f]) => heart(x, 55, k, f)).join("");
  const WINGED_LETTER = p("#ffffff", "M14 12Q4 10 1-1q9 0 15 7zM12 6Q6 0 7-7q8 3 10 11z", 'stroke="#c5d3e2" stroke-width=".9"') + g("translate(12 6) scale(1.700)", envelope) + p("#ffffff", "M30 10Q24-2 14-7q0 12 10 18z", 'stroke="#c5d3e2" stroke-width=".9"') + heart(-8, 16, .4, "#ff8fb1") + heart(-17, 9, .3, "#ff5470");

  // ── April 1 ──
  const DUCK = p("#ffd13b", "M3 18q5 4 10 1.500Q22 17 27 21q9-1 9-7 3 14-7 18H12Q3 30 3 18z") + c(13, 10, 8.5, "#ffd13b") + p("#f0b41e", "M14 22q8-4 13 1-3 7-10 5-4-2-3-6z") + p("#f5832a", "M6 9.500Q0 9-2 12q4 3.500 9 1.500z") + c(10, 8, 1.5, "#2a2030") + c(9.600, 7.600, .5, "#fff") + s("#fff2b0", 1.600, "M15 4.500q3 1 3.600 4");
  const JACK = '<g class="sg-boing">' + s("#8a93a8", 1.8, "M16 32l-6-2.500 12-3-12-3 12-3-6-2.500") + p("#8e4fd0", "M8 8Q2 2-1 6q0 3 2 4 2-1 3 2l5 2z") + p("#3fb36a", "M24 8q6-6 9-2 0 3-2 4-2-1-3 2l-5 2z") + p("#e23a55", "M8 9Q10-2 16-3q6 1 8 12z") + c(0, 10.500, 1.9, "#ffd54a") + c(32, 10.500, 1.9, "#ffd54a") + c(16, -4, 2, "#ffd54a")
    + c(16, 13, 6.800, "#ffe3c9") + c(13.500, 12, 1.1, "#2a2030") + c(18.500, 12, 1.1, "#2a2030") + c(16, 14.300, 1.7, "#e23a55") + s("#c9203f", 1.2, "M12 16.200q4 3.600 8 0") + "</g>"
    + p("#3f7ee8", "M4 31h24v17H4z") + p("#2f62bd", "M3 29.500h26v3.500H3z") + p("#ffd54a", "M16 34.500l1.700 3.600 3.900.5-2.900 2.700.8 3.900-3.500-1.900-3.500 1.900.8-3.900-2.900-2.700 3.900-.5z") + s("#c9d3e6", 1.8, "M28 41h4v-4") + c(32, 36, 1.7, "#e23a55");
  const RED_BUTTON = p("#4a5268", "M5 20h34v14H5z") + p("#ffd13b", "M5 24h34v6H5z") + p("#2a2f40", "M8 30l5-6h5l-5 6zM18 30l5-6h5l-5 6zM28 30l5-6h5l-5 6z") + p("#6a7390", "M9 16h26v4H9z") + p("#e0304c", "M12 16a10 10 0 0 1 20 0z", LIGHT) + s("#ff9aa8", 1.600, "M15.500 12.500q1.500-3 4.500-3.600");
  const BANANA = p("#f7c92e", "M14 6q4-1 6 1 2 6 11 9 4 2 2 4-9 1-14-8-1 5-9 8-5 1-7-1 0-3 4-3 6-3 7-10z") + p("#fff0b0", "M17 9q1 6 2 10-4 2-5-1 2-4 3-9z") + p("#e0ac12", "M20 7q2 6 11 9-7 0-12-6z") + p("#7a5a1a", "M13.500 3.500l4-.5 1 4-4 .5z");
  const SOCK = p("#6fc7ff", "M8 0h12v18q0 4 6 6 5 2 3 7-3 4-9 2Q8 29 8 20z") + p("#ffffff", "M7 0h14v5H7z") + s("#e23a55", 2.400, "M8.500 9h11M8.500 14h11");
  // a propeller cap and joke glasses with nose and moustache; his eyes stay visible
  const JOKE_FACE = p("#3f7ee8", "M88 27Q90-16 128-18 166-16 168 27 128 7 88 27z") + p("#ffd54a", "M112 11Q113-14 128-18 143-14 144 11 128 7 112 11z") + p("#e23a55", "M88 27Q90-16 128-18 114-10 112 11 98 15 88 27z") + s("#2f62bd", 8, "M88 27Q128 5 168 27") + s("#8a93a8", 4, "M128-18v-12")
    + '<g class="sg-spin">' + p("#ff5470", "M128-34q-34-12-40 2 14 8 40-2z") + p("#6fd3ff", "M128-34q34-12 40 2-14 8-40-2z") + c(128, -33, 5, "#ffd54a") + "</g>"
    + s("#2a2030", 5, "M94 60a15.500 15.500 0 1 0 31 0a15.500 15.500 0 1 0-31 0M132 60a15.500 15.500 0 1 0 31 0a15.500 15.500 0 1 0-31 0M125 58q3.500-3 7 0") + s("#2a2030", 7, "M97 40q10-7 22-1M138 39q12-6 22 1") + e(128.500, 69, 7.500, 8.500, "#f2b48c") + p("#2a2030", "M128.500 75q-9-4-20 5 10 3.500 20-1 10 4.500 20 1-11-9-20-5z");
  const WIND_UP_KEY = p("#c9a227", "M44 46h6v4h-6z") + s("#e8c547", 2.600, "M51 48q2-7 6.500-6T55 48q7 1 2.500 6T51 48");

  // ── his birthday (no number on the cake: no years) ──
  const CAKE = [13, 23, 33].map((x, i) => p(["#6fd3ff", "#ffd54a", "#7cf0a0"][i], "M" + (x - 1.4) + " 8h2.800v9h-2.800z") + p("#ff9a3c", "M" + x + " 0q3.200 4.500 0 7-3.200-2.500 0-7z", LIGHT)).join("")
    + p("#f7dfc0", "M9 17h28v11H9z") + p("#ff8fb1", "M9 16h28v4q-2 4-4 0-2 5-5 0-2 4-5 0-2 5-5 0-2 4-5 0-2 3-4 0z") + p("#f7dfc0", "M3 28h40v13H3z") + p("#8e6fe0", "M3 27h40v4q-2.500 4-5 0-2.500 5-5.500 0-2.500 4-5.500 0-2.500 5-5.500 0-2.500 4-5.500 0-2.500 5-5.500 0-2.500 4-5 0z")
    + [9, 18, 28, 37].map((x, i) => c(x, 37.500, 1.4, ["#ff5470", "#6fd3ff", "#ffd54a", "#7cf0a0"][i])).join("") + p("#c5cde0", "M0 41h46v3H0z");
  const balloon = (x, y, fill, k) => g("translate(" + x + " " + y + ") scale(" + (k || 1) + ")", e(0, 0, 8.500, 10.500, fill) + p(fill, "M-2 12.800 0 9.500l2 3.300z") + s("#ffffff", 1.6, "M-4.600-3.500q.6-3 2.800-4", 'opacity=".7"'));
  const BALLOONS = s("#9aa3b8", .9, "M20 64Q12 46 10 28M20 64Q26 44 31 23M20 64V44") + balloon(10, 16, "#5fb8ff") + balloon(31, 11, "#ff5470") + balloon(20, 31, "#ffd13b") + p("#8e4fd0", "M14.500 61h11v6h-11z");
  const ONE_BALLOON = s("#c5cde0", 2.400, "M57 104Q50 60 46 12") + balloon(45, -18, "#7cd992", 2.500);

  // ── shows: `k` is the kit of stage.js { sky, deco, play, all, wave, look } ──
  const pick = (a) => a[Math.floor(Math.random() * a.length)];
  const between = (a, b) => a + Math.random() * (b - a);
  function guest(layer, view, w, h, inner, first) {
    const el = document.createElementNS(SVG, "svg");
    el.setAttribute("class", "sg-guest"); el.setAttribute("viewBox", view);
    el.style.width = w + "px"; el.style.height = h + "px"; el.innerHTML = inner;
    if (first) layer.insertBefore(el, layer.firstChild); else layer.appendChild(el);
    return el;
  }
  /** Plays once and leaves. */
  const once = (el, frames, opts) => { const a = el.animate(frames, Object.assign({ fill: "both" }, opts)); a.onfinish = a.oncancel = () => el.remove(); return a; };
  const lights = (k, ms) => k.all(".sg-lit").forEach((b, i) => b.animate([1, .25, 1, .25, 1, .25, 1].map((o) => ({ opacity: o })), { duration: ms, delay: (i % 3) * 170 }));
  /** Across the sky from left to right, below the speech bubble. */
  function flyBy(k, view, w, h, inner, ms, delay, bottom) {
    const el = guest(k.sky, view, w, h, inner), way = k.sky.clientWidth + w + 24;
    el.style.left = -w - 12 + "px"; el.style.bottom = (bottom === undefined ? 4 : bottom) + "px";
    once(el, [0, 1, 2, 3, 4, 5, 6].map((i) => ({ transform: "translate(" + way * i / 6 + "px," + [0, -5, 0, -5, 0, -5, 0][i] + "px) rotate(" + [0, -2, 1, -2, 1, -2, 0][i] + "deg)", easing: "ease-in-out" })), { duration: ms * way / 700, delay: delay || 0 });
  }
  /** Something small peeks out from behind the rocket. */
  function peek(k, view, w, h, inner) {
    const el = guest(k.deco, view, w, h, inner, true);
    el.style.left = "calc(var(--ship) - " + w / 2 + "px)"; el.style.bottom = "10px";
    once(el, [
      { transform: "none", opacity: 0 }, { transform: "none", opacity: 1, offset: .02 },
      { transform: "translate(-27px,-20px) rotate(-14deg)", offset: .2 }, { transform: "translate(-25px,-18px) rotate(-9deg)", offset: .35 }, { transform: "translate(-28px,-21px) rotate(-16deg)", offset: .5 },
      { transform: "translate(-27px,-20px) rotate(-12deg)", offset: .78 }, { transform: "none", opacity: 1, offset: .98 }, { transform: "none", opacity: 0 },
    ], { duration: 3600, easing: "ease-in-out" });
  }
  const COLORS = [["#ff5470", "#ffd54a"], ["#5fd0ff", "#b98cff"], ["#ffc93c", "#ff8a3c"], ["#7cf0a0", "#5fd0ff"], ["#ff8ad8", "#ffe08a"]];
  /** A skyrocket climbs from (x, from) and bursts at the height `to` (both from the bottom of the layer). */
  function firework(layer, x, from, to, size, delay) {
    const [a, b] = pick(COLORS), up = 520 + Math.random() * 200, d = delay || 0;
    const r = guest(layer, "0 0 4 12", 4, 12, p("#ffe9a8", "M0 3 2 0l2 3v4H0z") + s("#ff9a3c", 1.6, "M2 8v3"));
    r.style.left = x - 2 + "px"; r.style.bottom = from + "px"; r.style.opacity = 0; // until its turn
    once(r, [{ transform: "none", opacity: 1 }, { transform: "translateY(" + (from - to) + "px)", opacity: 1 }], { duration: up, delay: d, easing: "cubic-bezier(.2,.6,.5,1)", fill: "none" });
    let rays = "";
    for (let i = 0; i < 12; i++) {
      const cos = Math.cos(i * Math.PI / 6), sin = Math.sin(i * Math.PI / 6), n = (v) => v.toFixed(1), far = i % 2 ? 17 : 21;
      rays += s(i % 2 ? b : a, 1.6, "M" + n(cos * 8) + " " + n(sin * 8) + "L" + n(cos * far * .82) + " " + n(sin * far * .82)) + c(n(cos * far), n(sin * far), 1.3, i % 2 ? a : b);
    }
    const f = guest(layer, "-23 -23 46 46", size, size, rays + c(0, 0, 3, "#fff"));
    f.style.left = x - size / 2 + "px"; f.style.bottom = to - size / 2 + 6 + "px";
    once(f, [{ transform: "scale(.08)", opacity: 0 }, { transform: "scale(.2)", opacity: 1, offset: .04 }, { transform: "scale(.95)", opacity: 1, offset: .45, easing: "ease-out" }, { transform: "scale(1.06) translateY(5px)", opacity: 0 }], { duration: 1300, delay: d + up - 40, easing: "cubic-bezier(.1,.7,.3,1)" });
  }

  function twinkle(k) { lights(k, 2600); }
  function flurry(k) {
    const el = document.createElement("div");
    el.className = "sg-guest sg-snow"; k.deco.appendChild(el);
    once(el, [{ transform: "none", opacity: 0 }, { opacity: 1, offset: .15 }, { opacity: 1, offset: .8 }, { transform: "translateY(188px)", opacity: 0 }], { duration: 9000 });
  }
  /** He swings his sparkler, looks over — and off they go. */
  function launch(k) {
    k.wave();
    k.play(k.all(".sg-spark"), [0, 40, 80, 120, 160].map((d, i) => ({ transform: "rotate(" + d + "deg) scale(" + (i % 2 ? 1.5 : 1) + ")" })), 1900);
    lights(k, 1800);
    k.all(".sg-crate").filter((el) => el.getClientRects().length).forEach((el, i) => {
      const x = el.offsetLeft + el.offsetWidth / 2;
      firework(k.deco, x + between(-9, -3), 30, between(64, 70), between(40, 48), 700 + i * 350);
      if (Math.random() < .6) firework(k.deco, x + between(3, 10), 30, between(54, 62), between(34, 42), 1250 + i * 350);
    });
  }
  function bursts(k) {
    // where the sky is free: left of the rocket or right of the speech bubble, else anywhere below it
    const box = k.sky.getBoundingClientRect(), at = (sel) => k.all(sel)[0].getBoundingClientRect();
    const spots = [[26, at(".sg-ship").left - box.left - 24], [at(".sg-bubble").right - box.left + 24, box.width - 26]].filter(([a, b]) => b - a > 12);
    const total = spots.reduce((sum, [a, b]) => sum + b - a, 0);
    const n = Math.random() < .35 ? 2 : 1;
    for (let i = 0; i < n; i++) {
      let r = Math.random() * total;
      const spot = spots.find(([a, b]) => (r -= b - a) <= 0);
      if (spot) firework(k.sky, between(spot[0], spot[1]), 0, between(46, 66), between(38, 50), i * 450);
      else firework(k.sky, between(24, box.width - 24), 0, 24, 36, i * 450);
    }
  }
  function haunt(k) { peek(k, "0 0 26 32", 27, 33, GHOST); }
  function glimmer(k) { k.play(k.all(".sg-lit"), [1, .45, .9, .3, 1, .55, .95, .4, 1].map((o) => ({ opacity: o })), 2400); }
  function bats(k, n, delay) {
    for (let i = 0; i < n; i++) flyBy(k, "0 0 18 11", 18, 11, BAT, 5200 + i * 500, (delay || 0) + i * 420, 14 + ((i * 23) % 50));
  }
  function witch(k) { flyBy(k, "-4 -9 74 42", 69, 39, WITCH, 6500, 0, 1); bats(k, 3, 700); }
  function eggs(k) {
    for (let i = 0; i < 3; i++) {
      const [fill, stripe] = [["#ff8fb1", "#fff"], ["#6fc7ff", "#fff"], ["#ffd54a", "#e8556f"], ["#8f6be0", "#ffe08a"], ["#6fd3a8", "#fff"]][(i * 2 + Math.floor(Math.random() * 2)) % 5];
      const el = guest(k.sky, "0 0 32 42", 14, 18, egg(0, 0, 1, fill, stripe)), turn = between(-200, 200);
      el.style.left = between(4, 96) + "%"; el.style.top = "-22px";
      once(el, [{ transform: "rotate(0)" }, { transform: "translateY(122px) rotate(" + turn + "deg)" }], { duration: between(4200, 6500), delay: i * between(500, 1300) });
    }
  }
  /** Things tumbling down through the sky: [picture, viewBox, width, height], picked at random. */
  function tumble(k, things) {
    for (let i = 0; i < 3; i++) {
      const [inner, view, w, h] = pick(things), el = guest(k.sky, view, w, h, inner), turn = between(-240, 240);
      el.style.left = between(4, 94) + "%"; el.style.top = -h - 4 + "px";
      once(el, [{ transform: "rotate(0)" }, { transform: "translateY(" + (102 + h) + "px) rotate(" + turn + "deg)" }], { duration: between(4200, 6500), delay: i * between(500, 1300) });
    }
  }
  /** Hearts or balloons floating up; `from` = where along the layer (0…1). */
  function floatUp(layer, things, n, from) {
    for (let i = 0; i < n; i++) {
      const [inner, view, w, h] = pick(things), el = guest(layer, view, w, h, inner), way = layer.clientHeight + h + 6, sway = between(5, 11) * (i % 2 ? 1 : -1);
      el.style.left = between(from[0], from[1]) * layer.clientWidth - w / 2 + "px"; el.style.bottom = -h - 3 + "px";
      once(el, [0, 1, 2, 3, 4].map((q) => ({ transform: "translate(" + [0, sway, 0, -sway, 0][q] + "px," + -way * q / 4 + "px) rotate(" + [0, 6, 0, -6, 0][q] + "deg)", opacity: q === 4 ? .2 : 1 })), { duration: between(4200, 6000), delay: i * between(300, 800) });
    }
  }
  const HEART_BITS = [["#ff5470", 13], ["#ff8fb1", 11], ["#e0304c", 15]].map(([f, w]) => [heart(0, 0, 1, f), "-10 -9 20 19", w, w]);
  const BALLOON_BITS = ["#ff5470", "#5fb8ff", "#ffd13b", "#7cd992", "#b98cff"].map((f) => [balloon(0, 0, f) + s("#9aa3b8", .9, "M0 13q3 6 0 12t0 9"), "-9 -11 18 46", 18, 46]);
  const JOKE_BITS = [[DUCK, "-3 0 40 33", 24, 20], [BANANA, "0 2 36 22", 24, 15], [SOCK, "5 0 26 35", 16, 21]];
  function confetti(k, layer) {
    const w = layer.clientWidth, n = Math.min(70, Math.round(w / 11));
    let bits = "";
    for (let i = 0; i < n; i++) bits += g("translate(" + between(0, w).toFixed() + " " + between(0, 150).toFixed() + ") rotate(" + between(0, 180).toFixed() + ")", p(pick(["#ff5470", "#ffd54a", "#5fd0ff", "#7cf0a0", "#b98cff"]), "M-1.300-2.500h2.600v5h-2.600z"));
    const el = guest(layer, "0 0 " + w + " 150", w, 150, bits);
    el.style.left = 0; el.style.top = "-150px";
    once(el, [{ transform: "none", opacity: 1 }, { opacity: 1, offset: .75 }, { transform: "translateY(244px)", opacity: .3 }], { duration: 5200 });
  }
  function jackInTheBox(k) {
    k.play(k.all(".sg-boing"), [[1, 1], [1.15, .45], [.9, 1.12], [1.06, .92], [.97, 1.05], [1, 1]].map(([x, y], i) => ({ transform: "scale(" + x + "," + y + ")", offset: [0, .3, .45, .62, .8, 1][i] })), 1500);
    spin(k);
  }
  const spin = (k) => k.play(k.all(".sg-spin"), [1, .1, 1, .1, 1, .1, 1, .1, 1, .1, 1].map((x) => ({ transform: "scaleX(" + x + ")" })), 1600);
  /** Where he and the decoration stand, as a share of the layer. */
  const spot = (k) => { const w = k.deco.clientWidth, x = k.all(".sg-ship")[0].offsetLeft + 28; return [Math.max(0, x - 60) / w, (x + 80) / w]; };

  const hopEgg = (k) => k.play(k.all(".sg-hop"), [{ transform: "none" }, { transform: "translateY(-7px) rotate(-6deg)", offset: .2 }, { transform: "none", offset: .4 }, { transform: "translateY(-5px) rotate(5deg)", offset: .6 }, { transform: "none", offset: .8 }, { transform: "none" }], 1100);

  /* An event:
     hat · trim · prop · planet  what he wears (logo coordinates) · on the rocket's hull (its coordinates) · in his raised hand · instead of the planet
     items   [picture, viewBox, width, distance of its middle from the rocket's middle, class]; the class says from which panel width on it has room
     ground / air  shows while landed / in the air as [share, function]; …Every = pause between them in seconds */
  const list = {
    winter: {
      hat: SANTA_HAT, trim: LIGHTS,
      items: [[TREE, "0 0 46 70", 47, -47, ""], [GIFTS, "0 0 34 23", 36, 112, "w1"], [SNOWMAN, "0 0 30 44", 32, -95, "w2"], [FIRS, "0 0 44 46", 46, -146, "w3"]],
      ground: [[3, twinkle], [2, flurry]], groundEvery: [6, 11],
      air: [[3, (k) => flyBy(k, "-28 -3 146 37", 142, 36, SANTA, 8000)], [1, twinkle]], airEvery: [16, 30],
    },
    newyear: {
      hat: PARTY_HAT, trim: BUNTING, prop: SPARKLER,
      items: [[CRATE, "0 0 40 36", 40, -46, "sg-crate"], [TOAST, "5 0 33 27", 35, 112, "w1"], [CRATE, "0 0 40 36", 40, -93, "w2 sg-crate"]],
      ground: [[1, launch]], groundEvery: [4, 8],
      air: [[1, bursts]], airEvery: [2.5, 5.5],
    },
    easter: {
      hat: BUNNY_EARS, trim: PAINT, planet: egg(0, -5, 1, "#8f6be0", "#ffe08a"),
      items: [[NEST, "0 0 46 35", 46, -47, "sg-hop"], [CHICK, "0 0 37 23", 37, 112, "w1 sg-hop"], [TULIPS, "0 0 34 40", 36, -93, "w2"], [BIG_EGG, "0 0 35 44", 36, -140, "w3 sg-hop"]],
      ground: [[2, (k) => peek(k, "2 0 20 39", 20, 39, BUNNY)], [1, hopEgg]], groundEvery: [6, 12],
      air: [[1, (k) => flyBy(k, "-11 -12 92 47", 76, 39, CARROT_RIDE, 7000, 0, 1)], [1, eggs]], airEvery: [9, 18],
    },
    halloween: {
      hat: WITCH_HAT, trim: WEB, planet: PUMPKIN,
      items: [[PUMPKIN, "0 0 42 38", 42, -47, ""], [SMALL_PUMPKINS, "0 0 38 22", 36, 112, "w1"], [GRAVE, "0 0 31 36", 34, -92, "w2"], [DEAD_TREE, "0 0 46 68", 48, -138, "w3"]],
      ground: [[2, haunt], [2, glimmer]], groundEvery: [5, 10],
      air: [[2, witch], [1, (k) => bats(k, 6)]], airEvery: [10, 20],
    },
  };

  Object.assign(list, {
    valentine: {
      hat: HEART_BAND, trim: HEARTS, prop: ONE_ROSE, planet: heart(21, 20, 2, "#e0304c"),
      items: [[ROSES, "0 0 38 52", 40, -47, ""], [CHOCOLATES, "0 0 38 25", 38, 113, "w1"], [MAILBOX, "0 -5 32 53", 32, -91, "w2"], [HEART_BALLOONS, "0 0 41 67", 42, -136, "w3"]],
      ground: [[3, (k) => floatUp(k.deco, HEART_BITS, 6, spot(k))], [1, twinkle]], groundEvery: [6, 11],
      air: [[1, (k) => flyBy(k, "-23 -9 64 36", 68, 38, WINGED_LETTER, 7500, 0, 2)], [1, (k) => floatUp(k.sky, HEART_BITS, 8, [.03, .97])]], airEvery: [8, 16],
    },
    april: { // the rocket stands on its nose and flies backwards: app.css
      hat: JOKE_FACE, trim: WIND_UP_KEY,
      items: [[DUCK, "-3 0 40 33", 44, -47, "sg-hop"], [BANANA, "0 2 36 22", 34, 112, "w1"], [JACK, "-3 -7 38 55", 38, -92, "w2"], [RED_BUTTON, "3 4 38 30", 42, -137, "w3"]],
      ground: [[2, jackInTheBox], [1, hopEgg], [1, twinkle]], groundEvery: [5, 10],
      air: [[1, (k) => flyBy(k, "-3 0 40 33", 46, 38, DUCK, 7000, 0, 2)], [1, (k) => { tumble(k, JOKE_BITS); spin(k); }]], airEvery: [8, 16],
    },
    birthday: {
      hat: PARTY_HAT, trim: BUNTING, prop: ONE_BALLOON,
      items: [[CAKE, "0 0 46 44", 46, -48, ""], [GIFTS, "0 0 34 23", 36, 112, "w1"], [BALLOONS, "0 0 41 67", 42, -94, "w2"], [GIFTS, "0 0 34 23", 36, -140, "w3"]],
      ground: [[2, (k) => confetti(k, k.deco)], [2, twinkle]], groundEvery: [6, 11],
      air: [[2, (k) => floatUp(k.sky, BALLOON_BITS, 5, [.03, .97])], [1, (k) => confetti(k, k.sky)]], airEvery: [7, 14],
    },
  });

  window.AstroSeasons = { at, current, list };
})();
