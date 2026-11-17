#!/usr/bin/env node
// Source contract checker (add-backoffice-shell design D2/D10): templates carry semantic component classes and
// layout utilities only; presentation lives in the one global component layer of src/styles.css.
//
//   node scripts/check-component-classes.mjs [--files <file>...] [--root <dir>] [--styles <css>] [--no-global] [--list]
//
//   (no --files)   checks every .ts/.html/.css under the app root (default ../src/app): the full-tree mode,
//                  required once the template groups have migrated (it fails on unmigrated sources by design).
//   --files        checks only those sources (one migrated ownership set); paths are relative to the cwd.
//   --styles       the global stylesheet (default ../src/styles.css). Its structure is always checked: every
//                  required class defined exactly once under `@layer components`, @apply only there and only of
//                  primitive utilities, every colour token with light and dark values, the preserved Tailwind
//                  directives. --no-global skips that part (fixture trees of the unit tests).
//   --list         prints the defined semantic classes and exits.
//
// Exit codes: 0 clean, 1 violations, 2 usage error. Diagnostics: `file:line:col: error CCnnn: message`.
// Node stdlib only; reuses the palette guard's tokenising helpers.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { inlineStyleRanges, listSources, scanText, splitVariants } from './check-template-colours.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));

/** The global semantic vocabulary: every name here must be defined exactly once in styles.css. */
export const VOCABULARY = {
  shell: ['renderer-shell', 'activity-bar', 'activity-item', 'panel', 'scrim', 'title-row', 'status-bar', 'nav-heading', 'nav-item', 'nav-item-active', 'count-badge'],
  menus: ['menu', 'menu-heading', 'menu-item', 'lookup-options', 'lookup-option'],
  buttons: ['btn', 'btn-primary', 'btn-secondary', 'btn-danger', 'btn-ghost', 'btn-sm', 'btn-icon'],
  controls: ['input', 'input-sm', 'select', 'checkbox', 'field-label', 'field-required', 'field-error'],
  surfaces: ['card', 'empty-state', 'alert-error', 'alert-success', 'badge', 'badge-primary', 'badge-neutral', 'badge-danger', 'badge-success', 'badge-warning', 'chip', 'chip-remove', 'unread-dot', 'dialog', 'toolbar', 'pager'],
  tables: ['data-table', 'row-divider', 'row-link', 'card-field'],
  progress: ['view-link', 'view-link-current', 'progress-step', 'progress-step-current', 'progress-step-done'],
  typography: ['page-heading', 'section-heading', 'subsection-heading', 'text-subtle', 'text-label', 'text-small', 'text-strong', 'text-medium', 'text-link', 'numeric-value'],
};
export const REQUIRED_CLASSES = Object.values(VOCABULARY).flat();

/** Tailwind directives the global stylesheet must keep verbatim (design D2). */
const SOURCE_DIRECTIVES = [
  { text: "@import 'tailwindcss' source(none);", what: "@import 'tailwindcss' source(none);" },
  { text: '@source "./app";', what: '@source "./app";' },
  { text: '@custom-variant dark (&:where([data-theme=dark], [data-theme=dark] *));', what: '@custom-variant dark (&:where([data-theme=dark], [data-theme=dark] *));' },
];

