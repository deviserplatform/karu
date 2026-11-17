// Unit tests of the source-contract checker. They run against isolated fixture trees (fixtures/component-classes)
// and temporary mutated copies of the real global stylesheet; they deliberately do NOT assert that the
// not-yet-migrated production templates pass the full-tree check.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import {
  REQUIRED_CLASSES, VOCABULARY, checkGlobalStyles, checkSources, classifyToken, definedClasses, extractClassTokens, main, parseStyles,
} from './check-component-classes.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const script = path.join(here, 'check-component-classes.mjs');
const fixtures = path.join(here, 'fixtures', 'component-classes');
const realStyles = path.resolve(here, '..', 'src', 'styles.css');
const fixtureStyles = path.join(fixtures, 'styles.css');
const run = (args, opts = {}) => spawnSync(process.execPath, [script, ...args], { encoding: 'utf8', ...opts });
const codes = (r) => r.diagnostics.map((d) => `${path.basename(d.file)}:${d.line}:${d.code}`);

function temp(files) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'karu-classes-'));
  for (const [name, text] of Object.entries(files)) fs.writeFileSync(path.join(root, name), text);
  return [root, () => fs.rmSync(root, { recursive: true, force: true })];
}

test('the vocabulary contains the whole D2 minimum contract exactly once', () => {
  const d2 = ['btn', 'btn-primary', 'btn-secondary', 'btn-danger', 'btn-ghost', 'btn-icon', 'input', 'select', 'field-label', 'field-error', 'card', 'badge',
    'badge-primary', 'badge-neutral', 'badge-danger', 'badge-success', 'badge-warning', 'data-table', 'dialog', 'alert-error', 'toolbar', 'nav-item',
    'nav-item-active', 'activity-item', 'panel', 'status-bar', 'renderer-shell', 'title-row', 'page-heading', 'text-subtle', 'text-label', 'text-link',
    'numeric-value', 'empty-state', 'progress-step', 'progress-step-current', 'progress-step-done', 'lookup-options', 'menu', 'menu-item'];
  for (const name of d2) assert.ok(REQUIRED_CLASSES.includes(name), `${name} missing from the vocabulary`);
  assert.equal(new Set(REQUIRED_CLASSES).size, REQUIRED_CLASSES.length, 'no duplicate vocabulary entry');
  assert.ok(Object.keys(VOCABULARY).length >= 8);
});

test('the real global stylesheet defines every vocabulary class exactly once and passes all structure checks', () => {
  const diagnostics = checkGlobalStyles(realStyles);
  assert.deepEqual(diagnostics, []);
  const defined = definedClasses(realStyles);
  for (const name of REQUIRED_CLASSES) assert.ok(defined.has(name), name);
});

test('layout utilities are accepted, presentation utilities and variants are classified', () => {
  const defined = new Set(['btn', 'card']);
  const kind = (t) => classifyToken(t, defined).kind;
  for (const t of ['flex', 'inline-flex', 'hidden', 'grid', 'grid-cols-2', 'md:grid-cols-2', 'gap-2', 'gap-x-3', 'p-4', 'px-3', 'mt-4', '-mt-2', 'ml-auto', 'mx-auto', 'space-y-2',
    'w-full', 'w-[min(28rem,calc(100vw-2rem))]', 'max-w-md', 'min-w-0', 'md:w-64', 'size-4', 'h-screen', 'items-center', 'justify-between', 'self-end', 'flex-1', 'flex-col',
    'relative', 'absolute', 'z-10', 'top-0', 'inset-0', 'right-0', 'overflow-x-auto', 'truncate', 'break-words', 'whitespace-pre', 'text-right', 'text-center', 'sr-only',
    'table-fixed', 'align-top', 'col-span-2', 'md:col-span-2', 'order-2', 'shrink-0', 'grow', 'basis-1/2', 'aspect-square', 'max-h-56', 'sm:flex-row', 'first:mt-0', 'translate-x-1'])
    assert.equal(kind(t), 'layout', t);
  for (const t of ['text-sm', 'text-xs', 'text-lg', 'text-muted', 'font-semibold', 'font-sans', 'leading-tight', 'tracking-wide', 'uppercase', 'underline', 'tabular-nums',
    'bg-surface', 'bg-primary-600', 'text-on-primary', 'border', 'border-line', 'border-b', 'rounded', 'rounded-card', 'rounded-full', 'shadow-lg', 'ring-2', 'outline-2',
    'opacity-60', 'cursor-pointer', 'pointer-events-none', 'transition', 'accent-primary-600', 'inset-ring-1', 'italic', 'divide-line', 'list-none'])
    assert.equal(kind(t), 'presentation', t);
  for (const t of ['hover:bg-primary-50', 'focus-visible:outline-2', 'disabled:opacity-60', 'dark:flex', 'backdrop:bg-x', 'aria-[invalid=true]:flex', 'group-hover:flex', 'md:hover:flex', 'md:btn', 'hover:card'])
    assert.equal(kind(t), 'variant', t);
  for (const t of ['btn', 'card']) assert.equal(kind(t), 'semantic', t);
  for (const t of ['btn-ghost', 'some-class', 'row-x']) assert.equal(kind(t), 'undefined', t);
});

