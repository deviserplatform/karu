// Unit tests of the palette guard. Negative cases are written into isolated temporary source trees and never
// touch the production sources; the guard is also run against the real renderer sources (they must be clean).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { main, rawColourReason, scanText, splitVariants } from './check-template-colours.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const script = path.join(here, 'check-template-colours.mjs');
const webRoot = path.resolve(here, '..');

/** Creates a temporary source tree; returns [root, cleanup]. */
function tree(files) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'karu-colours-'));
  for (const [name, text] of Object.entries(files)) {
    fs.mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
    fs.writeFileSync(path.join(root, name), text);
  }
  return [root, () => fs.rmSync(root, { recursive: true, force: true })];
}
const run = (args, opts = {}) => spawnSync(process.execPath, [script, ...args], { encoding: 'utf8', ...opts });

test('splitVariants separates variant chains at top-level colons only', () => {
  assert.deepEqual(splitVariants('hover:bg-blue-500'), { variants: ['hover'], utility: 'bg-blue-500' });
  assert.deepEqual(splitVariants('md:hover:!bg-red-100/50'), { variants: ['md', 'hover'], utility: 'bg-red-100/50' });
  assert.deepEqual(splitVariants('aria-[invalid=true]:border-red-500'), { variants: ['aria-[invalid=true]'], utility: 'border-red-500' });
  assert.deepEqual(splitVariants('[color:#fff]'), { variants: [], utility: '[color:#fff]' });
  assert.deepEqual(splitVariants('[&>p:first-child]:text-white'), { variants: ['[&>p:first-child]'], utility: 'text-white' });
});

const REJECTED = [
  'bg-blue-500', 'hover:bg-blue-500', 'dark:text-white', 'backdrop:bg-black/40', 'text-black', 'bg-white/50',
  'text-red-500/50', 'md:hover:ring-offset-slate-950', '!bg-gray-100', 'bg-gray-100!', 'aria-[invalid=true]:border-red-500',
  'data-[state=open]:bg-amber-50', 'group-hover:text-emerald-600', '[&>p]:text-pink-600', 'from-sky-500', 'via-violet-400',
  'to-fuchsia-600', 'fill-white', 'stroke-zinc-900', 'accent-lime-500', 'caret-teal-500', 'divide-stone-200', 'decoration-rose-400',
  'outline-indigo-500', 'border-t-cyan-300', 'bg-neutral-100', 'text-orange-800', 'shadow-yellow-300/40', 'placeholder-slate-400',
  'bg-[#fff]', 'text-[#ff000080]', 'text-[rgb(1,2,3)]', 'border-[oklch(0.5_0.1_20)]', 'bg-[red]', 'text-[color:#123456]', 'ring-[hsl(0_0%_0%)]',
  'bg-[color-mix(in_srgb,red,blue)]', '[color:#ff0000]', '[background:red]', '[--x:#fff]', 'bg-[linear-gradient(red,blue)]',
];
const ACCEPTED = [
  'bg-primary-600', 'text-on-primary', 'border-line', 'bg-danger-soft', 'hover:bg-primary-50', 'focus-visible:outline-primary-500',
  'text-primary-700/50', 'bg-surface/80', 'ring-primary-100', 'btn-primary', 'badge-neutral', 'text-ink', 'bg-canvas', 'text-muted',
  'bg-transparent', 'text-current', 'fill-current', 'border-transparent', 'flex', 'gap-2', 'md:w-64', 'w-[min(28rem,calc(100vw-2rem))]',
  'bg-[var(--color-primary-600)]', 'bg-[color:var(--color-primary-600)]', 'text-[length:var(--x)]', 'border-[3px]', 'text-[1.2rem]',
  'bg-dialog-backdrop', 'backdrop:bg-dialog-backdrop', 'dark:bg-surface', 'text-neutral', 'bg-red', 'redbg-100', 'sr-only',
];

test('every rejected class form is a raw colour, in every position', () => {
  for (const token of REJECTED) assert.ok(rawColourReason(token), `expected ${token} to be rejected`);
});

test('semantic token and layout classes are accepted; primary and neutral names are not palette utilities', () => {
  for (const token of ACCEPTED) assert.equal(rawColourReason(token), null, `expected ${token} to be accepted`);
});