// ------------------------------------------------------------------------------------------------
// Class classification
// ------------------------------------------------------------------------------------------------
const OK_VARIANT = /^(?:sm|md|lg|xl|2xl|3xl|max-(?:sm|md|lg|xl|2xl|3xl)|min-\[[^\]]+\]|max-\[[^\]]+\]|@[a-z0-9]+|first|last|only|odd|even|rtl|ltr)$/;
// Value grammars of the layout families: a suffix must be a real Tailwind value, not any word (`w-foo`, `my-custom`).
const NUM = String.raw`\d+(?:\.\d+)?`;
const ARB = String.raw`\[.+\]|\(.+\)`;
const SPACE = `(?:px|${NUM}|${ARB})`;
const FRAC = String.raw`\d+/\d+`;
const BOX_KW = String.raw`auto|full|screen|min|max|fit|none|lh|(?:s|l|d)?v(?:w|h|i|b)|svmin|svmax|lvmin|lvmax|dvmin|dvmax|(?:3xs|2xs|xs|sm|md|lg|xl|[2-9]xl)|prose|screen-(?:sm|md|lg|xl|2xl|3xl)`;
const BOX = `(?:${SPACE}|${FRAC}|${BOX_KW})`;
const INSET = `(?:${SPACE}|${FRAC}|auto|full)`;
const ALIGN_KW = String.raw`start|end|center|between|around|evenly|stretch|baseline|baseline-last|normal|auto|flex-start|flex-end|center-safe|end-safe|start-safe|last-baseline`;
const TRACKS = String.raw`(?:${NUM}|none|subgrid|${ARB})`;
const LAYOUT = [
  /^(?:block|inline|inline-block|flex|inline-flex|grid|inline-grid|contents|hidden|flow-root|list-item|table|inline-table|table-(?:auto|fixed|caption|cell|column|column-group|footer-group|header-group|row-group|row)|border-(?:collapse|separate))$/,
  new RegExp(`^border-spacing(?:-[xy])?-${SPACE}$`),
  /^(?:static|fixed|absolute|relative|sticky|isolate|visible|invisible|collapse|container|sr-only|not-sr-only|truncate|grow|shrink|box-border|box-content)$/,
  /^(?:float|clear)-(?:left|right|start|end|none|both)$/,
  new RegExp(`^(?:top|right|bottom|left|start|end)-${INSET}$`),
  new RegExp(`^inset(?:-[xy])?-${INSET}$`),
  new RegExp(`^z-(?:${NUM}|auto|${ARB})$`),
  new RegExp(`^(?:m|p)[trblxyse]?-(?:${SPACE}|auto)$`),
  new RegExp(`^space-[xy]-(?:${SPACE}|reverse)$`),
  new RegExp(`^gap(?:-[xy])?-${SPACE}$`),
  new RegExp(`^(?:w|h|size|min-w|max-w|min-h|max-h|basis)-${BOX}$`),
  new RegExp(`^aspect-(?:square|video|auto|${FRAC}|${ARB})$`),
  new RegExp(`^(?:flex-(?:1|auto|initial|none|row|col|wrap|nowrap|row-reverse|col-reverse|wrap-reverse|grow|grow-0|shrink|shrink-0|${NUM}|${ARB})|(?:grow|shrink)-(?:${NUM}|${ARB})|order-(?:${NUM}|first|last|none|${ARB}))$`),
  new RegExp(`^grid-(?:cols|rows)-${TRACKS}$`),
  /^grid-flow-(?:row|col|dense|row-dense|col-dense)$/,
  new RegExp(`^(?:col|row)-(?:span-(?:${NUM}|full|${ARB})|(?:start|end)-(?:${NUM}|auto|${ARB})|auto)$`),
  new RegExp(`^auto-(?:cols|rows)-(?:auto|min|max|fr|${ARB})$`),
  new RegExp(`^(?:items|justify|justify-items|justify-self|content|self|place-content|place-items|place-self)-(?:${ALIGN_KW})$`),
  /^text-(?:left|center|right|justify|start|end|ellipsis|clip|wrap|nowrap|balance|pretty)$/,
  /^break-(?:normal|words|all|keep|(?:after|before|inside)-(?:auto|avoid|all|avoid-page|page|left|right|column|avoid-column))$/,
  /^whitespace-(?:normal|nowrap|pre|pre-line|pre-wrap|break-spaces)$/,
  new RegExp(`^align-(?:baseline|top|middle|bottom|text-top|text-bottom|sub|super|${ARB})$`),
  /^overflow(?:-[xy])?-(?:auto|hidden|clip|visible|scroll)$/,
  /^overscroll(?:-[xy])?-(?:auto|contain|none)$/,
  new RegExp(`^object-(?:contain|cover|fill|none|scale-down|(?:left|right|top|bottom|center)(?:-(?:left|right|top|bottom))?|${ARB})$`),
  new RegExp(`^columns-(?:${NUM}|auto|${BOX_KW}|${ARB})$`),
  new RegExp(`^translate(?:-[xyz])?-(?:${SPACE}|${FRAC}|full|none)$`),
];
const PRESENTATION = [
  /^(?:bg|text|font|leading|tracking|decoration|underline-offset|indent|accent|caret|fill|stroke|divide|placeholder|from|via|to|ring|ring-offset|inset-ring|outline|shadow|inset-shadow|drop-shadow|rounded(?:-[a-z]{1,2})?|border(?:-[xytrblse])?|opacity|blur|brightness|contrast|grayscale|hue-rotate|invert|saturate|sepia|backdrop|mix-blend|bg-blend|cursor|pointer-events|select|resize|appearance|transition|duration|ease|delay|animate|scale|rotate|skew|origin|will-change|list|line-clamp|touch|snap|scroll|field-sizing)-.+$/,
  /^(?:border|rounded|shadow|ring|outline|blur|invert|grayscale|sepia|transition|transform|underline|overline|line-through|no-underline|uppercase|lowercase|capitalize|normal-case|italic|not-italic|antialiased|subpixel-antialiased|tabular-nums|oldstyle-nums|lining-nums|proportional-nums|slashed-zero|ordinal|diagonal-fractions|stacked-fractions|normal-nums|resize|visited)$/,
];

