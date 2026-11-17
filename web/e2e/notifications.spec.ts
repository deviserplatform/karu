// Mock-only cases for the notification bell and My notifications (web-renderer: Notification bell, My notifications
// page, Message text is shown as text, Record link and mark as read). The mocks follow design D11 and D12 exactly.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { BRANDS, COMMIT, DEV_USERS, metadata, mockApi, mockSession, product, test } from './fixtures';
import { clickNav } from './navigation-helpers';

type TI = { project: { name: string } };
const isPhone = (ti: TI) => ti.project.name === 'phone';
const L = (key: string, text: string) => ({ key, text });

/** Design D12: the page, inserted before the approvals page, and the top-level block (after `pages`). */
const NOTIFICATIONS_BLOCK = { page: 'karu.MyNotifications', unreadEndpoint: '/api/notifications/unread', readAllEndpoint: '/api/notifications/read-all' };
const MY_NOTIFICATIONS_PAGE = {
  name: 'karu.MyNotifications', template: 'notifications', route: 'notifications', title: L('karu.pages.MyNotifications', 'My notifications'),
  isDefault: true, dataEndpoint: '/api/notifications',
};

/** Item of GET /api/notifications (design D11). */
export interface MockItem {
  id: number;
  definition: string;
  message: { key: string; text: string };
  createdAt: string;
  readAt: string | null;
  record: { entity: string; id: number; detailPage: string | null } | null;
}

export const item = (id: number, text: string, o: Partial<MockItem> = {}): MockItem => ({
  id, definition: 'Catalogue.ProductAwaitsApproval', message: L('catalogue.notifications.productAwaitsApproval', text),
  createdAt: `2026-11-11T10:${String(id % 60).padStart(2, '0')}:00.000Z`, readAt: null,
  record: { entity: 'Catalogue.Product', id: 7, detailPage: 'ProductDetail' }, ...o,
});

const unauthenticated = { status: 401, json: { errors: [{ field: null, code: 'unauthenticated', message: 'Sign in to use this application.' }] } };

interface Failure { status: number; json: unknown }
interface NotificationsMock {
  /** Items in storage order; the list answers them by id descending. */
  items: MockItem[];
  /** When set, the unread endpoint answers this count instead of the number of unread items. */
  count: number | null;
  /** Answers the next unread, list, read or read-all request(s) with these, one each, in order. */
  failures: { unread: Failure[]; list: Failure[]; read: Failure[]; readAll: Failure[] };
  unreadRequests: number;
  listRequests: URL[];
  reads: number[];
  readAlls: number;
}

/** Mocks the notification endpoints (design D11). Call it after mockApi/mockSession: the later route wins. */
async function mockNotifications(page: Page, items: MockItem[]): Promise<NotificationsMock> {
  const m: NotificationsMock = {
    items: [...items], count: null, failures: { unread: [], list: [], read: [], readAll: [] }, unreadRequests: 0, listRequests: [], reads: [], readAlls: 0,
  };
  const unread = () => m.items.filter((i) => !i.readAt).length;
  await page.route('**/api/notifications**', (r) => {
    const req = r.request();
    const url = new URL(req.url());
    const path = url.pathname;
    if (req.method() === 'GET' && path === '/api/notifications/unread') {
      m.unreadRequests++;
      const f = m.failures.unread.shift();
      return f ? r.fulfill(f) : r.fulfill({ json: { count: m.count ?? unread() } });
    }
    if (req.method() === 'GET' && path === '/api/notifications') {
      m.listRequests.push(url);
      const f = m.failures.list.shift();
      if (f) return r.fulfill(f);
      const pageNo = Number(url.searchParams.get('page') ?? '1'), size = Number(url.searchParams.get('size') ?? '25');
      const sorted = [...m.items].sort((a, b) => b.id - a.id);
      return r.fulfill({ json: { items: sorted.slice((pageNo - 1) * size, pageNo * size), total: sorted.length, unread: unread(), page: pageNo, size } });
    }
    if (req.method() === 'POST' && path === '/api/notifications/read-all') {
      m.readAlls++;
      const f = m.failures.readAll.shift();
      if (f) return r.fulfill(f);
      const open = m.items.filter((i) => !i.readAt);
      open.forEach((i) => (i.readAt = new Date().toISOString()));
      return r.fulfill({ json: { marked: open.length } });
    }
    const one = path.match(/^\/api\/notifications\/(\d+)\/read$/);
    if (req.method() === 'POST' && one) {
      const id = Number(one[1]);
      m.reads.push(id);
      const f = m.failures.read.shift();
      if (f) return r.fulfill(f);
      const target = m.items.find((i) => i.id === id);
      if (!target) return r.fulfill({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: 'Notification was not found.' }] } });
      target.readAt ??= new Date().toISOString();
      return r.fulfill({ json: { id, readAt: target.readAt } });
    }
    return r.fulfill({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: 'Not found.' }] } });
  });
  return m;
}

