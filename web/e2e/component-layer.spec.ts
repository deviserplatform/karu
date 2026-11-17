import { type Page, expect, test } from '@playwright/test';
import {
  FOCUS_INDICATOR, type Mode, type PairSpec, type Rgba, expectFocusIndicator, expectPairs, relativeLuminance, contrastRatio, resolveColour, setMode, tokenColour,
} from './contrast-helpers';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

/** The vocabulary is the single contract of scripts/check-component-classes.mjs (an ES module; Playwright loads specs as CJS). */
async function requiredClasses(): Promise<string[]> {
  const load = new Function('url', 'return import(url)') as (url: string) => Promise<{ REQUIRED_CLASSES: string[] }>;
  return (await load(pathToFileURL(path.resolve(__dirname, '..', 'scripts', 'check-component-classes.mjs')).href)).REQUIRED_CLASSES;
}

/**
 * Global token and component layer (add-backoffice-shell group 1). The specimens below are a fixture DOM served from
 * a throw-away in-test route that only links the production stylesheet: no production route or template is added. The
 * matrix measures real computed colours (OKLCH resolved through a canvas) in both modes against the surface actually
 * behind each text, not token presence.
 */

const SPECIMEN_PATH = '/__karu-component-layer-specimen';

const SPECIMEN = `
<main class="renderer-shell" data-spec="canvas" style="padding:16px">
  <p data-spec="canvas-ink">Text on the canvas</p>
  <p class="text-subtle" data-spec="canvas-muted">Muted text on the canvas</p>
  <p class="text-label" data-spec="canvas-label">Label text on the canvas</p>
  <a href="#x" class="text-link" data-spec="canvas-link">Link on the canvas</a>
  <h1 class="page-heading" data-spec="canvas-heading">Heading on the canvas</h1>

  <section class="card" data-spec="card" style="padding:12px">
    <h2 class="section-heading" data-spec="card-heading">Section</h2>
    <p data-spec="card-ink">Text on a card</p>
    <p class="text-subtle" data-spec="card-muted">Muted text on a card</p>
    <p class="text-label" data-spec="card-label">Label on a card</p>
    <a href="#x" class="text-link" data-spec="card-link">Link on a card</a>
    <label class="field-label" data-spec="card-field-label" for="f1">Field label <span class="field-required" data-spec="field-required">*</span></label>
    <input id="f1" class="input" data-spec="input" placeholder="Placeholder text" value="Typed value" />
    <input id="f1b" class="input" data-spec="input-placeholder" placeholder="Placeholder text" />
    <input class="input input-sm" data-spec="input-sm" value="Small" />
    <input class="input" data-spec="input-invalid" aria-invalid="true" value="Invalid" />
    <input class="input" data-spec="input-disabled" disabled value="Disabled" />
    <select class="select" data-spec="select"><option>Option</option></select>
    <input type="checkbox" class="checkbox" data-spec="checkbox" />
    <p class="field-error" data-spec="field-error" role="alert">This value is required</p>
    <span class="numeric-value" data-spec="numeric">1,234.50</span>
    <p class="empty-state" data-spec="empty-state">No records yet</p>
    <p class="alert-error" data-spec="alert-error" role="alert">Something failed</p>
    <p class="alert-success" data-spec="alert-success" role="status">Saved</p>
    <div class="toolbar" data-spec="toolbar">
      <button class="btn btn-primary" data-spec="btn-primary">Primary</button>
      <button class="btn btn-secondary" data-spec="btn-secondary">Secondary</button>
      <button class="btn btn-danger" data-spec="btn-danger">Danger</button>
      <button class="btn btn-ghost" data-spec="btn-ghost">Ghost</button>
      <button class="btn btn-ghost btn-icon" data-spec="btn-icon" aria-label="Icon">&#9776;</button>
      <button class="btn btn-secondary btn-sm" data-spec="btn-sm">Small</button>
      <button class="btn btn-primary" data-spec="btn-disabled" disabled>Disabled</button>
    </div>
    <div class="toolbar">
      <span class="badge badge-primary" data-spec="badge-primary">Pending</span>
      <span class="badge badge-neutral" data-spec="badge-neutral">Waiting</span>
      <span class="badge badge-danger" data-spec="badge-danger">Rejected</span>
      <span class="badge badge-success" data-spec="badge-success">Approved</span>
      <span class="badge badge-warning" data-spec="badge-warning">Attention</span>
      <span class="chip" data-spec="chip">Filter chip <button class="chip-remove" data-spec="chip-remove" aria-label="Remove">&times;</button></span>
      <a href="#x" class="view-link" data-spec="view-link">View</a>
      <a href="#x" class="view-link view-link-current" data-spec="view-link-current" aria-current="page">Current view</a>
      <span class="progress-step" data-spec="progress-step">Draft</span>
      <span class="progress-step progress-step-current" data-spec="progress-step-current">Active</span>
      <span class="progress-step progress-step-done" data-spec="progress-step-done">Done</span>
    </div>
    <table class="data-table" data-spec="table">
      <thead><tr><th data-spec="th">Name <button data-spec="th-button" type="button">sort</button></th><th class="numeric-value">Price</th></tr></thead>
      <tbody><tr data-spec="row"><td data-spec="td">Widget</td><td class="numeric-value">9.50</td></tr></tbody>
    </table>
    <dialog open class="dialog" data-spec="dialog" style="position:static"><p style="padding:12px" data-spec="dialog-text">Dialog text</p></dialog>
  </section>

  <aside class="panel" data-spec="panel" style="padding:12px">
    <p class="nav-heading" data-spec="nav-heading">Catalogue</p>
    <a href="#x" class="nav-item" data-spec="nav-item" style="display:block">Products</a>
    <a href="#x" class="nav-item nav-item-active" data-spec="nav-item-active" aria-current="page" style="display:block">Draft products</a>
    <p data-spec="panel-ink">Text in the panel</p>
    <p class="text-subtle" data-spec="panel-muted">Muted text in the panel</p>
    <a href="#x" class="text-link" data-spec="panel-link">Link in the panel</a>
    <button class="btn btn-ghost btn-icon" data-spec="panel-collapse" aria-label="Collapse">&laquo;</button>
  </aside>

  <nav class="activity-bar" data-spec="activity-bar" style="padding:12px;display:flex;gap:8px;align-items:center">
    <button class="activity-item" data-spec="activity-item" style="padding:8px" aria-pressed="false">C</button>
    <button class="activity-item" data-spec="activity-item-pressed" style="padding:8px" aria-pressed="true">P</button>
    <span class="count-badge" data-spec="count-badge">3</span>
  </nav>

  <div class="title-row" data-spec="title-row" style="padding:8px">Karu / Products</div>
  <footer class="status-bar" data-spec="status-bar" style="padding:8px">model 3f9c2a1 &middot; Manager, Sales</footer>

  <div class="menu" data-spec="menu" role="menu" style="width:16rem">
    <p class="menu-heading" data-spec="menu-heading" style="padding:4px 12px">Mode</p>
    <button class="menu-item" role="menuitemradio" aria-checked="false" data-spec="menu-item" style="display:block">Light</button>
    <button class="menu-item" role="menuitemradio" aria-checked="true" data-spec="menu-item-checked" style="display:block">Dark</button>
    <button class="menu-item" role="menuitem" data-spec="menu-item-hover" style="display:block"><span class="text-subtle" data-spec="menu-hover-muted">Muted on hover</span> <a href="#x" class="text-link" data-spec="menu-hover-link">link</a></button>
  </div>
  <ul class="lookup-options" data-spec="lookup" role="listbox" style="width:16rem">
    <li class="lookup-option" role="option" aria-selected="false" data-spec="lookup-option" tabindex="-1">Acme</li>
    <li class="lookup-option" role="option" aria-selected="true" data-spec="lookup-option-selected" tabindex="-1">Globex</li>
  </ul>
</main>
`;