/**
 * Classifies one class token. kind: `semantic` (defined global class), `layout`, `presentation` (a utility that
 * belongs in the component layer), `variant` (a state/colour-scheme/arbitrary variant, or a variant on a semantic
 * class), `undefined` (neither known nor a utility).
 */
export function classifyToken(token, defined) {
  const { variants, utility } = splitVariants(token);
  const badVariant = variants.find((v) => !OK_VARIANT.test(v));
  if (defined.has(token)) return { kind: 'semantic' };
  if (defined.has(utility)) return variants.length ? { kind: 'variant', detail: `semantic class '${utility}' cannot take the variant '${variants.join(':')}:'` } : { kind: 'semantic' };
  const base = LAYOUT.some((re) => re.test(utility)) ? 'layout' : PRESENTATION.some((re) => re.test(utility)) ? 'presentation' : 'undefined';
  if (base === 'undefined') return { kind: 'undefined' };
  if (badVariant !== undefined) return { kind: 'variant', detail: `state/arbitrary variant '${badVariant}:' is presentation; move it into a global component class` };
  return { kind: base };
}

const HOST_CLASS_EXPR = /\[(?:attr\.)?(?:class|ngClass)\]['"]?\s*:\s*$/;
const SHAPE = /^[!@a-z[*-][^\s<>{}|;]*$/;

// ------------------------------------------------------------------------------------------------
// Extraction of class tokens from sources
// ------------------------------------------------------------------------------------------------
function blank(text, re) {
  return text.replace(re, (m) => m.replace(/[^\n]/g, ' '));
}

function lineStarts(text) {
  const s = [0];
  for (let i = 0; i < text.length; i++) if (text.charCodeAt(i) === 10) s.push(i + 1);
  return s;
}
function pos(starts, offset) {
  let lo = 0;
  let hi = starts.length - 1;
  while (lo < hi) {
    const mid = (lo + hi + 1) >> 1;
    if (starts[mid] <= offset) lo = mid;
    else hi = mid - 1;
  }
  return { line: lo + 1, column: offset - starts[lo] + 1 };
}

/** `${...}` interpolations of a template literal, replaced by NUL characters of the same length. */
function maskInterpolations(value) {
  let out = '';
  for (let i = 0; i < value.length; i++) {
    if (value[i] === '$' && value[i + 1] === '{') {
      let depth = 0;
      let j = i + 1;
      for (; j < value.length; j++) {
        if (value[j] === '{') depth++;
        else if (value[j] === '}' && --depth === 0) break;
      }
      out += '\0'.repeat(j - i + 1);
      i = j;
    } else out += value[i];
  }
  return out;
}

/** Whitespace-separated tokens; tokens touching a `${...}` interpolation are dynamic fragments and are skipped. */
function splitStaticTokens(value, baseOffset) {
  return splitTokens(maskInterpolations(value), baseOffset).filter((t) => !t.token.includes('\0'));
}

function splitTokens(value, baseOffset) {
  const out = [];
  for (let m, re = /\S+/g; (m = re.exec(value)); ) out.push({ token: m[0], offset: baseOffset + m.index });
  return out;
}

/** Splits a TypeScript source into code strings and markup regions (template literals containing tags). */
export function lexTs(text) {
  const strings = [];
  const markup = [];
  let i = 0;
  const n = text.length;
  const readTemplate = (start) => {
    // returns end index (exclusive) of the template literal starting at `start` (a backtick)
    let j = start + 1;
    let depth = 0;
    while (j < n) {
      const c = text[j];
      if (c === '\\') j += 2;
      else if (depth === 0 && c === '`') return j + 1;
      else if (c === '$' && text[j + 1] === '{') { depth++; j += 2; }
      else if (depth > 0 && c === '{') { depth++; j++; }
      else if (depth > 0 && c === '}') { depth--; j++; }
      else j++;
    }
    return n;
  };
  while (i < n) {
    const c = text[i];
    if (c === '/' && text[i + 1] === '/') {
      while (i < n && text[i] !== '\n') i++;
    } else if (c === '/' && text[i + 1] === '*') {
      const end = text.indexOf('*/', i + 2);
      i = end < 0 ? n : end + 2;
    } else if (c === "'" || c === '"') {
      let j = i + 1;
      while (j < n && text[j] !== c && text[j] !== '\n') j += text[j] === '\\' ? 2 : 1;
      strings.push({ start: i + 1, value: text.slice(i + 1, j), before: text.slice(Math.max(0, i - 40), i) });
      i = j + 1;
    } else if (c === '`') {
      const end = readTemplate(i);
      const body = text.slice(i + 1, end - 1);
      if (/<[a-zA-Z][^>]*>/.test(body)) markup.push({ start: i + 1, text: body });
      else strings.push({ start: i + 1, value: body, before: text.slice(Math.max(0, i - 40), i) });
      i = end;
    } else i++;
  }
  return { strings, markup };
}

/** Class tokens of a markup region: static class attributes, bindings, routerLinkActive and [class.x] names. */
export function markupClassTokens(region, baseOffset) {
  // Hide comments and interpolations so they cannot contribute tokens.
  const text = blank(blank(region, /<!--[\s\S]*?-->/g), /\{\{[\s\S]*?\}\}/g);
  const out = [];
  const push = (value, at, via) => splitTokens(value, baseOffset + at).forEach((t) => out.push({ ...t, via, strict: true }));
  for (let m, re = /(?<=\s)class\s*=\s*(?:"([^"]*)"|'([^']*)')/g; (m = re.exec(text)); ) {
    const value = m[1] ?? m[2] ?? '';
    const at = m.index + m[0].indexOf(value, m[0].indexOf('=') + 1) ;
    push(value, at, 'class attribute');
  }
  for (let m, re = /(?<=\s)routerLinkActive\s*=\s*(?:"([^"]*)"|'([^']*)')/g; (m = re.exec(text)); ) {
    const value = m[1] ?? m[2] ?? '';
    push(value, m.index + m[0].indexOf(value, m[0].indexOf('=') + 1), 'routerLinkActive');
  }
  for (let m, re = /\[(?:attr\.)?(?:class|ngClass|routerLinkActive)\]\s*=\s*"([^"]*)"/g; (m = re.exec(text)); ) {
    const exprAt = m.index + m[0].indexOf('"') + 1;
    for (let s, sre = /'((?:[^'\\]|\\.)*)'|`((?:[^`\\]|\\.)*)`/g; (s = sre.exec(m[1])); ) {
      const value = s[1] ?? s[2] ?? '';
      push(value, exprAt + s.index + 1, 'class binding');
    }
  }
  for (let m, re = /\[class\.([^\]=\s]+)\]/g; (m = re.exec(text)); ) {
    out.push({ token: m[1], offset: baseOffset + m.index + 7, via: '[class.x] binding', strict: true });
  }
  return out;
}

