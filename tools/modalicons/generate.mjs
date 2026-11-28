// Modal's own icons, drawn as geometry on a 24x24 grid and checked against GUIDELINES.md before they're written.
//
// Usage: node tools/modalicons/generate.mjs
//
// Writes src/Modal.UI/Icons/ModalIconData.g.cs, keyed by LucideIconKind (the icon each one stands in for): each icon's
// lines (stroked) and solid parts (filled). Stops, writing nothing, if an icon breaks a checked rule.
//
// A squircle corner is one cubic curve whose two control points both sit on the corner: it leaves each straight side
// with no bend at all (where a circular arc starts bending at once), so it flows out of its sides like Modal's boxes.
// To look as round as a circle of radius r it spans about 1.65 r.

import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const outFile = path.resolve(here, '../../src/Modal.UI/Icons/ModalIconData.g.cs');

// ------------------------------------------------------------------ the rules (GUIDELINES.md)

const STROKE = 2.5;          // §2: one weight
const HALF = STROKE / 2;
const LIVE = [2, 22];        // §1: everything inside, half of each line included
const LIVE_SLACK = 0.15;     // round things may touch the edge (a circle's outer edge is exactly on it)
const MIN_GAP = 1.75;        // §5: between parts that don't touch
const JOIN = HALF * 0.9;     // §4/§5: parts that touch overlap by at least (about) half a line
const MIN_SOLID = 2.5;       // §4: a solid part is at least this across
const MAX_SOLIDS = 2;        // §4
const R = { container: 4, core: 1.5, small: 0.8 }; // §3: the three radii
const KEY = { circle: 20, square: 18, portraitW: 16, portraitH: 20, landscapeW: 20, landscapeH: 16 }; // §1, outer sizes

// ------------------------------------------------------------------ geometry

const f = (n) => {
  const v = Math.round(n * 1000) / 1000;
  return Object.is(v, -0) ? '0' : String(v);
};
const pt = (p) => `${f(p[0])} ${f(p[1])}`;
const sub = (a, b) => [a[0] - b[0], a[1] - b[1]];
const len = (v) => Math.hypot(v[0], v[1]);
const toward = (from, to, d) => {
  const v = sub(to, from);
  const l = len(v);
  return [from[0] + (v[0] / l) * d, from[1] + (v[1] / l) * d];
};
const SPAN = 1.65;

// Points along a straight segment and along a corner curve (for the checks).
const sampleLine = (a, b, out) => {
  const n = Math.max(2, Math.ceil(len(sub(b, a)) / 0.2));
  for (let i = 0; i <= n; i++) out.push([a[0] + ((b[0] - a[0]) * i) / n, a[1] + ((b[1] - a[1]) * i) / n]);
};
const sampleCorner = (a, v, b, out) => {
  for (let i = 0; i <= 16; i++) {
    const t = i / 16, u = 1 - t;
    // P1 = P2 = v: B(t) = u³a + 3u²t v + 3ut² v + t³ b
    const k = 3 * u * u * t + 3 * u * t * t;
    out.push([u * u * u * a[0] + k * v[0] + t * t * t * b[0], u * u * u * a[1] + k * v[1] + t * t * t * b[1]]);
  }
};

/** A part: its path data, the points along its edge or centre line, and whether it's a line or solid. */
const part = (kind, d, pts, name) => ({ kind, d, pts, name });

/**
 * A polygon or polyline with squircle corners; `radius` is one number or one per point (0: sharp). Two corners on a
 * side too short for both share it in proportion, so a corner next to a sharp one keeps its full curve (and a solid
 * part's corner follows its container's exactly).
 */
function shapeData(points, radius, closed) {
  const n = points.length;
  const want = (i) => (!closed && (i === 0 || i === n - 1) ? 0 : (Array.isArray(radius) ? radius[i] : radius) * SPAN);
  const share = (i, j) => {
    const side = len(sub(points[j], points[i]));
    return want(i) + want(j) <= side ? want(i) : (side * want(i)) / (want(i) + want(j));
  };
  const corner = (i) => {
    if (want(i) <= 0) return null;
    const v = points[i];
    const pi = (i - 1 + n) % n, qi = (i + 1) % n;
    const reach = Math.min(share(i, pi), share(i, qi));
    return reach <= 0 ? null : { a: toward(v, points[pi], reach), v, b: toward(v, points[qi], reach) };
  };
  const pts = [];
  let d = '';
  let at;
  const start = closed ? 0 : 0;
  const c0 = corner(start);
  at = c0 ? c0.b : points[start];
  d += `M${pt(at)}`;
  const last = closed ? n : n - 1;
  for (let k = 1; k <= last; k++) {
    const i = k % n;
    const c = corner(i);
    if (c) {
      sampleLine(at, c.a, pts);
      sampleCorner(c.a, c.v, c.b, pts);
      d += `L${pt(c.a)}C${pt(c.v)} ${pt(c.v)} ${pt(c.b)}`;
      at = c.b;
    } else {
      sampleLine(at, points[i], pts);
      d += `L${pt(points[i])}`;
      at = points[i];
    }
  }
  return { d: d + (closed ? 'Z' : ''), pts };
}

