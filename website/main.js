'use strict';
{
// The files of the newest release on GitHub. Without an address, the button says "coming soon".
// Apple has not checked the app, so a Mac opens it only after its owner has allowed it once; the guide under the cards says how.
const LATEST = 'https://github.com/vtwogo/v2go/releases/latest/download/';
const FILES = {
  'mac-arm': LATEST + 'V2Go-mac-apple.zip', 'mac-intel': LATEST + 'V2Go-mac-intel.zip',
  'windows-x64': LATEST + 'V2Go-windows-x64.zip', 'windows-arm': '',
  'android-phone': LATEST + 'V2Go-android-arm64.apk', 'android-tv': LATEST + 'V2Go-android-tv.apk',
};
// The project on GitHub, such as https://github.com/vtwogo/v2go. While it is empty, the page does not say that the app is open source.
const REPO = 'https://github.com/vtwogo/v2go';
// The address people write to for help. Without one, that button says "coming soon" too.
const SUPPORT = window.SUPPORT ?? ''; // from support.js, which is not in the repository: window.SUPPORT = 'address';

const $ = id => document.getElementById(id), all = q => [...document.querySelectorAll(q)], still = matchMedia('(prefers-reduced-motion:reduce)');
const NAMES = { mac: 'Mac', windows: 'Windows', android: 'Android', linux: 'Linux', iphone: 'iPhone' }, named = os => t.names?.[os] ?? NAMES[os], agent = navigator.userAgent;
const mine = /Android/.test(agent) ? 'android' : /Windows/.test(agent) ? 'windows' : /iPhone|iPad|iPod/.test(agent) || /Macintosh/.test(agent) && navigator.maxTouchPoints > 1 ? 'iphone' : /Macintosh/.test(agent) ? 'mac' : /Linux/.test(agent) ? 'linux' : '';

// ---- Language: asked on the first visit, changed at the top ----
for (const e of all('[data-t]')) WORDS.en[e.dataset.t] = e.textContent;
const KEY = 'v2go-language', known = l => LANGS.find(x => x[0] === l)?.[0], tongues = $('tongues'), spoken = []; // spoken: what else has to follow the language
let lang = 'en', t = WORDS.en;
const saved = () => { try { return known(localStorage.getItem(KEY)); } catch { } }, keep = () => { try { localStorage.setItem(KEY, lang); } catch { } };
const place = code => { try { return new Intl.DisplayNames([lang], { type: 'region' }).of(code); } catch { return code; } };
function speak(to) {
  lang = to; t = WORDS[to];
  const html = document.documentElement, [, flag, name] = LANGS.find(x => x[0] === to);
  html.lang = to; html.dir = to === 'fa' || to === 'ar' ? 'rtl' : 'ltr';
  for (const e of all('[data-t]')) e.textContent = t[e.dataset.t];
  $('lang').firstElementChild.src = `flags/${flag}.png`; $('lang').setAttribute('aria-label', `${t.language}: ${name}`); $('menu').setAttribute('aria-label', t.menu);
  for (const b of $('all').children) b.setAttribute('aria-pressed', b.lang === to);
  for (const f of spoken) f();
}
for (const [code, flag, name] of LANGS) {
  const b = document.createElement('button'); b.lang = code; b.innerHTML = `<img src="flags/${flag}.png" alt="" width="30" height="30"><span>${name}</span>`;
  b.onclick = () => { speak(code); if (!tongues.classList.contains('first')) { keep(); tongues.close(); } };
  $('all').append(b);
}
const asked = new URLSearchParams(location.search).get('lang'), told = known(asked) ?? saved(); // ?lang=fa opens the page in Persian
$('lang').onclick = () => { tongues.classList.remove('first'); tongues.showModal(); $('all').querySelector('[aria-pressed=true]').focus(); };
$('go').onclick = () => tongues.close();
tongues.addEventListener('click', e => { if (e.target === tongues && !tongues.classList.contains('first')) tongues.close(); });
const chosen = new Promise(done => {
  if (told) return done();
  clearTimeout(hold); // the opening waits for the answer
  tongues.classList.add('first'); tongues.addEventListener('close', () => { keep(); done(); }, { once: true });
});

// ---- The globe of the app: dots on land, lit from above ----
const RAD = Math.PI / 180, SHADES = 20, CELL = 28;
const vec = (lat, lon) => [Math.cos(lat) * Math.sin(lon), Math.sin(lat), Math.cos(lat) * Math.cos(lon)];
const bytes = Uint8Array.from(atob(LAND), c => c.charCodeAt(0)), nums = new Int16Array(bytes.buffer), dots = [], fine = [];
for (let i = 0; i < nums.length; i += 2) {
  const lat = nums[i] / 10, lon = nums[i + 1] / 10;
  dots.push(vec(lat * RAD, lon * RAD));
  fine.push(dots.at(-1), vec((lat + .65) * RAD, (lon + .65 / Math.max(.2, Math.cos(lat * RAD))) * RAD)); // the big one gets twice as many
}
const mix = (a, b, t) => a.map((v, i) => Math.round(v + (b[i] - v) * t)), DIM = [58, 76, 64], BRIGHT = [124, 203, 146], HOT = [240, 250, 241];
const sprites = document.createElement('canvas');
{
  sprites.width = SHADES * CELL; sprites.height = CELL;
  const g = sprites.getContext('2d'), dot = (i, r, c, a) => { g.fillStyle = `rgba(${c},${a})`; g.beginPath(); g.arc((i + .5) * CELL, CELL / 2, r, 0, 7); g.fill(); };
  for (let i = 0; i < SHADES; i++) {
    const b = i / (SHADES - 1);
    if (i >= SHADES / 2) dot(i, 12, BRIGHT, .13 * b);
    dot(i, 2.6 + b * 1.8, b < .6 ? mix(DIM, BRIGHT, b / .6) : mix(BRIGHT, HOT, (b - .6) / .4), .25 + .75 * b);
  }
}
/** Runs draw(g, width, height, seconds) while the canvas is on the screen. Returns a function that draws once more. */
function stage(canvas, draw) {
  const g = canvas.getContext('2d');
  let w = 0, h = 0, seen = false, frame = 0;
  const paint = now => { g.clearRect(0, 0, w, h); draw(g, w, h, still.matches ? 4.2 : now / 1000); };
  function loop(now) {
    frame = 0;
    if (!seen || document.hidden || !w) return;
    paint(now);
    if (!still.matches) frame = requestAnimationFrame(loop);
  }
  const wake = () => { if (!frame) frame = requestAnimationFrame(loop); };
  const fit = () => {
    const d = Math.min(devicePixelRatio || 1, 2);
    [w, h] = [canvas.clientWidth, canvas.clientHeight];
    canvas.width = w * d; canvas.height = h * d; g.setTransform(d, 0, 0, d, 0, 0);
    if (w) paint(performance.now());
  };
  const sizes = new ResizeObserver(() => { if (seen) fit(); else w = 0; });
  const sight = new IntersectionObserver(e => { seen = e.at(-1).isIntersecting; if (seen && !w) fit(); wake(); }, { rootMargin: '120px' });
  sizes.observe(canvas); sight.observe(canvas);
  document.addEventListener('visibilitychange', wake);
  still.addEventListener('change', wake);
  return wake;
}
const disc = (g, x, y, r, c) => { g.fillStyle = c; g.beginPath(); g.arc(x, y, Math.max(0, r), 0, 7); g.fill(); };
/** A soft light: colour is "r,g,b". */
function light(g, x, y, r, c, a) {
  a *= c === '95,220,132' ? .34 : c === '240,255,244' ? .55 : 1; // the scenes on the cards stay quiet
  const f = g.createRadialGradient(x, y, 0, x, y, r);
  f.addColorStop(0, `rgba(${c},${a})`); f.addColorStop(.35, `rgba(${c},${a * .42})`); f.addColorStop(1, `rgba(${c},0)`);
  g.fillStyle = f; g.fillRect(x - r, y - r, r * 2, r * 2);
}
function air(g, w, h, cx, cy, r, power) {
  const a = g.createRadialGradient(cx, cy, r * .9, cx, cy, r * 1.34);
  a.addColorStop(0, 'rgba(124,203,146,0)'); a.addColorStop(.2, `rgba(150,240,175,${.55 * power})`); a.addColorStop(.3, `rgba(80,190,112,${.3 * power})`); a.addColorStop(1, 'rgba(40,140,72,0)');
  g.fillStyle = a; g.fillRect(0, 0, w, h);
}
/** view(w, h, t) gives { x, y, r, lat, lon, power, size, server, routes, bare } */
const globe = (canvas, points, view) => stage(canvas, (g, w, h, t) => drawGlobe(g, w, h, t, points, view));
function drawGlobe(g, w, h, t, points, view) {
  const { x: cx, y: cy, r, lat, lon, power, size, server, routes, bare, age = 99 } = view(w, h, t);
  if (!bare) air(g, w, h, cx, cy, r, power);
  const ball = g.createRadialGradient(cx, cy + r * .1, r * .2, cx, cy, r);
  ball.addColorStop(0, '#060807'); ball.addColorStop(.86, '#070b08'); ball.addColorStop(1, '#17341f');
  disc(g, cx, cy, r, ball);
  // The lit edge, brightest on top
  const rim = g.createLinearGradient(0, cy - r, 0, cy + r * .1);
  rim.addColorStop(0, `rgba(240,255,244,${power})`); rim.addColorStop(.3, `rgba(124,220,150,${.7 * power})`); rim.addColorStop(1, 'rgba(60,140,84,0)');
  g.strokeStyle = rim; g.lineWidth = Math.max(1.5, r / 170); g.beginPath(); g.arc(cx, cy, r, Math.PI, 0); g.stroke();
  const sa = Math.sin(lat * RAD), ca = Math.cos(lat * RAD), so = Math.sin(lon * RAD), co = Math.cos(lon * RAD), s = CELL / 4 * size;
  const project = ([x, y, z]) => { const q = x * so + z * co; return [cx + (x * co - z * so) * r, cy - (y * ca - q * sa) * r, y * sa + q * ca]; };
  for (const p of points) {
    const q = p[0] * so + p[2] * co, depth = p[1] * sa + q * ca;
    if (depth < .015) continue;
    const y = p[1] * ca - q * sa, py = cy - y * r, px = cx + (p[0] * co - p[2] * so) * r;
    if (py > h + 4 || px < -4 || px > w + 4) continue;
    const edge = (1 - depth) ** 2, shine = .2 + .13 * (y + 1) + edge * Math.max(0, y + .25) * .95;
    // At first the land appears from the top down, with a bright front
    const come = age > 5 ? 9 : age * 1.15 - .75 - (1 - y) * 1.5;
    if (come < 0) continue;
    const flash = come < .45 ? .75 * (1 - come / .45) : 0;
    g.drawImage(sprites, Math.min(SHADES - 1, Math.max(0, (shine + flash) * power * SHADES | 0)) * CELL, 0, CELL, CELL, px - s / 2, py - s / 2, s, s);
  }
  // Light travelling between places, a little above the ground
  for (const [i, way] of (routes ?? []).entries()) {
    const head = (t * .28 + i * .37) % 1.7;
    g.lineCap = 'round';
    for (let k = 1; k < way.length; k++) {
      const at = k / (way.length - 1), a = project(way[k - 1]), b = project(way[k]), near = 1 - (head - at) / .45;
      if (Math.min(a[2], b[2]) < .02) continue;
      const lit = head >= at && near > 0 ? near : 0;
      g.strokeStyle = `rgba(${lit > .7 ? '240,255,244' : '124,220,150'},${.16 + .8 * lit})`; g.lineWidth = 1.2 + 1.8 * lit;
      g.beginPath(); g.moveTo(a[0], a[1]); g.lineTo(b[0], b[1]); g.stroke();
    }
    for (const end of [way[0], way.at(-1)]) { const [x, y, d] = project(end); if (d > .02) { light(g, x, y, 16, '124,220,150', .7); disc(g, x, y, 2.6, '#fff'); } }
  }
  if (server) {
    const [x, y, d] = project(vec(server[0] * RAD, server[1] * RAD)), pulse = still.matches ? .4 : t / 2.2 % 1;
    if (d > .1) { disc(g, x, y, 5 + pulse * 13, `rgba(240,250,241,${.43 * (1 - pulse)})`); disc(g, x, y, 7.5, 'rgba(124,203,146,.35)'); disc(g, x, y, 3.5, '#fff'); }
  }
}

// ---- First screen: the name rises behind the planet ----
const title = $('name');
const first = document.querySelector('header'), words = document.querySelector('.hero'), glow = $('glow'), sky = $('sky');
function route([a, b], [c, d]) {
  const p = vec(a * RAD, b * RAD), q = vec(c * RAD, d * RAD), all = Math.acos(p.reduce((s, v, i) => s + v * q[i], 0)), out = [];
  for (let i = 0; i <= 44; i++) { const k = i / 44, m = Math.sin((1 - k) * all) / Math.sin(all), n = Math.sin(k * all) / Math.sin(all), up = 1 + .3 * all * k * (1 - k); out.push(p.map((v, j) => (v * m + q[j] * n) * up)); }
  return out;
}
const ways = [[50.1, 8.7], [60.2, 24.9], [35.7, 139.7], [1.35, 103.8], [51.5, -.1]].map(to => route([35.7, 51.4], to));

/** Draws the planet, its land and the routes on the graphics card. Returns nothing where there is none. */
function graphics(canvas, points) {
  const gl = canvas.getContext('webgl', { alpha: true, antialias: false, powerPreference: 'high-performance' });
  if (!gl) return;
  const turn = `uniform vec2 res; uniform vec3 at; uniform vec4 rot; uniform float d, size, power, age, time;
    vec3 place(vec3 p) { float q = p.x * rot.z + p.z * rot.w; return vec3(p.x * rot.w - p.z * rot.z, p.y * rot.y - q * rot.x, p.y * rot.x + q * rot.y); }
    vec4 screen(vec3 v) { vec2 s = vec2(at.x + v.x * at.z, at.y - v.y * at.z) / res * 2. - 1.; return vec4(s.x, -s.y, 0., 1.); }`;
  const program = (vertex, fragment) => {
    const p = gl.createProgram();
    for (const [type, code] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, 'precision highp float;' + fragment]]) { const s = gl.createShader(type); gl.shaderSource(s, code); gl.compileShader(s); gl.attachShader(p, s); }
    gl.bindAttribLocation(p, 0, 'p'); gl.bindAttribLocation(p, 1, 'k'); gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p) || 'shader');
    const all = {}; for (let i = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS) - 1; i >= 0; i--) { const n = gl.getActiveUniform(p, i).name; all[n] = gl.getUniformLocation(p, n); }
    return { p, all };
  };
  const ball = program('attribute vec3 p; void main() { gl_Position = vec4(p.xy, 0., 1.); }', `uniform vec2 res; uniform vec3 at; uniform float d, power;
    void main() {
      vec2 v = vec2(gl_FragCoord.x / d, res.y - gl_FragCoord.y / d) - at.xy; float l = length(v), r = at.z, e = l / r;
      vec3 c = mix(vec3(.0235, .0314, .0275), vec3(.09, .204, .122), smoothstep(.8, 1., e)); float a = clamp(r - l + .5, 0., 1.);
      float y = (v.y + r) / (1.1 * r), wide = max(1.5, r / 170.) * .5, line = clamp(wide - abs(l - r) + .5, 0., 1.);
      float lit = (y < .3 ? mix(1., .7, y / .3) : .7 * clamp(1. - (y - .3) / .7, 0., 1.)) * power * line;
      vec3 rim = mix(vec3(.94, 1., .957), vec3(.486, .863, .588), clamp(y / .3, 0., 1.));
      c += (fract(sin(dot(gl_FragCoord.xy, vec2(12.99, 78.23))) * 43758.5) - .5) / 200.; // no visible steps in the dark
      gl_FragColor = vec4(c * a * (1. - lit) + rim * lit, a * (1. - lit) + lit);
    }`);
  const land = program(`attribute vec3 p; ${turn} varying float b, w;
    void main() {
      vec3 v = place(p); float come = age > 5. ? 9. : age * 1.15 - .75 - (1. - v.y) * 1.5;
      if (v.z < .015 || come < 0.) { gl_Position = vec4(2., 2., 0., 1.); gl_PointSize = 1.; return; }
      float edge = (1. - v.z) * (1. - v.z);
      b = clamp((.2 + .13 * (v.y + 1.) + edge * max(0., v.y + .25) * .95 + .75 * max(0., 1. - come / .45)) * power, 0., 1.) * smoothstep(.0, .08, come);
      w = 7. * size * d; gl_PointSize = w; gl_Position = screen(v);
    }`, `varying float b, w; uniform float d, size;
    void main() {
      float l = length(gl_PointCoord - .5) * w / d, r = (.65 + b * .45) * size, dot = clamp((r - l) * d + .5, 0., 1.) * (.25 + .75 * b);
      vec3 c = b < .6 ? mix(vec3(.227, .298, .251), vec3(.486, .796, .573), b / .6) : mix(vec3(.486, .796, .573), vec3(.94, .98, .945), (b - .6) / .4);
      float halo = b > .45 ? .2 * b * (1. - smoothstep(0., 3.2 * size, l)) : 0., a = max(dot, halo);
      gl_FragColor = vec4((dot > halo ? c : vec3(.486, .796, .573)) * a, a);
    }`);
  const path = program(`attribute vec3 p; attribute vec2 k; ${turn} varying float a, w, end;
    void main() {
      vec3 v = place(p); end = k.x < 0. ? 1. : 0.; float show = clamp((age - 2.) / .8, 0., 1.) * smoothstep(.0, .06, v.z);
      float head = mod(time * .28 + k.y * .37, 1.7), near = 1. - (head - k.x) / .45, lit = head >= k.x && near > 0. ? near : 0.;
      a = (end > .5 ? 1. : .17 + .83 * lit) * show; w = (end > .5 ? 34. : 3. + 1.6 * lit) * d; gl_PointSize = w; gl_Position = show > 0. ? screen(v) : vec4(2., 2., 0., 1.);
    }`, `varying float a, w, end; uniform float d;
    void main() {
      float l = length(gl_PointCoord - .5) * w / d, r = w / d * .5;
      float s = end > .5 ? max(clamp((2.6 - l) * d + .5, 0., 1.), .55 * pow(max(0., 1. - l / 17.), 2.2)) : clamp((r - 1. - l) * d + .5, 0., 1.);
      vec3 c = end > .5 ? mix(vec3(.486, .863, .588), vec3(1.), step(l, 2.8)) : mix(vec3(.486, .863, .588), vec3(.94, 1., .957), smoothstep(.6, .9, a));
      gl_FragColor = vec4(c * s * a, s * a);
    }`);
  const buffer = data => { const b = gl.createBuffer(); gl.bindBuffer(gl.ARRAY_BUFFER, b); gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(data), gl.STATIC_DRAW); return b; };
  const lines = ways.flatMap((way, i) => {
    const out = [], n = way.length - 1;
    for (let q = 0; q <= n * 22; q++) { const a = Math.min(n - 1, q / 22 | 0), f = q / 22 - a; out.push(...way[a].map((v, j) => v + (way[a + 1][j] - v) * f), q / n / 22, i); }
    for (const e of [way[0], way[n]]) out.push(...e, -1, i);
    return out;
  });
  const quad = buffer([-1, -1, 0, 1, -1, 0, -1, 1, 0, 1, 1, 0]), dotsAt = buffer(points.flat()), linesAt = buffer(lines);
  gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA); gl.enableVertexAttribArray(0);
  return (w, h, t, v) => {
    const d = canvas.width / w;
    gl.viewport(0, 0, canvas.width, canvas.height); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT);
    const use = ({ p, all }, from, step) => {
      gl.useProgram(p); gl.bindBuffer(gl.ARRAY_BUFFER, from); gl.vertexAttribPointer(0, 3, gl.FLOAT, false, step, 0);
      gl.uniform2f(all.res, w, h); gl.uniform3f(all.at, v.x, v.y, v.r); gl.uniform1f(all.d, d); gl.uniform1f(all.power, v.power);
      if (all.rot) gl.uniform4f(all.rot, Math.sin(v.lat * RAD), Math.cos(v.lat * RAD), Math.sin(v.lon * RAD), Math.cos(v.lon * RAD));
      if (all.size) gl.uniform1f(all.size, v.size);
      if (all.age) gl.uniform1f(all.age, v.age);
      if (all.time) gl.uniform1f(all.time, t);
    };
    use(ball, quad, 0); gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    use(land, dotsAt, 0); gl.drawArrays(gl.POINTS, 0, points.length);
    if (v.age > 2) { use(path, linesAt, 20); gl.enableVertexAttribArray(1); gl.vertexAttribPointer(1, 2, gl.FLOAT, false, 20, 12); gl.drawArrays(gl.POINTS, 0, lines.length / 5); gl.disableVertexAttribArray(1); }
  };
}

