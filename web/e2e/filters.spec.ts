// Filter bar and query columns on the query-based ProductList (web-renderer: Filter bar, Columns by path).
// Mock-only: the runtime serves the query list page from group 8 on; smoke.spec.ts covers the real runtime.
import { expect } from '@playwright/test';
import { BRANDS, mockApi, product, test } from './fixtures';
import type { Page } from '@playwright/test';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';

const PRODUCTS = () => [
  product(1, 'Alpha'),
  { ...product(2, 'Beta', '20.00', 'SKU-2', BRANDS[1]), status: 'Draft' as const },
  product(3, 'Gamma', '30.00', 'SKU-3', null),
];

/** Waits for the list request that matches, while `act` runs. */
const listRequest = (page: Page, act: () => Promise<unknown>, pred: (u: URL) => boolean = () => true) =>
  Promise.all([
    page.waitForRequest((r) => r.url().includes('/api/list/catalogue/ProductList') && pred(new URL(r.url()))),
    act(),
  ]).then(([r]) => new URL(r.url()));

/** The visible rows: table rows from md, cards below. */
const rows = (page: Page, phone: boolean) => page.getByTestId(phone ? 'card' : 'grid-row');

test.describe('filter bar', () => {
  test('filter by status sends f=status:eq:Active and page=1 and shows a chip', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await expect(rows(page, isPhone(ti))).toHaveCount(3);
    const bar = page.getByTestId('filter-bar');
    await bar.getByTestId('filter-field').selectOption('status');
    await bar.getByTestId('filter-op').selectOption('eq');
    await bar.getByTestId('filter-value').selectOption('Active');
    const url = await listRequest(page, () => bar.getByTestId('filter-add').click(), (u) => u.searchParams.has('f'));
    expect(url.searchParams.getAll('f')).toEqual(['status:eq:Active']);
    expect(url.searchParams.get('page')).toBe('1');
    await expect(page.getByTestId('filter-chip')).toHaveText(['Status eq Active×']);
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
  });

  test('a query list sends no sort until a header is clicked', async ({ page }) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('row-count')).toHaveText('3 rows');
    const first = mock.listRequests[0];
    expect(first.pathname).toBe('/api/list/catalogue/ProductList');
    expect(first.searchParams.has('sort')).toBe(false);
    expect(first.searchParams.has('dir')).toBe(false);
  });

  test('adding a filter returns to page 1', async ({ page }, ti) => {
    test.skip(isPhone(ti), 'paging is the same on both projects');
    const many = Array.from({ length: 25 }, (_, i) => product(i + 1, `P${String(i + 1).padStart(2, '0')}`));
    await mockApi(page, many, { queryList: true });
    await page.goto('/catalogue/product');
    await listRequest(page, () => page.getByTestId('next').click(), (u) => u.searchParams.get('page') === '2');
    await page.getByTestId('filter-field').selectOption('name');
    await page.getByTestId('filter-op').selectOption('startsWith');
    await page.getByTestId('filter-value').fill('p1');
    const url = await listRequest(page, () => page.getByTestId('filter-add').click(), (u) => u.searchParams.has('f'));
    expect(url.searchParams.getAll('f')).toEqual(['name:startsWith:p1']);
    expect(url.searchParams.get('page')).toBe('1');
    await expect(page.getByTestId('pager-status')).toHaveText('Rows 1–10 of 10');
  });

  test('removing a filter requests the list without f', async ({ page }, ti) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await page.getByTestId('filter-field').selectOption('status');
    await page.getByTestId('filter-value').selectOption('Active');
    await listRequest(page, () => page.getByTestId('filter-add').click(), (u) => u.searchParams.has('f'));
    await expect(page.getByTestId('filter-chip')).toHaveCount(1);
    const n = mock.listRequests.length;
    const url = await listRequest(page, () => page.getByTestId('filter-remove').click());
    expect(url.searchParams.has('f')).toBe(false);
    expect(url.searchParams.get('page')).toBe('1');
    await expect(page.getByTestId('filter-chip')).toHaveCount(0);
    await expect(rows(page, isPhone(ti))).toHaveCount(3);
    expect(mock.listRequests.length).toBeGreaterThan(n);
  });

  test('two filters are sent as repeated f parameters', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await page.getByTestId('filter-field').selectOption('status');
    await page.getByTestId('filter-value').selectOption('Active');
    await listRequest(page, () => page.getByTestId('filter-add').click(), (u) => u.searchParams.has('f'));
    await page.getByTestId('filter-field').selectOption('sku');
    await page.getByTestId('filter-op').selectOption('eq');
    await page.getByTestId('filter-value').fill('SKU-1');
    const url = await listRequest(page, () => page.getByTestId('filter-add').click(), (u) => u.searchParams.getAll('f').length === 2);
    expect(url.searchParams.getAll('f')).toEqual(['status:eq:Active', 'sku:eq:SKU-1']);
    await expect(page.getByTestId('filter-chip')).toHaveText(['Status eq Active×', 'Sku eq SKU-1×']);
    await expect(rows(page, isPhone(ti))).toHaveCount(1);
  });

  test('brand through the lookup sends f=brand:eq:3 and the chip shows Lumina', async ({ page }, ti) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await page.getByTestId('filter-field').selectOption('brand');
    await expect(page.getByTestId('filter-op')).toHaveValue('eq');
    await page.getByTestId('field-brand').fill('lum');
    await page.getByTestId('options-brand').getByRole('option', { name: 'Lumina' }).click();
    expect(mock.lookupRequests.at(-1)!.pathname).toBe('/api/lookup/catalogue/Brand');
    const url = await listRequest(page, () => page.getByTestId('filter-add').click(), (u) => u.searchParams.has('f'));
    expect(url.searchParams.getAll('f')).toEqual(['brand:eq:3']);
    await expect(page.getByTestId('filter-chip')).toHaveText(['Brand eq Lumina×']);
    await expect(rows(page, isPhone(ti))).toHaveCount(1);
    // The lookup is cleared for the next filter.
    await expect(page.getByTestId('field-brand')).toHaveValue('');
    await expect(page.getByTestId('filter-add')).toBeDisabled();
  });

  test('isNull on an optional reference sends true', async ({ page }, ti) => {
    const ps = PRODUCTS();
    ps[0] = { ...ps[0], category: null };
    await mockApi(page, ps, { queryList: true });
    await page.goto('/catalogue/product');
    await page.getByTestId('filter-field').selectOption('category');
    await page.getByTestId('filter-op').selectOption('isNull');
    await expect(page.getByTestId('filter-value')).toHaveValue('true');
    const url = await listRequest(page, () => page.getByTestId('filter-add').click(), (u) => u.searchParams.has('f'));
    expect(url.searchParams.getAll('f')).toEqual(['category:isNull:true']);
    await expect(page.getByTestId('filter-chip')).toHaveText(['Category isNull true×']);
    await expect(rows(page, isPhone(ti))).toHaveCount(1);
  });

  test('a 400 shows its message in list-errors', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { queryList: true, staleFilter: true });
    await page.goto('/catalogue/product');
    await page.getByTestId('filter-field').selectOption('price');
    await page.getByTestId('filter-op').selectOption('lt');
    await page.getByTestId('filter-value').fill('100');
    await page.getByTestId('filter-add').click();
    await expect(page.getByTestId('list-errors')).toHaveText("Filter 'price' is not allowed; allowed filters: sku, name, brand, category, status.");
    await page.getByTestId('filter-remove').click();
    await expect(page.getByTestId('list-errors')).toHaveCount(0);
    await expect(page.getByTestId('row-count')).toHaveText('3 rows');
  });

  test('a page without filters shows no bar', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS());
    await page.goto('/catalogue/product');
    await expect(rows(page, isPhone(ti))).toHaveCount(3);
    await expect(page.getByTestId('filter-bar')).toHaveCount(0);
  });
});