const outline = (name, points, radius, closed = true) => { const s = shapeData(points, radius, closed); return part('stroke', s.d, s.pts, name); };
const solid = (name, points, radius) => { const s = shapeData(points, radius, true); return part('fill', s.d, s.pts, name); };
const box = (x, y, w, h) => [[x, y], [x + w, y], [x + w, y + h], [x, y + h]];
const line = (name, x1, y1, x2, y2) => { const pts = []; sampleLine([x1, y1], [x2, y2], pts); return part('stroke', `M${f(x1)} ${f(y1)}L${f(x2)} ${f(y2)}`, pts, name); };
const ring = (name, cx, cy, r, kind = 'stroke') => {
  const pts = [];
  for (let i = 0; i < 96; i++) pts.push([cx + r * Math.cos((i / 96) * Math.PI * 2), cy + r * Math.sin((i / 96) * Math.PI * 2)]);
  return part(kind, `M${f(cx - r)} ${f(cy)}A${f(r)} ${f(r)} 0 1 0 ${f(cx + r)} ${f(cy)}A${f(r)} ${f(r)} 0 1 0 ${f(cx - r)} ${f(cy)}Z`, pts, name);
};

/** The centre-line box of a container whose outer edge is a keyline of this size, centred on the canvas. */
const keyline = (w, h, cy = 12) => [12 - w / 2 + HALF, cy - h / 2 + HALF, w - STROKE, h - STROKE];

/** Points turned by `deg` degrees (clockwise on screen) around (12, 12): draw a thing upright, then lean it. */
const turn = (deg, points) => {
  const a = (deg * Math.PI) / 180, c = Math.cos(a), s = Math.sin(a);
  return points.map(([x, y]) => [12 + (x - 12) * c - (y - 12) * s, 12 + (x - 12) * s + (y - 12) * c]);
};
/** A point at `r` from the centre, `deg` degrees clockwise from straight up. */
const polar = (r, deg) => [12 + r * Math.sin((deg * Math.PI) / 180), 12 - r * Math.cos((deg * Math.PI) / 180)];
const lineAt = (name, [x1, y1], [x2, y2]) => line(name, x1, y1, x2, y2);

/** A square's centre-line box on the square keyline. */
const SQ = keyline(KEY.square, KEY.square);

// ------------------------------------------------------------------ the icons (GUIDELINES.md §7)

/**
 * A jigsaw piece, solid. Each knob is a round on a neck: `r` the round, `n` half the neck, `len` the neck's length;
 * the socket is the same, smaller, going in. Drawn from the live area's corners, so it fills it.
 */
function jigsaw() {
  const r = 3.3, n = 2.0, len = 0.5, sr = 2.4, sn = 1.6, slen = 0.4, corner = 3.2, foot = 1.0;
  const round = (at, rr, nn, d) => {
    const s = Math.sqrt(rr * rr - nn * nn), pts = [at(-nn, 0), at(-nn, d - s)];
    const f0 = Math.atan2(-s, -nn), f1 = Math.atan2(-s, nn) - 2 * Math.PI;
    for (let i = 1; i < 40; i++) {
      const f = f0 + ((f1 - f0) * i) / 40;
      pts.push(at(rr * Math.cos(f), d + rr * Math.sin(f)));
    }
    pts.push(at(nn, d - s), at(nn, 0));
    return pts;
  };
  const d = Math.sqrt(r * r - n * n) + len, sd = Math.sqrt(sr * sr - sn * sn) + slen;
  const x0 = 2, y1 = 22, y0 = 2 + d + r, x1 = 22 - d - r;
  const pts = [], radii = [];
  const add = (p, rad) => { pts.push(p); radii.push(rad); };
  const bump = (list) => list.forEach((p, i) => add(p, i === 0 || i === list.length - 1 ? foot : 0));
  add([x0, y0], corner);
  bump(round((u, v) => [(x0 + x1) / 2 + u, y0 - v], r, n, d));         // knob, top
  add([x1, y0], corner);
  bump(round((u, v) => [x1 + v, (y0 + y1) / 2 + u], r, n, d));         // knob, right
  add([x1, y1], corner);
  add([x0, y1], corner);
  bump(round((u, v) => [x0 + v, (y0 + y1) / 2 - u], sr, sn, sd));      // socket, left (outward negated: it goes in)
  return solid('piece', pts, radii);
}