{ // One loop moves everything on the first screen, so that nothing trails behind.
  const points = innerWidth > 700 ? fine : dots;
  let paint, flat = null, w = 0, h = 0, name = 0, base = 1, frame = 0, last = 0, age = still.matches ? 9 : 0, gone = 0, clock = 0, ready = still.matches;
  try { paint = graphics(sky, points); } catch { paint = null; }
  if (!paint) { const c = sky.cloneNode(); sky.replaceWith(c); flat = c.getContext('2d'); paint = (w, h, t, v) => { flat.clearRect(0, 0, w, h); drawGlobe(flat, w, h, t, points, () => ({ ...v, routes: v.age > 2.2 ? ways : null, bare: true })); }; }
  const canvas = $('sky');
  const goal = () => still.matches ? 0 : Math.min(1, Math.max(0, scrollY / (h || 1)));
  function draw(step) {
    // Follows the wheel softly: 0 at the top of the page, 1 once the page covers the first screen
    gone += (goal() - gone) * (1 - Math.exp(-11 * step)); if (Math.abs(goal() - gone) < .0004) gone = goal();
    const dawn = 1 - Math.exp(-2.6 * age), r = base * (1 + .34 * gone), y = name + r + 150 * Math.exp(-3.6 * age) - gone * h * .1;
    const shine = Math.min(1, dawn * (.86 + .14 * Math.sin(clock * .8)) + .3 * Math.exp(-(((age - 1.1) / .4) ** 2)));
    glow.style.transform = `translate3d(${w / 2 - base * 1.34}px,${y - base * 1.34}px,0) scale(${r / base})`; glow.style.opacity = shine;
    title.style.transform = `translate3d(0,${gone * h * .3}px,0) scale(${1 - gone * .2})`;
    words.style.transform = `translate3d(0,${-gone * h * .12}px,0)`; words.style.opacity = Math.max(0, 1 - gone * 2.4); words.style.visibility = gone > .42 ? 'hidden' : '';
    paint(w, h, clock, { x: w / 2, y, r, lat: 14, lon: 44 + (still.matches ? 0 : 16 * Math.sin(clock * .11)) + gone * 75, power: dawn, size: w > 700 ? 1.55 : 1.1, age });
  }
  function loop(now) {
    frame = 0;
    const step = Math.min(.05, last ? (now - last) / 1000 : .016); last = now;
    if (!still.matches && ready) { age += step; clock += step; }
    draw(step);
    if (gone >= 1 || document.hidden || still.matches) last = 0; else frame = requestAnimationFrame(loop);
  }
  const wake = () => { if (!frame && w) frame = requestAnimationFrame(loop); };
  new ResizeObserver(() => {
    const d = Math.min(devicePixelRatio || 1, 2);
    [w, h] = [first.clientWidth, first.clientHeight];
    canvas.width = Math.round(w * d); canvas.height = Math.round(h * d); flat?.setTransform(d, 0, 0, d, 0, 0);
    base = Math.min(980, Math.max(330, w * .62)); name = title.offsetTop + title.offsetHeight * .93;
    glow.style.width = glow.style.height = base * 2.68 + 'px';
    draw(ready ? 0 : 1); wake();
  }).observe(first);
  // The opening waits for the font and the first picture, so that it does not stumble.
  const fonts = Promise.race([document.fonts.load('850 80px Inter', 'V2Go'), new Promise(r => setTimeout(r, 1500))]).catch(() => { });
  Promise.all([fonts, chosen]).then(() => requestAnimationFrame(() => setTimeout(() => requestAnimationFrame(() => { ready = true; last = 0; document.documentElement.classList.remove('hold'); wake(); performance.mark('open'); }), 60)));
  addEventListener('scroll', wake, { passive: true }); document.addEventListener('visibilitychange', wake); still.addEventListener('change', wake);
  canvas.addEventListener('webglcontextlost', e => e.preventDefault());
  canvas.addEventListener('webglcontextrestored', () => { paint = graphics(canvas, points); wake(); });
}

