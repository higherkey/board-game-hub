#!/usr/bin/env node
/**
 * Game style audit: checks every game's stylesheets and templates against the Bitwright Webcore rules
 * that can be read from source.
 *
 *   node scripts/game-style-audit.mjs [--game one-and-only] [--json] [--strict]
 *
 * Contrast: for every rule that sets `color`, the text colour is resolved through the game's own
 * custom properties (and the global tokens in src/styles.scss) and checked against the background that
 * rule sits on: its own, else the nearest enclosing rule's, else the stylesheet's :host surface.
 * Floors are APCA Lc 75 / WCAG 4.5 for body text and Lc 60 / WCAG 3 for large text (>= 24px, or
 * >= 18.66px bold), with `opacity` blended in. It is a static estimate: a rule whose colours can't be
 * resolved (color-mix, currentColor, runtime values) is skipped, and an inherited background is a best guess.
 * Rendered specs such as one-and-only-contrast.spec.ts remain the source of truth for a game.
 *
 * Other checks: !important outside a reduced-motion block, pill radii (999px or more), backdrop-filter blur,
 * physical left/right properties, text faded with opacity, emoji in templates, and a missing
 * prefers-reduced-motion block.
 *
 * Exit code: 0 always, unless --strict, then 1 when any contrast failure is found.
 */
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join, relative, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const gamesDir = join(root, 'src/app/features/games');
const args = process.argv.slice(2);
const onlyGame = args.includes('--game') ? args[args.indexOf('--game') + 1] : null;
const asJson = args.includes('--json');
const strict = args.includes('--strict');

// ---------- Colour maths (sRGB 0..1) ----------

function oklchToSrgb(L, C, H) {
  const a = C * Math.cos((H * Math.PI) / 180), b = C * Math.sin((H * Math.PI) / 180);
  const l_ = L + 0.3963377774 * a + 0.2158037573 * b;
  const m_ = L - 0.1055613458 * a - 0.0638541728 * b;
  const s_ = L - 0.0894841775 * a - 1.291485548 * b;
  const [l, m, s] = [l_ ** 3, m_ ** 3, s_ ** 3];
  const lin = [
    4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
    -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
    -0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s
  ];
  return lin.map(x => {
    x = Math.min(Math.max(x, 0), 1);
    return x <= 0.0031308 ? 12.92 * x : 1.055 * x ** (1 / 2.4) - 0.055;
  });
}

/** APCA 0.0.98G (apca-w3), absolute Lc. */
function apca(txt, bg) {
  const Y = c => 0.2126729 * c[0] ** 2.4 + 0.7151522 * c[1] ** 2.4 + 0.072175 * c[2] ** 2.4;
  const clamp = y => (y > 0.022 ? y : y + (0.022 - y) ** 1.414);
  const yt = clamp(Y(txt)), yb = clamp(Y(bg));
  if (yb > yt) { const s = (yb ** 0.56 - yt ** 0.57) * 1.14; return s < 0.1 ? 0 : (s - 0.027) * 100; }
  const s = (yb ** 0.65 - yt ** 0.62) * 1.14; return s > -0.1 ? 0 : Math.abs((s + 0.027) * 100);
}

