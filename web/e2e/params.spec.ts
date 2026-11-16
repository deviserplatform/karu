// Parameter form on list pages and the required-parameter wait (web-renderer: Parameter form on list and report pages,
// Required parameters before rows). Mock-only; smoke.spec.ts and group 11 cover the real runtime.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { BRANDS, MAX_PRICE_PARAM, MIN_PRICE_PARAM, ParamMeta, mockApi, mockReport, paramInvalid, product, reply, test } from './fixtures';

const isPhone = (ti: { project: { name: string } }) => ti.project.name === 'phone';
const rows = (page: Page, phone: boolean) => page.getByTestId(phone ? 'card' : 'grid-row');
const PRODUCTS = () => [product(1, 'Alpha', '100.00'), product(2, 'Beta', '300.00', 'SKU-2', BRANDS[1])];

/** Waits for the list request that matches, while `act` runs. */
const listRequest = (page: Page, act: () => Promise<unknown>, pred: (u: URL) => boolean = () => true) =>
  Promise.all([
    page.waitForRequest((r) => r.url().includes('/api/list/catalogue/ProductList') && pred(new URL(r.url()))),
    act(),
  ]).then(([r]) => new URL(r.url()));

const apply = (page: Page) => page.getByTestId('param-apply').click();

test.describe('parameter form on a list page', () => {
  test('Apply a parameter: p.maxPrice=250&page=1 with the view and filters still sent', async ({ page }, ti) => {
    await mockApi(page, PRODUCTS(), { views: true, params: [MAX_PRICE_PARAM] });
    await page.goto('/catalogue/product?view=ActiveProducts');
    await expect(rows(page, isPhone(ti))).toHaveCount(2);
    await expect(page.getByTestId('param-label-maxPrice')).toHaveText('Max price');
    const bar = page.getByTestId('filter-bar');
    await bar.getByTestId('filter-field').selectOption('sku');
    await bar.getByTestId('filter-op').selectOption('startsWith');
    await bar.getByTestId('filter-value').fill('SKU');
    await bar.getByTestId('filter-add').click();
    await expect(page.getByTestId('filter-chip')).toHaveCount(1);
    await page.getByTestId('param-maxPrice').fill('250');
    const url = await listRequest(page, () => apply(page), (u) => u.searchParams.has('p.maxPrice'));
    expect(url.search).toContain('p.maxPrice=250&page=1');
    expect(url.searchParams.get('view')).toBe('ActiveProducts');
    expect(url.searchParams.getAll('f')).toEqual(['sku:startsWith:SKU']);
    await expect(rows(page, isPhone(ti))).toHaveCount(1);
  });

  test('Apply returns to page 1', async ({ page }, ti) => {
    test.skip(isPhone(ti), 'paging is the same on both projects');
    const many = Array.from({ length: 25 }, (_, i) => product(i + 1, `P${String(i + 1).padStart(2, '0')}`, '10.00'));
    await mockApi(page, many, { queryList: true, params: [MAX_PRICE_PARAM] });
    await page.goto('/catalogue/product');
    await listRequest(page, () => page.getByTestId('next').click(), (u) => u.searchParams.get('page') === '2');
    await page.getByTestId('param-maxPrice').fill('50');
    const url = await listRequest(page, () => apply(page), (u) => u.searchParams.has('p.maxPrice'));
    expect(url.searchParams.get('page')).toBe('1');
  });

  test('Empty value not sent', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { queryList: true, params: [MAX_PRICE_PARAM] });
    await page.goto('/catalogue/product');
    await page.getByTestId('param-maxPrice').fill('250');
    await listRequest(page, () => apply(page), (u) => u.searchParams.has('p.maxPrice'));
    await page.getByTestId('param-maxPrice').fill('');
    const url = await listRequest(page, () => apply(page), (u) => !u.searchParams.has('p.maxPrice'));
    expect(url.searchParams.has('p.maxPrice')).toBe(false);
    expect(url.search).not.toContain('p.');
  });

  test('Server error on a parameter shows at the control', async ({ page }) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true, params: [MAX_PRICE_PARAM] });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('param-form')).toBeVisible();
    reply(mock, 'GET', '/api/list/catalogue/ProductList', paramInvalid('maxPrice', 'Max price needs a number such as 12.50.'));
    await page.getByTestId('param-maxPrice').fill('250');
    await apply(page);
    await expect(page.getByTestId('param-error-maxPrice')).toHaveText('Max price needs a number such as 12.50.');
    await expect(page.getByTestId('list-errors')).toHaveCount(0);
  });

  test('a ref parameter with lookup sends the picked id', async ({ page }) => {
    const brandParam: ParamMeta = { field: 'brand', label: { key: 'k', text: 'Brand' }, type: 'ref', lookup: '/api/lookup/catalogue/Brand' };
    await mockApi(page, PRODUCTS(), { queryList: true, params: [brandParam] });
    await page.goto('/catalogue/product');
    await page.getByTestId('field-brand').fill('lum');
    await page.getByTestId('options-brand').getByRole('option', { name: 'Lumina' }).click();
    const url = await listRequest(page, () => apply(page), (u) => u.searchParams.has('p.brand'));
    expect(url.searchParams.get('p.brand')).toBe('3');
  });

  test('a bool parameter offers blank, Yes and No', async ({ page }) => {
    const flag: ParamMeta = { field: 'active', label: { key: 'k', text: 'Active' }, type: 'bool' };
    const mock = await mockApi(page, PRODUCTS(), { queryList: true, params: [flag] });
    await page.goto('/catalogue/product');
    const select = page.getByTestId('param-active');
    await expect(select.locator('option')).toHaveText(['', 'Yes', 'No']);
    await expect(select).toHaveValue('');
    await select.selectOption('Yes');
    expect((await listRequest(page, () => apply(page), (u) => u.searchParams.has('p.active'))).searchParams.get('p.active')).toBe('true');
    await select.selectOption('No');
    expect((await listRequest(page, () => apply(page), (u) => u.searchParams.get('p.active') === 'false')).searchParams.get('p.active')).toBe('false');
    await select.selectOption('');
    const url = await listRequest(page, () => apply(page));
    expect(url.searchParams.has('p.active')).toBe(false);
    await expect.poll(() => mock.listRequests.at(-1)?.search).toBe('?page=1&size=20');
  });

  test('a datetime parameter is sent as UTC ISO', async ({ page }) => {
    const since: ParamMeta = { field: 'since', label: { key: 'k', text: 'Since' }, type: 'datetime' };
    await mockApi(page, PRODUCTS(), { queryList: true, params: [since] });
    await page.goto('/catalogue/product');
    await page.getByTestId('param-since').fill('2026-01-31T09:30');
    const url = await listRequest(page, () => apply(page), (u) => u.searchParams.has('p.since'));
    const expected = await page.evaluate(() => new Date('2026-01-31T09:30').toISOString());
    expect(url.searchParams.get('p.since')).toBe(expected);
    expect(expected).toMatch(/^2026-01-3[01]T\d\d:\d\d:00\.000Z$/);
  });

  test('the client refuses values that do not fit and sends nothing', async ({ page }) => {
    const params: ParamMeta[] = [
      { field: 'count', label: { key: 'k', text: 'Count' }, type: 'int' },
      { field: 'day', label: { key: 'k', text: 'Day' }, type: 'date' },
      { field: 'brandId', label: { key: 'k', text: 'Brand id' }, type: 'ref' },
    ];
    const mock = await mockApi(page, PRODUCTS(), { queryList: true, params });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('param-form')).toBeVisible();
    const before = mock.listRequests.length;
    await page.getByTestId('param-count').fill('1.5');
    await page.getByTestId('param-brandId').fill('0');
    await apply(page);
    await expect(page.getByTestId('param-error-count')).toHaveText('Count needs a whole number.');
    await expect(page.getByTestId('param-error-brandId')).toHaveText('Brand id needs the id of a brand id.');
    expect(mock.listRequests.length).toBe(before);
  });
});

