// The activity bar, sidebar panel, title row and status bar (add-backoffice-shell: D4 state transitions and D5 keyboard
// and focus behaviour). Mock-only: the metadata is the fixture's, so group order, keys and routes are exact.
import { expect } from '@playwright/test';
import type { Locator, Page } from '@playwright/test';
import { COMMIT, DEV_USERS, metadata, mockApi, mockSession, product, test } from './fixtures';
import type { MetadataOptions } from './fixtures';
import { activityGroup, openGroup, sidebarLinks } from './navigation-helpers';

const DESKTOP = { width: 1280, height: 800 };
const PHONE = { width: 390, height: 844 };
const COLLAPSE_KEY = 'karu.sidebar.collapsed';
/** Four groups in this order: Catalogue (Products + views + Brands), Orders, Customers, Approvals. */
const FULL: MetadataOptions = { brands: true, viewNav: true, views: true, orders: true, customers: true, approvals: true };
const GROUPS = ['Catalogue', 'Orders', 'Customers', 'Approvals'];
const KEYS = ['catalogue.label', 'orders.label', 'customers.label', 'karu.navigation.approvals'];
const CATALOGUE_LINKS = ['Products', 'Draft products', 'Active products', 'Discontinued products', 'Brands'];

async function boot(page: Page, url: string, o: MetadataOptions = FULL, viewport = DESKTOP, user: string | null = 'manager.dev') {
  await page.setViewportSize(viewport);
  await mockApi(page, [product(1, 'Alpha')], o);
  await mockSession(page, { user, metadata: o });
  await page.goto(url);
  await expect(page.getByTestId('activity-bar')).toBeVisible();
}
const group = (page: Page, label: string) => activityGroup(page, label);
const stored = (page: Page) => page.evaluate((k) => localStorage.getItem(k), COLLAPSE_KEY);
const selectedLabels = (page: Page) => page.locator('[data-testid="activity-group"][aria-pressed="true"] [data-testid="nav-group"]');
const links = (page: Page) => sidebarLinks(page);
const panel = (page: Page) => page.getByTestId('sidebar-panel');
const activeId = (page: Page) => page.evaluate(() => (document.activeElement as HTMLElement | null)?.getAttribute('data-testid') ?? document.activeElement?.tagName ?? '');
/** Whether the focused element is inside the given panel. */
const focusInside = (loc: Locator) => loc.evaluate((el) => el.contains(document.activeElement));

