// Generates Avalonia-ready geometry for Lucide icons (https://lucide.dev, ISC license).
//
// Usage: node tools/lucide/generate.mjs [lucideVersion]
//
// Every icon is fetched from the official `lucide-static` package, each SVG element
// (path, circle, rect, line, polyline, polygon, ellipse) is converted to path data on
// Lucide's 24x24 grid, and the result is written to src/Modal.UI/Icons/LucideIconData.g.cs.
// Add a name to ICONS and re-run to make a new icon available as LucideIconKind.<PascalName>.

import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ICONS = [
  // navigation & chrome
  'calendar-clock', 'circle-minus', 'volume-x', 'router', 'file-x',
  'house', 'layers', 'compass', 'settings', 'user', 'users', 'minus', 'square', 'copy', 'x',
  'chevron-left', 'chevron-right', 'chevron-down', 'chevron-up', 'arrow-left', 'arrow-right', 'arrow-up-right',
  'ellipsis', 'ellipsis-vertical', 'menu',
  // actions
  'play', 'plus', 'search', 'download', 'upload', 'trash-2', 'folder-open', 'folder', 'pencil', 'save',
  'refresh-cw', 'external-link', 'check', 'log-in', 'log-out', 'power', 'filter', 'link', 'rotate-ccw',
  'circle-stop', 'square-pen', 'clipboard-copy', 'list-filter', 'arrow-down-to-line', 'hard-drive-download',
  // status
  'loader-circle', 'circle-alert', 'circle-check', 'circle-x', 'info', 'triangle-alert', 'shield-check',
  'bell', 'clock', 'calendar', 'history', 'zap', 'heart', 'star', 'eye', 'eye-off', 'lock', 'lock-open', 'key-round',
  // content
  'package', 'puzzle', 'box', 'boxes', 'blocks', 'sparkles', 'rocket', 'gamepad-2', 'image', 'file-text',
  'scroll-text', 'terminal', 'square-terminal', 'memory-stick', 'cpu', 'coffee', 'hard-drive', 'database',
  'sliders-horizontal', 'palette', 'sun', 'moon', 'monitor', 'globe', 'tag', 'trending-up', 'flame',
  'hammer', 'anvil', 'feather', 'leaf', 'scroll', 'grid-2x2', 'layout-grid', 'list', 'wrench', 'smartphone',
  'mail', 'server', 'wifi-off', 'swords', 'pickaxe', 'mountain', 'trees', 'bug', 'code', 'gauge',
  'toggle-left', 'toggle-right', 'circle-help', 'badge-check', 'sparkle', 'cloud-download', 'package-plus',
  'package-check', 'folder-cog', 'monitor-cog', 'app-window', 'mouse-pointer-click', 'type',
  // skins
  'shirt', 'paintbrush', 'eraser', 'pipette', 'paint-bucket', 'undo-2', 'redo-2', 'image-plus', 'user-round',
  'grid-3x3', 'flip-horizontal-2', 'wand-sparkles', 'at-sign', 'rotate-cw', 'file-image',
  // discover categories, servers
  'earth', 'map', 'signal', 'wifi', 'swatch-book', 'package-open', 'server-off', 'users-round',
  // project and server pages
  'images', 'message-circle', 'coins', 'map-pin', 'trophy', 'crown', 'maximize', 'minimize-2', 'zoom-in',
  // skin editor
  'move', 'grip', 'grip-horizontal', 'rotate-3d', 'layers-2', 'brush', 'square-dashed', 'contrast', 'droplet',
  'flip-horizontal', 'search-x', 'trash', 'download', 'upload', 'scan', 'person-standing',
  // server manager
  'archive', 'archive-restore', 'file', 'arrow-up', 'send-horizontal', 'user-plus', 'user-minus', 'ban', 'plug',
  'network', 'activity', 'layout-dashboard', 'corner-down-left', 'shield', 'timer', 'folder-plus', 'folder-input',
  'database-backup', 'settings-2', 'gem', 'user-x', 'circle-play', 'file-code', 'file-archive', 'shield-off',
  'unplug', 'house-plus', 'mountain-snow', 'skull', 'sword', 'cloud', 'bot', 'paintbrush-vertical', 'film',
  'binoculars', 'telescope', 'library', 'aperture', 'satellite', 'radar', 'orbit', 'castle', 'tent-tree',
  // discover filters (one per Modrinth / server tag)
  'flower-2', 'shield', 'apple', 'cog', 'rabbit', 'train-front', 'cooking-pot', 'camera', 'ice-cream-cone',
  'volume-2', 'cat', 'languages', 'shapes', 'smile', 'lightbulb', 'route', 'waves', 'battery-low', 'signal-low',
  'signal-medium', 'signal-high', 'flower', 'glasses', 'footprints', 'flag', 'egg', 'funnel', 'funnel-x', 'lock',
  // Modrinth disclosures
  'megaphone', 'circle-dollar-sign', 'git-fork', 'shield-alert',
];