/** Every class token a source file contributes, with 1-based line/column. */
export function extractClassTokens(text, kind) {
  const starts = lineStarts(text);
  let found = [];
  if (kind === 'html') {
    found = markupClassTokens(text, 0);
  } else if (kind === 'ts') {
    const { strings, markup } = lexTs(text);
    for (const region of markup) found.push(...markupClassTokens(region.text, region.start));
    for (const s of strings) {
      const strict = /\bclass\s*:\s*$/.test(s.before);
      const hostBinding = /^\[class\.([^\]]+)\]$/.exec(s.value);
      if (hostBinding) {
        found.push({ token: hostBinding[1], offset: s.start + 7, via: 'host class binding', strict: true });
        continue;
      }
      if (HOST_CLASS_EXPR.test(s.before)) {
        // host '[class]': "open ? 'shadow-lg' : 'p-1'": every string literal of the expression is a class list
        for (let l, lre = /'((?:[^'\\]|\\.)*)'|"((?:[^"\\]|\\.)*)"|`((?:[^`\\]|\\.)*)`/g; (l = lre.exec(s.value)); ) {
          const lit = l[1] ?? l[2] ?? l[3] ?? '';
          found.push(...splitStaticTokens(lit, s.start + l.index + 1).map((t) => ({ ...t, via: 'host class binding', strict: true })));
        }
        continue;
      }
      if (!strict) continue; // free strings are decided per string by checkSources
      found.push(...splitStaticTokens(s.value, s.start).map((t) => ({ ...t, via: 'host class', strict: true })));
    }
  }
  return found.map((f) => ({ ...f, ...pos(starts, f.offset) }));
}