function wcag(a, b) {
  const lum = c => c.map(x => (x <= 0.04045 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4))
    .reduce((t, x, i) => t + x * [0.2126, 0.7152, 0.0722][i], 0);
  const [hi, lo] = [lum(a), lum(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

const blend = (fg, bg, alpha) => fg.map((f, i) => f * alpha + bg[i] * (1 - alpha));

// ---------- Parsing colours and tokens ----------

const NAMED = { white: [1, 1, 1], black: [0, 0, 0] };

function num(token, percentScale = 1) {
  token = token.trim();
  if (token.endsWith('%')) return (parseFloat(token) / 100) * percentScale;
  return parseFloat(token);
}

/** Resolves a CSS colour value to { rgb, alpha }, or null when it can't be known statically. */
function parseColor(value, tokens, depth = 0) {
  if (!value || depth > 12) return null;
  value = value.replace(/!important/, '').trim();
  const varMatch = value.match(/^var\(\s*(--[\w-]+)\s*(?:,\s*(.+))?\)$/s);
  if (varMatch) {
    const resolved = tokens.get(varMatch[1]);
    return parseColor(resolved ?? varMatch[2], tokens, depth + 1);
  }
  if (NAMED[value]) return { rgb: NAMED[value], alpha: 1 };
  if (value === 'transparent') return { rgb: [0, 0, 0], alpha: 0 };
  let m = value.match(/^#([0-9a-f]{3,8})$/i);
  if (m) {
    let h = m[1];
    if (h.length <= 4) h = [...h].map(c => c + c).join('');
    const rgb = [0, 2, 4].map(i => parseInt(h.slice(i, i + 2), 16) / 255);
    return { rgb, alpha: h.length === 8 ? parseInt(h.slice(6, 8), 16) / 255 : 1 };
  }
  m = value.match(/^oklch\((.*)\)$/s);
  if (m) {
    // Arguments may themselves be var() calls, such as the brand hue: split on spaces outside parentheses.
    const [channels, alphaPart] = m[1].split('/').map(x => x.trim());
    const args = channels.match(/var\([^)]*\)|[^\s]+/g) ?? [];
    if (args.length !== 3) return null;
    const parts = args.map(p => p.startsWith('var(') ? parseColorNumber(p, tokens) : p);
    if (parts.some(p => p === null)) return null;
    return { rgb: oklchToSrgb(num(parts[0]), num(parts[1]), num(parts[2])), alpha: alphaPart ? num(alphaPart) : 1 };
  }
  m = value.match(/^rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)\s*(?:[,/]\s*([\d.%]+))?\s*\)$/);
  if (m) return { rgb: [m[1], m[2], m[3]].map(x => parseFloat(x) / 255), alpha: m[4] ? num(m[4]) : 1 };
  return null;
}

/** A var() used inside oklch(), such as the brand hue. */
function parseColorNumber(value, tokens) {
  const m = value.match(/^var\(\s*(--[\w-]+)\s*(?:,\s*([^)]+))?\)$/);
  if (!m) return null;
  return tokens.get(m[1]) ?? m[2] ?? null;
}

/** A `background` shorthand's colour, if it has a single resolvable one. */
function backgroundColor(value, tokens) {
  if (!value || /gradient|url\(|color-mix/.test(value)) return null;
  const direct = parseColor(value, tokens);
  if (direct) return direct;
  const candidates = value.match(/(var\([^()]*(?:\([^()]*\))?[^()]*\)|oklch\([^)]*\)|#[0-9a-f]{3,8}\b|white|black)/gi) ?? [];
  for (const c of candidates) {
    const parsed = parseColor(c, tokens);
    if (parsed) return parsed;
  }
  return null;
}

// ---------- A small SCSS block parser ----------

/** Splits SCSS into nested blocks: { selector, decls: Map, children, parent }. Comments are stripped. */
function parseBlocks(source) {
  const text = source.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:])\/\/.*$/gm, '$1');
  const top = { selector: '', decls: new Map(), children: [], parent: null };
  let current = top, buffer = '';
  for (const ch of text) {
    if (ch === '{') {
      const block = { selector: buffer.trim(), decls: new Map(), children: [], parent: current };
      current.children.push(block);
      current = block;
      buffer = '';
    } else if (ch === '}') {
      addDecl(current, buffer);
      current = current.parent ?? top;
      buffer = '';
    } else if (ch === ';') {
      addDecl(current, buffer);
      buffer = '';
    } else {
      buffer += ch;
    }
  }
  return top;
}

function addDecl(block, raw) {
  const i = raw.indexOf(':');
  if (i <= 0) return;
  const prop = raw.slice(0, i).trim();
  if (!/^(--)?[a-z-]+$/i.test(prop)) return;
  block.decls.set(prop, raw.slice(i + 1).trim());
}

function* walk(block) {
  for (const child of block.children) {
    yield child;
    yield* walk(child);
  }
}

function collectTokens(blocks, into) {
  for (const block of walk(blocks)) {
    for (const [prop, value] of block.decls) if (prop.startsWith('--') && !into.has(prop)) into.set(prop, value);
  }
  return into;
}

/** Font size in px, taking the smallest value of a clamp() or min(). Unknown sizes count as body text. */
function fontPx(value) {
  if (!value) return null;
  const sizes = [...value.matchAll(/([\d.]+)(rem|px|em)\b/g)].map(([, n, unit]) => parseFloat(n) * (unit === 'px' ? 1 : 16));
  return sizes.length ? Math.min(...sizes) : null;
}

function inherited(block, prop) {
  for (let b = block; b; b = b.parent) if (b.decls.has(prop)) return b.decls.get(prop);
  return null;
}