// ---- One button: the phone follows the page, and can be used too ----
const story = $('story'), stick = story.firstElementChild, demo = $('demo'), steps = all('#story li'), two = n => String(n).padStart(2, '0');
let state = 'off', shared = false, step = 0, since = 0, timer = 0;
const pose = { r: 128, y: 366, lon: 10, spin: 0, power: .72, t: 0 };
const redraw = globe($('ball'), dots, (w, h, t) => {
  const step = still.matches ? 9 : Math.min(.1, t - pose.t), go = (k, to, v) => pose[k] += (to - pose[k]) * (1 - Math.exp(-v * step));
  pose.t = t;
  const on = state === 'on';
  go('r', on ? w * .56 : w * .43, 3); go('y', on ? 372 : 366, 3); go('power', on ? 1 : .75, 3); go('spin', state === 'busy' && !still.matches ? 170 : 0, 3);
  pose.lon += pose.spin * step;
  if (state !== 'busy') go('lon', 10 + 360 * Math.round((pose.lon - 10) / 360), 2.4);
  return { x: w / 2, y: pose.y, r: pose.r, lat: on ? 20 : 12, lon: pose.lon, power: pose.power, size: 1, server: state === 'busy' ? null : [51, 10] };
});
$('time').innerHTML = [...'00:00:00'].map((c, i) => `<b${i > 5 ? ' class="s"' : ''}>${c}</b>`).join('');
const digits = [...$('time').children];
const amount = mb => mb < 1000 ? mb.toFixed(1) + ' MB' : (mb / 1000).toFixed(2) + ' GB', speed = (i, s) => i ? 420 + 260 * Math.cos(s / 2) : 3400 + 2100 * Math.sin(s / 3) + 500 * Math.sin(s * 1.7);
function tick() {
  const s = Math.floor((Date.now() - since) / 1000);
  [...`${two(s / 3600 | 0)}:${two((s / 60 | 0) % 60)}:${two(s % 60)}`].forEach((c, i) => {
    if (digits[i].textContent === c) return;
    digits[i].textContent = c;
    if (!still.matches) digits[i].animate([{ transform: 'translateY(45%)', opacity: 0 }, { transform: 'none', opacity: 1 }], { duration: 320, easing: 'cubic-bezier(.2,.8,.2,1)' });
  });
  ['down', 'up'].forEach((id, i) => {
    const now = speed(i, s), c = $(id + 'Bars'), g = c.getContext('2d');
    $(id).textContent = amount((i ? .5 : 4.1) * (s + 1)); $(id + 'Now').textContent = now > 1000 ? (now / 1000).toFixed(1) + ' MB/s' : Math.round(now) + ' KB/s';
    c.width = 108; c.height = 40;
    for (let k = 0; k < 11; k++) { const high = Math.max(3, speed(i, s - 10 + k) / (i ? 700 : 6000) * 38); g.fillStyle = `rgba(190,205,195,${.25 + k * .045})`; g.beginPath(); g.roundRect(k * 10, 40 - high, 5, high, 2.5); g.fill(); }
  });
}
function show() {
  for (const e of [demo, story]) { e.classList.toggle('on', state === 'on'); e.classList.toggle('busy', state === 'busy'); e.classList.toggle('shared', state === 'on' && shared); }
  $('state').textContent = state === 'on' ? t.on : ''; $('powerText').textContent = t[state]; $('place').textContent = place('DE');
  $('power').setAttribute('aria-label', state === 'off' ? t.connect : t.disconnect); $('sharing').setAttribute('aria-checked', shared); $('sharing').disabled = state !== 'on';
  redraw();
}
function connected() { state = 'on'; since = Date.now(); tick(); timer = setInterval(tick, 1000); shared = step === 2; show(); }
function turn(on) {
  if (on === (state !== 'off')) return;
  clearInterval(timer); clearTimeout(timer); shared = false; state = on ? 'busy' : 'off';
  if (on) timer = setTimeout(connected, still.matches ? 300 : 1200);
  show();
}
$('power').addEventListener('click', () => turn(state === 'off'));
$('sharing').addEventListener('click', () => { shared = !shared; show(); });
spoken.push(show);
const STOPS = [0, .22, .62], way = () => story.offsetHeight - stick.offsetHeight;
function tell() {
  const p = Math.min(1, Math.max(0, (scrollY - story.offsetTop - story.offsetParent.offsetTop) / way())), now = p < STOPS[1] ? 0 : p < STOPS[2] ? 1 : 2;
  story.style.setProperty('--p', p);
  if (now === step) return;
  story.dataset.step = step = now;
  turn(now > 0); if (state === 'on') { shared = now === 2; show(); }
}
steps.forEach((li, i) => li.firstElementChild.addEventListener('click', () => scrollTo({ top: story.offsetTop + story.offsetParent.offsetTop + way() * (STOPS[i] + (i ? .1 : 0)) })));
// The phone is as large as the screen allows
const room = () => { const tight = innerWidth <= 860, z = (stick.clientHeight - (tight ? story.querySelector('.say').offsetHeight + 124 : 136)) / 693; story.style.setProperty('--z', Math.min(1, Math.max(.45, z)).toFixed(3)); };
new ResizeObserver(room).observe(stick); new ResizeObserver(room).observe(story.querySelector('.say'));
addEventListener('scroll', tell, { passive: true }); tell();