interface Setup { block?: boolean; user?: string | null; products?: ReturnType<typeof product>[] }

/** Product mocks, the session and the metadata with (or without) the notifications page and block. */
async function setup(page: Page, items: MockItem[], o: Setup = {}): Promise<NotificationsMock> {
  await mockApi(page, o.products ?? [product(7, '55" OLED TV', '1299.00', 'TV-55-OLED', BRANDS[0])]);
  const user = o.user === undefined ? 'manager.dev' : o.user;
  await mockSession(page, { user, devUsers: DEV_USERS });
  if (o.block !== false) {
    await page.route('**/api/metadata', (r) => {
      const base = metadata(COMMIT, { brands: true });
      return r.fulfill({ json: { ...base, pages: [...base.pages, MY_NOTIFICATIONS_PAGE], notifications: NOTIFICATIONS_BLOCK } });
    });
  }
  return mockNotifications(page, items);
}

const rows = (page: Page, ti: TI) => (isPhone(ti) ? page.getByTestId('notification-card') : page.getByTestId('notification-row'));

test.describe('notification bell', () => {
  test('unread count, and the bell opens /notifications', async ({ page }) => {
    const m = await setup(page, [item(1, 'One'), item(2, 'Two'), item(3, 'Three'), item(4, 'Four', { readAt: '2026-11-11T09:00:00.000Z' })]);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('notification-bell')).toBeVisible();
    await expect(page.getByTestId('notification-bell')).toHaveAttribute('aria-label', 'Notifications');
    await expect(page.getByTestId('notification-count')).toHaveText('3');
    // The activity bar's bottom controls: the bell comes before the theme picker and the user menu.
    const bell = await page.getByTestId('notification-bell').boundingBox();
    const picker = await page.getByTestId('theme-toggle').boundingBox();
    const menu = await page.getByTestId('user-control').boundingBox();
    expect(bell!.y + bell!.height).toBeLessThanOrEqual(picker!.y + 1);
    expect(picker!.y + picker!.height).toBeLessThanOrEqual(menu!.y + 1);
    await page.getByTestId('notification-bell').click();
    await expect(page).toHaveURL(/\/notifications$/);
    await expect(page.getByTestId('page-title')).toHaveText('My notifications');
    expect(m.unreadRequests).toBeGreaterThan(0);
  });

  test('the count is refreshed after navigation', async ({ page }) => {
    const m = await setup(page, [], {});
    m.count = 3;
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('notification-count')).toHaveText('3');
    m.count = 4;
    await clickNav(page, 'Brands');
    await expect(page).toHaveURL(/\/catalogue\/brand$/);
    await expect(page.getByTestId('notification-count')).toHaveText('4');
  });

  test('the count is refreshed on window focus', async ({ page }) => {
    const m = await setup(page, []);
    m.count = 1;
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('notification-count')).toHaveText('1');
    m.count = 2;
    await page.evaluate(() => window.dispatchEvent(new Event('focus')));
    await expect(page.getByTestId('notification-count')).toHaveText('2');
  });

  test('metadata without notifications: no bell and the unread endpoint is never requested', async ({ page }) => {
    const seen: string[] = [];
    page.on('request', (req) => {
      const path = new URL(req.url()).pathname;
      if (path.startsWith('/api/notifications')) seen.push(path);
    });
    await setup(page, [item(1, 'One')], { block: false });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
    await expect(page.getByTestId('notification-bell')).toHaveCount(0);
    await clickNav(page, 'Brands');
    await expect(page.getByTestId('page-title')).toHaveText('Brands');
    expect(seen).toEqual([]);
  });

  test('no signed-in user: no bell and no request', async ({ page }) => {
    const m = await setup(page, [item(1, 'One')], { user: null });
    // Without a user the session mock asks for sign-in; a runtime without sessions has no user either.
    await page.route('**/api/session', (r) => r.fulfill({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: 'Not found.' }] } }));
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page.getByTestId('notification-bell')).toHaveCount(0);
    expect(m.unreadRequests).toBe(0);
  });

  test('a 401 from the unread endpoint hides the bell', async ({ page }) => {
    const m = await setup(page, [item(1, 'One')]);
    m.failures.unread.push(unauthenticated);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect.poll(() => m.unreadRequests).toBeGreaterThan(0);
    await expect(page.getByTestId('notification-bell')).toHaveCount(0);
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
  });

  test('the count is hidden at 0 and shown as 99+ above 99', async ({ page }) => {
    const m = await setup(page, []);
    m.count = 0;
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('notification-bell')).toBeVisible();
    await expect(page.getByTestId('notification-count')).toHaveCount(0);
    m.count = 99;
    await page.evaluate(() => window.dispatchEvent(new Event('focus')));
    await expect(page.getByTestId('notification-count')).toHaveText('99');
    m.count = 100;
    await page.evaluate(() => window.dispatchEvent(new Event('focus')));
    await expect(page.getByTestId('notification-count')).toHaveText('99+');
  });
});

