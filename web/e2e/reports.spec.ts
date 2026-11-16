// Report and Max price parameter on the real runtime (web-renderer: Report on the real runtime). The runtime and the
// shared smoke database come from serve.sh; both viewport projects use it, so every test creates its own brand and SKU
// prefix and asserts only on its own rows. Nothing is mocked.
import { type APIRequestContext, type Page, expect, test } from '@playwright/test';

type Ti = { project: { name: string } };
const isPhone = (ti: Ti) => ti.project.name === 'phone';
const unique = (ti: Ti, tag: string) => `${tag}-${ti.project.name}-${Date.now()}`;
const rows = (page: Page, ti: Ti) => (isPhone(ti) ? page.getByTestId('card') : page.getByTestId('grid-row'));

/** Signs the user in through the session API; the cookie is shared with the page. manager.dev is provisioned by this
 * session before any product is created (the sample assigns a ProductApproval to it). */
async function signIn(page: Page, user: string): Promise<APIRequestContext> {
  const res = await page.request.post('/api/session', { data: { user } });
  expect(res.status(), await res.text()).toBe(200);
  return page.request;
}

/** Creates the test's own brand and category, then one product per price (SKU `<prefix>-<n>`). */
async function seed(request: APIRequestContext, ti: Ti, prices: string[]) {
  const brand = unique(ti, 'ReportBrand');
  const category = unique(ti, 'ReportCategory');
  const ids: Record<string, number> = {};
  for (const [entity, name] of [['Brand', brand], ['Category', category]] as const) {
    const res = await request.post(`/api/data/catalogue/${entity}`, { data: { name } });
    expect(res.status(), await res.text()).toBe(201);
    ids[entity] = (await res.json()).id;
  }
  const prefix = unique(ti, 'RPT');
  const skus: string[] = [];
  for (const [i, price] of prices.entries()) {
    const sku = `${prefix}-${i + 1}`;
    const res = await request.post('/api/data/catalogue/Product', {
      data: { sku, name: `Product ${sku}`, brand: ids['Brand'], category: ids['Category'], price, warrantyMonths: 12 },
    });
    expect(res.status(), await res.text()).toBe(201);
    skus.push(sku);
  }
  return { brand, prefix, skus };
}

const navLink = (page: Page, name: string) => page.getByTestId('nav').getByRole('link', { name, exact: true });

test.describe('report on the real runtime', () => {
  test('Manager runs the report: the test brand shows 2 products and 150.01', async ({ page }, ti) => {
    const request = await signIn(page, 'manager.dev');
    const { brand } = await seed(request, ti, ['100.00', '200.02']);
    await page.goto('/');
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
    await navLink(page, 'Brand summary report').click();
    await expect(page).toHaveURL(/\/catalogue\/brand-summary-report$/);
    await expect(page.getByTestId('page-title')).toHaveText('Brand summary report');

    // Min price is required: nothing is requested before it is applied.
    await page.getByTestId('param-minPrice').fill('0');
    const [response] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/api/list/catalogue/BrandSummaryReport') && r.request().method() === 'GET'),
      page.getByTestId('param-apply').click(),
    ]);
    const url = new URL(response.url());
    expect(response.status()).toBe(200);
    expect([...url.searchParams.keys()]).toEqual(['p.minPrice']);
    expect(url.searchParams.get('p.minPrice')).toBe('0');
    const body = await response.json();
    expect(Object.keys(body).sort()).toEqual(['items', 'truncated']);
    expect(body.items.filter((r: { brand: string }) => r.brand === brand)).toEqual([{ brand, products: 2, averagePrice: '150.01' }]);

    const own = rows(page, ti).filter({ hasText: brand });
    await expect(own).toHaveCount(1);
    await expect(own).toContainText('2');
    await expect(own).toContainText('150.01');
    if (!isPhone(ti)) {
      await expect(page.getByTestId('grid').locator('th')).toHaveText(['Brand', 'Products', 'Average price']);
      const cells = own.locator('td');
      await expect(cells).toHaveText([brand, '2', '150.01']);
    }
    await expect(page.getByTestId('action-create')).toHaveCount(0);
  });

  test('Sales does not see the report', async ({ page }) => {
    await signIn(page, 'sales.dev');
    await page.goto('/');
    await expect(page.getByTestId('user-name')).toHaveText('sales.dev');
    await expect(navLink(page, 'Products')).toBeVisible();
    await expect(navLink(page, 'Brand summary report')).toHaveCount(0);
    await expect(page.getByTestId('nav').getByText('Brand summary report')).toHaveCount(0);
  });

  test('Max price on the Products list lists only the 100.00 product of the test', async ({ page }, ti) => {
    const request = await signIn(page, 'manager.dev');
    const { prefix, skus } = await seed(request, ti, ['100.00', '999.00']);
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('page-title')).toHaveText('Products');

    const bar = page.getByTestId('filter-bar');
    await bar.getByTestId('filter-field').selectOption('sku');
    await bar.getByTestId('filter-op').selectOption('startsWith');
    await bar.getByTestId('filter-value').fill(prefix);
    await bar.getByTestId('filter-add').click();
    await expect(page.getByTestId('filter-chip')).toHaveCount(1);
    await expect(rows(page, ti)).toHaveCount(2);

    await page.getByTestId('param-maxPrice').fill('500');
    const [response] = await Promise.all([
      page.waitForResponse((r) => r.url().includes('/api/list/catalogue/ProductList') && new URL(r.url()).searchParams.has('p.maxPrice')),
      page.getByTestId('param-apply').click(),
    ]);
    const url = new URL(response.url());
    expect(response.status()).toBe(200);
    expect(url.searchParams.get('p.maxPrice')).toBe('500');
    expect(url.searchParams.get('page')).toBe('1');
    expect(url.searchParams.getAll('f')).toEqual([`sku:startsWith:${prefix}`]);
    const body = await response.json();
    expect(body.items.map((p: { sku: string }) => p.sku)).toEqual([skus[0]]);
    expect(body.total).toBe(1);

    await expect(rows(page, ti)).toHaveCount(1);
    await expect(rows(page, ti)).toContainText(skus[0]);
    await expect(rows(page, ti)).toContainText('100.00');
    await expect(page.getByText(skus[1])).toHaveCount(0);
    await expect(page.getByText('999.00')).toHaveCount(0);
  });
});