test('violations are found in attributes, constants, conditionals, host and bindings with line and column', () => {
  const src = [
    "import { Component } from '@angular/core';", // 1
    "const A = 'rounded bg-red-500 px-2';", // 2
    "const B = cond ? 'hover:bg-blue-500' : 'text-ink';", // 3
    "@Component({ host: { class: 'flex dark:text-white' }, template: `", // 4
    '  <p class="p-2 backdrop:bg-black/40">x</p>', // 5
    '  <p [class.bg-green-600]="on" [class]="on ? \'border-[#fff]\' : \'border-line\'">y</p>', // 6
    '  <p style="color: red">z</p>', // 7
    '` }) class X {}',
  ].join('\n');
  const found = scanText(src, 'ts').filter((f) => f.code === 'COL001' || f.code === 'COL002');
  const at = found.map((f) => `${f.line}:${f.code}`);
  assert.deepEqual(at, ['2:COL001', '3:COL001', '4:COL001', '5:COL001', '6:COL001', '6:COL001', '7:COL002']);
  assert.equal(found[0].column, 20, 'column points at the token');
  assert.ok(found[4].message.includes('bg-green-600'));
});

test('inline colour styles, literal colour attributes and script-set colours are rejected', () => {
  const cases = {
    '<p style="background-color: #fff">': 'COL002',
    "<p style='color:red'>": 'COL002',
    '<p [style.color]="c">': 'COL002',
    '<p [style.background-color]="c">': 'COL002',
    "<p [ngStyle]=\"{ color: 'red' }\">": 'COL002',
    'el.style.color = x;': 'COL002',
    "el.style.setProperty('color', x);": 'COL002',
    '<svg><path fill="#fff" /></svg>': 'COL003',
    '<svg stroke="rgb(1,2,3)">': 'COL003',
    '<svg fill="red">': 'COL003',
  };
  for (const [text, code] of Object.entries(cases)) {
    assert.deepEqual(scanText(text, 'ts').map((f) => f.code), [code], text);
  }
  for (const ok of ['<svg fill="none" stroke="currentColor">', '<p style="width: 3rem">', '<p [style.width.px]="w">', '<svg fill="url(#a)">']) {
    assert.deepEqual(scanText(ok, 'ts'), [], ok);
  }
});

test('component css rejects literal colours and any @apply, accepts token references', () => {
  const css = ['a { color: var(--color-ink); }', 'b { color: #fff; }', 'c { background: rgb(1 2 3); }', 'd { border-color: red; }', 'e { @apply px-2; }', 'f { width: 3rem; border: 1px solid var(--color-line); }'].join('\n');
  const found = scanText(css, 'css');
  assert.deepEqual(found.map((f) => `${f.line}:${f.code}`), ['2:COL003', '3:COL003', '4:COL003', '5:COL004']);
});

test('component-local @apply is rejected in ts and html', () => {
  assert.deepEqual(scanText("styles: [`.a { @apply px-2; }`]", 'ts').map((f) => f.code), ['COL004']);
  assert.deepEqual(scanText('<style>.a { @apply px-2; }</style>', 'html').map((f) => f.code), ['COL004']);
});

test('tree scan names file, line and column and stops (exit 1) for a violating tree', () => {
  const [root, cleanup] = tree({
    'ok.ts': "export const A = 'flex gap-2 md:w-64 btn btn-primary';\n",
    'nested/bad.ts': "const x = 1;\nconst y = 'hover:bg-blue-500 text-ink';\n",
    'nested/page.html': '<p class="p-2">a</p>\n<p class="dark:text-white">b</p>\n',
    'nested/styles.css': '.a {\n  color: #123456;\n}\n',
  });
  try {
    const r = run(['--root', root]);
    assert.equal(r.status, 1);
    const lines = r.stderr.trim().split('\n');
    assert.ok(lines.some((l) => /nested\/bad\.ts:2:12: error COL001: raw colour 'hover:bg-blue-500'/.test(l)), r.stderr);
    assert.ok(lines.some((l) => /nested\/page\.html:2:11: error COL001: raw colour 'dark:text-white'/.test(l)), r.stderr);
    assert.ok(lines.some((l) => /nested\/styles\.css:2:\d+: error COL003/.test(l)), r.stderr);
    assert.ok(!r.stderr.includes('ok.ts'));
    assert.match(lines.at(-1), /3 violation\(s\) in 3 file\(s\); build stopped before Angular compilation/);
  } finally {
    cleanup();
  }
});