// ------------------------------------------------------------------------------------------------
// Global stylesheet analysis
// ------------------------------------------------------------------------------------------------
/** Minimal CSS structure walk: at-rule/selector blocks, @apply statements, custom properties, top-level statements. */
export function parseStyles(css) {
  const text = blank(css, /\/\*[\s\S]*?\*\//g);
  const starts = lineStarts(text);
  const stack = [];
  const result = { rules: [], applies: [], statements: [], customProps: [], declarations: [] };
  let segStart = 0;
  const ctx = () => stack.map((s) => s.prelude);
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === '(') {
      // skip balanced parentheses (selectors/values may hold `;` `{`-free text with colons)
      let depth = 1;
      while (++i < text.length && depth) {
        if (text[i] === '(') depth++;
        else if (text[i] === ')') depth--;
      }
      i--;
    } else if (c === '{') {
      const prelude = text.slice(segStart, i).trim();
      const offset = segStart + (text.slice(segStart, i).length - text.slice(segStart, i).trimStart().length);
      stack.push({ prelude, offset });
      if (!prelude.startsWith('@')) result.rules.push({ selector: prelude, ctx: ctx().slice(0, -1), ...pos(starts, offset) });
      segStart = i + 1;
    } else if (c === '}') {
      stack.pop();
      segStart = i + 1;
    } else if (c === ';') {
      const stmt = text.slice(segStart, i).trim();
      const offset = segStart + (text.slice(segStart, i).length - text.slice(segStart, i).trimStart().length);
      if (stmt.startsWith('@apply')) result.applies.push({ classes: stmt.slice(6).trim().split(/\s+/).filter(Boolean), ctx: ctx(), ...pos(starts, offset) });
      else if (stmt.startsWith('@')) result.statements.push({ text: stmt + ';', ctx: ctx(), ...pos(starts, offset) });
      else if (stmt) {
        const m = /^(--[\w-]+)\s*:\s*([\s\S]+)$/.exec(stmt);
        if (m) result.customProps.push({ name: m[1], value: m[2], ctx: ctx(), ...pos(starts, offset) });
        const d = /^([\w-]+)\s*:\s*([\s\S]+)$/.exec(stmt);
        if (d) result.declarations.push({ property: d[1], value: d[2], ctx: ctx(), ...pos(starts, offset) });
      }
      segStart = i + 1;
    }
  }
  return result;
}