/** The arrow (pointing right; `left` mirrors it). */
function arrow(left) {
  const x = (v) => (left ? 24 - v : v);
  const joint = 13.25, back = 11.25, tip = 20.75, spread = 7.25;
  return [
    line('shaft', x(3.75), 12, x(joint - 2), 12),
    solid('head', [
      [x(joint - 3), 12 - HALF], [x(joint), 12 - HALF], [x(back), 12 - spread], [x(tip), 12], [x(back), 12 + spread], [x(joint), 12 + HALF], [x(joint - 3), 12 + HALF],
    ], [0, 1.0, 2.0, 1.8, 2.0, 1.0, 0]),
  ];
}

/** The gear's outline: [points, radii]. Teeth straight up and down, so it sits square in a row of icons. */
function gear(teeth = 6, tip = KEY.circle / 2 - HALF, base = 6.25, tipHalf = 1.6, baseHalf = 1.9) {
  const at = (Math.asin(tipHalf / tip) * 180) / Math.PI, ab = (Math.asin(baseHalf / base) * 180) / Math.PI;
  const step = 360 / teeth, points = [], radii = [];
  for (let k = 0; k < teeth; k++) {
    const t = k * step;
    points.push(polar(base, t - ab), polar(tip, t - at), polar(tip, t + at), polar(base, t + ab));
    radii.push(R.small, R.small, R.small, R.small);
    for (let v = 1; v <= 3; v++) { points.push(polar(base, t + ab + ((step - 2 * ab) * v) / 4)); radii.push(0); }
  }
  return [points, radii];
}