test('clean temporary tree passes and --files scopes the scan', () => {
  const [root, cleanup] = tree({ 'a.ts': "const A = 'flex gap-2 btn';\n", 'b.ts': "const B = 'bg-red-500';\n" });
  try {
    assert.equal(run(['--root', root, '--files', path.join(root, 'a.ts')]).status, 0);
    assert.equal(run(['--files', path.join(root, 'b.ts')]).status, 1);
    assert.equal(run(['--root', root]).status, 1);
  } finally {
    cleanup();
  }
});

test('usage errors exit 2', () => {
  assert.equal(run(['--nope']).status, 2);
  assert.equal(run(['--root']).status, 2);
  assert.equal(run(['--files']).status, 2);
  assert.equal(run(['--root', path.join(os.tmpdir(), 'karu-does-not-exist-xyz')]).status, 2);
  const out = [];
  assert.equal(main(['--bogus'], { out: (s) => out.push(s), err: (s) => out.push(s) }), 2);
  assert.match(out[0], /unknown argument/);
});

test('the build script runs the guard before Angular compilation and a violation prevents ng build', () => {
  const pkg = JSON.parse(fs.readFileSync(path.join(webRoot, 'package.json'), 'utf8'));
  assert.equal(pkg.scripts.build, 'node scripts/check-template-colours.mjs && ng build');
  assert.deepEqual(Object.keys(pkg.scripts), ['ng', 'start', 'build', 'watch']);
  assert.equal(pkg.dependencies['tailwindcss'], undefined);
  assert.equal(pkg.devDependencies['tailwindcss'], '~4.3.0');
  assert.equal(pkg.devDependencies['@tailwindcss/postcss'], '~4.3.0');
  const [root, cleanup] = tree({ 'x.ts': "const A = 'backdrop:bg-black/40';\n" });
  try {
    // The same `&&` chain as the build script, with a stand-in for ng build that would print ANGULAR_RAN.
    const chain = pkg.scripts.build
      .replace('node scripts/check-template-colours.mjs', `"${process.execPath}" "${script}" --root "${root}"`)
      .replace('ng build', `"${process.execPath}" -e "console.log('ANGULAR_RAN')"`);
    const r = spawnSync('sh', ['-c', chain], { encoding: 'utf8' });
    assert.notEqual(r.status, 0);
    assert.ok(!r.stdout.includes('ANGULAR_RAN'));
    assert.match(r.stderr, /x\.ts:1:\d+: error COL001: raw colour 'backdrop:bg-black\/40'/);
  } finally {
    cleanup();
  }
});

test('the real renderer sources are free of raw colours and local @apply', () => {
  const r = run([], { cwd: webRoot });
  assert.equal(r.status, 0, r.stderr);
  assert.match(r.stdout, /source file\(s\) clean/);
});

// ---- review G1-B: every css declaration of external and inline styles, host and bound styles -------------
const codesOf = (text, kind = 'ts') => scanText(text, kind).map((f) => f.code);
test('raw literal fallbacks inside var remain colours rather than bypassing the guard', () => {
  for (const value of ['red', '#fff', 'rgb(1 2 3)']) {
    assert.ok(scanText(`a { color: var(--color-ink, ${value}); }`, 'css').some((d) => d.code === 'COL003'), value);
  }
  assert.ok(rawColourReason('text-[color:var(--color-ink,#fff)]'));
  assert.deepEqual(scanText('a { color: var(--color-ink, var(--color-muted)); }', 'css'), []);
});
const NEGATIVES = {
  'inline style border shorthand with a raw colour': ['<p style="border: 1px solid red">x</p>', 'html', 'COL002'],
  'inline style box-shadow with a named colour': ['<p style="box-shadow:0 0 2px black">x</p>', 'html', 'COL002'],
  'second declaration of an inline style': ['<p style="width: 1rem; color: Red">x</p>', 'html', 'COL002'],
  'bound style.border with a raw colour': ["<p [style.border]=\"'1px solid red'\">x</p>", 'html', 'COL002'],
  'bound style.box-shadow with a raw colour': ["<p [style.box-shadow]=\"'0 0 2px black'\">x</p>", 'html', 'COL002'],
  'style object binding with a raw border': ["<p [ngStyle]=\"{ border: '1px solid red' }\">x</p>", 'html', 'COL002'],
  'style string binding': ["<p [style]=\"'width: 1rem; color: red'\">x</p>", 'html', 'COL002'],
  'host style string': ["@Component({ host: { style: 'color:red' } }) class A {}", 'ts', 'COL002'],
  'host quoted style key': ['@Component({ host: { "style": "background: #fff" } }) class A {}', 'ts', 'COL002'],
  'host [style.border] binding': ['@Component({ host: { \'[style.border]\': "\'1px solid red\'" } }) class A {}', 'ts', 'COL002'],
  'host [style.color] binding': ["@Component({ host: { '[style.color]': 'c()' } }) class A {}", 'ts', 'COL002'],
  'component css border shorthand': ['a { border: 1px solid red; }', 'css', 'COL003'],
  'component css named colour after another property on the same line': ['a { width: 1rem; color: Red; }', 'css', 'COL003'],
  'component css box-shadow': ['a { box-shadow: 0 0 2px black; }', 'css', 'COL003'],
  'component css second declaration on a line': ['a { color: var(--color-ink); background: red; }', 'css', 'COL003'],
  'component css hex in a custom property': ['a { --x: #fff; }', 'css', 'COL003'],
  'inline styles string with two declarations on one line': ['@Component({ styles: [`.x{color:#fff;background:red}`] }) class A {}', 'ts', 'COL003'],
  'inline styles plain string': ["@Component({ styles: '.x { border-bottom: 2px dashed tomato }' }) class A {}", 'ts', 'COL003'],
  'inline styles second array entry': ["@Component({ styles: ['.a { width: 1px }', `.b { outline: 1px solid blue }`] }) class A {}", 'ts', 'COL003'],
  'style block in a template': ['<style>.x { color: rgb(1 2 3) }</style><p>x</p>', 'html', 'COL003'],
};
for (const [name, [text, kind, code]] of Object.entries(NEGATIVES)) {
  test(`G1-B negative: ${name}`, () => {
    const found = codesOf(text, kind);
    assert.ok(found.includes(code), `${text} -> ${found}`);
  });
}