test('token extraction covers attributes, bindings, host, routerLinkActive, [class.x] and free strings of ts', () => {
  const src = [
    "const C = 'rounded px-2';",
    '@Component({ host: { class: "flex a", "[class.b]": "x" }, template: `',
    '  <p class="c1 {{ skip }} c2" [class.c3]="v" [class]="e ? \'c4 c5\' : \'c6\'" [ngClass]="{ \'c7\': y }" routerLinkActive="c8" ngClass="no" [attr.class]="\'c9\'">',
    '  <!-- class="hidden-comment" -->',
    '` })',
  ].join('\n');
  const tokens = extractClassTokens(src, 'ts').map((t) => t.token);
  assert.deepEqual(tokens.sort(), ['a', 'b', 'c1', 'c2', 'c3', 'c4', 'c5', 'c6', 'c7', 'c8', 'c9', 'flex'].sort());
});

test('a clean fixture tree passes', () => {
  const r = checkSources({ root: path.join(fixtures, 'good'), stylesFile: fixtureStyles });
  assert.deepEqual(r.diagnostics, []);
  assert.equal(r.files.length, 2);
  assert.equal(run(['--root', path.join(fixtures, 'good'), '--styles', fixtureStyles, '--no-global']).status, 0);
});

test('presentation utilities in attributes, constants, conditionals, host and bindings are rejected with file:line:col', () => {
  const bad = path.join(fixtures, 'bad');
  const attr = checkSources({ root: bad, files: [path.join(bad, 'presentation-attr.ts')], stylesFile: fixtureStyles });
  assert.deepEqual(attr.diagnostics.map((d) => [d.line, d.column, d.code, /'([^']+)'/.exec(d.message)[1]]), [
    [7, 17, 'CC001', 'text-sm'], [7, 25, 'CC001', 'font-semibold'], [7, 39, 'CC001', 'tabular-nums'],
  ]);
  const constants = checkSources({ root: bad, files: [path.join(bad, 'presentation-constant.ts')], stylesFile: fixtureStyles });
  assert.deepEqual([...new Set(constants.diagnostics.map((d) => d.line))], [1, 2, 3, 4]);
  assert.ok(constants.diagnostics.some((d) => d.line === 2 && d.message.includes("'hover:bg-primary-50'")));
  const binding = checkSources({ root: bad, files: [path.join(bad, 'binding.ts')], stylesFile: fixtureStyles });
  const tokens = binding.diagnostics.map((d) => /'([^']+)'/.exec(d.message)[1]);
  for (const t of ['bg-canvas', 'text-ink', 'font-sans', 'cursor-pointer', 'bg-primary-100', 'font-semibold', 'shadow-lg', 'dark:text-ink', 'md:hover:bg-surface', 'row-x'])
    assert.ok(tokens.includes(t), `${t} in ${tokens}`);
  assert.ok(!tokens.includes('flex') && !tokens.includes('min-h-screen'), 'layout utilities pass');
});

