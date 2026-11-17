// Light, dark and system mode (add-backoffice-shell D3, D9): the first-paint script, the service and picker, storage
// failures, the model stylesheet's place in the production document and its precedence over the built-in tokens.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectFocusIndicator, expectTextContrast } from './contrast-helpers';
import { mockApi, mockSession, mockTheme, product, test } from './fixtures';
import { closePanel, openGroup } from './navigation-helpers';

const KEY = 'karu.theme';
const html = (page: Page) =>
  page.evaluate(() => ({
    theme: document.documentElement.dataset['theme'] ?? null,
    scheme: document.documentElement.style.colorScheme,
    computed: getComputedStyle(document.documentElement).colorScheme,
  }));
const stored = (page: Page) => page.evaluate((k) => localStorage.getItem(k), KEY);
const pickMode = async (page: Page, mode: 'light' | 'dark' | 'system') => {
  await page.getByTestId('theme-toggle').click();
  await page.getByTestId(`theme-${mode}`).click();
};
const boot = async (page: Page, o: { user?: string | null } = {}) => {
  await mockApi(page, [product(1, 'Alpha')]);
  if (o.user !== undefined) await mockSession(page, { user: o.user });
  await page.goto('/catalogue/product');
  await expect(page.getByTestId('activity-bar')).toBeVisible();
};
/** Holds back every script of the renderer bundle, so the document is as it is before Angular boots. */
const delayBundles = (page: Page, ms = 1500) =>
  page.route(/\/(main|chunk|polyfills)[^/]*\.js(\?.*)?$/, async (route) => {
    await new Promise((resolve) => setTimeout(resolve, ms));
    await route.fallback();
  });

test.describe('first paint', () => {
  for (const [os, stored_, expected] of [
    ['dark', null, 'dark'],
    ['light', null, 'light'],
    ['dark', 'light', 'light'],
    ['light', 'dark', 'dark'],
    ['dark', 'system', 'dark'],
    ['dark', 'purple', 'dark'],
    ['light', 'purple', 'light'],
  ] as const) {
    test(`OS ${os}, stored ${stored_ ?? 'nothing'}: ${expected} before Angular boots`, async ({ page }) => {
      await page.emulateMedia({ colorScheme: os });
      if (stored_ !== null) await page.addInitScript(([k, v]) => localStorage.setItem(k, v), [KEY, stored_]);
      await mockApi(page, [product(1, 'Alpha')]);
      await delayBundles(page);
      await page.goto('/catalogue/product', { waitUntil: 'commit' });
      await page.waitForFunction(() => document.documentElement.dataset['theme']);
      // The bundles are still held back: nothing of the app exists yet, but the mode and color-scheme do.
      expect(await page.evaluate(() => document.querySelector('app-root')?.children.length ?? -1)).toBe(0);
      const before = await html(page);
      expect(before).toEqual({ theme: expected, scheme: expected, computed: expected });
      await expect(page.getByTestId('activity-bar')).toBeVisible();
      expect(await html(page)).toEqual(before);
    });
  }

  test('the bootstrap script is in the head before any stylesheet', async ({ page }) => {
    await boot(page);
    const order = await page.evaluate(() => {
      const kids = Array.from(document.head.children).map((e) =>
        e.tagName === 'SCRIPT' && !e.hasAttribute('src') ? 'inline-script' : e.tagName === 'STYLE' ? 'style' : e.tagName === 'LINK' && /stylesheet/.test(e.getAttribute('rel') ?? '') ? 'stylesheet' : e.tagName.toLowerCase(),
      );
      return { firstSheet: kids.findIndex((k) => k === 'stylesheet' || k === 'style'), script: kids.indexOf('inline-script') };
    });
    expect(order.script).toBeGreaterThanOrEqual(0);
    expect(order.script).toBeLessThan(order.firstSheet);
  });

  test('Angular keeps the bootstrap preference when storage becomes unreadable after first paint', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.addInitScript((key) => {
      const original = Storage.prototype.getItem;
      let reads = 0;
      Storage.prototype.getItem = function (name: string) {
        if (name !== key) return original.call(this, name);
        if (++reads === 1) return 'light';
        throw new DOMException('storage became unavailable', 'SecurityError');
      };
    }, KEY);
    await mockApi(page, [product(1, 'Alpha')]);
    await delayBundles(page);
    await page.goto('/catalogue/product', { waitUntil: 'commit' });
    await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');
    expect(await page.evaluate(() => document.querySelector('app-root')?.children.length ?? -1)).toBe(0);
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    expect(await html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-light')).toHaveAttribute('aria-checked', 'true');
  });
});