test('G1-B: inline css findings carry file:line:col of the declaration', () => {
  const [root, cleanup] = tree({
    'c.ts': "import { Component } from '@angular/core';\n@Component({\n  styles: [`\n    .x { width: 1rem; }\n    .y{color:#fff;background:red}\n  `],\n  host: { style: 'color:red' },\n})\nclass C {}\n",
  });
  try {
    const r = run(['--root', root]);
    assert.equal(r.status, 1);
    const lines = r.stderr.trim().split('\n');
    assert.ok(lines.some((l) => /c\.ts:5:8: error COL003: literal colour in component css 'color:#fff'/.test(l)), r.stderr);
    assert.ok(lines.some((l) => /c\.ts:5:19: error COL003: literal colour in component css 'background:red'/.test(l)), r.stderr);
    assert.ok(lines.some((l) => /c\.ts:7:\d+: error COL002: host inline colour style 'color:red'/.test(l)), r.stderr);
  } finally {
    cleanup();
  }
});

test('G1-B positives: semantic var colours, layout-only inline styles and token colours stay clean', () => {
  const clean = [
    ['<p style="color: var(--color-ink); border: 1px solid var(--color-line)">x</p>', 'html'],
    ['<p style="width: 3rem; margin: 0 auto; display:flex; border: none">x</p>', 'html'],
    ['<p style="background: transparent; box-shadow: none; outline: 0">x</p>', 'html'],
    ["<p [style.border]=\"'1px solid var(--color-line)'\" [style.width.px]=\"w\" [style.color]=\"'var(--color-ink)'\">x</p>", 'html'],
    ["<p [ngStyle]=\"{ width: '3rem', color: 'var(--color-ink)' }\">x</p>", 'html'],
    ["@Component({ host: { style: 'display:block; box-shadow: 0 0 2px var(--color-line)', '[style.border]': \"'1px solid var(--color-line)'\" } }) class A {}", 'ts'],
    ['@Component({ styles: [`.x{color:var(--color-ink);background:var(--color-surface);border:1px solid currentColor}`] }) class A {}', 'ts'],
    ["@Component({ styles: '.x { width: 1rem; font-family: cursive; content: \"red\"; }' }) class A {}", 'ts'],
    ['a { border: 1px solid var(--color-line); box-shadow: 0 0 2px color-mix(in srgb, var(--color-ink) 20%, transparent); background: url(x.svg) no-repeat; }', 'css'],
    ['a:hover { color: var(--color-ink); }\n@media (min-width: 40rem) { a { width: 2rem; } }', 'css'],
  ];
  for (const [text, kind] of clean) assert.deepEqual(scanText(text, kind), [], text);
});