async function stylesheetHref(page: Page): Promise<string> {
  const index = await (await page.request.get('/')).text();
  const m = /href="(styles-[^"]+\.css)"/.exec(index);
  expect(m, 'index.html links the production stylesheet').not.toBeNull();
  return '/' + m![1];
}

async function openSpecimen(page: Page, mode: Mode): Promise<string> {
  const href = await stylesheetHref(page);
  await page.route('**' + SPECIMEN_PATH, (route) =>
    route.fulfill({ contentType: 'text/html', body: `<!doctype html><html lang="en"><head><meta charset="utf-8"><link rel="stylesheet" href="${href}"></head><body>${SPECIMEN}</body></html>` }));
  await page.goto(SPECIMEN_PATH);
  await page.waitForFunction(() => getComputedStyle(document.querySelector('[data-spec=card]')!).borderTopWidth === '1px');
  await setMode(page, mode);
  return href;
}

const s = (name: string) => `[data-spec="${name}"]`;
const pair = (name: string, spec: string, extra: Partial<PairSpec> = {}): PairSpec => ({ name, selector: s(spec), ...extra });

/** Every rendered text/background pair of the default theme (D10); hover pairs run where the device can hover. */
const TEXT_PAIRS: PairSpec[] = [
  pair('ink on canvas', 'canvas-ink'), pair('muted on canvas', 'canvas-muted'), pair('label on canvas', 'canvas-label'), pair('link on canvas', 'canvas-link'),
  pair('heading on canvas', 'canvas-heading'),
  pair('heading on surface', 'card-heading'), pair('ink on surface', 'card-ink'), pair('muted on surface', 'card-muted'), pair('label on surface', 'card-label'),
  pair('link on surface', 'card-link'), pair('field label on surface', 'card-field-label'), pair('required marker', 'field-required'), pair('field error on surface', 'field-error'),
  pair('numeric value', 'numeric'), pair('empty state', 'empty-state'),
  pair('input text', 'input'), pair('input placeholder', 'input-placeholder', { placeholder: true }), pair('small input text', 'input-sm'), pair('invalid input text', 'input-invalid'),
  pair('select text', 'select'),
  pair('alert-error', 'alert-error'), pair('alert-success', 'alert-success'),
  pair('btn-primary', 'btn-primary'), pair('btn-secondary', 'btn-secondary'), pair('btn-danger', 'btn-danger'), pair('btn-ghost', 'btn-ghost'), pair('btn-icon', 'btn-icon'), pair('btn-sm', 'btn-sm'),
  pair('badge-primary', 'badge-primary'), pair('badge-neutral', 'badge-neutral'), pair('badge-danger', 'badge-danger'), pair('badge-success', 'badge-success'), pair('badge-warning', 'badge-warning'),
  pair('chip', 'chip'), pair('chip-remove', 'chip-remove'), pair('view-link', 'view-link'), pair('view-link-current', 'view-link-current'),
  pair('progress-step', 'progress-step'), pair('progress-step-current', 'progress-step-current'), pair('progress-step-done', 'progress-step-done'),
  pair('table header', 'th'), pair('table sort button', 'th-button'), pair('table cell', 'td'), pair('dialog text', 'dialog-text'),
  pair('nav heading on sidebar', 'nav-heading'), pair('nav-item on sidebar', 'nav-item'), pair('nav-item-active', 'nav-item-active'), pair('ink on sidebar', 'panel-ink'),
  pair('muted on sidebar', 'panel-muted'), pair('link on sidebar', 'panel-link'), pair('sidebar collapse button', 'panel-collapse'),
  pair('activity-item', 'activity-item'), pair('activity-item pressed', 'activity-item-pressed'), pair('count-badge', 'count-badge'),
  pair('title row', 'title-row'), pair('status bar', 'status-bar'),
  pair('menu heading', 'menu-heading'), pair('menu-item', 'menu-item'), pair('menu-item checked', 'menu-item-checked'), pair('lookup option', 'lookup-option'),
  pair('lookup option selected', 'lookup-option-selected'),
  // hover pairs
  pair('ink on hover (menu-item)', 'menu-item', { hover: true }), pair('muted on hover', 'menu-hover-muted', { hover: true }), pair('link on hover', 'menu-hover-link', { hover: true }),
  pair('nav-item hover', 'nav-item', { hover: true }), pair('table cell on row hover', 'td', { hover: true }), pair('lookup option hover', 'lookup-option', { hover: true }),
  pair('btn-secondary hover', 'btn-secondary', { hover: true }), pair('btn-ghost hover', 'btn-ghost', { hover: true }), pair('btn-primary hover', 'btn-primary', { hover: true }),
  pair('activity-item hover', 'activity-item', { hover: true }), pair('view-link hover', 'view-link', { hover: true }),
  pair('chip-remove hover', 'chip-remove', { hover: true }),
];

