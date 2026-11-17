// Icons through the actual shell and KaruIcon (add-backoffice-shell D6): all 16 schema names, the first-character
// fallback for missing, unknown, prototype and platform names, accessible names and decorative SVG.
import { expect } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { COMMIT, metadata, mockApi, mockSession, product, test } from './fixtures';

const schema = JSON.parse(fs.readFileSync(path.resolve(__dirname, '../../schemas/ui.schema.json'), 'utf8'));
const NAMES: string[] = schema.properties.navigation.items.properties.icon.enum;

const glyph = (button: Locator) => button.locator('karu-icon svg[data-icon-glyph]');
const fallback = (button: Locator) => button.locator('karu-icon [data-icon-fallback]');

/** Serves metadata whose groups all open the Products page; `groups` are `[label, icon?]` in order. */
async function boot(page: Page, groups: { text: string; icon?: unknown }[]) {
  await page.setViewportSize({ width: 1280, height: 800 });
  await mockApi(page, [product(1, 'Alpha')]);
  await mockSession(page, { user: 'manager.dev' });
  await page.route('**/api/metadata', (r) => {
    const base = metadata(COMMIT);
    const navigation = groups.map((g, i) => ({ label: { key: `g.${i}`, text: g.text }, items: [{ label: { key: `g.${i}.i`, text: `Item ${i}` }, page: 'ProductList' }], ...(g.icon === undefined ? {} : { icon: g.icon }) }));
    return r.fulfill({ json: { ...base, navigation } });
  });
  await page.goto('/catalogue/product');
  await expect(page.getByTestId('activity-bar')).toBeVisible();
}
const button = (page: Page, i: number) => page.getByTestId('activity-group').nth(i);

test.describe('schema icon names', () => {
  test('the schema vocabulary is the 16 expected names', () => {
    expect(NAMES).toHaveLength(16);
    expect(new Set(NAMES).size).toBe(16);
  });

  test('every name renders a decorative currentColor SVG in a button named by its label', async ({ page }) => {
    await boot(page, NAMES.map((n) => ({ text: `Group ${n}`, icon: n })));
    await expect(page.getByTestId('activity-group')).toHaveCount(16);
    const shapes: string[] = [];
    for (const [i, name] of NAMES.entries()) {
      const b = button(page, i);
      await expect(b, name).toHaveAccessibleName(`Group ${name}`);
      await expect(page.getByRole('button', { name: `Group ${name}`, exact: true }), name).toHaveCount(1);
      await expect(glyph(b), name).toHaveCount(1);
      await expect(fallback(b), name).toHaveCount(0);
      const svg = glyph(b);
      await expect(svg).toHaveAttribute('aria-hidden', 'true');
      await expect(svg).toHaveAttribute('stroke', 'currentColor');
      await expect(svg).toHaveAttribute('viewBox', '0 0 24 24');
      await expect(b.locator('karu-icon')).toHaveAttribute('aria-hidden', 'true');
      const info = await svg.evaluate((el) => ({
        children: el.children.length,
        tags: Array.from(el.children).map((c) => c.tagName.toLowerCase()),
        stroke: getComputedStyle(el).stroke,
        color: getComputedStyle(el.closest('button')!).color,
        box: el.getBoundingClientRect().width,
        html: el.innerHTML,
        scripts: el.querySelectorAll('script, foreignObject, image, use, style').length,
      }));
      expect(info.children, name).toBeGreaterThan(0);
      expect(info.tags.every((t) => ['path', 'circle', 'rect', 'line', 'polyline'].includes(t)), `${name} ${info.tags}`).toBe(true);
      expect(info.scripts, name).toBe(0);
      expect(info.stroke, name).toBe(info.color);
      expect(info.box, name).toBeGreaterThan(8);
      shapes.push(info.html);
    }
    // Every name has its own drawing: no two icons share a shape.
    expect(new Set(shapes).size).toBe(16);
  });

  test('the glyph follows the button colour, also when selected', async ({ page }) => {
    await boot(page, NAMES.slice(0, 2).map((n) => ({ text: `Group ${n}`, icon: n })));
    for (const i of [0, 1]) {
      await button(page, i).hover();
      const { stroke, color } = await glyph(button(page, i)).evaluate((el) => ({ stroke: getComputedStyle(el).stroke, color: getComputedStyle(el.closest('button')!).color }));
      expect(stroke).toBe(color);
    }
    await button(page, 1).click();
    const pressed = await glyph(button(page, 1)).evaluate((el) => ({ stroke: getComputedStyle(el).stroke, color: getComputedStyle(el.closest('button')!).color }));
    expect(pressed.stroke).toBe(pressed.color);
  });
});