const ICONS = {
  // Home: the roof floats over squircle walls; the solid door sits on the floor
  House: [
    outline('roof', [[3.5, 10.5], [12, 3.5], [20.5, 10.5]], [0, R.small, 0], false),
    outline('walls', box(6, 13.25, 12, 7.5), R.container),
    solid('door', [[10.5, 20.75], [10.5, 17], [13.5, 17], [13.5, 20.75]], [0, R.small, R.small, 0]),
  ],
  // Instances: the game you're on, a solid card, with another behind it
  Layers: [
    outline('card behind', [[4, 15.25], [4, 4], [15.25, 4]], [0, R.container, 0], false),
    solid('card', box(8, 8, 13, 13), R.core * 2),
  ],
  // Discover: a compass (round, as compasses are: the circle keyline), its four points marked on the ring, and the
  // solid needle floating in the middle
  Compass: [
    ring('ring', 12, 12, KEY.circle / 2 - HALF),
    ...[0, 90, 180, 270].map((deg) => lineAt(`tick ${deg}`, polar(KEY.circle / 2 - HALF, deg), polar(6.25, deg))),
    solid('needle', [[15.9, 8.1], [13.8, 13.8], [8.1, 15.9], [10.2, 10.2]], [R.small, R.small * 1.4, R.small, R.small * 1.4]),
  ],
  // Skins: a blocky face (a skin's front), solid square eyes, a short mouth
  Shirt: [
    (() => { const [x, y, w, h] = keyline(KEY.square, KEY.square); return outline('head', box(x, y, w, h), R.container); })(),
    solid('left eye', box(7.75, 8.75, 3.25, 3.25), R.small),
    solid('right eye', box(13, 8.75, 3.25, 3.25), R.small),
    line('mouth', 10.25, 15, 13.75, 15),
  ],
  // Screenshots: a picture (the landscape keyline), a solid hill on its floor and a solid sun
  Images: [
    (() => { const [x, y, w, h] = keyline(KEY.landscapeW, KEY.landscapeH); return outline('frame', box(x, y, w, h), R.container * 0.85); })(),
    solid('hill', [[6.25, 18.75], [10.75, 12.75], [13.5, 15.5], [15.25, 14], [18, 16.75], [18, 18.75]], [0, R.small, R.small, R.small, R.small, 0]),
    ring('sun', 15.75, 10.1, 1.55, 'fill'),
  ],
  // My servers: one squircle tower (the portrait keyline) split into two units, each with its solid drive slot
  Server: [
    (() => { const [x, y, w, h] = keyline(KEY.portraitW, KEY.portraitH); return outline('tower', box(x, y, w, h), R.container); })(),
    line('divider', 5.25, 12, 18.75, 12),
    solid('top slot', box(8.5, 6.375, 5, 2.5), R.small),
    solid('bottom slot', box(8.5, 15.125, 5, 2.5), R.small),
  ],
  // Settings: a gear (what everyone looks for), six square-shouldered teeth on the circle keyline, a solid hub
  Settings: [
    outline('gear', ...gear()),
    ring('hub', 12, 12, 2.5, 'fill'),
  ],
  // The account: a squircle portrait (the square keyline), the person solid: a floating head, shoulders on its floor
  User: [
    (() => { const [x, y, w, h] = keyline(KEY.square, KEY.square); return outline('frame', box(x, y, w, h), R.container); })(),
    ring('head', 12, 10, 2.7, 'fill'),
    solid('shoulders', [[7.25, 19.75], [7.25, 17], [12, 14.5], [16.75, 17], [16.75, 19.75]], [0, R.core * 1.6, R.core * 2.2, R.core * 1.6, 0]),
  ],

  // ---- Discover's tabs (and the same things elsewhere: a mod, a modpack, a world...)

  // Mods: a piece that adds on: a real jigsaw piece, solid (an outline's necks close up at 15 px), knobs out on its
  // top and right on clear necks, a socket in on its left, its body a squircle and every neck's foot rounded
  Puzzle: [jigsaw()],
  // Modpacks: a chest (the landscape keyline): the lid's seam across it, the solid latch on the seam
  Package: (() => {
    const [x, y, w, h] = keyline(KEY.landscapeW, KEY.landscapeH);
    return [
      outline('chest', box(x, y, w, h), R.container),
      line('seam', x, 10.5, x + w, 10.5),
      solid('latch', box(10, 8.5, 4, 5), R.small),
    ];
  })(),
  // Resource packs: a texture, a squircle tile checkered with two solid squares
  Image: (() => {
    const [x, y, w] = SQ, m = x + w / 2, e = x + w;
    return [
      outline('tile', box(x, y, w, w), R.container),
      // One solid in two squares meeting at the middle, like a checkerboard's
      solid('checks', [[x, y], [m, y], [m, m], [e, m], [e, e], [m, e], [m, m], [x, m]], [R.container, 0, 0, 0, R.container, 0, 0, 0]),
    ];
  })(),
  // Data packs: braces (what a data pack is written in) around a solid block of data
  PackageOpen: (() => {
    const brace = [[9.5, 3.75], [7.25, 3.75], [7.25, 9.75], [5, 12], [7.25, 14.25], [7.25, 20.25], [9.5, 20.25]];
    const radii = [0, R.core, R.core, 0, R.core, R.core, 0];
    return [
      outline('left brace', brace, radii, false),
      outline('right brace', brace.map(([px, py]) => [24 - px, py]), radii, false),
      solid('data', box(10.5, 10.5, 3, 3), R.small),
    ];
  })(),
  // Shaders: light. A solid sun, its rays short and clear of it
  Sun: [
    ring('sun', 12, 12, 4, 'fill'),
    ...[0, 45, 90, 135, 180, 225, 270, 315].map((deg) => lineAt(`ray ${deg}`, polar(7.1, deg), polar(KEY.circle / 2 - HALF, deg))),
  ],
  // Worlds: a grass block's side, the solid grass hanging over the dirt in two drips
  Earth: (() => {
    const [x, y, w] = SQ, e = x + w;
    return [
      outline('block', box(x, y, w, w), R.container),
      solid('grass', [[x, y], [e, y], [e, 10.5], [17, 10.5], [17, 14], [14, 14], [14, 10.5], [10, 10.5], [10, 13], [7, 13], [7, 10.5], [x, 10.5]],
        [R.container, R.container, 0, R.small * 0.5, R.small, R.small, R.small * 0.5, R.small * 0.5, R.small, R.small, R.small * 0.5, 0]),
    ];
  })(),

  // ---- Actions

  // Arrows (Next, Back): one smooth shape. A round-capped shaft runs into a swept solid head whose neck is exactly the
  // shaft's width, through softly rounded inside corners; left is right mirrored.
  ArrowRight: arrow(false),
  ArrowLeft: arrow(true),
  // Upload: a solid arrowhead rising out of a squircle tray
  Upload: [
    outline('tray', [[3.5, 14], [3.5, 20.5], [20.5, 20.5], [20.5, 14]], [0, R.container, R.container, 0], false),
    solid('head', [[12, 2.5], [17.5, 9.5], [6.5, 9.5]], [R.small, R.small, R.small]),
    line('shaft', 12, 9, 12, 15.5),
  ],
  // Create a skin (and edit): a pencil, drawn upright and leaned over: a squircle body, its solid point drawing
  Paintbrush: [
    outline('body', turn(45, [[9, 14.5], [9, 2.5], [15, 2.5], [15, 14.5]]), [0, R.core, R.core, 0]),
    solid('point', turn(45, [[8.75, 14.5], [15.25, 14.5], [12, 21.75]]), [R.small * 0.5, R.small * 0.5, R.small * 1.4]),
  ],
  // Add a picture from a file: a page with its corner cut, a solid plus on it
  ImagePlus: [
    outline('page', [[5.25, 3.25], [13.75, 3.25], [18.75, 8.25], [18.75, 20.75], [5.25, 20.75]], [R.container, R.small, R.small, R.container, R.container]),
    solid('plus', (() => {
      const cx = 12, cy = 13.5, a = 3.75, t = 1.375;
      return [[cx - t, cy - a], [cx + t, cy - a], [cx + t, cy - t], [cx + a, cy - t], [cx + a, cy + t], [cx + t, cy + t],
        [cx + t, cy + a], [cx - t, cy + a], [cx - t, cy + t], [cx - a, cy + t], [cx - a, cy - t], [cx - t, cy - t]];
    })(), [R.small, R.small, R.small * 0.5, R.small, R.small, R.small * 0.5, R.small, R.small, R.small * 0.5, R.small, R.small, R.small * 0.5]),
  ],
  // From a player: their skin copied, a blocky face (as Skins draws it) over another behind it
  AtSign: [
    outline('face behind', [[3.5, 15.25], [3.5, 3.5], [15.25, 3.5]], [0, R.container, 0], false),
    outline('face', box(7.75, 7.75, 13, 13), R.container),
    solid('left eye', box(10.875, 11.5, 2.5, 2.5), R.small),
    solid('right eye', box(15.125, 11.5, 2.5, 2.5), R.small),
  ],
};