test.describe('shell structure', () => {
  test('one activity button per group in metadata order, keyed by label.key, each named by its label', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await expect(page.getByTestId('nav-group')).toHaveText(GROUPS);
    await expect(page.getByTestId('activity-group')).toHaveCount(4);
    expect(await page.getByTestId('activity-group').evaluateAll((els) => els.map((e) => e.getAttribute('data-group-key')))).toEqual(KEYS);
    for (const label of GROUPS) await expect(page.getByTestId('activity-bar').getByRole('button', { name: label, exact: true })).toHaveCount(1);
    // Every state is announced: pressed = selection, expanded = panel visible, controls = the panel.
    const first = group(page, 'Catalogue');
    await expect(first).toHaveAttribute('aria-pressed', 'true');
    await expect(first).toHaveAttribute('aria-expanded', 'true');
    await expect(first).toHaveAttribute('aria-controls', 'sidebar-panel');
    await expect(page.locator('#sidebar-panel')).toHaveAttribute('data-testid', 'sidebar-panel');
    for (const other of ['Orders', 'Customers', 'Approvals']) {
      await expect(group(page, other)).toHaveAttribute('aria-pressed', 'false');
      await expect(group(page, other)).toHaveAttribute('aria-expanded', 'false');
      await expect(group(page, other)).toHaveAttribute('aria-controls', 'sidebar-panel');
    }
  });

  test('the sidebar lists only the selected group and the landmarks are distinct and labelled', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await expect(links(page)).toHaveText(CATALOGUE_LINKS);
    await expect(page.getByTestId('nav')).toHaveCount(1);
    for (const hidden of ['Orders', 'Customers', 'My approvals']) await expect(page.getByRole('link', { name: hidden, exact: true })).toHaveCount(0);
    // The shell has exactly two navigation landmarks (the page may add its own, e.g. a view picker or pager).
    const activityNav = page.getByTestId('activity-bar').getByRole('navigation');
    const sidebarNav = page.getByTestId('sidebar-panel').getByRole('navigation');
    await expect(activityNav).toHaveCount(1);
    await expect(sidebarNav).toHaveCount(1);
    await expect(activityNav).toHaveAccessibleName('Navigation groups');
    await expect(sidebarNav).toHaveAccessibleName('Catalogue');
    await expect(page.getByTestId('nav')).toHaveAccessibleName('Catalogue');
  });

  test('title row, status bar commit tooltip and roles, one page heading', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await expect(page.getByTestId('app-title')).toHaveText('Backoffice');
    await expect(page.getByTestId('shell-page-title')).toHaveText('Products');
    await expect(page.getByTestId('page-title')).toHaveCount(1);
    await expect(page.getByTestId('shell-page-title')).not.toHaveAttribute('data-testid', 'page-title');
    const commit = page.getByTestId('footer-commit');
    await expect(commit).toHaveText('model 3f9c2a1b7d4e');
    await expect(commit).toHaveAttribute('title', COMMIT);
    await expect(page.getByTestId('status-roles')).toHaveText('Manager, Sales');
    expect(await page.getByTestId('footer-commit').evaluate((e) => !!e.closest('footer'))).toBe(true);
    await page.getByTestId('user-menu').click();
    await expect(page.getByTestId('user-roles')).toHaveText('Manager, Sales');
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
  });

  test('the dirty suffix and a runtime that reports no commit', async ({ page }) => {
    await page.setViewportSize(DESKTOP);
    await mockApi(page, [product(1, 'Alpha')], { commit: `${COMMIT}-dirty` });
    await page.goto('/');
    await expect(page.getByTestId('footer-commit')).toHaveText('model 3f9c2a1b7d4e-dirty');
    await expect(page.getByTestId('footer-commit')).toHaveAttribute('title', `${COMMIT}-dirty`);
    // Access checks off: nobody is signed in, so there are no user controls and no roles, but the mode picker stays.
    await expect(page.getByTestId('status-roles')).toHaveCount(0);
    await expect(page.getByTestId('user-control')).toHaveCount(0);
    await expect(page.getByTestId('theme-toggle')).toBeVisible();
  });

  test('the shell title is the actual page title, never the group name or the URL', async ({ page }) => {
    await boot(page, '/customers/customer/4');
    await expect(page.getByTestId('shell-page-title')).toHaveText('Customer');
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    await page.goto('/catalogue/mystery');
    await expect(page.getByTestId('shell-page-title')).toHaveText('Mystery');
    await expect(page.getByTestId('shell-page-title')).not.toHaveText('Catalogue');
  });

  test('no metadata groups: no activity buttons, no links, the page still shows', async ({ page }) => {
    await page.setViewportSize(DESKTOP);
    await mockApi(page, [product(1, 'Alpha')]);
    await page.route('**/api/metadata', (r) => r.fulfill({ json: { ...metadata(), navigation: [] } }));
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page.getByTestId('activity-group')).toHaveCount(0);
    await expect(page.getByTestId('nav-group')).toHaveCount(0);
    await expect(links(page)).toHaveCount(0);
    await expect(panel(page)).toBeHidden();
    await expect(page.getByTestId('theme-toggle')).toBeVisible();
  });

  test('sign-in and load-error states keep the mode picker and show no navigation', async ({ page }) => {
    await page.setViewportSize(DESKTOP);
    await mockApi(page, [product(1, 'Alpha')]);
    await mockSession(page, { user: null });
    await page.goto('/');
    await expect(page.getByTestId('sign-in-page')).toBeVisible();
    await expect(page.getByTestId('shell-page-title')).toHaveText('Sign in');
    await expect(page.getByTestId('nav')).toHaveCount(0);
    await expect(page.getByTestId('activity-group')).toHaveCount(0);
    await expect(page.getByTestId('footer-commit')).toHaveCount(0);
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('theme-options')).toBeVisible();

    const failing = await page.context().newPage();
    await failing.setViewportSize(DESKTOP);
    await mockApi(failing, [], { metadataStatus: 500 });
    await failing.goto('/');
    await expect(failing.getByTestId('load-error')).toBeVisible();
    await expect(failing.getByTestId('nav')).toHaveCount(0);
    await failing.getByTestId('theme-toggle').click();
    await failing.getByTestId('theme-dark').click();
    await expect(failing.locator('html')).toHaveAttribute('data-theme', 'dark');
  });
});