test.describe('fallback character', () => {
  test('a missing icon shows the first character of the label, as text', async ({ page }) => {
    await boot(page, [{ text: 'Customers' }, { text: 'ärzte' }, { text: 'Catalogue', icon: 'package' }]);
    await expect(fallback(button(page, 0))).toHaveText('C');
    await expect(glyph(button(page, 0))).toHaveCount(0);
    await expect(fallback(button(page, 1))).toHaveText('ä');
    await expect(button(page, 0)).toHaveAccessibleName('Customers');
    await expect(glyph(button(page, 2))).toHaveCount(1);
    await expect(fallback(button(page, 2))).toHaveCount(0);
    await expect(fallback(button(page, 0))).toHaveAttribute('aria-hidden', 'true');
  });

  test('unknown, prototype-key, platform-glyph and non-string icons fall back to the label character', async ({ page }) => {
    const bad: unknown[] = ['not-an-icon', 'constructor', '__proto__', 'toString', 'hasOwnProperty', 'bell', 'sun', 'Package', ' package', 42, null, { name: 'package' }, ['package'], true, '<img src=x onerror=alert(1)>'];
    await boot(page, bad.map((icon, i) => ({ text: `${String.fromCharCode(65 + i)}-group`, icon })));
    for (const [i] of bad.entries()) {
      const b = button(page, i);
      await expect(glyph(b), `icon ${JSON.stringify(bad[i])}`).toHaveCount(0);
      await expect(fallback(b), `icon ${JSON.stringify(bad[i])}`).toHaveText(String.fromCharCode(65 + i));
    }
    await expect(page.locator('img')).toHaveCount(0);
    await expect(page.getByTestId('activity-bar').locator('[onerror]')).toHaveCount(0);
  });

  test('the fallback is the exact first code point: no trim, no filtering, no case change, emoji and combining marks whole', async ({ page }) => {
    const labels = [' Leading space', '\u{1F600} Smile', 'élan', '\u0041\u0301 combining', '1st', '-dash', '<b>x</b>', '"quote', 'ǅ title case', '\u{20BB7} wide'];
    await boot(page, labels.map((text) => ({ text })));
    for (const [i, text] of labels.entries()) {
      const expected = Array.from(text)[0];
      const got = await fallback(button(page, i)).evaluate((el) => el.textContent);
      expect(got, JSON.stringify(text)).toBe(expected);
    }
    await expect(page.getByTestId('activity-bar').locator('b')).toHaveCount(0);
  });

  test('an empty label gives the bullet placeholder and the button keeps working', async ({ page }) => {
    await boot(page, [{ text: '', icon: 'not-an-icon' }, { text: 'Second' }]);
    await expect(fallback(button(page, 0))).toHaveText('\u2022');
    await button(page, 0).click();
    await expect(button(page, 0)).toHaveAttribute('aria-pressed', 'true');
  });
});

test.describe('platform glyphs', () => {
  test('bell, mode picker, user menu and collapse button render decorative glyphs; the buttons carry the names', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 });
    await mockApi(page, [product(1, 'Alpha')]);
    await mockSession(page, { user: 'manager.dev' });
    await page.route('**/api/metadata', (r) => {
      const base = metadata(COMMIT);
      return r.fulfill({
        json: {
          ...base,
          pages: [...base.pages, { name: 'karu.MyNotifications', template: 'notifications', route: 'notifications', title: { key: 'k', text: 'My notifications' }, isDefault: true, dataEndpoint: '/api/notifications' }],
          notifications: { page: 'karu.MyNotifications', unreadEndpoint: '/api/notifications/unread', readAllEndpoint: '/api/notifications/read-all' },
        },
      });
    });
    await page.route('**/api/notifications**', (r) => r.fulfill({ json: { count: 1 } }));
    await page.goto('/catalogue/product');
    for (const [id, name] of [['notification-bell', 'Notifications'], ['theme-toggle', 'Colour mode'], ['user-menu', 'User menu'], ['sidebar-collapse', 'Collapse sidebar']] as const) {
      const b = page.getByTestId(id);
      await expect(b, id).toHaveAccessibleName(name);
      await expect(glyph(b), id).toHaveCount(1);
      await expect(glyph(b).first(), id).toHaveAttribute('aria-hidden', 'true');
    }
    await page.getByTestId('theme-toggle').click();
    for (const m of ['light', 'dark', 'system']) await expect(glyph(page.getByTestId(`theme-${m}`)), m).toHaveCount(1);
    await expect(page.getByTestId('theme-light')).toHaveAccessibleName('Light');
  });
});