/** Elements that take keyboard focus, with their adjoining colour measured by the helper. */
const FOCUS_TARGETS = [
  'btn-primary', 'btn-secondary', 'btn-danger', 'btn-ghost', 'btn-icon', 'input', 'input-invalid', 'select', 'checkbox', 'card-link', 'canvas-link', 'panel-link',
  'nav-item', 'nav-item-active', 'menu-item', 'menu-item-checked', 'lookup-option', 'view-link', 'view-link-current', 'chip-remove', 'th-button', 'panel-collapse',
  'activity-item', 'activity-item-pressed',
];

const TOKENS = [
  'primary-50', 'primary-100', 'primary-500', 'primary-600', 'primary-700', 'primary-hover', 'on-primary', 'surface', 'canvas', 'ink', 'muted', 'line', 'link', 'hover', 'focus',
  'sidebar', 'activity', 'on-activity', 'dialog-backdrop', 'danger', 'danger-soft', 'on-danger', 'success', 'success-soft', 'on-success', 'warning', 'warning-soft', 'on-warning',
].map((n) => `--color-${n}`);

const near = (a: Rgba, b: Rgba, tol = 1.5) => Math.abs(a.r - b.r) <= tol && Math.abs(a.g - b.g) <= tol && Math.abs(a.b - b.b) <= tol && Math.abs(a.a - b.a) <= 0.02;
const bgOf = (page: Page, spec: string) => page.locator(s(spec)).evaluate((e) => getComputedStyle(e).backgroundColor).then((c) => resolveColour(page, c));
const fgOf = (page: Page, spec: string) => page.locator(s(spec)).evaluate((e) => getComputedStyle(e).color).then((c) => resolveColour(page, c));