test.describe('group selection and the desktop panel (D4)', () => {
  test('a different group opens without navigating; the selected group toggles the panel', async ({ page }) => {
    await boot(page, '/catalogue/product');
    const url = page.url();
    await group(page, 'Customers').click();
    expect(page.url()).toBe(url);
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    await expect(links(page)).toHaveText(['Customers']);
    await expect(group(page, 'Customers')).toHaveAttribute('aria-expanded', 'true');
    await expect(group(page, 'Catalogue')).toHaveAttribute('aria-pressed', 'false');
    await expect(page.getByTestId('shell-page-title')).toHaveText('Products');
    await expect(page.getByTestId('nav').getByRole('link', { name: 'Products' })).toHaveCount(0);

    // The same group toggles: collapsed, then open again.
    await group(page, 'Customers').click();
    await expect(panel(page)).toBeHidden();
    await expect(group(page, 'Customers')).toHaveAttribute('aria-expanded', 'false');
    await expect(group(page, 'Customers')).toHaveAttribute('aria-pressed', 'true');
    await expect(links(page)).toHaveCount(0);
    expect(await stored(page)).toBe('true');
    await group(page, 'Customers').click();
    await expect(panel(page)).toBeVisible();
    expect(await stored(page)).toBe('false');

    // Activating its link navigates to the existing route and moves the page.
    await links(page).first().click();
    await expect(page).toHaveURL(/\/customers\/customer$/);
    await expect(page.getByTestId('shell-page-title')).toHaveText('Customers');
    await expect(links(page).first()).toHaveAttribute('aria-current', 'page');
    await expect(links(page).first()).toHaveClass(/nav-item-active/);
  });

  test('selecting another group while collapsed opens it and persists open', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await page.getByTestId('sidebar-collapse').click();
    await expect(panel(page)).toBeHidden();
    expect(await stored(page)).toBe('true');
    await group(page, 'Orders').click();
    await expect(panel(page)).toBeVisible();
    await expect(group(page, 'Orders')).toHaveAttribute('aria-expanded', 'true');
    expect(await stored(page)).toBe('false');
    await expect(links(page)).toHaveText(['Orders']);
  });

  test('the collapse choice survives a reload; the icon opens it again', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeHidden();
    await page.reload();
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    await expect(panel(page)).toBeHidden();
    await expect(group(page, 'Catalogue')).toHaveAttribute('aria-expanded', 'false');
    await expect(group(page, 'Catalogue')).toHaveAttribute('aria-pressed', 'true');
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await page.reload();
    await expect(panel(page)).toBeVisible();
    expect(await stored(page)).toBe('false');
  });

  test('an invalid stored value means open', async ({ page }) => {
    await page.addInitScript((k) => localStorage.setItem(k, 'maybe'), COLLAPSE_KEY);
    await boot(page, '/catalogue/product');
    await expect(panel(page)).toBeVisible();
    await expect(links(page).first()).toBeVisible();
  });

  test('storage that throws on read and write leaves the controls working in memory', async ({ page }) => {
    await page.addInitScript(() => {
      const fail = () => {
        throw new DOMException('denied', 'SecurityError');
      };
      Storage.prototype.getItem = fail;
      Storage.prototype.setItem = fail;
    });
    await boot(page, '/catalogue/product');
    await expect(panel(page)).toBeVisible();
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeHidden();
    await group(page, 'Orders').click();
    await expect(panel(page)).toBeVisible();
    await expect(links(page)).toHaveText(['Orders']);
    await page.getByTestId('sidebar-collapse').click();
    await expect(panel(page)).toBeHidden();
  });

  test('a storage object that throws on access is tolerated too', async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(window, 'localStorage', { get() { throw new DOMException('denied', 'SecurityError'); } });
    });
    await boot(page, '/catalogue/product');
    await expect(panel(page)).toBeVisible();
    await page.getByTestId('sidebar-collapse').click();
    await expect(panel(page)).toBeHidden();
  });
});