// ---- Pictures ----
const G = '95,220,132', W = '240,255,244', font = (g, size, weight = 600) => g.font = `${weight} ${size}px Inter,Vazirmatn,sans-serif`;
const ground = (g, w, h, x = .5, y = 0, a = .62) => light(g, w * x, h * y, Math.max(w, h) * .8, '38,132,72', a * .34);
const fade = (g, w, h, from = .72) => { const f = g.createLinearGradient(0, h * from, 0, h); f.addColorStop(0, 'rgba(10,14,11,0)'); f.addColorStop(1, '#0a0e0b'); g.fillStyle = f; g.fillRect(0, h * from, w, h * (1 - from) + 1); };
const bar = (g, x, y, w, h, c, r = h / 2) => { g.fillStyle = c; g.beginPath(); g.roundRect(x, y, w, h, r); g.fill(); };

const GEAR = ['M2 19h20M6 5h12a1.500 1.500 0 0 1 1.500 1.500v9h-15v-9A1.500 1.500 0 0 1 6 5z', 'M9.500 2.500h5a2.500 2.500 0 0 1 2.500 2.500v14a2.500 2.500 0 0 1-2.500 2.500h-5A2.500 2.500 0 0 1 7 19V5a2.500 2.500 0 0 1 2.500-2.500zM10.800 5h2.400', 'M4 4.500h16a1.500 1.500 0 0 1 1.500 1.500v9.500A1.500 1.500 0 0 1 20 17H4a1.500 1.500 0 0 1-1.500-1.500V6A1.500 1.500 0 0 1 4 4.500zM8 20.500h8', 'M7 3h10a2.500 2.500 0 0 1 2.500 2.500v13A2.500 2.500 0 0 1 17 21H7a2.500 2.500 0 0 1-2.500-2.500v-13A2.500 2.500 0 0 1 7 3zM10.500 18h3'].map(d => new Path2D(d));
const SHIELD = new Path2D('M12 1.800l8.200 3.100v6.700c0 5.100-3.500 8.800-8.200 10.700-4.700-1.900-8.200-5.600-8.200-10.700V4.900z'), TICK = new Path2D('M8.300 12l2.600 2.600 4.800-5.300');