for (const mode of ['light', 'dark'] as const) {
  test.describe(`${mode} mode`, () => {
    test.beforeEach(async ({ page }) => {
      await openSpecimen(page, mode);
    });

    test('color-scheme and every colour token resolve for the mode', async ({ page }) => {
      expect(await page.evaluate(() => getComputedStyle(document.documentElement).colorScheme)).toBe(mode);
      for (const name of TOKENS) {
        const value = await page.evaluate((n) => getComputedStyle(document.documentElement).getPropertyValue(n).trim(), name);
        expect(value, `${name} in ${mode}`).not.toBe('');
        await resolveColour(page, value);
      }
      const canvas = await tokenColour(page, '--color-canvas');
      const html = await page.evaluate(() => getComputedStyle(document.documentElement).backgroundColor).then((c) => resolveColour(page, c));
      expect(near(canvas, html)).toBe(true);
      // The mode actually changes the surface: dark canvas is dark, light canvas is light.
      expect(relativeLuminance(canvas) < 0.2).toBe(mode === 'dark');
    });

    test('text/surface contrast matrix of controls, links, badges, errors, navigation and status meets WCAG AA', async ({ page }) => {
      const rows = await expectPairs(page, TEXT_PAIRS);
      expect(rows.length).toBeGreaterThanOrEqual(60);
      // The large heading also clears the stricter normal-text threshold, so no exemption is used.
    });

    test('focus indicators are visible against the adjoining colours', async ({ page }) => {
      for (const spec of FOCUS_TARGETS) {
        await expectFocusIndicator(page.locator(s(spec)), FOCUS_INDICATOR, `${mode} focus on ${spec}`);
      }
    });

    test('intent classes select the intended token backgrounds', async ({ page }) => {
      const expectColours: [string, 'bg' | 'fg', string][] = [
        ['btn-primary', 'bg', '--color-primary-600'], ['btn-primary', 'fg', '--color-on-primary'],
        ['btn-secondary', 'bg', '--color-surface'], ['btn-secondary', 'fg', '--color-ink'],
        ['btn-danger', 'bg', '--color-danger'], ['btn-danger', 'fg', '--color-on-danger'],
        ['badge-primary', 'bg', '--color-primary-50'], ['badge-primary', 'fg', '--color-primary-700'],
        ['badge-neutral', 'bg', '--color-canvas'], ['badge-neutral', 'fg', '--color-muted'],
        ['badge-danger', 'bg', '--color-danger-soft'], ['badge-danger', 'fg', '--color-danger'],
        ['badge-success', 'bg', '--color-success-soft'], ['badge-success', 'fg', '--color-success'],
        ['badge-warning', 'bg', '--color-warning-soft'], ['badge-warning', 'fg', '--color-warning'],
        ['alert-error', 'bg', '--color-danger-soft'], ['alert-success', 'bg', '--color-success-soft'],
        ['nav-item-active', 'bg', '--color-primary-100'], ['nav-item-active', 'fg', '--color-primary-700'],
        ['panel', 'bg', '--color-sidebar'], ['activity-bar', 'bg', '--color-activity'], ['activity-item', 'fg', '--color-on-activity'],
        ['activity-item-pressed', 'bg', '--color-primary-600'], ['count-badge', 'bg', '--color-danger'], ['count-badge', 'fg', '--color-on-danger'],
        ['card', 'bg', '--color-surface'], ['status-bar', 'bg', '--color-surface'], ['status-bar', 'fg', '--color-muted'], ['canvas', 'bg', '--color-canvas'],
        ['progress-step-current', 'bg', '--color-primary-600'], ['dialog', 'bg', '--color-surface'],
      ];
      for (const [spec, kind, token] of expectColours) {
        const actual = kind === 'bg' ? await bgOf(page, spec) : await fgOf(page, spec);
        expect(near(actual, await tokenColour(page, token)), `${spec} ${kind} should be ${token}`).toBe(true);
      }
      // Ghost buttons are transparent, secondary has a visible border, neutral/secondary differ from primary.
      expect((await bgOf(page, 'btn-ghost')).a).toBe(0);
      expect(near(await bgOf(page, 'btn-primary'), await bgOf(page, 'btn-secondary'))).toBe(false);
      const sorted = (await page.locator(s('btn-disabled')).evaluate((e) => [getComputedStyle(e).cursor, getComputedStyle(e).opacity]));
      expect(sorted).toEqual(['not-allowed', '0.6']);
    });

    test('table, dialog and field states use the shared layer', async ({ page }) => {
      const th = await page.locator(s('th')).evaluate((e) => ({ border: getComputedStyle(e).borderBottomWidth, weight: getComputedStyle(e).fontWeight, align: getComputedStyle(e).textAlign }));
      expect(th).toEqual({ border: '1px', weight: '600', align: 'left' });
      expect(await page.locator('.numeric-value').first().evaluate((e) => getComputedStyle(e).fontVariantNumeric)).toContain('tabular-nums');
      expect(await page.locator(s('input-invalid')).evaluate((e) => getComputedStyle(e).borderTopColor)).toBe(await page.locator(s('btn-danger')).evaluate((e) => getComputedStyle(e).backgroundColor));
      expect(await page.locator(s('input-disabled')).evaluate((e) => getComputedStyle(e).cursor)).toBe('not-allowed');
      await page.locator(s('dialog')).evaluate((e) => (e as HTMLDialogElement).close());
      const backdrop = await page.evaluate(() => {
        const d = document.createElement('dialog');
        d.className = 'dialog';
        document.body.append(d);
        d.showModal();
        const c = getComputedStyle(d, '::backdrop').backgroundColor;
        d.close();
        d.remove();
        return c;
      });
      const resolved = await resolveColour(page, backdrop);
      const token = await tokenColour(page, '--color-dialog-backdrop');
      expect(near(resolved, token, 2), `backdrop ${backdrop} should be the dialog-backdrop token`).toBe(true);
      expect(resolved.a).toBeGreaterThan(0.3);
      expect(resolved.a).toBeLessThan(0.7);
    });

    test('an unlayered model theme beats the layered defaults in both modes', async ({ page }) => {
      await page.addStyleTag({ content: ':root { --color-primary-600: rgb(255 0 0); }\n[data-theme="dark"] { --color-primary-600: rgb(0 0 255); }' });
      const bg = await bgOf(page, 'btn-primary');
      expect(near(bg, mode === 'light' ? { r: 255, g: 0, b: 0, a: 1 } : { r: 0, g: 0, b: 255, a: 1 })).toBe(true);
      const ratio = contrastRatio(await fgOf(page, 'btn-primary'), bg);
      expect(ratio).toBeGreaterThan(1); // helper works on themed colours too (the sample theme group measures real pairs)
    });
  });
}