test('undefined semantic classes and variants on semantic classes are rejected', () => {
  const bad = path.join(fixtures, 'bad');
  const u = checkSources({ root: bad, files: [path.join(bad, 'undefined-class.ts')], stylesFile: fixtureStyles });
  assert.deepEqual(codes(u), ['undefined-class.ts:1:CC002']);
  assert.match(u.diagnostics[0].message, /'btn-not-defined'/);
  const v = checkSources({ root: bad, files: [path.join(bad, 'semantic-variant.html')], stylesFile: fixtureStyles });
  assert.deepEqual(codes(v), ['semantic-variant.html:1:CC001', 'semantic-variant.html:1:CC001']);
  assert.match(v.diagnostics[0].message, /cannot take the variant/);
});

test('component-local @apply and per-component duplicates of global classes are rejected', () => {
  const bad = path.join(fixtures, 'bad');
  const css = checkSources({ root: bad, files: [path.join(bad, 'local-apply.css')], stylesFile: fixtureStyles });
  assert.deepEqual(codes(css), ['local-apply.css:2:CC003', 'local-apply.css:4:CC013']);
  const ts = checkSources({ root: bad, files: [path.join(bad, 'local-apply.ts')], stylesFile: fixtureStyles });
  assert.deepEqual(codes(ts), ['local-apply.ts:2:CC003']);
});

test('scoped --files mode checks only the listed sources; full-tree mode reports every file', () => {
  const bad = path.join(fixtures, 'bad');
  const one = run(['--files', path.join(bad, 'undefined-class.ts'), '--styles', fixtureStyles, '--no-global']);
  assert.equal(one.status, 1);
  assert.match(one.stderr, /undefined-class\.ts:1:16: error CC002/);
  assert.ok(!one.stderr.includes('presentation-attr'));
  const good = run(['--files', path.join(fixtures, 'good', 'widget.ts'), path.join(fixtures, 'good', 'page.html'), '--styles', fixtureStyles, '--no-global']);
  assert.equal(good.status, 0, good.stderr);
  const all = run(['--root', bad, '--styles', fixtureStyles, '--no-global']);
  assert.equal(all.status, 1);
  for (const f of ['presentation-attr.ts', 'presentation-constant.ts', 'binding.ts', 'undefined-class.ts', 'semantic-variant.html', 'local-apply.css', 'local-apply.ts']) assert.ok(all.stderr.includes(f), f);
});

test('usage errors exit 2 and --list prints the defined vocabulary', () => {
  assert.equal(run(['--unknown']).status, 2);
  assert.equal(run(['--files']).status, 2);
  assert.equal(run(['--root', path.join(os.tmpdir(), 'karu-nope-xyz')]).status, 2);
  assert.equal(run(['--files', path.join(os.tmpdir(), 'karu-nope-xyz.ts')]).status, 2);
  const out = [];
  assert.equal(main(['--list', '--styles', fixtureStyles], { out: (s) => out.push(s), err: () => {} }), 0);
  assert.deepEqual(out, ['btn', 'btn-primary', 'card', 'data-table', 'text-subtle']);
});

// ---- global stylesheet structure: mutations of a temporary copy of the real styles.css ----------------
function mutated(fn) {
  const [dir, cleanup] = temp({ 'styles.css': fn(fs.readFileSync(realStyles, 'utf8')) });
  const file = path.join(dir, 'styles.css');
  try {
    return checkGlobalStyles(file).map((d) => `${d.code}:${d.message}`);
  } finally {
    cleanup();
  }
}