const inLayer = (ctx, name) => ctx.some((p) => new RegExp(`^@layer\\s+${name}$`).test(p));
const normSelector = (s) => s.replace(/\s+/g, ' ').replace(/"/g, "'").replace(/\[data-theme=dark\]/, "[data-theme='dark']");

/** Primary class definitions: selector-list items that are exactly `.name`. */
export function primaryDefinitions(parsed) {
  const defs = new Map();
  for (const r of parsed.rules) {
    for (const item of r.selector.split(',').map((s) => s.trim())) {
      const m = /^\.([A-Za-z][\w-]*)$/.exec(item);
      if (!m) continue;
      if (!defs.has(m[1])) defs.set(m[1], []);
      defs.get(m[1]).push({ line: r.line, column: r.column, inComponents: inLayer(r.ctx, 'components') });
    }
  }
  return defs;
}

export function definedClasses(stylesFile) {
  if (!fs.existsSync(stylesFile)) return new Set();
  const defs = primaryDefinitions(parseStyles(fs.readFileSync(stylesFile, 'utf8')));
  return new Set([...defs].filter(([, d]) => d.some((x) => x.inComponents)).map(([name]) => name));
}

/** Structure checks of the global stylesheet. `required` is overridable for fixtures. */
export function checkGlobalStyles(stylesFile, { required = REQUIRED_CLASSES, cwd = process.cwd() } = {}) {
  const file = path.relative(cwd, stylesFile).split(path.sep).join('/');
  const out = [];
  const at = (line, column, code, message) => out.push({ file, line, column, code, message });
  if (!fs.existsSync(stylesFile)) {
    at(1, 1, 'CC010', `global stylesheet ${file} does not exist`);
    return out;
  }
  const css = fs.readFileSync(stylesFile, 'utf8');
  const parsed = parseStyles(css);
  const defs = primaryDefinitions(parsed);

  for (const name of required) {
    const list = defs.get(name) ?? [];
    const inComp = list.filter((d) => d.inComponents);
    if (!list.length) at(1, 1, 'CC010', `required semantic class '.${name}' is not defined in ${file}`);
    else if (!inComp.length) at(list[0].line, list[0].column, 'CC011', `'.${name}' must be defined under @layer components`);
    for (const stray of list.filter((d) => !d.inComponents && inComp.length)) at(stray.line, stray.column, 'CC011', `'.${name}' is also defined outside @layer components; define it once, under @layer components`);
  }
  for (const [name, list] of defs) {
    const inComp = list.filter((d) => d.inComponents);
    if (inComp.length > 1) at(inComp[1].line, inComp[1].column, 'CC012', `'.${name}' is defined ${inComp.length} times (first at line ${inComp[0].line}); define each component class once`);
  }
  const componentNames = new Set([...defs].filter(([, d]) => d.some((x) => x.inComponents)).map(([n]) => n));
  for (const a of parsed.applies) {
    if (!inLayer(a.ctx, 'components')) at(a.line, a.column, 'CC014', '@apply is only allowed inside @layer components of the global stylesheet');
    for (const cls of a.classes) {
      const { utility } = splitVariants(cls);
      // `text-link` is both a token utility and a component class; applying component classes is rejected
      // unless the name is a token-backed utility, which the stylesheet avoids by not applying it.
      if (componentNames.has(utility) && required.includes(utility)) at(a.line, a.column, 'CC015', `@apply of the component class '${utility}'; apply primitive token utilities only`);
    }
  }

  // Preserved Tailwind directives, in order of the design (D2).
  const code = blank(css, /\/\*[\s\S]*?\*\//g);
  for (const d of SOURCE_DIRECTIVES) {
    if (!code.includes(d.text)) at(1, 1, 'CC016', `the stylesheet must keep exactly: ${d.what}`);
  }

  // Tokens: every colour in `@theme static` has a dark override in `@layer theme` on html[data-theme='dark'].
  const light = parsed.customProps.filter((p) => p.name.startsWith('--color-') && p.ctx.some((c) => /^@theme\s+static$/.test(c)));
  const darkBlock = (p) => inLayer(p.ctx, 'theme') && p.ctx.some((c) => normSelector(c) === "html[data-theme='dark']");
  const dark = parsed.customProps.filter((p) => p.name.startsWith('--color-') && darkBlock(p));
  if (!light.length) at(1, 1, 'CC017', "no colour tokens in '@theme static'");
  const darkNames = new Set(dark.map((p) => p.name));
  const lightNames = new Set(light.map((p) => p.name));
  for (const p of light) if (!darkNames.has(p.name)) at(p.line, p.column, 'CC017', `colour token ${p.name} has no dark value in @layer theme html[data-theme='dark']`);
  for (const p of dark) if (!lightNames.has(p.name)) at(p.line, p.column, 'CC017', `dark colour token ${p.name} has no light value in '@theme static'`);
  const darkOutside = parsed.customProps.filter((p) => p.name.startsWith('--color-') && p.ctx.some((c) => normSelector(c) === "html[data-theme='dark']") && !darkBlock(p));
  for (const p of darkOutside) at(p.line, p.column, 'CC018', 'dark overrides must live in @layer theme so unlayered model themes win');
  const scheme = (value, selector) => parsed.declarations.some((d) => d.property === 'color-scheme' && d.value.trim() === value && d.ctx.some((c) => normSelector(c) === selector));
  if (!scheme('dark', "html[data-theme='dark']")) at(1, 1, 'CC019', "missing 'color-scheme: dark' on html[data-theme='dark']");
  if (!scheme('light', 'html')) at(1, 1, 'CC019', "missing 'color-scheme: light' on html");
  return out;
}

// ------------------------------------------------------------------------------------------------
// Source checks
// ------------------------------------------------------------------------------------------------
/**
 * Checks sources. `files` (absolute paths) restricts the check; otherwise every source below `root` is used.
 * Returns `{ diagnostics, files, defined }`; diagnostic files are relative to `cwd`.
 */
export function checkSources({ root, files = null, stylesFile, cwd = process.cwd() }) {
  const defined = definedClasses(stylesFile);
  const list = files ?? listSources(root);
  const diagnostics = [];
  for (const abs of list) {
    const text = fs.readFileSync(abs, 'utf8');
    const kind = path.extname(abs).slice(1);
    const file = path.relative(cwd, abs).split(path.sep).join('/');
    const at = (line, column, code, message) => diagnostics.push({ file, line, column, code, message });
    // Raw colours are the palette guard's job (check-template-colours.mjs); here only its @apply finding is reused.
    for (const f of scanText(text, kind)) {
      if (f.code === 'COL004') at(f.line, f.column, 'CC003', 'component-local @apply; shared classes are defined once in the global component layer');
    }
    if (kind !== 'css') {
      // Inline component styles (`styles: [...]`, <style>) may not redefine global classes either.
      const ranges = inlineStyleRanges(text);
      if (ranges.length) {
        const keep = new Uint8Array(text.length);
        for (const [from, to] of ranges) keep.fill(1, from, to);
        const padded = [...text].map((c, i) => (keep[i] || c === '\n' ? c : ' ')).join('');
        for (const [name, d] of primaryDefinitions(parseStyles(padded))) {
          if (REQUIRED_CLASSES.includes(name) || defined.has(name)) at(d[0].line, d[0].column, 'CC013', `'.${name}' duplicates a global component class; do not define it per component`);
        }
      }
    }
    if (kind === 'css') {
      const parsed = parseStyles(text);
      for (const [name, d] of primaryDefinitions(parsed)) {
        if (REQUIRED_CLASSES.includes(name) || defined.has(name)) at(d[0].line, d[0].column, 'CC013', `'.${name}' duplicates a global component class; do not define it per component`);
      }
      continue;
    }
    const first = diagnostics.length;
    const seen = new Set();
    for (const t of extractClassTokens(text, kind)) {
      if (/[{}$?]|^\[?\(/.test(t.token)) continue;
      const key = `${t.line}:${t.column}`;
      if (seen.has(key)) continue;
      seen.add(key);
      if (!t.strict && !SHAPE.test(t.token)) continue;
      const cls = classifyToken(t.token, defined);
      report(t, cls, at);
    }
    // Free strings: decide per string.
    if (kind === 'ts') {
      const { strings } = lexTs(text);
      const starts = lineStarts(text);
      for (const s of strings) {
        if (/\bclass\s*:\s*$/.test(s.before) || HOST_CLASS_EXPR.test(s.before) || /^\[class\.[^\]]+\]$/.test(s.value) || /\{\{/.test(s.value)) continue;
        const tokens = splitStaticTokens(s.value, s.start);
        if (!tokens.length || !tokens.every((t) => SHAPE.test(t.token))) continue;
        const classes = tokens.map((t) => ({ t, cls: classifyToken(t.token, defined) }));
        if (!classes.some((c) => c.cls.kind !== 'undefined')) continue;
        for (const { t, cls } of classes) report({ ...t, ...pos(starts, t.offset), via: 'class string' }, cls, at);
      }
    }
    diagnostics.splice(first, diagnostics.length - first, ...diagnostics.slice(first).sort((a, b) => a.line - b.line || a.column - b.column));
  }
  return { diagnostics, files: list, defined };
}

function report(t, cls, at) {
  if (cls.kind === 'presentation') at(t.line, t.column, 'CC001', `presentation utility '${t.token}' in markup (${t.via}); layout utilities only, use a semantic class from styles.css`);
  else if (cls.kind === 'variant') at(t.line, t.column, 'CC001', `'${t.token}' (${t.via}): ${cls.detail}`);
  else if (cls.kind === 'undefined') at(t.line, t.column, 'CC002', `class '${t.token}' (${t.via}) is neither a defined semantic class in styles.css @layer components nor a layout utility`);
}

export function format(d) {
  return `${d.file}:${d.line}:${d.column}: error ${d.code}: ${d.message}`;
}

export function main(argv, io = { out: (s) => process.stdout.write(s + '\n'), err: (s) => process.stderr.write(s + '\n') }) {
  let root = path.resolve(here, '..', 'src', 'app');
  let stylesFile = path.resolve(here, '..', 'src', 'styles.css');
  let files = null;
  let global = true;
  let list = false;
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--root' || a === '--styles') {
      if (!argv[i + 1]) { io.err(`check-component-classes: ${a} needs a path`); return 2; }
      if (a === '--root') root = path.resolve(argv[++i]);
      else stylesFile = path.resolve(argv[++i]);
    } else if (a === '--files') {
      files = [];
      while (i + 1 < argv.length && !argv[i + 1].startsWith('--')) files.push(path.resolve(argv[++i]));
      if (!files.length) { io.err('check-component-classes: --files needs at least one file'); return 2; }
    } else if (a === '--no-global') global = false;
    else if (a === '--list') list = true;
    else {
      io.err(`check-component-classes: unknown argument '${a}'. Usage: check-component-classes.mjs [--files <file>...] [--root <dir>] [--styles <css>] [--no-global] [--list]`);
      return 2;
    }
  }
  if (list) {
    for (const name of [...definedClasses(stylesFile)].sort()) io.out(name);
    return 0;
  }
  if (!files && !fs.existsSync(root)) { io.err(`check-component-classes: ${root} does not exist`); return 2; }
  for (const f of files ?? []) if (!fs.existsSync(f)) { io.err(`check-component-classes: ${f} does not exist`); return 2; }
  const diagnostics = [];
  if (global) diagnostics.push(...checkGlobalStyles(stylesFile));
  const result = checkSources({ root, files, stylesFile });
  diagnostics.push(...result.diagnostics);
  if (diagnostics.length) {
    for (const d of diagnostics) io.err(format(d));
    io.err(`check-component-classes: ${diagnostics.length} violation(s)`);
    return 1;
  }
  io.out(`check-component-classes: ${result.files.length} source file(s) satisfy the component contract`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  process.exitCode = main(process.argv.slice(2));
}