test.describe('route to group (D4)', () => {
  test('a customer detail and create link select Customers; a product detail keeps Products current', async ({ page }) => {
    await boot(page, '/customers/customer/4');
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    await expect(links(page)).toHaveText(['Customers']);
    await expect(links(page).first()).toHaveAttribute('aria-current', 'page');
    await page.goto('/customers/customer/new');
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    await page.goto('/catalogue/product/new');
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    await page.goto('/catalogue/product/1');
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    await expect(links(page).filter({ hasText: /^Products$/ })).toHaveAttribute('aria-current', 'page');
    await expect(links(page).filter({ hasText: /^Draft products$/ })).not.toHaveAttribute('aria-current', /.*/);
  });

  test('the exact view matches: Draft products current, Products not', async ({ page }) => {
    await boot(page, '/catalogue/product?view=DraftProducts');
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    const current = page.getByTestId('nav').locator('[aria-current="page"]');
    await expect(current).toHaveCount(1);
    await expect(current).toHaveText('Draft products');
    await expect(current).toHaveClass(/nav-item-active/);
    await expect(links(page).filter({ hasText: /^Products$/ })).not.toHaveClass(/nav-item-active/);
    await expect(page.getByTestId('shell-page-title')).toHaveText('Products');
  });

  test('a page without a group keeps a valid selection and shows its own title', async ({ page }) => {
    const notes = { page: 'karu.MyNotifications', unreadEndpoint: '/api/notifications/unread', readAllEndpoint: '/api/notifications/read-all' };
    await page.setViewportSize(DESKTOP);
    await mockApi(page, [product(1, 'Alpha')], FULL);
    await mockSession(page, { user: 'manager.dev', metadata: FULL });
    await page.route('**/api/metadata', (r) => {
      const base = metadata(COMMIT, FULL);
      const nav = { name: 'karu.MyNotifications', template: 'notifications', route: 'notifications', title: { key: 'karu.pages.MyNotifications', text: 'My notifications' }, isDefault: true, dataEndpoint: '/api/notifications' };
      return r.fulfill({ json: { ...base, pages: [...base.pages, nav], notifications: notes } });
    });
    await page.route('**/api/notifications**', (r) =>
      r.request().url().includes('/unread') ? r.fulfill({ json: { count: 2 } }) : r.fulfill({ json: { items: [], total: 0, unread: 2, page: 1, size: 25 } }));
    await page.goto('/customers/customer');
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    await expect(page.getByTestId('notification-count')).toHaveText('2');
    await page.getByTestId('notification-bell').click();
    await expect(page).toHaveURL(/\/notifications$/);
    await expect(page.getByTestId('shell-page-title')).toHaveText('My notifications');
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    // Straight to the unlisted page: the first group.
    await page.goto('/notifications');
    await expect(page.getByTestId('shell-page-title')).toHaveText('My notifications');
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    await expect(page.getByTestId('page-title')).toHaveText('My notifications');
  });

  test('navigating to another group page selects it', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await group(page, 'Customers').click();
    await links(page).first().click();
    await page.goBack();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    await expect(links(page)).toHaveText(CATALOGUE_LINKS);
  });

  test('switching to a user whose groups differ discards the stale group', async ({ page }) => {
    await page.setViewportSize(DESKTOP);
    await mockApi(page, [product(1, 'Alpha')], FULL);
    const managerOnly = (u: { roles: string[] }): MetadataOptions => (u.roles.includes('Manager') ? FULL : { brands: false });
    const s = await mockSession(page, { user: 'manager.dev', metadataFor: managerOnly });
    await page.goto('/customers/customer');
    await expect(selectedLabels(page)).toHaveText(['Customers']);
    await expect(page.getByTestId('nav-group')).toHaveText(GROUPS);
    await page.getByTestId('user-menu').click();
    const reloaded = page.waitForEvent('load');
    await page.getByTestId('switch-warehouse.dev').click();
    await reloaded;
    await expect(page.getByTestId('user-name')).toHaveText('warehouse.dev');
    await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue']);
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    await expect(links(page)).toHaveText(['Products']);
    await expect(page.getByRole('link', { name: 'Customers', exact: true })).toHaveCount(0);
    await expect(page.getByTestId('status-roles')).toHaveText('Warehouse');
    expect(s.posts).toEqual([{ user: 'warehouse.dev' }]);
  });
});