test.describe('query columns', () => {
  test('brand.name shows Lumina from a query row and nothing when null', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    if (isPhone(ti)) {
      const brand = (i: number) => page.getByTestId('card').nth(i).locator('div', { hasText: 'Brand name' }).locator('span').nth(1);
      await expect(page.getByTestId('card')).toHaveCount(3);
      await expect(brand(0)).toHaveText('Lumina');
      await expect(brand(2)).toHaveText('');
    } else {
      await expect(page.getByRole('columnheader', { name: 'Brand name' })).toBeVisible();
      const cells = page.locator('td[data-col="brand.name"]');
      await expect(cells).toHaveText(['Lumina', 'Sonora', '']);
      await expect(page.locator('td[data-col="status"]').first()).toHaveText('Active');
    }
  });

  test('phone layout with the filter bar has no horizontal scroll', async ({ page }, ti) => {
    test.skip(!isPhone(ti), 'phone viewport only');
    await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('filter-bar')).toBeVisible();
    await page.getByTestId('filter-field').selectOption('brand');
    await page.getByTestId('field-brand').fill('lum');
    await page.getByTestId('options-brand').getByRole('option', { name: 'Lumina' }).click();
    await page.getByTestId('filter-add').click();
    await expect(page.getByTestId('filter-chip')).toHaveCount(1);
    const { scroll, client } = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }));
    expect(scroll).toBeLessThanOrEqual(client);
  });
});