test('missing, duplicated, misplaced and chained component definitions are rejected', () => {
  assert.ok(mutated((s) => s.replace(/  \.btn-ghost \{[^}]*\}\n/, '')).some((m) => m.startsWith('CC010') && m.includes('.btn-ghost')));
  assert.ok(mutated((s) => s.replace('@layer components {', '@layer components {\n  .card {\n    @apply p-2;\n  }')).some((m) => m.startsWith('CC012') && m.includes("'.card'")));
  assert.ok(mutated((s) => s + '\n.dialog {\n  padding: 0;\n}\n').some((m) => m.startsWith('CC011') && m.includes("'.dialog'")));
  assert.ok(mutated((s) => s.replace('.data-table th {', '.data-table th {\n    @apply btn;')).some((m) => m.startsWith('CC015') && m.includes("'btn'")));
  assert.ok(mutated((s) => s + '\n.stray {\n  @apply px-2;\n}\n').some((m) => m.startsWith('CC014')));
  assert.ok(mutated((s) => s.replace('  .badge-warning {', '  .card {\n    @apply p-1;\n  }\n  .badge-warning {')).length > 0);
});

test('tokens: every colour needs light and dark values, dark overrides must sit in @layer theme, color-scheme is required', () => {
  assert.ok(mutated((s) => s.replace('    --color-warning-soft: oklch(0.3 0.06 80);\n', '')).some((m) => m.startsWith('CC017') && m.includes('--color-warning-soft')));
  assert.ok(mutated((s) => s.replace('  --color-on-warning: #ffffff;\n', '')).some((m) => m.startsWith('CC017') && m.includes('--color-on-warning')));
  assert.ok(mutated((s) => s.replace("@layer theme {\n  html[data-theme='dark'] {", "html[data-theme='dark'] {").replace(/\n  \}\n\}\n\n@layer base/, '\n  }\n\n@layer base')).some((m) => m.startsWith('CC017') || m.startsWith('CC018')));
  assert.ok(mutated((s) => s.replace("    color-scheme: dark;\n", '')).some((m) => m.startsWith('CC019') && m.includes('dark')));
  assert.ok(mutated((s) => s.replace("    color-scheme: light;\n", '')).some((m) => m.startsWith('CC019') && m.includes('light')));
});

test('the Tailwind directives are preserved verbatim', () => {
  assert.ok(mutated((s) => s.replace("@import 'tailwindcss' source(none);", "@import 'tailwindcss';")).some((m) => m.startsWith('CC016')));
  assert.ok(mutated((s) => s.replace('@source "./app";', '@source "./src";')).some((m) => m.startsWith('CC016') && m.includes('@source')));
  assert.ok(mutated((s) => s.replace('[data-theme=dark] *', '[data-theme=dark] > *')).some((m) => m.startsWith('CC016') && m.includes('@custom-variant')));
});

test('parseStyles understands layers, selector lists, apply statements and custom properties', () => {
  const p = parseStyles('/* c */ @layer components { .a, .b { @apply px-2 hover:bg-x; } } @theme static { --color-x: #fff; }');
  assert.deepEqual(p.rules.map((r) => r.selector), ['.a, .b']);
  assert.deepEqual(p.applies[0].classes, ['px-2', 'hover:bg-x']);
  assert.equal(p.customProps[0].name, '--color-x');
});