// Hotspot: waves go out from the phone, and every device they reach lights up
stage($('share'), (g, w, h, t) => {
  const cx = w / 2, cy = h * .47, far = Math.min(w * .37, 230), R = far * 1.75, beat = 4, others = [[-1, -.27, 0], [.98, -.29, 1], [-.93, .25, 2], [1, .23, 3]];
  ground(g, w, h, .5, .45, .8);
  const waves = Array.from({ length: beat }, (_, i) => (t * .2 + i / beat) % 1);
  for (const p of waves) { const a = Math.min(1, p * 7) * (1 - p) ** 1.4; g.strokeStyle = `rgba(${G},${.75 * a})`; g.lineWidth = 2.4 - p * 1.4; g.beginPath(); g.arc(cx, cy, 40 + (R - 40) * p, 0, 7); g.stroke(); g.fillStyle = `rgba(${G},${.045 * a})`; g.fill(); }
  others.forEach(([x, y, kind], i) => {
    const dx = cx + x * far, dy = cy + y * h, d = Math.hypot(dx - cx, dy - cy), lit = Math.max(...waves.map(p => { const past = 40 + (R - 40) * p - d; return past > -4 ? Math.exp(-Math.max(0, past) / 60) : 0; }));
    g.strokeStyle = `rgba(${G},.3)`; g.lineWidth = 1.5; g.setLineDash([2, 7]); g.lineCap = 'round'; g.beginPath(); g.moveTo(cx, cy); g.lineTo(dx, dy); g.stroke(); g.setLineDash([]);
    for (let k = 0; k < 2; k++) { const p = (t * .4 + k / 2 + i * .23) % 1; if (p > .16 && p < .84) { const q = i % 2 ? p : 1 - p; light(g, cx + (dx - cx) * q, cy + (dy - cy) * q, 13, W, .8); disc(g, cx + (dx - cx) * q, cy + (dy - cy) * q, 2.4, '#fff'); } }
    light(g, dx, dy, 74, G, .3 + .6 * lit); disc(g, dx, dy, 33, '#0a130d'); g.strokeStyle = `rgba(${lit > .5 ? W : G},${.55 + .45 * lit})`; g.lineWidth = 1.6 + lit; g.beginPath(); g.arc(dx, dy, 33, 0, 7); g.stroke();
    g.save(); g.translate(dx - 16.500, dy - 16.500); g.scale(1.375, 1.375); g.strokeStyle = '#eafff0'; g.lineWidth = 1.4; g.lineCap = g.lineJoin = 'round'; g.stroke(GEAR[kind]); g.restore();
  });
  light(g, cx, cy, 120, G, .9); bar(g, cx - 34, cy - 61, 68, 122, '#0b120e', 17); g.strokeStyle = '#f0fff4'; g.lineWidth = 2.6; g.stroke(); bar(g, cx - 10, cy - 53, 20, 5, '#f0fff4');
  disc(g, cx, cy + 2, 19, '#5fdc84'); g.strokeStyle = '#06200f'; g.lineWidth = 2.6; g.lineCap = 'round';
  g.beginPath(); g.moveTo(cx, cy - 7); g.lineTo(cx, cy + 2); g.moveTo(cx - 5.500, cy - 2.500); g.arc(cx, cy + 3, 8, -2.300, -.840, true); g.stroke();
  fade(g, w, h, .82);
});