test.describe('phone overlay (D4/D5)', () => {
  test('starts closed whatever the stored desktop preference says, and the activity bar stays visible', async ({ page }) => {
    for (const value of ['false', 'true']) {
      await page.addInitScript(([k, v]) => localStorage.setItem(k, v), [COLLAPSE_KEY, value]);
      await boot(page, '/catalogue/product', FULL, PHONE);
      await expect(panel(page)).toBeHidden();
      await expect(page.getByTestId('sidebar-backdrop')).toHaveCount(0);
      await expect(page.getByTestId('activity-bar')).toBeVisible();
      await expect(group(page, 'Catalogue')).toHaveAttribute('aria-expanded', 'false');
      expect(await stored(page)).toBe(value);
      await page.reload();
    }
  });

  test('opening: modal dialog, focus inside, background inert, no desktop preference written', async ({ page }) => {
    await boot(page, '/catalogue/product', FULL, PHONE);
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await expect(panel(page)).toHaveAttribute('role', 'dialog');
    await expect(panel(page)).toHaveAttribute('aria-modal', 'true');
    await expect(page.getByTestId('sidebar-backdrop')).toBeVisible();
    await expect(group(page, 'Catalogue')).toHaveAttribute('aria-expanded', 'true');
    await expect.poll(() => focusInside(panel(page))).toBe(true);
    // The page and the activity bar are inert while the modal is open.
    expect(await page.locator('main').evaluate((m) => !!m.closest('[inert]'))).toBe(true);
    expect(await page.getByTestId('activity-bar').evaluate((b) => b.hasAttribute('inert'))).toBe(true);
    expect(await panel(page).evaluate((p) => !!p.closest('[inert]'))).toBe(false);
    await expect(page.getByTestId('activity-bar')).toBeVisible();
    expect(await stored(page)).toBeNull();
  });

  test('Tab and Shift+Tab stay inside the overlay', async ({ page }) => {
    await boot(page, '/catalogue/product', FULL, PHONE);
    await group(page, 'Catalogue').click();
    const p = panel(page);
    await expect.poll(() => focusInside(p)).toBe(true);
    const count = 1 + CATALOGUE_LINKS.length; // collapse button and the links
    const seen: string[] = [];
    for (let i = 0; i < count * 2 + 1; i++) {
      await page.keyboard.press('Tab');
      expect(await focusInside(p), `Tab ${i}`).toBe(true);
      seen.push(await page.evaluate(() => document.activeElement?.textContent?.trim() || document.activeElement?.getAttribute('data-testid') || ''));
    }
    expect(new Set(seen).size).toBe(count);
    for (let i = 0; i < count * 2 + 1; i++) {
      await page.keyboard.press('Shift+Tab');
      expect(await focusInside(p), `Shift+Tab ${i}`).toBe(true);
    }
    // Focus that strayed to the body comes back in.
    await page.evaluate(() => (document.activeElement as HTMLElement).blur());
    await page.keyboard.press('Tab');
    expect(await focusInside(p)).toBe(true);
  });

  test('Escape closes, restores focus to the invoking button and keeps the desktop preference', async ({ page }) => {
    await page.addInitScript((k) => localStorage.setItem(k, 'false'), COLLAPSE_KEY);
    await boot(page, '/catalogue/product', FULL, PHONE);
    const customers = group(page, 'Customers');
    await customers.click();
    await expect(links(page)).toHaveText(['Customers']);
    await page.keyboard.press('Escape');
    await expect(panel(page)).toBeHidden();
    await expect(customers).toBeFocused();
    await expect(customers).toHaveAttribute('aria-pressed', 'true');
    await expect(customers).toHaveAttribute('aria-expanded', 'false');
    expect(await stored(page)).toBe('false');
    expect(await page.locator('main').evaluate((m) => !!m.closest('[inert]'))).toBe(false);
    await page.setViewportSize(DESKTOP);
    await expect(panel(page)).toBeVisible();
    expect(await stored(page)).toBe('false');
  });

  test('the backdrop and the collapse button close it and restore focus', async ({ page }) => {
    await boot(page, '/catalogue/product', FULL, PHONE);
    const catalogue = group(page, 'Catalogue');
    await catalogue.click();
    await page.getByTestId('sidebar-backdrop').click({ position: { x: 280, y: 400 } });
    await expect(panel(page)).toBeHidden();
    await expect(catalogue).toBeFocused();
    await catalogue.click();
    await expect(panel(page)).toBeVisible();
    await page.getByTestId('sidebar-collapse').click();
    await expect(panel(page)).toBeHidden();
    await expect(catalogue).toBeFocused();
    expect(await stored(page)).toBeNull();
  });

  test('keyboard: Enter and Space open a group, the selected one toggles', async ({ page }) => {
    await boot(page, '/catalogue/product', FULL, PHONE);
    const orders = group(page, 'Orders');
    await orders.focus();
    await page.keyboard.press('Enter');
    await expect(panel(page)).toBeVisible();
    await expect(links(page)).toHaveText(['Orders']);
    await expect(orders).toHaveAttribute('aria-expanded', 'true');
    await page.keyboard.press('Escape');
    await expect(orders).toBeFocused();
    await page.keyboard.press('Space');
    await expect(panel(page)).toBeVisible();
    await expect.poll(() => focusInside(panel(page))).toBe(true);
    await page.keyboard.press('Escape');
    await expect(orders).toBeFocused();
    // Tab reaches every group button and the bottom controls in order.
    await group(page, 'Catalogue').focus();
    const order: string[] = [];
    for (let i = 0; i < 7; i++) {
      order.push(await activeId(page));
      await page.keyboard.press('Tab');
    }
    expect(order.slice(0, 4)).toEqual(['activity-group', 'activity-group', 'activity-group', 'activity-group']);
    expect(order.slice(4)).toContain('theme-toggle');
    expect(order).toContain('user-menu');
  });

  test('navigation closes the overlay, even for the current route, and focuses the page heading', async ({ page }) => {
    await boot(page, '/catalogue/product', FULL, PHONE);
    await group(page, 'Catalogue').click();
    const url = page.url();
    await links(page).filter({ hasText: /^Products$/ }).click();
    expect(page.url()).toBe(url);
    await expect(panel(page)).toBeHidden();
    await expect(page.getByTestId('page-title')).toBeFocused();
    await expect(page.getByTestId('activity-bar')).toBeVisible();

    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await links(page).filter({ hasText: /^Brands$/ }).click();
    await expect(page).toHaveURL(/\/catalogue\/brand$/);
    await expect(page.getByTestId('page-title')).toHaveText('Brands');
    await expect(panel(page)).toBeHidden();
    await expect(page.getByTestId('page-title')).toBeFocused();
    expect(await page.locator('main').evaluate((m) => !!m.closest('[inert]'))).toBe(false);

    // Re-opens on later navigation, and the stored desktop preference is still untouched.
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await expect(links(page).filter({ hasText: /^Brands$/ })).toHaveAttribute('aria-current', 'page');
    expect(await stored(page)).toBeNull();
  });

  test('browser back and forward close an open overlay and focus the page heading (navigation not from the sidebar)', async ({ page }) => {
    await boot(page, '/catalogue/product', FULL, PHONE);
    await group(page, 'Catalogue').click();
    await links(page).filter({ hasText: /^Brands$/ }).click();
    await expect(page).toHaveURL(/\/catalogue\/brand$/);
    await expect(panel(page)).toBeHidden();

    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await page.goBack();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(panel(page)).toBeHidden();
    await expect(page.getByTestId('sidebar-backdrop')).toHaveCount(0);
    await expect(page.getByTestId('page-title')).toBeFocused();
    expect(await page.locator('main').evaluate((m) => !!m.closest('[inert]'))).toBe(false);
    expect(await stored(page)).toBeNull();

    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await page.goForward();
    await expect(page).toHaveURL(/\/catalogue\/brand$/);
    await expect(panel(page)).toBeHidden();
    await expect(page.getByTestId('page-title')).toBeFocused();
  });

  test('resizing across md closes the overlay and restores the desktop preference', async ({ page }) => {
    await page.addInitScript((k) => localStorage.setItem(k, 'true'), COLLAPSE_KEY);
    await boot(page, '/catalogue/product', FULL, DESKTOP);
    await expect(panel(page)).toBeHidden();
    await page.setViewportSize(PHONE);
    await expect(panel(page)).toBeHidden();
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await page.setViewportSize(DESKTOP);
    await expect(panel(page)).toBeHidden(); // the preference is collapsed
    await expect(page.getByTestId('sidebar-backdrop')).toHaveCount(0);
    expect(await page.locator('main').evaluate((m) => !!m.closest('[inert]'))).toBe(false);
    expect(await stored(page)).toBe('true');
    await group(page, 'Catalogue').click();
    await expect(panel(page)).toBeVisible();
    await page.setViewportSize(PHONE);
    await expect(panel(page)).toBeHidden();
    await page.setViewportSize(DESKTOP);
    await expect(panel(page)).toBeVisible(); // desktop preference is open now
  });
});