// ---- review G1-C: interpolated templates, host [class] expressions, inline duplicates, layout suffixes ----
function sourceCheck(name, text) {
  const [dir, cleanup] = temp({ [name]: text });
  try {
    const r = checkSources({ root: dir, files: [path.join(dir, name)], stylesFile: fixtureStyles, cwd: dir });
    return r.diagnostics.map((d) => ({ ...d, token: /'([^']+)'/.exec(d.message)?.[1] }));
  } finally {
    cleanup();
  }
}

test('G1-C: static segments of interpolated template strings are checked, dynamic fragments are skipped', () => {
  const d = sourceCheck('a.ts', 'const c = `rounded border ${x} flex btn-${kind} gap-2`;\n');
  assert.deepEqual(d.map((x) => [x.line, x.column, x.code, x.token]), [[1, 12, 'CC001', 'rounded'], [1, 20, 'CC001', 'border']]);
  const nested = sourceCheck('b.ts', 'const c = `flex ${a ? `shadow-lg` : \'\'} p-2`;\n');
  assert.deepEqual(nested.map((x) => x.token), [], 'nested template text is left alone; the outer static tokens are layout');
  assert.deepEqual(sourceCheck('c.ts', 'const c = `p-2 ${x} flex`;\n'), []);
  assert.deepEqual(sourceCheck('d.ts', "@Component({ host: { class: `flex ${x} bg-surface` } }) class A {}\n").map((x) => x.token), ['bg-surface']);
});

test('G1-C: host [class] and [ngClass] expression literals are checked', () => {
  const src = "@Component({ host: { '[class]': \"open ? 'shadow-lg' : 'p-1'\", '[ngClass]': \"{ 'rounded': on, 'flex': off }\" } }) class A {}\n";
  const d = sourceCheck('h.ts', src);
  assert.deepEqual(d.map((x) => [x.code, x.token]), [['CC001', 'shadow-lg'], ['CC001', 'rounded']]);
  assert.ok(d[0].column > 30, 'column points into the expression');
  assert.deepEqual(sourceCheck('ok.ts', "@Component({ host: { '[class]': \"open ? 'flex p-1' : 'btn'\" } }) class A {}\n"), []);
});

test('G1-C: inline component styles may not redefine global classes (CC013) in ts and html', () => {
  const ts = sourceCheck('s.ts', "@Component({\n  styles: [`\n    .btn { width: 1rem; }\n    .local { width: 2rem; }\n    .card,\n    .x { width: 3rem; }\n  `],\n}) class A {}\n");
  assert.deepEqual(ts.map((x) => [x.line, x.column, x.code, x.token]), [[3, 5, 'CC013', '.btn'], [5, 5, 'CC013', '.card']]);
  const html = sourceCheck('s.html', '<style>\n.btn-primary { width: 1rem }\n</style><p class="flex">x</p>\n');
  assert.deepEqual(html.map((x) => [x.line, x.code, x.token]), [[2, 'CC013', '.btn-primary']]);
  assert.deepEqual(sourceCheck('t.ts', "@Component({ styles: '.local { width: 1rem }' }) class A {}\n"), []);
});

test('G1-C: bogus layout suffixes are not layout utilities, real layout utilities still are', () => {
  const defined = new Set();
  for (const t of ['my-custom', 'w-foo', 'top-x', 'p-big', 'gap-lots', 'z-high', 'h-tall', 'items-nowhere', 'justify-wild', 'overflow-sideways', 'inset-x-foo', 'grid-cols-many', 'col-span-wide', 'basis-weird', 'min-w-tiny', 'max-h-huge', 'order-late', 'translate-x-far', 'aspect-odd', 'whitespace-fancy', 'break-up', 'align-nowhere', 'object-nowhere', 'float-up', 'space-y-wide'])
    assert.equal(classifyToken(t, defined).kind, 'undefined', t);
  for (const t of ['my-2', 'my-auto', 'mx-0.5', '-mt-2', 'p-px', 'px-[3px]', 'w-1/2', 'w-full', 'w-screen', 'w-fit', 'h-dvh', 'h-lh', 'min-h-screen', 'min-w-0', 'max-w-md', 'max-w-2xl', 'max-w-none', 'max-w-prose', 'max-w-screen-lg', 'size-4',
    'top-0', 'top-1/2', 'top-full', 'top-auto', 'bottom-[2px]', 'inset-0', 'inset-x-0', 'z-50', 'z-[100]', 'gap-4', 'gap-x-1.5', 'space-x-2', 'grid-cols-3', 'grid-cols-[1fr_2fr]', 'grid-cols-none', 'col-span-full', 'col-start-2', 'row-span-2',
    'items-start', 'items-baseline', 'justify-end', 'justify-between', 'self-center', 'place-items-center', 'content-center', 'overflow-hidden', 'overflow-y-auto', 'overscroll-contain', 'basis-1/2', 'basis-64', 'aspect-video', 'aspect-[4/3]', 'order-first',
    'whitespace-nowrap', 'break-words', 'break-all', 'align-middle', 'object-cover', 'object-left-top', 'float-right', 'translate-x-1/2', 'w-[min(28rem,calc(100vw-2rem))]', 'flex-1', 'flex-[2]', 'grow', 'shrink-0', 'md:w-64', 'sm:flex-row', 'first:mt-0'])
    assert.equal(classifyToken(t, defined).kind, 'layout', t);
});