test.describe('my notifications page', () => {
  test('items: newest first with text, time and an unread marker; cards on phone, a table on desktop', async ({ page }, ti) => {
    const m = await setup(page, [
      item(1, 'Product NT-0 (Old) awaits your approval', { readAt: '2026-11-11T09:30:00.000Z' }),
      item(2, 'Product NT-1 (Lamp) awaits your approval'),
    ]);
    await page.goto('/notifications');
    await expect(page.getByTestId('page-title')).toHaveText('My notifications');
    await expect(rows(page, ti)).toHaveCount(2);
    const [first, second] = [rows(page, ti).nth(0), rows(page, ti).nth(1)];
    await expect(first.getByTestId('notification-text')).toHaveText('Product NT-1 (Lamp) awaits your approval');
    await expect(first.getByTestId('notification-unread')).toHaveCount(1);
    await expect(first.locator('[data-col="createdAt"]')).toContainText('2026');
    await expect(second.getByTestId('notification-text')).toHaveText('Product NT-0 (Old) awaits your approval');
    await expect(second.getByTestId('notification-unread')).toHaveCount(0);
    expect(m.listRequests).toHaveLength(1);
    expect(m.listRequests[0].search).toBe('?page=1&size=25');
    if (isPhone(ti)) {
      await expect(page.getByTestId('notifications-grid')).toBeHidden();
      await expect(page.getByTestId('notification-cards')).toBeVisible();
    } else {
      await expect(page.getByTestId('notification-cards')).toBeHidden();
      await expect(page.getByTestId('notifications-grid')).toBeVisible();
    }
  });

  test('nothing yet', async ({ page }, ti) => {
    await setup(page, []);
    await page.goto('/notifications');
    await expect(page.getByTestId('notifications-empty')).toHaveText('No notifications yet.');
    await expect(rows(page, ti)).toHaveCount(0);
    await expect(page.getByTestId('notification-mark-all')).toHaveCount(0);
    await expect(page.getByTestId('notifications-next')).toBeDisabled();
  });

  test('next page requests page=2&size=25', async ({ page }, ti) => {
    const m = await setup(page, Array.from({ length: 30 }, (_, i) => item(i + 1, `Notification ${i + 1}`)));
    await page.goto('/notifications');
    await expect(rows(page, ti)).toHaveCount(25);
    await expect(page.getByTestId('notifications-pager-status')).toHaveText('Notifications 1–25 of 30');
    await page.getByTestId('notifications-next').click();
    await expect(rows(page, ti)).toHaveCount(5);
    await expect(rows(page, ti).first().getByTestId('notification-text')).toHaveText('Notification 5');
    await expect(page.getByTestId('notifications-next')).toBeDisabled();
    expect(m.listRequests[m.listRequests.length - 1].search).toBe('?page=2&size=25');
    await page.getByTestId('notifications-prev').click();
    await expect(rows(page, ti)).toHaveCount(25);
    expect(m.listRequests[m.listRequests.length - 1].search).toBe('?page=1&size=25');
  });

  test('markup in a record value is shown as text', async ({ page }, ti) => {
    const text = 'Product <img src=x onerror=alert(1)> awaits your approval';
    await setup(page, [item(1, text, { record: null }), item(2, '<b>bold</b> & <script>window.__x = 1</script>', { record: null })]);
    const dialogs: string[] = [];
    page.on('dialog', (d) => { dialogs.push(d.message()); void d.dismiss(); });
    await page.goto('/notifications');
    await expect(rows(page, ti)).toHaveCount(2);
    await expect(rows(page, ti).nth(1).getByTestId('notification-text')).toHaveText(text);
    await expect(rows(page, ti).nth(0).getByTestId('notification-text')).toHaveText('<b>bold</b> & <script>window.__x = 1</script>');
    await expect(page.getByTestId('notifications-page').locator('img, b, script')).toHaveCount(0);
    expect(await page.evaluate(() => (window as unknown as Record<string, unknown>)['__x'])).toBeUndefined();
    expect(dialogs).toEqual([]);
  });

  test('open the record posts the read and shows the detail page', async ({ page }, ti) => {
    const m = await setup(page, [item(12, 'Product TV-55-OLED awaits your approval')]);
    await page.goto('/notifications');
    const link = rows(page, ti).first().getByTestId('notification-link');
    await expect(link).toHaveAttribute('href', '/catalogue/product/7');
    await link.click();
    await expect(page).toHaveURL(/\/catalogue\/product\/7$/);
    await expect(page.getByTestId('field-sku')).toHaveValue('TV-55-OLED');
    expect(m.reads).toEqual([12]);
    await expect(page.getByTestId('notification-count')).toHaveCount(0);
  });

  test('mark one: the row loses its marker and the count goes away', async ({ page }, ti) => {
    const m = await setup(page, [item(1, 'Only one')]);
    await page.goto('/notifications');
    await expect(page.getByTestId('notification-count')).toHaveText('1');
    await rows(page, ti).first().getByTestId('notification-mark-read').click();
    await expect(rows(page, ti).first().getByTestId('notification-unread')).toHaveCount(0);
    await expect(rows(page, ti).first().getByTestId('notification-mark-read')).toHaveCount(0);
    await expect(page.getByTestId('notification-count')).toHaveCount(0);
    expect(m.reads).toEqual([1]);
  });

  test('mark all as read updates the rows and the bell', async ({ page }, ti) => {
    const m = await setup(page, [item(1, 'A'), item(2, 'B'), item(3, 'C', { readAt: '2026-11-11T09:00:00.000Z' })]);
    await page.goto('/notifications');
    await expect(page.getByTestId('notification-count')).toHaveText('2');
    await expect(rows(page, ti).getByTestId('notification-unread')).toHaveCount(2);
    await page.getByTestId('notification-mark-all').click();
    await expect(rows(page, ti).getByTestId('notification-unread')).toHaveCount(0);
    await expect(page.getByTestId('notification-count')).toHaveCount(0);
    await expect(page.getByTestId('notification-mark-all')).toHaveCount(0);
    expect(m.readAlls).toBe(1);
  });

  test('no detail page: the text is shown without a link', async ({ page }, ti) => {
    await setup(page, [
      item(1, 'Hidden record', { record: { entity: 'Catalogue.Product', id: 9, detailPage: null } }),
      item(2, 'No record', { record: null }),
    ]);
    await page.goto('/notifications');
    await expect(rows(page, ti)).toHaveCount(2);
    await expect(rows(page, ti).nth(0).getByTestId('notification-text')).toHaveText('No record');
    await expect(rows(page, ti).nth(1).getByTestId('notification-text')).toHaveText('Hidden record');
    await expect(rows(page, ti).getByTestId('notification-link')).toHaveCount(0);
  });

  test('a failed mark shows the error and keeps the row unread', async ({ page }, ti) => {
    const m = await setup(page, [item(1, 'Stays unread')]);
    m.failures.read.push({ status: 500, json: { errors: [{ field: null, code: 'notificationFailed', message: 'Notifications could not be updated.' }] } });
    await page.goto('/notifications');
    await rows(page, ti).first().getByTestId('notification-mark-read').click();
    await expect(page.getByTestId('notifications-errors')).toHaveText('Notifications could not be updated.');
    await expect(rows(page, ti).first().getByTestId('notification-unread')).toHaveCount(1);
    await expect(page.getByTestId('notification-count')).toHaveText('1');
    // A later success clears the message.
    await rows(page, ti).first().getByTestId('notification-mark-read').click();
    await expect(rows(page, ti).first().getByTestId('notification-unread')).toHaveCount(0);
    await expect(page.getByTestId('notifications-errors')).toHaveCount(0);
  });

  test('a failed list shows the error', async ({ page }, ti) => {
    const m = await setup(page, [item(1, 'x')]);
    m.failures.list.push({ status: 500, json: { errors: [{ field: null, code: 'error', message: 'boom' }] } });
    await page.goto('/notifications');
    await expect(page.getByTestId('notifications-errors')).toHaveText('boom');
    await expect(rows(page, ti)).toHaveCount(0);
    await expect(page.getByTestId('notifications-empty')).toHaveCount(0);
  });
});