test.describe('desktop focus and menus (D5)', () => {
  test('the desktop panel is not modal and does not trap focus', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await expect(panel(page)).not.toHaveAttribute('role', 'dialog');
    await expect(panel(page)).not.toHaveAttribute('aria-modal', /.*/);
    expect(await page.getByTestId('activity-bar').evaluate((b) => b.hasAttribute('inert'))).toBe(false);
    expect(await page.locator('main').evaluate((m) => !!m.closest('[inert]'))).toBe(false);
    await expect(page.getByTestId('sidebar-backdrop')).toHaveCount(0);
    await links(page).first().focus();
    let left = false;
    for (let i = 0; i < 12 && !left; i++) {
      await page.keyboard.press('Tab');
      left = !(await focusInside(panel(page)));
    }
    expect(left).toBe(true);
    await page.keyboard.press('Escape');
    await expect(panel(page)).toBeVisible();
  });

  test('Escape closes an open menu only, and a menu does not trigger a shell action', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await page.getByTestId('user-menu').click();
    await expect(page.getByTestId('user-menu-list')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.getByTestId('user-menu-list')).toHaveCount(0);
    await expect(page.getByTestId('user-menu')).toBeFocused();
    await expect(panel(page)).toBeVisible();
    expect(await stored(page)).toBeNull();

    // Opening the other menu replaces the first; picking a mode closes it and leaves selection and panel alone.
    await page.getByTestId('user-menu').click();
    await page.getByTestId('theme-toggle').click();
    await expect(page.getByTestId('user-menu-list')).toHaveCount(0);
    await expect(page.getByTestId('theme-options')).toBeVisible();
    await page.getByTestId('theme-dark').click();
    await expect(page.getByTestId('theme-options')).toHaveCount(0);
    await expect(page.getByTestId('theme-toggle')).toBeFocused();
    await expect(selectedLabels(page)).toHaveText(['Catalogue']);
    await expect(panel(page)).toBeVisible();
    expect(await stored(page)).toBeNull();

    // An outside click closes a menu.
    await page.getByTestId('theme-toggle').click();
    await page.getByTestId('shell-page-title').click();
    await expect(page.getByTestId('theme-options')).toHaveCount(0);
  });

  test('menu keyboard: arrows move, Escape returns focus to the button', async ({ page }) => {
    await boot(page, '/catalogue/product');
    await page.getByTestId('theme-toggle').focus();
    await page.keyboard.press('Enter');
    await expect(page.getByTestId('theme-light')).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await expect(page.getByTestId('theme-dark')).toBeFocused();
    await page.keyboard.press('End');
    await expect(page.getByTestId('theme-system')).toBeFocused();
    await page.keyboard.press('ArrowDown');
    await expect(page.getByTestId('theme-light')).toBeFocused();
    await page.keyboard.press('Escape');
    await expect(page.getByTestId('theme-toggle')).toBeFocused();
    await expect(page.getByTestId('theme-options')).toHaveCount(0);
  });

  test('dev switching, sign-out and the bell stay in the activity bar', async ({ page }) => {
    await boot(page, '/catalogue/product');
    const bar = page.getByTestId('activity-bar');
    await expect(bar.getByTestId('user-control')).toBeVisible();
    await expect(bar.getByTestId('theme-toggle')).toBeVisible();
    await page.getByTestId('user-menu').click();
    for (const u of DEV_USERS.filter((d) => d.name !== 'manager.dev')) await expect(page.getByTestId(`switch-${u.name}`)).toBeVisible();
    await expect(page.getByTestId('switch-manager.dev')).toHaveCount(0);
    await expect(page.getByTestId('sign-out')).toBeVisible();
  });
});
