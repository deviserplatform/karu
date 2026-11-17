// Source-contract tests of the compiled icon table (add-backoffice-shell group 2, design D6).
// Run with: node --test scripts/icon-coverage.test.mjs   (from web/)
//
// icons.ts is TypeScript with an Angular decorator, so it is not imported. The two data tables between the
// BEGIN/END ICON DATA markers and the fallback function are cut out of the source text, stripped of type
// annotations with node:module and evaluated; everything else is checked as source text. Browser rendering of the
// component is verified with the shell in group 5.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, '..', '..');
const source = readFileSync(join(root, 'web', 'src', 'app', 'icons.ts'), 'utf8');
const schema = JSON.parse(readFileSync(join(root, 'schemas', 'ui.schema.json'), 'utf8'));
const metadataSource = readFileSync(join(root, 'web', 'src', 'app', 'core', 'metadata.ts'), 'utf8');

const EXPECTED_NAMES = [
  'boxes', 'package', 'users', 'contact', 'shopping-cart', 'receipt', 'chart-no-axes-combined', 'clipboard-check',
  'calendar-days', 'warehouse', 'truck', 'settings', 'file-text', 'folder-open', 'circle-help', 'layout-dashboard',
];
const PLATFORM_NAMES = ['bell', 'sun', 'moon', 'monitor', 'user', 'log-out', 'chevron-down', 'panel-left-close', 'panel-left-open', 'x', 'check'];
// Glyphs used here that upstream's LICENSE lists as derived from Feather (MIT notice also applies).
const FEATHER_USED = ['check', 'chevron-down', 'circle-help', 'log-out', 'monitor', 'moon', 'x'];
const ALLOWED_ATTRS = {
  path: ['d'],
  circle: ['cx', 'cy', 'r'],
  rect: ['x', 'y', 'width', 'height', 'rx', 'ry'],
  line: ['x1', 'y1', 'x2', 'y2'],
  polyline: ['points'],
};

function strip(ts) {
  return stripTypeScriptTypes(ts, { mode: 'strip' });
}

function loadTables() {
  const begin = source.indexOf('// BEGIN ICON DATA');
  const end = source.indexOf('// END ICON DATA');
  assert.ok(begin > 0 && end > begin, 'ICON DATA markers present');
  const data = source.slice(begin, end);
  return new Function(`${strip(data)}\nreturn { NAV_ICON_DATA, PLATFORM_ICON_DATA };`)();
}

function loadFallback() {
  const m = source.match(/export const ICON_PLACEHOLDER[^\n]*\n/);
  const f = source.match(/export function iconFallbackChar[\s\S]*?\n}\n/);
  assert.ok(m && f, 'fallback function present');
  const js = strip(`${m[0]}${f[0]}`).replaceAll('export ', '');
  return new Function(`${js}\nreturn { ICON_PLACEHOLDER, iconFallbackChar };`)();
}

const { NAV_ICON_DATA, PLATFORM_ICON_DATA } = loadTables();

test('the schema enum is exactly the 16 names of design D6', () => {
  const icon = schema.properties.navigation.items.properties.icon;
  assert.equal(icon.type, 'string');
  assert.deepEqual(icon.enum, EXPECTED_NAMES);
  assert.equal(new Set(icon.enum).size, 16);
});

test('icon is the last property of the group and the only one added', () => {
  const props = Object.keys(schema.properties.navigation.items.properties);
  assert.deepEqual(props, ['label', 'items', 'icon']);
  assert.equal(schema.properties.navigation.items.additionalProperties, false);
  assert.deepEqual(schema.properties.navigation.items.required, ['label', 'items']);
});

test('schema enum and navigation table cover each other, in the same order', () => {
  const names = schema.properties.navigation.items.properties.icon.enum;
  assert.deepEqual(Object.keys(NAV_ICON_DATA), names);
});

test('the platform table holds exactly the shell controls and shares no name with the schema vocabulary', () => {
  assert.deepEqual(Object.keys(PLATFORM_ICON_DATA), PLATFORM_NAMES);
  for (const n of PLATFORM_NAMES) assert.ok(!(n in NAV_ICON_DATA), `${n} is not a metadata icon`);
});