// ---------- Audit ----------

const globalTokens = collectTokens(parseBlocks(readFileSync(join(root, 'src/styles.scss'), 'utf8')), new Map());
const PAGE_BG = parseColor('var(--bg-base)', globalTokens) ?? { rgb: [1, 1, 1], alpha: 1 };

function files(dir, ext) {
  return readdirSync(dir).flatMap(name => {
    const full = join(dir, name);
    if (statSync(full).isDirectory()) return files(full, ext);
    return name.endsWith(ext) && !name.endsWith('.spec.ts') ? [full] : [];
  });
}

function auditStylesheet(path) {
  const blocks = parseBlocks(readFileSync(path, 'utf8'));
  const tokens = collectTokens(blocks, new Map(globalTokens));
  // Tokens declared in the file win over global ones with the same name.
  for (const [k, v] of collectTokens(blocks, new Map())) tokens.set(k, v);

  const hostBg = [...walk(blocks)].find(b => /:host|^\.[\w-]+$/.test(b.selector) && b.decls.has('background'));
  const surface = backgroundColor(hostBg?.decls.get('background'), tokens) ?? PAGE_BG;

  /** Top-level rules by simple selector, for finding the background of an ancestor named in a selector. */
  const byClass = new Map();
  for (const block of walk(blocks)) {
    for (const sel of block.selector.split(',').map(x => x.trim())) if (/^[.#]?[\w-]+$/.test(sel) && !byClass.has(sel)) byClass.set(sel, block);
  }

  const contrast = [], lint = [];
  for (const block of walk(blocks)) {
    const selectorPath = [];
    for (let b = block; b && b.selector; b = b.parent) selectorPath.unshift(b.selector);
    const where = selectorPath.join(' ').replace(/\s+/g, ' ');
    const inReducedMotion = selectorPath.some(s => s.includes('prefers-reduced-motion'));
    const isAtRule = block.selector.startsWith('@');

    for (const [prop, value] of block.decls) {
      if (value.includes('!important') && !inReducedMotion) lint.push({ rule: 'NO_IMPORTANT', where, detail: `${prop}: ${value}` });
      if (prop === 'border-radius' && /\b(9{3,}px|50px)\b/.test(value) && /btn|button|pill|chip|tag/i.test(where))
        lint.push({ rule: 'NO_PILL_BUTTONS', where, detail: `${prop}: ${value}` });
      if (/backdrop-filter/.test(prop) && /blur/.test(value)) lint.push({ rule: 'NO_GLASSMORPHISM', where, detail: `${prop}: ${value}` });
      if (/^(margin|padding)-(left|right)$|^(left|right)$|^border-(left|right)/.test(prop))
        lint.push({ rule: 'CSS_LOGICAL_PROPERTIES', where, detail: `${prop}: ${value}` });
    }

    const opacity = block.decls.has('opacity') ? parseFloat(block.decls.get('opacity')) : 1;
    if (opacity < 0.7 && !/disabled|hidden|ghost|placeholder|::?before|::?after|svg|img|icon/i.test(where) && !inReducedMotion && !isAtRule)
      lint.push({ rule: 'FADED_TEXT', where, detail: `opacity: ${block.decls.get('opacity')} (use a solid colour that meets contrast)` });

    if (!block.decls.has('color') || isAtRule || /:hover|:focus|:active|::placeholder|disabled/.test(where)) continue;
    const fg = parseColor(block.decls.get('color'), tokens);
    if (!fg || fg.alpha === 0) continue;

    // The background the text sits on: this rule's, else the nearest enclosing rule's, else a rule for an
    // ancestor named in the selector (".card .title" -> ".card"), else the surface.
    let bg = null, bgSource = null, unknownBg = false;
    for (let b = block; b && !bg; b = b.parent) {
      bgSource = b.decls.get('background') ?? b.decls.get('background-color');
      bg = backgroundColor(bgSource, tokens);
      // A background set here that can't be resolved (color-mix, gradient) hides whatever is behind it.
      if (!bg && bgSource && !/^(none|transparent|inherit|initial|unset)$/.test(bgSource.trim())) { unknownBg = true; break; }
    }
    if (unknownBg) continue;
    if (!bg) {
      const ancestors = where.split(/\s+/).slice(0, -1).reverse();
      for (const sel of ancestors) {
        const owner = byClass.get(sel.replace(/[>+~]/g, '').trim());
        bgSource = owner && (owner.decls.get('background') ?? owner.decls.get('background-color'));
        bg = owner && backgroundColor(bgSource, tokens);
        if (bg) break;
      }
    }
    let bgRgb = surface.rgb;
    if (bg) bgRgb = bg.alpha < 1 ? blend(bg.rgb, surface.rgb, bg.alpha) : bg.rgb;

    const text = blend(fg.rgb, bgRgb, fg.alpha * (Number.isFinite(opacity) ? opacity : 1));
    const px = fontPx(inherited(block, 'font-size'));
    const weight = parseInt(inherited(block, 'font-weight') ?? '400', 10) || 400;
    const large = px !== null && (px >= 24 || (px >= 18.66 && weight >= 700));
    // Icons are graphics, not text: they need the UI floor (Lc 45, 3:1).
    const icon = /(^|\s)(\.bi|i|svg|\.icon|\[class\*=bi-\])$/.test(where);
    const [lcFloor, wFloor] = icon ? [45, 3] : large ? [60, 3] : [75, 4.5];
    const lc = apca(text, bgRgb), ratio = wcag(text, bgRgb);
    if (lc < lcFloor || ratio < wFloor) {
      contrast.push({
        where, color: block.decls.get('color'), background: bg ? bgSource : 'surface', lc: Math.round(lc * 10) / 10, ratio: Math.round(ratio * 100) / 100,
        floor: `Lc ${lcFloor} / ${wFloor}:1${icon ? ' (icon)' : large ? ' (large)' : ''}`, guessedBackground: !bg
      });
    }
  }

  if (!/prefers-reduced-motion/.test(readFileSync(path, 'utf8')) && /animation|transition/.test(readFileSync(path, 'utf8')))
    lint.push({ rule: 'REDUCED_MOTION', where: '(file)', detail: 'animates but has no @media (prefers-reduced-motion: reduce) block' });
  return { contrast, lint };
}

const EMOJI = /\p{Extended_Pictographic}/u;
function auditTemplate(path) {
  const lint = [];
  readFileSync(path, 'utf8').split('\n').forEach((line, i) => {
    if (line.trim().startsWith('<!--')) return;
    const m = line.match(EMOJI);
    if (m) lint.push({ rule: 'NO_EMOJIS', where: `line ${i + 1}`, detail: line.trim().slice(0, 100) });
  });
  return { contrast: [], lint };
}

const games = readdirSync(gamesDir).filter(d => statSync(join(gamesDir, d)).isDirectory() && d !== 'shared')
  .filter(d => !onlyGame || d === onlyGame);
const report = games.map(game => {
  const dir = join(gamesDir, game);
  const results = [
    ...files(dir, '.scss').map(f => ({ file: relative(root, f), ...auditStylesheet(f) })),
    ...files(dir, '.html').map(f => ({ file: relative(root, f), ...auditTemplate(f) }))
  ].filter(r => r.contrast.length || r.lint.length);
  return {
    game,
    contrastFailures: results.reduce((n, r) => n + r.contrast.filter(c => !c.guessedBackground).length, 0),
    possibleContrast: results.reduce((n, r) => n + r.contrast.filter(c => c.guessedBackground).length, 0),
    lintFindings: results.reduce((n, r) => n + r.lint.length, 0),
    files: results
  };
});

if (asJson) {
  console.log(JSON.stringify(report, null, 2));
} else {
  for (const g of report) {
    console.log(`\n${g.game}: ${g.contrastFailures} contrast, ${g.possibleContrast} possible, ${g.lintFindings} other`);
    for (const f of g.files) {
      for (const c of f.contrast)
        console.log(`  ${c.guessedBackground ? 'POSSIBLE' : 'CONTRAST'} ${f.file} | ${c.where} | ${c.color} on ${c.background} | Lc ${c.lc}, ${c.ratio}:1 < ${c.floor}${c.guessedBackground ? ' | background guessed: check the render' : ''}`);
      for (const l of f.lint) console.log(`  ${l.rule} ${f.file} | ${l.where} | ${l.detail}`);
    }
  }
  const total = report.reduce((n, g) => n + g.contrastFailures, 0);
  const possible = report.reduce((n, g) => n + g.possibleContrast, 0);
  console.log(`\n${report.length} games, ${total} contrast failures, ${possible} possible, ${report.reduce((n, g) => n + g.lintFindings, 0)} other findings.`);
}

if (strict && report.some(g => g.contrastFailures)) process.exit(1);
