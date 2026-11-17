#!/usr/bin/env node
// Palette guard (add-backoffice-shell design D2/D10): fails with file:line:column diagnostics when a renderer
// source under web/src/app carries a raw colour instead of a semantic token class. Node stdlib only; it runs
// before `ng build` (package.json "build") and is also usable on its own.
//
//   node scripts/check-template-colours.mjs [--root <dir>] [--files <file>...]
//
// Default root is ../src/app relative to this script. Exit 0 = clean, 1 = violations, 2 = usage error.
// Scans .ts, .html and .css, including class constants, conditional strings, host and [class] bindings.
// Rejected: built-in palette utilities (any prefix/variant chain/opacity form), black/white utilities, arbitrary
// literal colours, inline colour styles, literal colour attributes, colour literals in component css and any
// component-local @apply (shared classes are defined once, in src/styles.css).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const PALETTE_FAMILIES = [
  'slate', 'gray', 'zinc', 'neutral', 'stone', 'red', 'orange', 'amber', 'yellow', 'lime', 'green', 'emerald', 'teal',
  'cyan', 'sky', 'blue', 'indigo', 'violet', 'purple', 'fuchsia', 'pink', 'rose', 'mauve', 'olive', 'mist', 'taupe',
];

/** Utility prefixes that take a colour. */
const COLOUR_PREFIXES = [
  'bg', 'text', 'border', 'border-x', 'border-y', 'border-t', 'border-r', 'border-b', 'border-l', 'border-s', 'border-e',
  'ring', 'ring-offset', 'inset-ring', 'outline', 'shadow', 'inset-shadow', 'drop-shadow', 'text-shadow', 'fill', 'stroke',
  'accent', 'caret', 'divide', 'decoration', 'placeholder', 'from', 'via', 'to', 'bg-linear', 'bg-gradient',
];
const PREFIX_ALT = COLOUR_PREFIXES.map((p) => p.replace(/-/g, '\\-')).sort((a, b) => b.length - a.length).join('|');
const PALETTE_RE = new RegExp(`^(?:${PREFIX_ALT})-(?:${PALETTE_FAMILIES.join('|')})-(?:50|[1-9]00|950)(?:/.+)?$`);
const BLACK_WHITE_RE = new RegExp(`^(?:${PREFIX_ALT})-(?:black|white)(?:/.+)?$`);
const ARBITRARY_PREFIX_RE = new RegExp(`^(?:${PREFIX_ALT})-\\[(.*)\\](?:/.+)?$`);

export const NAMED_COLOURS = new Set(
  ('aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet brown burlywood cadetblue chartreuse chocolate coral cornflowerblue cornsilk crimson cyan darkblue darkcyan darkgoldenrod darkgray darkgreen darkgrey darkkhaki darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon darkseagreen darkslateblue darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue dimgray dimgrey dodgerblue firebrick floralwhite forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green greenyellow grey honeydew hotpink indianred indigo ivory khaki lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral lightcyan lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon lightseagreen lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen magenta maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream mistyrose moccasin navajowhite navy oldlace olive olivedrab orange orangered orchid palegoldenrod palegreen paleturquoise palevioletred papayawhip peachpuff peru pink plum powderblue purple rebeccapurple red rosybrown royalblue saddlebrown salmon sandybrown seagreen seashell sienna silver skyblue slateblue slategray slategrey snow springgreen steelblue tan teal thistle tomato turquoise violet wheat white whitesmoke yellow yellowgreen').split(' '),
);