for (const [label, table] of [['navigation', NAV_ICON_DATA], ['platform', PLATFORM_ICON_DATA]]) {
  test(`every ${label} entry is a nonempty list of safe primitives with only whitelisted attributes`, () => {
    for (const [name, prims] of Object.entries(table)) {
      assert.ok(Array.isArray(prims) && prims.length > 0, `${name}: nonempty`);
      for (const p of prims) {
        assert.ok(Object.hasOwn(ALLOWED_ATTRS, p.t), `${name}: element ${p.t} is allowed`);
        const attrs = Object.keys(p).filter((k) => k !== 't');
        for (const a of attrs) assert.ok(ALLOWED_ATTRS[p.t].includes(a), `${name}: attribute ${a} of ${p.t} is allowed`);
        const required = p.t === 'rect' ? ['x', 'y', 'width', 'height'] : p.t === 'circle' ? ['cx', 'cy', 'r'] : p.t === 'line' ? ['x1', 'y1', 'x2', 'y2'] : p.t === 'path' ? ['d'] : ['points'];
        for (const a of required) assert.ok(attrs.includes(a), `${name}: ${p.t} has ${a}`);
        for (const a of attrs) {
          const v = p[a];
          if (a === 'd') assert.match(v, /^[MmLlHhVvCcSsQqTtAaZz0-9eE.,+\- ]+$/, `${name}: path data is only commands and numbers`);
          else if (a === 'points') assert.match(v, /^[0-9.,+\- ]+$/, `${name}: points are only numbers`);
          else assert.ok(typeof v === 'number' && Number.isFinite(v), `${name}: ${p.t}.${a} is a finite number`);
        }
      }
    }
  });
}