test.describe('picker and service', () => {
  test('System by default follows the OS live; the choice is not stored', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await boot(page);
    expect(await html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-options').getByRole('menuitemradio')).toHaveCount(3);
    await expect(page.getByTestId('theme-system')).toHaveAttribute('aria-checked', 'true');
    await expect(page.getByTestId('theme-light')).toHaveAttribute('aria-checked', 'false');
    await expect(page.getByTestId('theme-dark')).toHaveAttribute('aria-checked', 'false');
    expect(await stored(page)).toBeNull();
    await page.emulateMedia({ colorScheme: 'dark' });
    await expect.poll(() => html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await page.emulateMedia({ colorScheme: 'light' });
    await expect.poll(() => html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
  });

  test('an explicit choice persists the preference, survives a reload, ignores the OS, and system returns', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await boot(page);
    await pickMode(page, 'dark');
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    expect(await stored(page)).toBe('dark');
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-dark')).toHaveAttribute('aria-checked', 'true');
    await expect(page.getByTestId('theme-system')).toHaveAttribute('aria-checked', 'false');
    await page.keyboard.press('Escape');
    // Explicit modes ignore OS changes.
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.emulateMedia({ colorScheme: 'light' });
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });

    await page.reload();
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-dark')).toHaveAttribute('aria-checked', 'true');
    await page.keyboard.press('Escape');

    await pickMode(page, 'light');
    await page.emulateMedia({ colorScheme: 'dark' });
    expect(await html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
    expect(await stored(page)).toBe('light');

    // Back to System: the OS decides again, and the preference stored is `system`, not the resolved mode.
    await pickMode(page, 'system');
    expect(await stored(page)).toBe('system');
    await expect.poll(() => html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await page.emulateMedia({ colorScheme: 'light' });
    await expect.poll(() => html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
    await page.reload();
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-system')).toHaveAttribute('aria-checked', 'true');
  });

  test('a bad stored value means System', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.addInitScript((k) => localStorage.setItem(k, 'sepia'), KEY);
    await boot(page);
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-system')).toHaveAttribute('aria-checked', 'true');
    await page.emulateMedia({ colorScheme: 'light' });
    await expect.poll(() => html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
  });

  test('reads and writes that throw: the app boots, a choice works for the page lifetime only', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await page.addInitScript(() => {
      const fail = () => {
        throw new DOMException('denied', 'SecurityError');
      };
      Storage.prototype.getItem = fail;
      Storage.prototype.setItem = fail;
    });
    await boot(page);
    expect(await html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
    await pickMode(page, 'dark');
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-dark')).toHaveAttribute('aria-checked', 'true');
    await page.keyboard.press('Escape');
    await page.emulateMedia({ colorScheme: 'light' });
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await page.reload();
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    expect(await html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
  });

  test('a localStorage that throws on access is tolerated before boot and after', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.addInitScript(() => {
      Object.defineProperty(window, 'localStorage', {
        get() {
          throw new DOMException('denied', 'SecurityError');
        },
      });
    });
    await boot(page);
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await pickMode(page, 'light');
    expect(await html(page)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
  });

  test('the picker is available on the sign-in page and on a load error', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await mockApi(page, []);
    await mockSession(page, { user: null });
    await page.goto('/');
    await expect(page.getByTestId('sign-in-page')).toBeVisible();
    await pickMode(page, 'dark');
    expect(await html(page)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    expect(await stored(page)).toBe('dark');

    const failing = await page.context().newPage();
    await failing.emulateMedia({ colorScheme: 'light' });
    await mockApi(failing, [], { metadataStatus: 500 });
    await failing.goto('/');
    await expect(failing.getByTestId('load-error')).toBeVisible();
    expect(await html(failing)).toEqual({ theme: 'dark', scheme: 'dark', computed: 'dark' });
    await pickMode(failing, 'light');
    expect(await html(failing)).toEqual({ theme: 'light', scheme: 'light', computed: 'light' });
  });

  test('the toggle shows the chosen preference and has an explicit name', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await boot(page);
    const glyph = () => page.getByTestId('theme-toggle').locator('svg').innerHTML();
    const system = await glyph();
    await pickMode(page, 'dark');
    await expect.poll(glyph).not.toBe(system);
    const dark = await glyph();
    await pickMode(page, 'light');
    await expect.poll(glyph).not.toBe(dark);
    const light = await glyph();
    expect(new Set([system, dark, light]).size).toBe(3);
    await expect(page.getByTestId('theme-toggle')).toHaveAccessibleName('Colour mode');
  });
});

test.describe('tokens follow the mode', () => {
  test('built-in tokens and the native color-scheme agree in both modes, and the shell text is readable', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await boot(page, { user: 'manager.dev' });
    const canvas = () => page.evaluate(() => getComputedStyle(document.documentElement).backgroundColor);
    const bar = () => page.evaluate(() => getComputedStyle(document.querySelector('[data-testid="activity-bar"]')!).backgroundColor);
    const seen: Record<string, { bar: string; canvas: string }> = {};
    for (const mode of ['light', 'dark'] as const) {
      await pickMode(page, mode);
      expect((await html(page)).computed).toBe(mode);
      seen[mode] = { bar: await bar(), canvas: await canvas() };
      await openGroup(page);
      await expectTextContrast(page.getByTestId('nav').getByRole('link').first(), 4.5, `nav link (${mode})`);
      await expectTextContrast(page.getByTestId('shell-page-title'), 4.5, `title (${mode})`);
      await expectTextContrast(page.getByTestId('footer-commit'), 4.5, `status bar (${mode})`);
      await expectTextContrast(page.getByTestId('status-roles'), 4.5, `roles (${mode})`);
      await closePanel(page);
      await page.getByTestId('theme-toggle').focus();
      await page.keyboard.press('Shift+Tab');
      await expectFocusIndicator(page.locator('[data-testid="activity-group"]:focus'), 3, `activity focus (${mode})`);
    }
    expect(seen['light']).not.toEqual(seen['dark']);
  });
});

test.describe('model stylesheet (D9)', () => {
  const CSS = [
    '/* model theme */',
    ':root {',
    '  --color-primary-600: rgb(10, 20, 30);',
    '  --color-canvas: rgb(250, 240, 230);',
    '}',
    '[data-theme="dark"] {',
    '  --color-primary-600: rgb(200, 150, 100);',
    '  --color-canvas: rgb(5, 6, 7);',
    '}',
    '',
  ].join('\n');

  test('production document order: bootstrap, compiled CSS in the head, then the theme link before app-root', async ({ page }) => {
    await boot(page);
    const doc = await page.evaluate(() => {
      const link = document.querySelector<HTMLLinkElement>('body > link[rel="stylesheet"]');
      const root = document.querySelector('app-root')!;
      const sheets = Array.from(document.querySelectorAll('head link[rel="stylesheet"], head style'));
      const before = (a: Node, b: Node) => !!(a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING);
      return {
        href: link?.getAttribute('href') ?? null,
        firstBodyChild: document.body.firstElementChild === link,
        linkBeforeRoot: !!link && before(link, root),
        sheets: sheets.length,
        allBefore: !!link && sheets.every((s) => before(s, link)),
        compiled: sheets.some((s) => /styles-[A-Z0-9]+\.css/i.test(s.getAttribute('href') ?? '') || /@layer\s+(properties|theme)/.test(s.textContent ?? '')),
        links: Array.from(document.querySelectorAll('link[rel="stylesheet"]')).map((l) => l.getAttribute('href')),
      };
    });
    expect(doc.href).toBe('/theme.css');
    expect(doc.firstBodyChild).toBe(true);
    expect(doc.linkBeforeRoot).toBe(true);
    expect(doc.sheets).toBeGreaterThan(0);
    expect(doc.compiled).toBe(true);
    expect(doc.allBefore).toBe(true);
    expect(doc.links.filter((h) => h === '/theme.css')).toHaveLength(1);
    expect(doc.links[doc.links.length - 1]).toBe('/theme.css');
  });

  test('model variables override the built-in tokens in light and dark, without a rebuild', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await mockApi(page, [product(1, 'Alpha')]);
    const theme = await mockTheme(page, CSS);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    expect(theme.requests).toBeGreaterThan(0);
    const read = () =>
      page.evaluate(() => {
        const cs = getComputedStyle(document.documentElement);
        const pressed = document.querySelector('[data-testid="activity-group"][aria-pressed="true"]')!;
        return {
          token: cs.getPropertyValue('--color-primary-600').trim(),
          canvasToken: cs.getPropertyValue('--color-canvas').trim(),
          htmlBackground: cs.backgroundColor,
          selectedButton: getComputedStyle(pressed).backgroundColor,
        };
      });
    for (const [mode, primary, canvas] of [
      ['light', 'rgb(10, 20, 30)', 'rgb(250, 240, 230)'],
      ['dark', 'rgb(200, 150, 100)', 'rgb(5, 6, 7)'],
    ] as const) {
      await pickMode(page, mode);
      expect((await html(page)).theme).toBe(mode);
      const got = await read();
      expect(got.token, mode).toBe(primary);
      expect(got.canvasToken, mode).toBe(canvas);
      expect(got.htmlBackground, mode).toBe(canvas);
      expect(got.selectedButton, mode).toBe(primary);
    }
  });

  test('a light-only block is unlayered and also wins in dark; unrelated tokens keep their built-in dark value', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await mockApi(page, [product(1, 'Alpha')]);
    await mockTheme(page, ':root {\n  --color-primary-600: rgb(1, 2, 3);\n}\n');
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    const token = (name: string) => page.evaluate((n) => getComputedStyle(document.documentElement).getPropertyValue(n).trim(), name);
    expect(await token('--color-primary-600')).toBe('rgb(1, 2, 3)');
    await pickMode(page, 'dark');
    expect(await token('--color-primary-600')).toBe('rgb(1, 2, 3)');
    expect(await token('--color-surface')).not.toBe('#ffffff');
  });

  test('an empty or refused model stylesheet leaves the defaults', async ({ page }) => {
    await page.emulateMedia({ colorScheme: 'light' });
    await mockApi(page, [product(1, 'Alpha')]);
    await mockTheme(page, '', 422);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    const token = await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--color-primary-600').trim());
    expect(token).toMatch(/^oklch/);
  });
});