const version = process.argv[2] ?? '1.55.0';
const here = path.dirname(fileURLToPath(import.meta.url));
const outFile = path.resolve(here, '../../src/Modal.UI/Icons/LucideIconData.g.cs');

const fmt = (n) => {
  const v = Math.round(n * 10000) / 10000;
  return Object.is(v, -0) ? '0' : String(v);
};

// --- SVG path normaliser -------------------------------------------------------------
// Re-emits path data with explicit separators so Avalonia's parser never has to deal with
// compact forms such as ".5.5" or arc flags written without spaces ("a1 1 0 001 1").
const ARG_COUNTS = { m: 2, l: 2, h: 1, v: 1, c: 6, s: 4, q: 4, t: 2, a: 7, z: 0 };

function normalizePath(d) {
  let i = 0;
  const out = [];
  const isWs = (c) => c === ' ' || c === ',' || c === '\n' || c === '\r' || c === '\t';
  const skip = () => { while (i < d.length && isWs(d[i])) i++; };
  const readNumber = () => {
    skip();
    const m = /^[-+]?(?:\d*\.\d+|\d+\.?\d*)(?:[eE][-+]?\d+)?/.exec(d.slice(i));
    if (!m) throw new Error(`Bad number in path at ${i}: ${d}`);
    i += m[0].length;
    return parseFloat(m[0]);
  };
  const readFlag = () => {
    skip();
    const c = d[i];
    if (c !== '0' && c !== '1') throw new Error(`Bad arc flag at ${i}: ${d}`);
    i++;
    return c === '1' ? 1 : 0;
  };

  let cmd = null;
  let leadingRelativeMove = false;
  while (true) {
    skip();
    if (i >= d.length) break;
    const c = d[i];
    if (/[a-zA-Z]/.test(c)) {
      // A relative moveto that starts a path is absolute (SVG spec). It must be written as 'M'
      // here because each icon's paths are concatenated into one geometry; the coordinate pairs
      // that implicitly follow it are still relative line-tos.
      leadingRelativeMove = cmd === null && c === 'm';
      cmd = leadingRelativeMove ? 'M' : c;
      i++;
      out.push(cmd);
      if (cmd === 'z' || cmd === 'Z') continue;
    } else if (cmd === null) {
      throw new Error(`Path data must start with a command: ${d}`);
    } else {
      // implicit repeat of previous command (M becomes L, m becomes l)
      if (cmd === 'M') { cmd = leadingRelativeMove ? 'l' : 'L'; out.push(cmd); }
      else if (cmd === 'm') { cmd = 'l'; out.push('l'); }
      else out.push(cmd);
    }
    const n = ARG_COUNTS[cmd.toLowerCase()];
    if (n === undefined) throw new Error(`Unsupported command ${cmd}`);
    const args = [];
    for (let k = 0; k < n; k++) {
      if (cmd.toLowerCase() === 'a' && (k === 3 || k === 4)) args.push(readFlag());
      else args.push(readNumber());
    }
    out.push(args.map(fmt).join(' '));
  }
  return out.join(' ').replace(/([a-zA-Z]) /g, '$1');
}

// --- element conversion --------------------------------------------------------------
function attrs(tag) {
  const o = {};
  for (const m of tag.matchAll(/([\w:-]+)="([^"]*)"/g)) o[m[1]] = m[2];
  return o;
}
const num = (v, def = 0) => (v === undefined ? def : parseFloat(v));

function ellipsePath(cx, cy, rx, ry) {
  return `M${fmt(cx - rx)} ${fmt(cy)}A${fmt(rx)} ${fmt(ry)} 0 1 0 ${fmt(cx + rx)} ${fmt(cy)}` +
         `A${fmt(rx)} ${fmt(ry)} 0 1 0 ${fmt(cx - rx)} ${fmt(cy)}Z`;
}

function pointsPath(points, close) {
  const nums = points.trim().split(/[\s,]+/).map(Number);
  const parts = [];
  for (let k = 0; k < nums.length; k += 2) parts.push(`${k === 0 ? 'M' : 'L'}${fmt(nums[k])} ${fmt(nums[k + 1])}`);
  return parts.join('') + (close ? 'Z' : '');
}

function rectPath(a) {
  const x = num(a.x), y = num(a.y), w = num(a.width), h = num(a.height);
  let rx = a.rx !== undefined ? num(a.rx) : (a.ry !== undefined ? num(a.ry) : 0);
  let ry = a.ry !== undefined ? num(a.ry) : rx;
  rx = Math.min(rx, w / 2); ry = Math.min(ry, h / 2);
  if (rx <= 0 || ry <= 0) return `M${fmt(x)} ${fmt(y)}H${fmt(x + w)}V${fmt(y + h)}H${fmt(x)}Z`;
  return [
    `M${fmt(x + rx)} ${fmt(y)}`, `H${fmt(x + w - rx)}`, `A${fmt(rx)} ${fmt(ry)} 0 0 1 ${fmt(x + w)} ${fmt(y + ry)}`,
    `V${fmt(y + h - ry)}`, `A${fmt(rx)} ${fmt(ry)} 0 0 1 ${fmt(x + w - rx)} ${fmt(y + h)}`,
    `H${fmt(x + rx)}`, `A${fmt(rx)} ${fmt(ry)} 0 0 1 ${fmt(x)} ${fmt(y + h - ry)}`,
    `V${fmt(y + ry)}`, `A${fmt(rx)} ${fmt(ry)} 0 0 1 ${fmt(x + rx)} ${fmt(y)}`, 'Z',
  ].join('');
}