test('names that are not own keys (prototype names) find no data: tables are looked up through a Map', () => {
  assert.match(source, /export const NAV_ICONS: ReadonlyMap<[^>]+> = new Map\(Object\.entries\(NAV_ICON_DATA\)\)/);
  assert.match(source, /export const PLATFORM_ICONS: ReadonlyMap<[^>]+> = new Map\(Object\.entries\(PLATFORM_ICON_DATA\)\)/);
  assert.match(source, /NAV_ICONS\.get\(name\)/);
  assert.match(source, /PLATFORM_ICONS\.get\(control\)/);
  assert.doesNotMatch(source, /NAV_ICON_DATA\[|PLATFORM_ICON_DATA\[|ICONS\[/);
  const nav = new Map(Object.entries(NAV_ICON_DATA));
  for (const n of ['constructor', '__proto__', 'toString', 'hasOwnProperty', '', 'Package', ' package']) assert.equal(nav.get(n), undefined, n);
});

test('component source: fixed element set, currentColor, viewBox, decorative aria-hidden, no HTML injection', () => {
  assert.match(source, /selector: 'karu-icon'/);
  for (const input of ['name', 'label', 'control']) assert.match(source, new RegExp(`readonly ${input} = input<string \\| null \\| undefined>\\(\\)`));
  assert.match(source, /stroke="currentColor"/);
  assert.match(source, /viewBox="0 0 24 24"/);
  assert.match(source, /aria-hidden="true"/);
  assert.match(source, /host: \{ 'aria-hidden': 'true'/);
  const template = source.match(/template: `([\s\S]*?)`,\n\}\)/)[1];
  assert.doesNotMatch(template, /stroke="(?!currentColor)/);
  const elements = [...template.matchAll(/<svg:(\w+)/g)].map((m) => m[1]).sort();
  assert.deepEqual(elements, ['circle', 'line', 'path', 'polyline', 'rect']);
  // Every dynamic attribute binding is one of the whitelisted primitive attributes and reads the primitive only.
  const bound = [...template.matchAll(/\[attr\.([\w-]+)\]="([^"]+)"/g)];
  const allowed = new Set(Object.values(ALLOWED_ATTRS).flat());
  assert.ok(bound.length > 0);
  for (const [, attr, expr] of bound) {
    assert.ok(allowed.has(attr), `binding ${attr} is a primitive attribute`);
    assert.equal(expr, `p.${attr}`);
  }
  // Nothing in the template is a free-form binding other than the primitive attributes and the two text outputs.
  assert.doesNotMatch(template, /\[(?!attr\.)[\w.-]+\]=/);
  assert.doesNotMatch(template, /\(\w+\)=/);
  assert.doesNotMatch(template, /<(?!\/?(svg|svg:\w+|span)\b)\w/);
  const interpolations = [...template.matchAll(/\{\{([^}]*)\}\}/g)].map((m) => m[1].trim());
  assert.deepEqual(interpolations, ['fallback()']);
});

test('no package, runtime fetch, dynamic HTML or sanitizer bypass', () => {
  const code = source.replace(/\/\*[\s\S]*?\*\//g, '');
  assert.doesNotMatch(code, /innerHTML|outerHTML|insertAdjacentHTML|document\.write|bypassSecurity|DomSanitizer|SafeHtml|trustAs/i);
  assert.doesNotMatch(code, /\bfetch\(|XMLHttpRequest|new Image|HttpClient|import\(|\beval\(|new Function|<script|<style|<foreignObject|xlink:href|\bhref\b|\bsrc\b|\burl\(/i);
  const imports = [...code.matchAll(/^import .* from '([^']+)'/gm)].map((m) => m[1]);
  assert.deepEqual(imports, ['@angular/core']);
  const pkg = JSON.parse(readFileSync(join(root, 'web', 'package.json'), 'utf8'));
  const deps = Object.keys({ ...pkg.dependencies, ...pkg.devDependencies });
  assert.deepEqual(deps.filter((d) => /lucide|feather|icon|fontawesome|heroicons/i.test(d)), []);
});

test('provenance: upstream repository, release, 40-hex revision, ISC and MIT (Feather) notices retained', () => {
  const header = source.slice(0, source.indexOf('*/'));
  assert.match(header, /https:\/\/github\.com\/lucide-icons\/lucide/);
  assert.match(header, /release tag 1\.73\.0, commit 55782beff3a0133df79c417eb68f96e8f19e2404/);
  assert.match(header, /ISC License\n \*\n \* Copyright \(c\) 2026 Lucide Icons and Contributors/);
  assert.match(header, /Permission to use, copy, modify, and\/or distribute this software for any/);
  assert.match(header, /The following Lucide icons are derived from the Feather project:/);
  assert.match(header, /The MIT License \(MIT\) \(for the icons listed above\)/);
  assert.match(header, /Copyright \(c\) 2013-present Cole Bemis/);
  assert.match(header, /Permission is hereby granted, free of charge, to any person obtaining a copy/);
  assert.match(header, /The above copyright notice and this permission notice shall be included in all/);
  // The glyphs used that upstream lists as Feather-derived are named; no other glyph is claimed as Feather.
  const line = header.match(/Feather:\s+per upstream LICENSE[\s\S]*?MIT notice below as well as ISC: ([^.]+)\./);
  assert.ok(line, 'Feather attribution line present');
  assert.deepEqual(line[1].replace(/\s*\*\s*/g, ' ').split(',').map((s) => s.replace(/\(.*?\)/g, '').trim()).filter(Boolean), FEATHER_USED);
  for (const n of FEATHER_USED) assert.ok(n in NAV_ICON_DATA || n in PLATFORM_ICON_DATA, `${n} is in a table`);
});

test('fallback: first Unicode character of the label, safe placeholder for unknown or empty input', () => {
  const { ICON_PLACEHOLDER, iconFallbackChar } = loadFallback();
  assert.equal(iconFallbackChar('Customers'), 'C');
  assert.equal(iconFallbackChar('  approvals'), ' ');
  assert.equal(iconFallbackChar('Ünïcode'), 'Ü');
  assert.equal(iconFallbackChar('日本語'), '日');
  assert.equal(iconFallbackChar('\u{1F600} smile'), '\u{1F600}'); // a whole code point, not half a surrogate pair
  assert.equal(iconFallbackChar('42 things'), '4');
  for (const label of ['   ', '\n\t', '\u0301', '\u200b']) assert.equal(iconFallbackChar(label), Array.from(label)[0]);
  for (const bad of ['', undefined, null, 7, {}, []]) assert.equal(iconFallbackChar(bad), ICON_PLACEHOLDER, String(bad));
  // The result is a single code point and never markup-looking beyond that.
  assert.equal(iconFallbackChar('<script>alert(1)</script>'), '<');
  assert.equal(Array.from(iconFallbackChar('<b>x</b>')).length, 1);
});

test('component resolves nav names through the schema vocabulary only and platform names through control', () => {
  assert.match(source, /if \(control\) return typeof control === 'string' \? \(PLATFORM_ICONS\.get\(control\) \?\? null\) : null;/);
  assert.match(source, /return typeof name === 'string' \? \(NAV_ICONS\.get\(name\) \?\? null\) : null;/);
  assert.match(source, /\} @else if \(!control\(\)\) \{/);
});

test('metadata.ts carries the optional icon on NavGroup and nowhere else', () => {
  assert.match(metadataSource, /export interface NavGroup \{[^}]*icon\?: string;[^}]*\}/);
  assert.equal([...metadataSource.matchAll(/\bicon\?:/g)].length, 1);
});
