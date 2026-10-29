import { type APIRequestContext, type Page, expect, test } from '@playwright/test';

// Real runtime, freshly migrated pilot database (see serve.sh). Both projects share the database,
// so every test uses its own SKU, brand and category names.
type Ti = { project: { name: string } };
const unique = (ti: Ti, tag: string) => `${tag}-${ti.project.name}-${Date.now()}`;
const sku = unique;

/** The database starts empty: creates a brand and a category through the data API and returns their names. */
async function seed(request: APIRequestContext, ti: Ti) {
  const brand = unique(ti, 'Brand');
  const category = unique(ti, 'Category');
  for (const [entity, name] of [['Brand', brand], ['Category', category]]) {
    const res = await request.post(`/api/data/catalogue/${entity}`, { data: { name } });
    expect(res.status()).toBe(201);
  }
  return { brand, category };
}

/** Types into a lookup and clicks the offered option. */
async function pick(page: Page, field: string, option: string) {
  await page.getByTestId('field-' + field).fill(option);
  await page.getByTestId('options-' + field).getByRole('option', { name: option, exact: true }).click();
  await expect(page.getByTestId('field-' + field)).toHaveValue(option);
}

async function fill(page: Page, refs: { brand: string; category: string }, sku: string, name = '55" OLED TV') {
  await page.getByTestId('field-sku').fill(sku);
  await page.getByTestId('field-name').fill(name);
  await pick(page, 'brand', refs.brand);
  await pick(page, 'category', refs.category);
  await page.getByTestId('field-price').fill('1299.00');
  await page.getByTestId('field-warrantyMonths').fill('24');
  await page.getByTestId('field-status').selectOption('Draft');
}

test('start page shows Products and navigation', async ({ page }) => {
  await page.goto('/');
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  await expect(page.getByTestId('nav-group')).toHaveText('Catalogue');
  for (const name of ['Products', 'Brands', 'Categories'])
    await expect(page.getByTestId('nav').getByRole('link', { name })).toBeVisible();
});

test('create a product and see it in the list', async ({ page, request }, ti) => {
  const refs = await seed(request, ti);
  const s = sku(ti, 'NEW');
  await page.goto('/');
  await page.getByTestId('action-create').click();
  await expect(page).toHaveURL(/\/catalogue\/product\/new$/);
  await fill(page, refs, s);
  await page.getByTestId('save').click();
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  const row = ti.project.name === 'phone' ? page.getByTestId('card') : page.getByTestId('grid-row');
  await expect(row.filter({ hasText: s })).toBeVisible();
  await expect(row.filter({ hasText: s })).toContainText('1,299.00');
  await expect(row.filter({ hasText: s })).toContainText(refs.brand);
  await expect(row.filter({ hasText: s })).toContainText(refs.category);
});

test('duplicate SKU shows the server message under Sku and clears on edit', async ({ page, request }, ti) => {
  const refs = await seed(request, ti);
  const s = sku(ti, 'DUP');
  for (const attempt of [1, 2]) {
    await page.goto('/catalogue/product/new');
    await fill(page, refs, s);
    await page.getByTestId('save').click();
    if (attempt === 1) await expect(page).toHaveURL(/\/catalogue\/product$/);
  }
  await expect(page).toHaveURL(/\/catalogue\/product\/new$/);
  await expect(page.getByTestId('error-sku')).toBeVisible();
  await expect(page.getByTestId('error-sku')).toContainText(/Sku/i);
  await page.getByTestId('field-sku').fill(s + '-2');
  await expect(page.getByTestId('error-sku')).toBeHidden();
});

test('empty Sku is rejected in the browser', async ({ page }) => {
  await page.goto('/catalogue/product/new');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('error-sku')).toHaveText('Sku is required.');
});

test('footer stamp equals the X-Karu-Model-Commit header', async ({ page, request }) => {
  const res = await request.get('/api/metadata');
  expect(res.status()).toBe(200);
  const commit = res.headers()['x-karu-model-commit'];
  expect(commit).toBeTruthy();
  await page.goto('/');
  const footer = page.getByTestId('footer-commit');
  await expect(footer).toHaveText(`model ${commit.slice(0, 12)}`);
  await expect(footer).toHaveAttribute('title', commit);
});

test('phone layout has no horizontal scroll', async ({ page }, ti) => {
  test.skip(ti.project.name !== 'phone', 'phone only');
  await page.goto('/');
  await expect(page.getByTestId('grid')).toBeHidden();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true);
});