const COLOUR_FUNCTION_RE = /\b(?:rgb|rgba|hsl|hsla|hwb|lab|lch|oklab|oklch|color|color-mix|device-cmyk)\(/i;
const HEX_RE = /#[0-9a-fA-F]{3,8}\b/;
const COLOUR_PROPERTY = '(?:color|background(?:-color|-image)?|border(?:-(?:top|right|bottom|left|inline|block)(?:-\\w+)?)?-color|outline(?:-color)?|fill|stroke|caret-color|accent-color|text-decoration-color|box-shadow|text-shadow|stop-color|flood-color)';

/** True when a CSS value text is (or contains) a literal colour: hex, colour function or named colour word. */
export function isColourLiteral(value) {
  const v = value.trim();
  if (HEX_RE.test(v) || COLOUR_FUNCTION_RE.test(v)) return true;
  return v.split(/[\s,/()]+/).some((w) => NAMED_COLOURS.has(w.toLowerCase()));
}

/** Splits a utility token into its variant chain and the utility itself, at top-level colons only. */
export function splitVariants(token) {
  const parts = [];
  let depth = 0;
  let cur = '';
  for (const ch of token) {
    if (ch === '[' || ch === '(') depth++;
    else if (ch === ']' || ch === ')') depth = Math.max(0, depth - 1);
    if (ch === ':' && depth === 0) {
      parts.push(cur);
      cur = '';
    } else cur += ch;
  }
  let utility = cur.replace(/^!/, '').replace(/!$/, '').replace(/^-/, '');
  if (utility.startsWith('!')) utility = utility.slice(1);
  return { variants: parts, utility };
}

/** Why a single class token is a raw colour, or null. */
export function rawColourReason(token) {
  const { utility } = splitVariants(token);
  if (PALETTE_RE.test(utility)) return 'built-in palette colour';
  if (BLACK_WHITE_RE.test(utility)) return 'black/white colour';
  const arb = ARBITRARY_PREFIX_RE.exec(utility);
  if (arb) {
    let inner = arb[1];
    const typed = /^([a-z-]+):(.*)$/.exec(inner);
    if (typed && typed[1] === 'color') {
      return /^var\(/.test(typed[2]) && !isColourLiteral(typed[2]) ? null : 'arbitrary literal colour';
    }
    if (typed && typed[1] !== 'color') return null; // length:, url:, ... are not colours
    if (isColourLiteral(inner.replace(/_/g, ' '))) return 'arbitrary literal colour';
    return null;
  }
  const prop = /^\[([a-zA-Z-]+):(.*)\]$/.exec(utility);
  if (prop && !prop[1].startsWith('--') && isColourLiteral(prop[2].replace(/_/g, ' '))) return 'arbitrary literal colour';
  if (prop && prop[1].startsWith('--') && (HEX_RE.test(prop[2]) || COLOUR_FUNCTION_RE.test(prop[2]))) return 'arbitrary literal colour';
  return null;
}

const STR = String.raw`"((?:\\.|[^"\\])*)"|'((?:\\.|[^'\\])*)'|\x60((?:\\.|[^\x60\\])*)\x60`;
const STYLE_ATTR_RE = /(?<![\w.-])style\s*=\s*(?:"([^"]*)"|'([^']*)')/g;
// `[style]`, `[style.x]`, `[ngStyle]` as template binding (`=`) or as host key (`'[style.x]': '...'`).
const STYLE_BINDING_RE = new RegExp(`\\[(?:style|ngStyle)(?:\\.([\\w.-]+))?\\]['"]?\\s*[=:]\\s*(?:${STR})`, 'g');
// host `style: '...'` (also quoted key).
const HOST_STYLE_RE = new RegExp(`(?<![\\w.\\[-])['"]?style['"]?\\s*:\\s*(?:${STR})`, 'g');
const DOM_STYLE_RE = /\.style\.(?:color|background\w*|border(?:\w*Color)?|outline(?:Color)?|fill|stroke|caretColor|accentColor|boxShadow|textShadow)\b|setProperty\(\s*['"`](?:color|background[\w-]*|border[\w-]*|outline[\w-]*|box-shadow|text-shadow|fill|stroke|--color-[\w-]*)['"`]/g;
const COLOUR_ATTR_RE = /\b(fill|stroke|stop-color|flood-color|lighting-color|color)\s*=\s*(?:"([^"]*)"|'([^']*)')/g;
const NEUTRAL_VALUES = new Set(['none', 'currentcolor', 'inherit', 'transparent', 'context-fill', 'context-stroke']);

function lineStarts(text) {
  const starts = [0];
  for (let i = 0; i < text.length; i++) if (text.charCodeAt(i) === 10) starts.push(i + 1);
  return starts;
}
function position(starts, offset) {
  let lo = 0;
  let hi = starts.length - 1;
  while (lo < hi) {
    const mid = (lo + hi + 1) >> 1;
    if (starts[mid] <= offset) lo = mid;
    else hi = mid - 1;
  }
  return { line: lo + 1, column: offset - starts[lo] + 1 };
}

const PURE_COLOUR_PROP = /(?:^|-)color$|^fill$|^stroke$/;
const COLOURISH_PROP = /color|background|border|outline|shadow|fill|stroke|caret|accent|decoration|column-rule|stop|flood|lighting|emphasis|^--/;

/** Blanks comments with spaces (same length, newlines kept) so offsets stay valid. */
function blankComments(text) {
  return text.replace(/\/\*[\s\S]*?\*\//g, (m) => m.replace(/[^\n]/g, ' '));
}
function stripCalls(value, names) {
  // removes `name( ... )` with balanced parentheses
  const re = new RegExp(`\\b(?:${names.join('|')})\\(`, 'gi');
  let out = '';
  let last = 0;
  for (let m; (m = re.exec(value)); ) {
    let depth = 1;
    let i = m.index + m[0].length;
    while (i < value.length && depth) {
      if (value[i] === '(') depth++;
      else if (value[i] === ')') depth--;
      i++;
    }
    out += value.slice(last, m.index) + ' ';
    last = i;
    re.lastIndex = i;
  }
  return out + value.slice(last);
}

/**
 * Whether one css declaration is a literal colour. Hex and colour functions are rejected in any property, named
 * colours in colour-bearing properties (shorthands included). `var(...)`, `url(...)`, strings and `color-mix`
 * wrappers around tokens are fine. `loose`: interpolated/dynamic values of a pure colour property are rejected too.
 */
export function colourDeclaration(property, value, loose) {
  const prop = property.toLowerCase();
  let v = value.replace(/!important/i, '');
  const dynamic = /\{\{/.test(v);
  v = v.replace(/\{\{[\s\S]*?\}\}/g, ' ');
  const hadVar = /\bvar\(/i.test(v);
  // Keep var() fallback values visible: var(--color-ink, red) still embeds a raw colour.
  v = stripCalls(v, ['url']).replace(/"[^"]*"|'[^']*'/g, ' ');
  if (/\bcolor-mix\(/i.test(v)) v = v.replace(/\bcolor-mix\(([^()]*(?:\([^()]*\)[^()]*)*)\)/gi, ' $1 ');
  const noMix = v.replace(/\bcolor-mix\(/gi, '(');
  if (HEX_RE.test(noMix) || /\b(?:rgb|rgba|hsl|hsla|hwb|lab|lch|oklab|oklch|color|device-cmyk)\(/i.test(noMix)) return true;
  if (COLOURISH_PROP.test(prop) && noMix.split(/[\s,/()]+/).some((w) => NAMED_COLOURS.has(w.toLowerCase()))) return true;
  if (loose && dynamic && !hadVar && PURE_COLOUR_PROP.test(prop) && !noMix.trim()) return true;
  return false;
}

/** Splits css text into declarations (`prop: value`) at top-level `;`, `{`, `}`; selector/at-rule preludes (before `{`) are skipped. */
export function declarationsIn(text, from = 0, to = text.length) {
  const src = blankComments(text);
  const out = [];
  let start = from;
  let depth = 0;
  let quote = null;
  const flush = (end, isPrelude) => {
    const raw = src.slice(start, end);
    const lead = raw.length - raw.trimStart().length;
    const body = raw.trim();
    if (!isPrelude && body && !body.startsWith('@')) {
      const m = /^([\w-]+)\s*:\s*([\s\S]*)$/.exec(body);
      if (m) out.push({ property: m[1], value: m[2], text: body.replace(/\s+/g, ' '), offset: start + lead });
    }
  };
  for (let i = from; i < to; i++) {
    const c = src[i];
    if (quote) { if (c === '\\') i++; else if (c === quote) quote = null; continue; }
    if (c === '"' || c === "'") quote = c;
    else if (c === '(') depth++;
    else if (c === ')') depth = Math.max(0, depth - 1);
    else if (depth === 0 && (c === ';' || c === '{' || c === '}')) {
      flush(i, c === '{');
      start = i + 1;
    }
  }
  flush(to, false);
  return out;
}

/** Declarations of a style attribute / host style string (a bare declaration list). */
function declarationsOf(value) {
  return declarationsIn(value);
}

/** Camel-case object keys (`backgroundColor`) to css property names. */
const kebab = (k) => k.replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`);

/** True when a `[style.x]` / `[style]` / `[ngStyle]` binding (value = expression text) carries a literal colour. */
function bindingHasColour(prop, expr) {
  if (prop) {
    const name = prop.split('.')[0];
    const bare = expr.replace(/['"`]/g, ' '); // string literals of the expression are the css value
    if (colourDeclaration(name, bare, false)) return true;
    return PURE_COLOUR_PROP.test(name.toLowerCase()) && !/\bvar\(/i.test(expr);
  }
  // [style]="'color:red'" / [ngStyle]="{ color: 'red', borderColor: c }"
  for (let m, re = new RegExp(STR, 'g'); (m = re.exec(expr)); ) {
    const lit = m[1] ?? m[2] ?? m[3] ?? '';
    if (declarationsOf(lit).some((d) => colourDeclaration(d.property, d.value, false))) return true;
  }
  for (let m, re = new RegExp(`(?:^|[{,\\s])['"]?([\\w-]+)['"]?\\s*:\\s*(?:${STR}|([^,}]+))`, 'g'); (m = re.exec(expr)); ) {
    const name = kebab(m[1]);
    const val = m[2] ?? m[3] ?? m[4] ?? m[5] ?? '';
    if (colourDeclaration(name, val, false)) return true;
    if (PURE_COLOUR_PROP.test(name) && !/\bvar\(/i.test(val)) return true;
  }
  return false;
}

/** Character ranges of inline component css: `styles: [...]`/`styles: '...'` strings and `<style>` blocks. */
export function inlineStyleRanges(text) {
  const ranges = [];
  for (let m, re = /<style\b[^>]*>([\s\S]*?)<\/style>/gi; (m = re.exec(text)); ) {
    const from = m.index + m[0].indexOf('>') + 1;
    ranges.push([from, from + m[1].length]);
  }
  for (let m, re = /(?<![\w.])styles\s*:\s*/g; (m = re.exec(text)); ) {
    let i = m.index + m[0].length;
    const bracket = text[i] === '[';
    if (bracket) i++;
    for (;;) {
      while (i < text.length && /[\s,]/.test(text[i])) i++;
      const q = text[i];
      if (q !== '"' && q !== "'" && q !== '`') break;
      let j = i + 1;
      while (j < text.length && text[j] !== q) j += text[j] === '\\' ? 2 : 1;
      ranges.push([i + 1, j]);
      i = j + 1;
      if (!bracket) break;
    }
  }
  return ranges;
}

/** Raw-colour and local-@apply findings of one source text. `kind` is the file extension without the dot. */
export function scanText(text, kind = 'ts') {
  const starts = lineStarts(text);
  const found = [];
  const add = (offset, code, message) => found.push({ ...position(starts, offset), code, message });

  // Class-like tokens: split on whitespace and quotes (arbitrary variants may contain `=`, `(`, `[`).
  const tokenRe = /[^\s"'`<>]+/g;
  for (let m; (m = tokenRe.exec(text)); ) {
    const raw = m[0];
    const candidates = new Map();
    candidates.set(0, raw);
    const cls = /^\[class\.([^\]]+)\]/.exec(raw);
    if (cls) candidates.set(7, cls[1]);
    const trimmed = raw.replace(/[,;:+)}]+$/, '');
    if (trimmed !== raw) candidates.set(0, trimmed);
    for (const [shift, cand] of candidates) {
      if (!cand) continue;
      const reason = rawColourReason(cand);
      if (reason) {
        add(m.index + shift, 'COL001', `raw colour '${cand}' (${reason}); use a semantic token class from src/styles.css`);
        break;
      }
    }
  }

  if (kind !== 'css') {
    for (let m; (m = STYLE_ATTR_RE.exec(text)); ) {
      const v = m[1] ?? m[2] ?? '';
      const bad = declarationsOf(v).find((d) => colourDeclaration(d.property, d.value, true));
      if (bad) add(m.index, 'COL002', `inline colour style '${v.trim()}'; use a semantic token class`);
    }
    for (let m; (m = HOST_STYLE_RE.exec(text)); ) {
      const v = m[1] ?? m[2] ?? m[3] ?? '';
      const bad = declarationsOf(v).find((d) => colourDeclaration(d.property, d.value, true));
      if (bad) add(m.index, 'COL002', `host inline colour style '${v.trim()}'; use a semantic token class`);
    }
    for (let m; (m = STYLE_BINDING_RE.exec(text)); ) {
      const prop = m[1];
      const v = m[2] ?? m[3] ?? m[4] ?? '';
      if (bindingHasColour(prop, v)) add(m.index, 'COL002', `inline colour style binding '${m[0].split(/[=:]/)[0].trim()}'; use a semantic token class`);
    }
    for (let m; (m = DOM_STYLE_RE.exec(text)); ) add(m.index, 'COL002', `script-set colour style '${m[0]}'; use a semantic token class`);
    for (let m; (m = COLOUR_ATTR_RE.exec(text)); ) {
      const v = (m[2] ?? m[3] ?? '').trim();
      if (!NEUTRAL_VALUES.has(v.toLowerCase()) && !/^(url|var)\(/.test(v) && isColourLiteral(v)) {
        add(m.index, 'COL003', `literal colour attribute '${m[0]}'; use currentColor or a token class`);
      }
    }
  }

  // Component css: external stylesheets in full, inline @Component styles and <style> blocks of ts/html.
  for (const [from, to] of kind === 'css' ? [[0, text.length]] : inlineStyleRanges(text)) {
    for (const d of declarationsIn(text, from, to)) {
      if (colourDeclaration(d.property, d.value, false)) add(d.offset, 'COL003', `literal colour in component css '${d.text}'; use var(--color-*) tokens`);
    }
  }

  for (let m, re = /@apply\b/g; (m = re.exec(text)); ) {
    add(m.index, 'COL004', '@apply is only allowed in src/styles.css @layer components, not in component styles');
  }
  found.sort((a, b) => a.line - b.line || a.column - b.column);
  return found;
}

/** Files below root (recursive, no symlinks) with a scanned extension. */
export function listSources(root) {
  const out = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.isFile() && /\.(ts|html|css)$/.test(entry.name) && !entry.name.endsWith('.d.ts')) out.push(full);
    }
  };
  walk(root);
  return out;
}

/** Scans files and returns diagnostics `{file, line, column, code, message}`; `file` is relative to cwd. */
export function scanFiles(files, cwd = process.cwd()) {
  const diagnostics = [];
  for (const file of files) {
    const text = fs.readFileSync(file, 'utf8');
    const kind = path.extname(file).slice(1);
    for (const f of scanText(text, kind)) diagnostics.push({ file: path.relative(cwd, file).split(path.sep).join('/'), ...f });
  }
  return diagnostics;
}

export function format(d) {
  return `${d.file}:${d.line}:${d.column}: error ${d.code}: ${d.message}`;
}

export function main(argv, io = { out: (s) => process.stdout.write(s + '\n'), err: (s) => process.stderr.write(s + '\n') }) {
  let root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'src', 'app');
  let files = null;
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--root') {
      if (!argv[i + 1]) { io.err('check-template-colours: --root needs a directory'); return 2; }
      root = path.resolve(argv[++i]);
    } else if (a === '--files') {
      files = [];
      while (i + 1 < argv.length && !argv[i + 1].startsWith('--')) files.push(path.resolve(argv[++i]));
      if (!files.length) { io.err('check-template-colours: --files needs at least one file'); return 2; }
    } else {
      io.err(`check-template-colours: unknown argument '${a}'. Usage: check-template-colours.mjs [--root <dir>] [--files <file>...]`);
      return 2;
    }
  }
  if (!files && !fs.existsSync(root)) { io.err(`check-template-colours: ${root} does not exist`); return 2; }
  const list = files ?? listSources(root);
  for (const f of list) if (!fs.existsSync(f)) { io.err(`check-template-colours: ${f} does not exist`); return 2; }
  const diagnostics = scanFiles(list);
  if (diagnostics.length) {
    for (const d of diagnostics) io.err(format(d));
    io.err(`check-template-colours: ${diagnostics.length} violation(s) in ${new Set(diagnostics.map((d) => d.file)).size} file(s); build stopped before Angular compilation`);
    return 1;
  }
  io.out(`check-template-colours: ${list.length} source file(s) clean`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  process.exitCode = main(process.argv.slice(2));
}