test.describe('required parameters', () => {
  test('Report waits for its parameter: no request, fill-in message', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { report: true });
    const report = await mockReport(page);
    await page.goto('/catalogue/brand-summary-report');
    await expect(page.getByTestId('page-title')).toHaveText('Brand summary report');
    await expect(page.getByTestId('params-required')).toHaveText('Fill in the required parameters to see rows.');
    await page.waitForTimeout(300);
    expect(report.requests).toHaveLength(0);
  });

  test('a list page with a required parameter waits too, and an empty Apply is refused', async ({ page }) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true, params: [MIN_PRICE_PARAM] });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('params-required')).toHaveText('Fill in the required parameters to see rows.');
    await expect(page.getByTestId('param-label-minPrice')).toHaveText('Min price *');
    await apply(page);
    await expect(page.getByTestId('param-error-minPrice')).toHaveText('Min price is required.');
    await page.waitForTimeout(300);
    expect(mock.listRequests).toHaveLength(0);
    await page.getByTestId('param-minPrice').fill('0');
    await listRequest(page, () => apply(page), (u) => u.searchParams.get('p.minPrice') === '0');
    await expect(page.getByTestId('params-required')).toHaveCount(0);
  });

  test('Invalid number not sent', async ({ page }) => {
    await mockApi(page, PRODUCTS(), { report: true });
    const report = await mockReport(page);
    await page.goto('/catalogue/brand-summary-report');
    await page.getByTestId('param-minPrice').fill('12,50');
    await apply(page);
    await expect(page.getByTestId('param-error-minPrice')).toHaveText('Min price needs a number such as 12.50.');
    await page.waitForTimeout(300);
    expect(report.requests).toHaveLength(0);
    await page.getByTestId('param-minPrice').fill('12.50');
    await apply(page);
    await expect.poll(() => report.requests.length).toBe(1);
    await expect(page.getByTestId('param-error-minPrice')).toHaveCount(0);
  });

  test('a page without params sends exactly today\'s requests and shows no form', async ({ page }) => {
    const mock = await mockApi(page, PRODUCTS(), { queryList: true });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('row-count')).toHaveText('2 rows');
    expect(mock.listRequests.map((u) => u.search)).toEqual(['?page=1&size=20']);
    await expect(page.getByTestId('param-form')).toHaveCount(0);
    await expect(page.getByTestId('params-required')).toHaveCount(0);
  });

  test('a data-endpoint list without params sends today\'s request', async ({ page }) => {
    const mock = await mockApi(page, PRODUCTS());
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('row-count')).toHaveText('2 rows');
    expect(mock.listRequests.map((u) => u.search)).toEqual(['?sort=id&dir=asc&page=1&size=20']);
  });
});
