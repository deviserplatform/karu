// Views on the query-based ProductList (web-renderer: Views from navigation, View picker on list pages, Views and user
// filters combine). Mock-only: the runtime serves views from add-views group 6 on; smoke.spec.ts covers the real runtime.
import { expect } from '@playwright/test';
import { mockApi, product, test } from './fixtures';
import { clickNav, navLink, openGroup } from './navigation-helpers';
import type { Page } from '@playwright/test';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';

/** Alpha and Gamma are Active, Beta is Draft; nothing is Discontinued. */
const PRODUCTS = () => [
  product(1, 'Alpha', '10.00', 'TV-1'),
  { ...product(2, 'Beta', '20.00', 'TV-2'), status: 'Draft' as const },
  { ...product(3, 'Gamma', '30.00', 'SKU-3'), status: 'Draft' as const },
  product(4, 'Delta', '40.00', 'TV-4'),
];

const LIST = '/api/list/catalogue/ProductList';

/** Waits for the list request that matches, while `act` runs. */
const listRequest = (page: Page, act: () => Promise<unknown>, pred: (u: URL) => boolean = () => true) =>
  Promise.all([page.waitForRequest((r) => r.url().includes(LIST) && pred(new URL(r.url()))), act()]).then(([r]) => new URL(r.url()));

/** The visible rows: table rows from md, cards below. */
const rows = (page: Page, phone: boolean) => page.getByTestId(phone ? 'card' : 'grid-row');
const picker = (page: Page) => page.getByTestId('view-picker');

/** Adds the user filter `Sku startsWith tv` and waits for its request. */
const addSkuFilter = (page: Page) =>
  listRequest(
    page,
    async () => {
      await page.getByTestId('filter-field').selectOption('sku');
      await page.getByTestId('filter-op').selectOption('startsWith');
      await page.getByTestId('filter-value').fill('tv');
      await page.getByTestId('filter-add').click();
    },
    (u) => u.searchParams.has('f'),
  );

test.describe('views from navigation', () => {
  test('open a view from the navigation', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { views: true, viewNav: true });
    await page.goto('/catalogue/product');
    await expect(rows(page, isPhone(ti))).toHaveCount(4);
    await expect(await navLink(page, 'Products')).toHaveAttribute('aria-current', 'page');

    const url = await listRequest(page, () => clickNav(page, 'Draft products'), (u) => u.searchParams.has('view'));
    expect(url.search).toBe('?view=DraftProducts&page=1&size=20');
    await expect(page).toHaveURL(/\/catalogue\/product\?view=DraftProducts$/);
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
    await expect(await navLink(page, 'Draft products')).toHaveAttribute('aria-current', 'page');
    await expect(await navLink(page, 'Products')).not.toHaveAttribute('aria-current', /.*/);
    await expect(await navLink(page, 'Active products')).not.toHaveAttribute('aria-current', /.*/);
    await expect(picker(page).getByTestId('view-DraftProducts')).toHaveAttribute('aria-current', 'page');

    // Back to the item without a view: the list is requested without `view` and `Products` is current again.
    const back = await listRequest(page, () => clickNav(page, 'Products'), (u) => !u.searchParams.has('view'));
    expect(back.searchParams.get('page')).toBe('1');
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(await navLink(page, 'Products')).toHaveAttribute('aria-current', 'page');
    await expect(await navLink(page, 'Draft products')).not.toHaveAttribute('aria-current', /.*/);
  });

  test('Products stays current on a product detail page', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { views: true, viewNav: true });
    await page.goto('/catalogue/product/1');
    await expect(page.getByTestId('page-title')).toHaveText('Product');
    await expect(await navLink(page, 'Products')).toHaveAttribute('aria-current', 'page');
    await expect(await navLink(page, 'Draft products')).not.toHaveAttribute('aria-current', /.*/);
  });

  test('start route with a view', async ({ page }, ti) => {
    const mock = await mockApi(page, PRODUCTS(), { views: true, viewNav: true, startRoute: 'catalogue/product?view=DraftProducts' });
    await page.goto('/');
    await expect(page).toHaveURL(/\/catalogue\/product\?view=DraftProducts$/);
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
    expect(mock.listRequests.map((u) => u.searchParams.get('view'))).toEqual(['DraftProducts']);
    await expect(await navLink(page, 'Draft products')).toHaveAttribute('aria-current', 'page');
  });

  test('runtime without views', async ({ page }, ti) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/');
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(rows(page, isPhone(ti))).toHaveCount(4);
    await expect(picker(page)).toHaveCount(0);
    await openGroup(page);
    await expect(page.getByTestId('nav').getByRole('link')).toHaveText(['Products']);
    expect(mock.listRequests.length).toBeGreaterThan(0);
    for (const u of mock.listRequests) expect(u.searchParams.has('view')).toBe(false);
  });
});