// ------------------------------------------------------------------ the checks

const half = (p) => (p.kind === 'stroke' ? HALF : 0);

function distance(a, b) {
  let best = Infinity;
  for (const p of a.pts) for (const q of b.pts) {
    const d = (p[0] - q[0]) ** 2 + (p[1] - q[1]) ** 2;
    if (d < best) best = d;
  }
  return Math.sqrt(best);
}

/** Whether a point is inside a closed solid part (even-odd over its edge points). */
function inside(point, poly) {
  let isIn = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const [xi, yi] = poly[i], [xj, yj] = poly[j];
    if ((yi > point[1]) !== (yj > point[1]) && point[0] < ((xj - xi) * (point[1] - yi)) / (yj - yi) + xi) isIn = !isIn;
  }
  return isIn;
}

/** Everything in a set of icons that breaks a checked rule. */
function check(icons) {
const problems = [];
for (const [icon, parts] of Object.entries(icons)) {
  const solids = parts.filter((p) => p.kind === 'fill');
  if (solids.length > MAX_SOLIDS) problems.push(`${icon}: ${solids.length} solid parts (at most ${MAX_SOLIDS})`);
  for (const p of parts) {
    const xs = p.pts.map((q) => q[0]), ys = p.pts.map((q) => q[1]);
    const lo = Math.min(...xs, ...ys) - half(p), hi = Math.max(...xs, ...ys) + half(p);
    if (lo < LIVE[0] - LIVE_SLACK || hi > LIVE[1] + LIVE_SLACK)
      problems.push(`${icon} › ${p.name}: outside the live area (${f(lo)}…${f(hi)}, must be ${LIVE[0]}…${LIVE[1]})`);
    if (p.kind === 'fill') {
      const across = Math.min(Math.max(...xs) - Math.min(...xs), Math.max(...ys) - Math.min(...ys));
      if (across < MIN_SOLID) problems.push(`${icon} › ${p.name}: ${f(across)} across (at least ${MIN_SOLID})`);
    }
  }
  for (let i = 0; i < parts.length; i++)
    for (let j = i + 1; j < parts.length; j++) {
      const a = parts[i], b = parts[j];
      // A line passing over a solid part overlaps it however far its points are from the solid's edge.
      const crosses = (l, s) => s.kind === 'fill' && l.pts.some((q) => inside(q, s.pts));
      const gap = crosses(a, b) || crosses(b, a) ? -Infinity : distance(a, b) - half(a) - half(b);
      if (gap >= MIN_GAP || gap <= -JOIN) continue;
      problems.push(gap >= 0
        ? `${icon}: ${a.name} and ${b.name} are ${f(gap)} apart (a gap is at least ${MIN_GAP}, or they touch)`
        : `${icon}: ${a.name} and ${b.name} only just touch (overlap ${f(-gap)}; touching parts overlap at least ${f(JOIN)})`);
    }
}
return problems;
}