function svgToPathData(svg) {
  const parts = [];
  for (const m of svg.matchAll(/<(path|circle|ellipse|line|polyline|polygon|rect)\b([^>]*)\/?>/g)) {
    const [, name, rest] = m;
    const a = attrs(rest);
    switch (name) {
      case 'path': parts.push(normalizePath(a.d)); break;
      case 'circle': parts.push(ellipsePath(num(a.cx), num(a.cy), num(a.r), num(a.r))); break;
      case 'ellipse': parts.push(ellipsePath(num(a.cx), num(a.cy), num(a.rx), num(a.ry))); break;
      case 'line': parts.push(`M${fmt(num(a.x1))} ${fmt(num(a.y1))}L${fmt(num(a.x2))} ${fmt(num(a.y2))}`); break;
      case 'polyline': parts.push(pointsPath(a.points, false)); break;
      case 'polygon': parts.push(pointsPath(a.points, true)); break;
      case 'rect': parts.push(rectPath(a)); break;
    }
  }
  if (parts.length === 0) throw new Error('No drawable elements found');
  return parts.join(' ');
}

const pascal = (name) => name.split('-').map((p) => p.charAt(0).toUpperCase() + p.slice(1)).join('');

// --- main ----------------------------------------------------------------------------
const MIRRORS = [
  (name) => `https://cdn.jsdelivr.net/npm/lucide-static@${version}/icons/${name}.svg`,
  (name) => `https://unpkg.com/lucide-static@${version}/icons/${name}.svg`,
];

// Returns the SVG text, or null when the icon doesn't exist in this Lucide version.
async function fetchSvg(name) {
  let lastError;
  for (let attempt = 0; attempt < 3; attempt++) {
    for (const mirror of MIRRORS) {
      try {
        const res = await fetch(mirror(name), { signal: AbortSignal.timeout(15000) });
        if (res.status === 404) return null;
        if (res.ok) return await res.text();
        lastError = new Error(`HTTP ${res.status}`);
      } catch (e) {
        lastError = e;
      }
    }
  }
  throw new Error(`Could not download ${name}: ${lastError}`);
}

const unique = [...new Set(ICONS)].sort();
const results = [];
const missing = [];
const queue = [...unique];
await Promise.all(Array.from({ length: 6 }, async () => {
  while (queue.length) {
    const name = queue.shift();
    const svg = await fetchSvg(name);
    if (svg === null) missing.push(name);
    else results.push({ name, data: svgToPathData(svg) });
  }
}));
results.sort((a, b) => a.name.localeCompare(b.name));

const lines = [];
lines.push('// <auto-generated>');
lines.push(`//   Generated by tools/lucide/generate.mjs from lucide-static@${version}. Do not edit by hand.`);
lines.push('//   Lucide icons are licensed under the ISC License. Copyright (c) Lucide Contributors.');
lines.push('//   https://lucide.dev/license');
lines.push('// </auto-generated>');
lines.push('#nullable enable');
lines.push('namespace Modal.UI.Icons;');
lines.push('');
lines.push('/// <summary>Every Lucide icon bundled with Modal. Names match lucide.dev in PascalCase.</summary>');
lines.push('public enum LucideIconKind');
lines.push('{');
lines.push('    None,');
for (const r of results) lines.push(`    ${pascal(r.name)},`);
lines.push('}');
lines.push('');
lines.push('internal static class LucideIconData');
lines.push('{');
lines.push(`    public const string Version = "${version}";`);
lines.push('');
lines.push('    /// <summary>Path data on Lucide\'s 24x24 grid, meant to be stroked (width 2, round caps and joins).</summary>');
lines.push('    public static string? GetPathData(LucideIconKind kind) => kind switch');
lines.push('    {');
for (const r of results) lines.push(`        LucideIconKind.${pascal(r.name)} => "${r.data}",`);
lines.push('        _ => null,');
lines.push('    };');
lines.push('}');
lines.push('');

await fs.mkdir(path.dirname(outFile), { recursive: true });
await fs.writeFile(outFile, lines.join('\r\n'), 'utf8');
console.log(`Wrote ${results.length} icons to ${outFile}`);
if (missing.length) console.log(`Missing (not in lucide-static@${version}): ${missing.sort().join(', ')}`);