test('production stylesheet: layer order, static token emission, dark overrides and the required selectors', async ({ page }) => {
  const href = await stylesheetHref(page);
  const css = await (await page.request.get(href)).text();

  // Layer order and where the dark defaults live (design D2: layer theme, not unlayered).
  expect(css.indexOf('@layer theme,base,components,utilities;')).toBeGreaterThanOrEqual(0);
  const darkAt = css.indexOf('html[data-theme=dark]{--color-');
  expect(darkAt, 'dark overrides are emitted').toBeGreaterThan(0);
  const beforeDark = css.slice(0, darkAt);
  const openLayer = beforeDark.lastIndexOf('@layer theme{');
  const depthBetween = (beforeDark.slice(openLayer).match(/\{/g) ?? []).length - (beforeDark.slice(openLayer).match(/\}/g) ?? []).length;
  expect(depthBetween, 'the dark block is a direct child of one @layer theme').toBe(1);
  expect(css).toContain('color-scheme:dark');
  expect(css).toContain('color-scheme:light');

  // Every colour token of the static emission has a dark twin.
  const root = /:root,:host\{([^}]*)\}/.exec(css)![1];
  const light = new Set([...root.matchAll(/(--color-[\w-]+):/g)].map((m) => m[1]));
  const darkBlock = /html\[data-theme=dark\]\{([^}]*)\}/.exec(css)![1];
  const dark = new Set([...darkBlock.matchAll(/(--color-[\w-]+):/g)].map((m) => m[1]));
  for (const t of TOKENS) {
    expect(light.has(t), `${t} emitted in :root`).toBe(true);
    expect(dark.has(t), `${t} has a dark value`).toBe(true);
  }
  const onlyOneSide = [...light].filter((n) => !dark.has(n) && n.startsWith('--color-') && TOKENS.includes(n));
  expect(onlyOneSide).toEqual([]);
  // The default Tailwind palette must not leak into the emitted variables (source(none) + semantic tokens only).
  expect(css).not.toMatch(/--color-(red|blue|gray|green)-\d{2,3}:/);

  // Every vocabulary class is compiled exactly as a rule selector.
  for (const name of await requiredClasses()) {
    expect(new RegExp(`\\.${name.replace(/-/g, '\\-')}(?![\\w-])[^{]*\\{`).test(css), `.${name} is compiled`).toBe(true);
  }
});

test('token colours differ between modes except the deliberately shared on-primary', async ({ page }) => {
  await openSpecimen(page, 'light');
  const lightValues: Record<string, Rgba> = {};
  for (const t of TOKENS) lightValues[t] = await tokenColour(page, t);
  await setMode(page, 'dark');
  const same: string[] = [];
  for (const t of TOKENS) if (near(lightValues[t], await tokenColour(page, t), 0.5)) same.push(t);
  expect(same).toEqual(['--color-on-primary']);
});

test('the dark primary-700 stays a readable foreground and primary-hover stays a readable button surface', async ({ page }) => {
  await openSpecimen(page, 'dark');
  const p700 = await tokenColour(page, '--color-primary-700');
  const p100 = await tokenColour(page, '--color-primary-100');
  const hover = await tokenColour(page, '--color-primary-hover');
  const onPrimary = await tokenColour(page, '--color-on-primary');
  expect(contrastRatio(p700, p100)).toBeGreaterThanOrEqual(4.5);
  expect(contrastRatio(onPrimary, hover)).toBeGreaterThanOrEqual(4.5);
});