test.describe('view picker', () => {
  test('pick a view on the list', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { views: true });
    await page.goto('/catalogue/product');
    await expect(picker(page).getByRole('link')).toHaveText(['All', 'Draft products', 'Active products', 'Discontinued products']);
    await expect(picker(page).getByTestId('view-all')).toHaveAttribute('aria-current', 'page');
    const url = await listRequest(page, () => picker(page).getByTestId('view-ActiveProducts').click(), (u) => u.searchParams.has('view'));
    expect(url.searchParams.get('view')).toBe('ActiveProducts');
    expect(url.searchParams.get('page')).toBe('1');
    await expect(page).toHaveURL(/\/catalogue\/product\?view=ActiveProducts$/);
    await expect(picker(page).getByTestId('view-ActiveProducts')).toHaveAttribute('aria-current', 'page');
    await expect(picker(page).getByTestId('view-all')).not.toHaveAttribute('aria-current', /.*/);
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
  });

  test('back to all', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { views: true });
    await page.goto('/catalogue/product?view=ActiveProducts');
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
    const url = await listRequest(page, () => picker(page).getByTestId('view-all').click(), (u) => !u.searchParams.has('view'));
    expect(url.searchParams.get('page')).toBe('1');
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(picker(page).getByTestId('view-all')).toHaveAttribute('aria-current', 'page');
    await expect(rows(page, isPhone(ti))).toHaveCount(4);
  });

  test('unknown view in the address', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { views: true });
    const res = page.waitForResponse((r) => r.url().includes(LIST));
    await page.goto('/catalogue/product?view=Bogus');
    const r = await res;
    expect(r.status()).toBe(400);
    expect(await r.json()).toEqual({
      errors: [{ field: 'view', code: 'unknownView', message: "Unknown view 'Bogus' of list page 'catalogue/ProductList'. Views: DraftProducts, ActiveProducts, DiscontinuedProducts." }],
    });
    await expect(page.getByTestId('list-errors')).toHaveText(
      "Unknown view 'Bogus' of list page 'catalogue/ProductList'. Views: DraftProducts, ActiveProducts, DiscontinuedProducts.",
    );
    await expect(picker(page)).toBeVisible();
    await expect(picker(page).locator('[aria-current]')).toHaveCount(0);
    await expect(page.getByTestId('empty')).toHaveCount(0);
    // Picking a declared view recovers.
    await picker(page).getByTestId('view-DraftProducts').click();
    await expect(page.getByTestId('list-errors')).toHaveCount(0);
    await expect(page.getByTestId('row-count')).toHaveText('2 rows');
  });
});

test.describe('views and user filters', () => {
  test('filter inside a view', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { views: true });
    await page.goto('/catalogue/product?view=DraftProducts');
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
    const url = await addSkuFilter(page);
    expect(url.searchParams.getAll('view')).toEqual(['DraftProducts']);
    expect(url.searchParams.getAll('f')).toEqual(['sku:startsWith:tv']);
    expect(url.searchParams.get('page')).toBe('1');
    expect([...url.searchParams.keys()]).toEqual(['view', 'page', 'size', 'f']);
    await expect(page.getByTestId('filter-chip')).toHaveText(['Sku startsWith tv×']);
    await expect(rows(page, isPhone(ti))).toHaveCount(1);
    await expect(page).toHaveURL(/\/catalogue\/product\?view=DraftProducts$/);
  });

  test('switching the view clears filters', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { views: true });
    await page.goto('/catalogue/product?view=DraftProducts');
    await addSkuFilter(page);
    await expect(page.getByTestId('filter-chip')).toHaveText(['Sku startsWith tv×']);
    const url = await listRequest(page, () => picker(page).getByTestId('view-ActiveProducts').click(), (u) => u.searchParams.get('view') === 'ActiveProducts');
    expect(url.search).toBe('?view=ActiveProducts&page=1&size=20');
    expect(url.searchParams.has('f')).toBe(false);
    await expect(page.getByTestId('filter-chip')).toHaveCount(0);
    await expect(rows(page, isPhone(ti))).toHaveCount(2);

    // `All` clears them too.
    await addSkuFilter(page);
    await expect(page.getByTestId('filter-chip')).toHaveCount(1);
    const all = await listRequest(page, () => picker(page).getByTestId('view-all').click(), (u) => !u.searchParams.has('view'));
    expect(all.searchParams.has('f')).toBe(false);
    expect(all.searchParams.get('page')).toBe('1');
    await expect(page.getByTestId('filter-chip')).toHaveCount(0);
  });

  test('switching the view returns to page 1', async ({ page }, ti) => {
    test.skip(isPhone(ti), 'paging is the same on both projects');
    const many = Array.from({ length: 25 }, (_, i) => product(i + 1, `P${String(i + 1).padStart(2, '0')}`));
    await mockApi(page, many, { views: true });
    await page.goto('/catalogue/product?view=ActiveProducts');
    await listRequest(page, () => page.getByTestId('next').click(), (u) => u.searchParams.get('page') === '2');
    await expect(page.getByTestId('pager-status')).toHaveText('Rows 21–25 of 25');
    const url = await listRequest(page, () => picker(page).getByTestId('view-all').click(), (u) => !u.searchParams.has('view'));
    expect(url.searchParams.get('page')).toBe('1');
    await expect(page.getByTestId('pager-status')).toHaveText('Rows 1–20 of 25');
  });

  test('empty view', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { views: true });
    await page.goto('/catalogue/product?view=DiscontinuedProducts');
    await expect(page.getByTestId('empty')).toHaveText('No records match the filters.');
    await expect(page.getByTestId('row-count')).toHaveText('0 rows');
  });

  test('an empty list without a view or filter still invites the first record', async ({ page }) => {
    await mockApi(page, [], { views: true });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('empty')).toHaveText('No records yet. Use the create action to add the first one.');
  });

  test('phone layout with the view picker has no horizontal scroll', async ({ page }, ti) => {
    test.skip(!isPhone(ti), 'phone viewport only');
    await mockApi(page, PRODUCTS(), { views: true, viewNav: true });
    await page.goto('/catalogue/product?view=DraftProducts');
    await expect(picker(page)).toBeVisible();
    await addSkuFilter(page);
    await expect(page.getByTestId('filter-chip')).toHaveCount(1);
    await expect(rows(page, true)).toHaveCount(1);
    const { scroll, client } = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }));
    expect(scroll).toBeLessThanOrEqual(client);
  });
});