// Addresses pass the shield: yours goes in, the server's comes out
const INSIDE = '198.51.100.24', OUTSIDE = '203.0.113.172'; // reserved for examples, nobody's
stage($('hide'), (g, w, h, t) => {
  const beam = w * .5, cy = h * .43;
  ground(g, w, h, .82, .4, .85);
  const line = (y, size, gap, pace, a, main) => {
    const adv = size * .64, long = adv * INSIDE.length + size * 1.5, n = Math.ceil(w / gap) + 2;
    font(g, size, main ? 700 : 600); g.textAlign = 'center';
    for (let i = 0; i < n; i++) {
      const x = ((i * gap + t * pace) % (n * gap)) - gap;
      for (const out of [0, 1]) {
        g.save(); g.beginPath(); g.rect(out ? beam : 0, 0, out ? w - beam : beam, h); g.clip();
        if (main) { bar(g, x, y - size * .95, long, size * 1.9, out ? '#0d2b17' : '#121614'); g.strokeStyle = out ? '#5fdc84' : '#5c6860'; g.lineWidth = 1.6; g.stroke(); }
        for (let k = 0; k < INSIDE.length; k++) {
          const px = x + size * .75 + adv * (k + .5), near = Math.abs(px - beam) < size * 2.2, c = near && !main ? String((k * 7 + t * 16 | 0) % 10) : (out ? OUTSIDE : INSIDE)[k];
          g.fillStyle = out ? `rgba(${main ? W : G},${a})` : `rgba(178,192,183,${a * .75})`; g.fillText(c, px, y + size * .36);
        }
        g.restore();
      }
    }
    g.textAlign = 'start';
  };
  line(cy - h * .3, 14, 250, 26, .38); line(cy - h * .17, 17, 300, 40, .5); line(cy + h * .17, 17, 290, 34, .5); line(cy + h * .3, 14, 240, 22, .34);
  const f = g.createLinearGradient(0, 0, 0, h * .9); f.addColorStop(0, `rgba(${G},0)`); f.addColorStop(.5, `rgba(${W},.95)`); f.addColorStop(1, `rgba(${G},0)`);
  light(g, beam, cy, h * .46, G, .6); g.fillStyle = f; g.fillRect(beam - 1, 0, 2, h * .9);
  line(cy, w < 460 ? 19 : 24, w < 460 ? 300 : 400, 58, 1, true);
  const z = 5.200 + .12 * Math.sin(t * 1.8), body = g.createLinearGradient(0, 0, 0, 24); body.addColorStop(0, '#d9ffe5'); body.addColorStop(.35, '#5fdc84'); body.addColorStop(1, '#1f8a46');
  light(g, beam, cy, 130, G, .75); g.save(); g.translate(beam - 12 * z, cy - 12 * z); g.scale(z, z); g.fillStyle = body; g.fill(SHIELD); g.strokeStyle = '#f0fff4'; g.lineWidth = .5; g.stroke(SHIELD); g.strokeStyle = '#06200f'; g.lineWidth = 2.1; g.lineCap = g.lineJoin = 'round'; g.stroke(TICK); g.restore();
  for (const [a, b] of [[0, .14], [1, .86]]) { const e = g.createLinearGradient(a * w, 0, b * w, 0); e.addColorStop(0, '#0a0e0b'); e.addColorStop(1, 'rgba(10,14,11,0)'); g.fillStyle = e; g.fillRect(Math.min(a, b) * w, 0, w * .14, h); }
  fade(g, w, h, .8);
});

// A short code: its letters leave one phone, wait in the middle to be read, and go into the other
const CODES = ['K7MP2QXR', 'T4WN9HCB', 'X3FV8LDJ', 'R6GY5ZAE'];
stage($('code'), (g, w, h, t) => {
  const small = w < 520, z = small ? .62 : 1, cy = h * .5, a = small ? 34 : w * .12, b = w - a, turn = 8.4, at = t % turn, code = CODES[Math.floor(t / turn) % CODES.length];
  const ease = p => 1 - (1 - Math.min(1, Math.max(0, p))) ** 3, size = Math.min(50, (b - a - (small ? 62 : 120)) / 9), gap = size * .12, long = size * 8 + gap * 8.500;
  ground(g, w, h, .5, .5, .8);
  g.strokeStyle = `rgba(${G},.26)`; g.lineWidth = 1.5; g.lineCap = 'round'; g.setLineDash([2, 7]); g.beginPath(); g.moveTo(a, cy); g.lineTo(b, cy); g.stroke(); g.setLineDash([]);
  const got = ease((at - 6.100) / .5) * (1 - ease((at - 7.800) / .5)), gives = 1 - ease((at - 2.200) / .6);
  const ring = (at - 6.100) / 1.500; if (ring > 0 && ring < 1) { g.strokeStyle = `rgba(${G},${.7 * (1 - ring)})`; g.lineWidth = 2; g.beginPath(); g.arc(b, cy, (60 + 70 * ring) * z, 0, 7); g.stroke(); }
  const phone = (x, power, full) => {
    light(g, x, cy, 120 * z, G, .35 + .65 * power); g.save(); g.translate(x, cy); g.scale(z, z);
    bar(g, -38, -68, 76, 136, '#0b120e', 19); g.strokeStyle = '#f0fff4'; g.lineWidth = 2.6; g.stroke(); bar(g, -11, -60, 22, 5, '#f0fff4');
    bar(g, -27, -38, 54, 30, `rgba(${G},${.12 + .3 * full})`, 9); g.strokeStyle = `rgba(${G},${.3 + .7 * full})`; g.lineWidth = 1.5; g.stroke();
    if (full > .02) { g.globalAlpha = full; disc(g, -15, -23, 6, '#5fdc84'); bar(g, -4, -27, 22, 3.500, '#f0fff4'); bar(g, -4, -20, 14, 3, '#8fb79c'); g.globalAlpha = 1; }
    for (const y of [2, 26]) bar(g, -27, y, 54, 18, '#ffffff12', 7);
    g.restore();
  };
  phone(a, gives, 1); phone(b, got, got);
  for (let i = 0; i < 8; i++) {
    const out = ease((at - .2 - i * .2) / .7), into = Math.min(1, Math.max(0, (at - 4.700 - i * .13) / .6)) ** 2;
    if (out <= 0 || into >= 1) continue;
    const place = w / 2 - long / 2 + size / 2 + i * (size + gap) + (i > 3 ? gap * 1.500 : 0), x = a + (place - a) * out + (b - place) * into;
    const y = cy - Math.sin(out * Math.PI) * h * .16 - Math.sin(into * Math.PI) * h * .12, k = Math.min(out * 1.4, 1) * (1 - into * .7), read = Math.max(0, 1 - Math.abs(at - 2.700 - i * .15) * 3);
    light(g, x, y, size * 1.3, G, .5 + read); g.save(); g.globalAlpha = Math.min(1, out * 2) * (1 - into ** 3); g.translate(x, y); g.scale(k, k);
    bar(g, -size / 2, -size * .62, size, size * 1.240, read > .3 ? '#1c5a34' : '#0e1c13', size * .28); g.strokeStyle = `rgba(${read > .3 ? W : G},${.6 + .4 * read})`; g.lineWidth = 1.500; g.stroke();
    font(g, size * .62, 750); g.textAlign = 'center'; g.fillStyle = '#f3fff6'; g.fillText(code[i], 0, size * .225); g.restore();
  }
  g.textAlign = 'start';
  if (small) fade(g, w, h, .86);
});