/** An icon as the app draws it: its lines' path data and its solid parts' (fill rule F1), joined. */
const render = (parts) => ({
  stroke: parts.filter((p) => p.kind === 'stroke').map((p) => p.d).join(' '),
  fill: parts.filter((p) => p.kind === 'fill').map((p) => p.d).join(' '),
});

// `node generate.mjs --variants drafts.mjs out.json`: drafts of icons (the default export of drafts.mjs, given these
// helpers), checked by the same rules and written as path data for `snapshots --icon-variants out.json` to draw.
// Nothing in the app changes.
if (process.argv[2] === '--variants') {
  const { pathToFileURL } = await import('node:url');
  const make = (await import(pathToFileURL(path.resolve(process.argv[3])).href)).default;
  const drafts = make({ outline, solid, line, lineAt, ring, box, turn, polar, keyline, R, KEY, SQ, HALF, STROKE });
  const problems = check(drafts);
  for (const p of problems) console.warn('  breaks a rule: ' + p);
  const out = Object.fromEntries(Object.entries(drafts).map(([name, parts]) => [name, render(parts)]));
  await fs.writeFile(path.resolve(process.argv[4]), JSON.stringify(out, null, 2), 'utf8');
  console.log(`Checked ${Object.keys(drafts).length} drafts (${problems.length} problems), wrote ${process.argv[4]}`);
  process.exit(0);
}

const problems = check(ICONS);
if (problems.length) {
  console.error('Not written: these break GUIDELINES.md\n  ' + problems.join('\n  '));
  process.exit(1);
}

// ------------------------------------------------------------------ out

const lines = [];
lines.push('// <auto-generated>');
lines.push('//   Generated by tools/modalicons/generate.mjs (rules: tools/modalicons/GUIDELINES.md). Do not edit by hand.');
lines.push('// </auto-generated>');
lines.push('#nullable enable');
lines.push('namespace Modal.UI.Icons;');
lines.push('');
lines.push('internal static class ModalIconData');
lines.push('{');
lines.push(`    /// <summary>The line these are drawn with, on the 24 grid (Lucide's is 2).</summary>`);
lines.push(`    public const double Stroke = ${STROKE};`);
lines.push('');
lines.push('    /// <summary>Modal\'s own icon for a Lucide one, its lines: path data on a 24x24 grid, stroked (round caps and joins). Null where there isn\'t one yet.</summary>');
lines.push('    public static string? GetPathData(LucideIconKind kind) => kind switch');
lines.push('    {');
for (const [kind, parts] of Object.entries(ICONS)) {
  const strokes = parts.filter((p) => p.kind === 'stroke').map((p) => p.d);
  if (strokes.length) lines.push(`        LucideIconKind.${kind} => "${strokes.join(' ')}",`);
}
lines.push('        _ => null,');
lines.push('    };');
lines.push('');
lines.push('    /// <summary>The same icon\'s solid parts: path data on the same grid, filled (nonzero). Null where it has none.</summary>');
lines.push('    public static string? GetFillData(LucideIconKind kind) => kind switch');
lines.push('    {');
for (const [kind, parts] of Object.entries(ICONS)) {
  const fills = parts.filter((p) => p.kind === 'fill').map((p) => p.d);
  if (fills.length) lines.push(`        LucideIconKind.${kind} => "F1 ${fills.join(' ')}",`);
}
lines.push('        _ => null,');
lines.push('    };');
lines.push('}');
lines.push('');
await fs.writeFile(outFile, lines.join('\r\n'), 'utf8');
console.log(`Checked and wrote ${Object.keys(ICONS).length} icons to ${outFile}`);