// Radar: every server answers as the beam passes, the fastest stays lit
const seenServers = [['FI', 48, .36, .52], ['DE', 71, .56, .8], ['JP', 212, .87, .8], ['SE', 96, .13, .8], ['FR', 88, .7, .36]].map(x => ({ code: x[0], rest: x.slice(1), name: '' }));
spoken.push(() => seenServers.forEach(x => x.name = place(x.code)));
stage($('radar'), (g, w, h, t) => {
  const ox = w / 2, oy = h * .93, R = Math.min(w * .56, h * .92), beam = t * .16 % 1.12;
  ground(g, w, h, .5, 1, .7);
  for (let i = 4; i; i--) { g.beginPath(); g.arc(ox, oy, R * i / 4, Math.PI, 0); g.fillStyle = 'rgba(60,170,96,.07)'; g.fill(); g.strokeStyle = 'rgba(124,220,150,.22)'; g.lineWidth = 1; g.stroke(); }
  // The beam and what it leaves behind
  for (let i = 0; i < 26; i++) { const a = beam - i * .012; if (a < 0 || a > 1) continue; g.fillStyle = `rgba(${G},${.17 * (1 - i / 26)})`; g.beginPath(); g.moveTo(ox, oy); g.arc(ox, oy, R, Math.PI * (1 + a - .013), Math.PI * (1 + a)); g.fill(); }
  if (beam <= 1) { const a = Math.PI * (1 + beam), f = g.createLinearGradient(ox, oy, ox + Math.cos(a) * R, oy + Math.sin(a) * R); f.addColorStop(0, '#fff'); f.addColorStop(1, `rgba(${G},.3)`); g.strokeStyle = f; g.lineWidth = 2.4; g.beginPath(); g.moveTo(ox, oy); g.lineTo(ox + Math.cos(a) * R, oy + Math.sin(a) * R); g.stroke(); }
  light(g, ox, oy, 70, W, .8); disc(g, ox, oy, 11, '#fff');
  for (const { code, name, rest: [ms, at, far] } of seenServers) {
    if (w < 460 && (code === 'FR' || code === 'SE')) continue; // no room for its label
    const a = Math.PI * (1 + at), x = ox + Math.cos(a) * R * far, y = oy + Math.sin(a) * R * far, best = ms === 48;
    const since = ((beam - at) + 1.12) % 1.12, hit = Math.exp(-since * 5), on = best ? Math.max(.85, hit) : hit;
    light(g, x, y, 34, G, .25 + .75 * on); g.strokeStyle = `rgba(${W},${.7 * hit})`; g.lineWidth = 1.5; g.beginPath(); g.arc(x, y, 5 + 26 * (1 - hit), 0, 7); g.stroke();
    disc(g, x, y, best ? 5.5 : 3.6, `rgba(${W},${.5 + .5 * on})`);
    const label = `\u2068${name}\u2069  ${ms} ms`; font(g, 13); const wide = g.measureText(label).width + 22, lx = Math.min(w - wide - 8, Math.max(8, x - wide / 2));
    if (best) { bar(g, lx, y - 44, wide, 28, '#5fdc84'); g.fillStyle = '#06200f'; } else { bar(g, lx, y - 44, wide, 28, `rgba(6,12,8,${.5 + .3 * on})`); g.fillStyle = `rgba(225,245,232,${.62 + .38 * on})`; }
    g.fillText(label, lx + 11, y - 25);
  }
  fade(g, w, h, .8);
});

// Lanes: everything the apps send goes into one tunnel
stage($('lanes'), (g, w, h, t) => {
  const mx = w * .72, my = h * .5, n = 11, gap = h * .085;
  ground(g, w, h, .72, .5, .7);
  const lane = (i, x) => { const y0 = my + (i - 5) * gap, k = Math.min(1, Math.max(0, (x - w * .3) / (mx - w * .3))), e = k * k * (3 - 2 * k); return y0 + (my - y0) * e; };
  for (let i = 0; i < n; i++) {
    g.strokeStyle = 'rgba(124,220,150,.17)'; g.lineWidth = 1; g.beginPath(); for (let x = 0; x <= mx; x += 8) g.lineTo(x, lane(i, x)); g.stroke();
    for (let j = 0; j < 7; j++) {
      const kind = (i * 5 + j * 3) % 7, speed = 34 + (i * 37 % 5) * 9, x = ((j * mx / 7 + i * 29 + t * speed) % (mx + 60)) - 40, long = [9, 22, 9, 44, 9, 22, 30][kind], hot = (i * 3 + j) % 9 === 0;
      const size = Math.max(.35, 1 - Math.max(0, x - w * .34) / (mx - w * .34) * .65), y = lane(i, x), slope = Math.atan2(lane(i, x + 6) - y, 6);
      g.save(); g.translate(x, y); g.rotate(slope); if (hot) light(g, 0, 0, 24, W, .6);
      bar(g, -long * size / 2, -4.5 * size, long * size, 9 * size, hot ? '#fff' : `rgba(${G},${[.95, .85, .7, .3, .9, .6, .4][kind]})`, kind % 2 ? 4.5 * size : 1.5); g.restore();
    }
  }
  // One bright way out
  const f = g.createLinearGradient(mx, 0, w, 0); f.addColorStop(0, '#fff'); f.addColorStop(1, `rgba(${G},.75)`);
  light(g, mx, my, h * .42, G, .75); light(g, mx, my, h * .2, W, .9);
  bar(g, mx, my - 4, w - mx + 4, 8, f, 4);
  for (let k = 0; k < 3; k++) { const p = (t * .45 + k / 3) % 1; light(g, mx + p * (w - mx), my, 26, W, .9 * Math.sin(p * Math.PI)); }
  for (let k = 0; k < 4; k++) { g.strokeStyle = `rgba(${W},${.75 - k * .17})`; g.lineWidth = 2.2 - k * .3; g.beginPath(); g.ellipse(mx - k * 15, my, 13 + k * 7, 40 + k * 22 + 3 * Math.sin(t * 2 - k), 0, 0, 7); g.stroke(); }
  fade(g, w, h);
});

// The ending of sites in the visitor's country, as far as the language tells
const ENDS = { de: '.de', es: '.es', fr: '.fr', tr: '.tr', ru: '.ru', fa: '.ir', ar: '.sa', zh: '.cn' }, home = () => ENDS[lang] ?? '.uk';
// Two ways: abroad through the server, home directly
stage($('split'), (g, w, h, t) => {
  const x0 = w * .15, y0 = h * .48, x1 = w * .8, ys = [h * .22, h * .74];
  ground(g, w, h, .2, .5, .7);
  const at = (k, y1) => { const e = k * k * (3 - 2 * k); return [x0 + (x1 - x0) * k, y0 + (y1 - y0) * e]; };
  for (const [i, y1] of ys.entries()) {
    g.strokeStyle = i ? 'rgba(240,255,244,.3)' : `rgba(${G},.55)`; g.lineWidth = i ? 2 : 3; g.setLineDash(i ? [2, 8] : []); g.lineCap = 'round'; g.beginPath(); for (let k = 0; k <= 1.001; k += .04) g.lineTo(...at(k, y1)); g.stroke(); g.setLineDash([]);
    for (let j = 0; j < 3; j++) { const [x, y] = at((t * (i ? .42 : .3) + j / 3) % 1, y1); light(g, x, y, 20, i ? W : G, .85); disc(g, x, y, 3.6, '#fff'); }
  }
  const [sx, sy] = at(.55, ys[0]); light(g, sx, sy, 40, G, .8); disc(g, sx, sy, 9, '#0d2515'); g.strokeStyle = '#5fdc84'; g.lineWidth = 3; g.stroke();
  light(g, x0, y0, 60, W, .5); disc(g, x0, y0, 21, '#fff'); g.fillStyle = '#0b1a10'; font(g, 22, 850); g.textAlign = 'center'; g.fillText('V', x0, y0 + 8);
  for (const [i, name] of ['.com', home()].entries()) { bar(g, x1 - 30, ys[i] - 19, 68, 38, '#070b08'); g.strokeStyle = i ? 'rgba(240,255,244,.5)' : '#5fdc84'; g.lineWidth = 1.5; g.stroke(); g.fillStyle = '#fff'; font(g, 16); g.fillText(name, x1 + 4, ys[i] + 6); }
  g.textAlign = 'start';
  fade(g, w, h, .86);
});

// Sections arrive as they are reached. What is on the screen already stays put.
if (!still.matches) {
  const come = new IntersectionObserver(seen => seen.forEach((e, i) => { if (e.isIntersecting) { come.unobserve(e.target); e.target.style.transitionDelay = i * 80 + 'ms'; e.target.classList.add('come'); e.target.classList.remove('wait'); } }), { rootMargin: '0px 0px -8% 0px' });
  for (const el of document.querySelectorAll('.head,.card,.chips,.facts li,.faq,.log article,.source,.help')) if (el.getBoundingClientRect().top > innerHeight) { el.classList.add('wait'); come.observe(el); }
}
{ // Looks like a QR code, but holds nothing.
  let seed = 7, out = '';
  const n = 21, u = 160 / n, eye = (x, y) => x < 8 && y < 8 || x > 12 && y < 8 || x < 8 && y > 12;
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) { seed = seed * 16807 % 2147483647; if (!eye(x, y) && seed % 100 < 48) out += `<rect x="${x * u}" y="${y * u}" width="${u + .3}" height="${u + .3}"/>`; }
  for (const [x, y] of [[0, 0], [14, 0], [0, 14]]) out += `<rect x="${(x + .5) * u}" y="${(y + .5) * u}" width="${6 * u}" height="${6 * u}" rx="7" fill="none" stroke="#000" stroke-width="${u}"/><rect x="${(x + 2) * u}" y="${(y + 2) * u}" width="${3 * u}" height="${3 * u}" rx="4"/>`;
  $('qr').innerHTML = out;
}

// ---- Downloads: the visitor's own system first ----
const say = (e, text) => e.querySelector('span:last-of-type').textContent = text;
// What to give without asking. A page can't tell the chip of a Mac, so there the visitor chooses below.
const FIRST = { windows: FILES['windows-x64'], android: FILES['android-phone'] };
const ARROW = '<svg class="get" viewBox="0 0 20 20" width="20" height="20" aria-hidden="true"><path class="arrow" d="M10 2.500v9.500M6 8.300l4 4 4-4"/><path d="M3 13.500v1.500a2.500 2.500 0 0 0 2.500 2.500h9a2.500 2.500 0 0 0 2.500-2.500v-1.500"/></svg>';
for (const a of all('.pick')) { a.classList.toggle('mine', a.dataset.os === mine); if (FIRST[a.dataset.os]) a.href = FIRST[a.dataset.os]; }
for (const card of all('article.os')) {
  const box = card.querySelector('.gets');
  card.classList.toggle('mine', card.dataset.os === mine);
  if (!box.dataset.files) { box.innerHTML = '<a class="btn" aria-disabled="true"><span></span></a>'; spoken.push(() => say(box, t.soon)); continue; }
  for (const id of box.dataset.files.split(' ')) {
    const a = document.createElement('a'); a.className = 'btn'; a.innerHTML = ARROW + '<span></span><small></small>';
    if (FILES[id]) a.href = FILES[id]; else a.setAttribute('aria-disabled', 'true');
    spoken.push(() => { say(a, t.kinds[id]); a.querySelector('small').textContent = FILES[id] ? '' : t.soon; });
    box.append(a);
  }
}
spoken.push(() => { for (const e of all('.pick b,article.os h3')) e.textContent = named(e.closest('[data-os]').dataset.os); });
const wait = ['iphone', 'linux'].includes(mine);
// The guide for the first start is open for those on a Mac, and for everyone who takes its file.
const guide = $('macFirst'); guide.open = mine === 'mac';
for (const a of all('[data-files^=mac] a')) a.addEventListener('click', () => { guide.open = true; guide.scrollIntoView({ behavior: still.matches ? 'auto' : 'smooth', block: 'center' }); });
if (mine) $('navGet').querySelector('use').setAttribute('href', '#i-' + mine);
if (FIRST[mine]) $('navGet').href = FIRST[mine];
if (REPO) for (const e of all('[data-repo]')) { e.href = REPO.replace(/\/$/, '') + e.dataset.repo; e.hidden = $('source').hidden = false; }
spoken.push(() => { const long = !mine ? t.dl : (wait ? t.soonFor : t.dlFor).replace('{0}', named(mine)); say($('navGet'), long); $('navGet').querySelector('b').textContent = wait ? t.soon : t.dl; $('navGet').setAttribute('aria-label', long); });

// ---- Support ----
if (SUPPORT) { $('mail').href = `mailto:${SUPPORT}?subject=${encodeURIComponent('V2Go' + (mine ? ` (${NAMES[mine]})` : ''))}`; $('copy').hidden = false; $('copy').firstElementChild.textContent = SUPPORT; } else $('mail').setAttribute('aria-disabled', 'true');
spoken.push(() => say($('mail'), SUPPORT ? t.suB : t.soon));
$('copy').onclick = async () => { try { await navigator.clipboard.writeText(SUPPORT); } catch { return; } const e = $('copy').lastElementChild; e.textContent = t.copied; setTimeout(() => e.textContent = t.suC, 1600); };

// ---- The menu shows where you are ----
const nav = document.querySelector('nav'), box = $('links'), pill = box.firstElementChild, links = [...box.querySelectorAll('a')], parts = [...links.map(a => $(a.hash.slice(1))), $('download')];
let here = null, going = 0;
function mark(a) {
  if (here !== a) { here?.removeAttribute('aria-current'); a?.setAttribute('aria-current', 'true'); }
  if (a) { if (!here) pill.style.transition = 'opacity .25s'; pill.style.transform = `translate(${a.offsetLeft}px,${a.offsetTop}px)`; pill.style.width = a.offsetWidth + 'px'; pill.style.height = a.offsetHeight + 'px'; if (!here) { pill.offsetWidth; pill.style.transition = ''; } }
  pill.style.opacity = a ? 1 : 0; here = a;
}
function spy() { if (going) return; const at = parts.findLastIndex(e => e.getBoundingClientRect().top < innerHeight * .4); mark(links[at] ?? null); }
const open = on => { nav.classList.toggle('open', on); $('menu').setAttribute('aria-expanded', on); if (on) mark(here); };
$('menu').onclick = () => open(!nav.classList.contains('open'));
document.addEventListener('click', e => { if (!nav.contains(e.target)) open(false); });
addEventListener('keydown', e => { if (e.key === 'Escape') open(false); });
const arrive = () => { clearTimeout(going); going = 0; spy(); };
links.forEach(a => a.addEventListener('click', () => { mark(a); clearTimeout(going); going = setTimeout(arrive, 1500); open(false); }));
addEventListener('scrollend', () => going && arrive()); addEventListener('scroll', spy, { passive: true });
new ResizeObserver(() => mark(here)).observe(box);
spoken.push(() => mark(here));

const tongue = navigator.languages?.map(l => known(l.slice(0, 2).toLowerCase())).find(Boolean) ?? 'en';
speak(told ?? tongue); if (!told) { tongues.showModal(); tongues.focus(); }
spy();
}
