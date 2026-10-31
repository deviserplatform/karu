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
  // The sample's declared navigation (catalogue.ui.yaml) equals the default group: same start page, group and items.
  await page.goto('/');
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  await expect(page.getByTestId('nav-group')).toHaveText('Catalogue');
  for (const name of ['Products', 'Brands', 'Categories'])
    await expect(page.getByTestId('nav').getByRole('link', { name })).toBeVisible();
  await expect(page.getByTestId('nav').getByRole('link')).toHaveText(['Products', 'Brands', 'Categories']);
  await page.getByTestId('nav').getByRole('link', { name: 'Brands' }).click();
  await expect(page).toHaveURL(/\/catalogue\/brand$/);
  await expect(page.getByTestId('page-title')).toHaveText('Brands');
});

/** Creates a brand, a category and the given products through the data API; returns the product ids by SKU. */
async function seedProducts(request: APIRequestContext, ti: Ti, products: { sku: string; status: string; price?: string }[]) {
  const ids: Record<string, number> = {};
  const refs: Record<string, number> = {};
  const names = { brand: unique(ti, 'Brand'), category: unique(ti, 'Category') };
  for (const [entity, key] of [['Brand', 'brand'], ['Category', 'category']] as const) {
    const res = await request.post(`/api/data/catalogue/${entity}`, { data: { name: names[key] } });
    expect(res.status()).toBe(201);
    refs[key] = (await res.json()).id;
  }
  for (const p of products) {
    const res = await request.post('/api/data/catalogue/Product', {
      data: { sku: p.sku, name: `Product ${p.sku}`, brand: refs['brand'], category: refs['category'], price: p.price ?? '100.00', warrantyMonths: 12, status: p.status },
    });
    expect(res.status(), await res.text()).toBe(201);
    ids[p.sku] = (await res.json()).id;
  }
  return { ids, ...names };
}

/** The list rows of the viewport: table rows on desktop, cards on the phone. */
const rows = (page: Page, ti: Ti) => (ti.project.name === 'phone' ? page.getByTestId('card') : page.getByTestId('grid-row'));

async function addFilter(page: Page, field: string, op: string, value: string, kind: 'select' | 'text') {
  const bar = page.getByTestId('filter-bar');
  await bar.getByTestId('filter-field').selectOption(field);
  await bar.getByTestId('filter-op').selectOption(op);
  if (kind === 'select') await bar.getByTestId('filter-value').selectOption(value);
  else await bar.getByTestId('filter-value').fill(value);
  await bar.getByTestId('filter-add').click();
}

test('Products list shows the Brand name column from its query', async ({ page, request }, ti) => {
  const s = sku(ti, 'COL');
  const refs = await seedProducts(request, ti, [{ sku: s, status: 'Draft' }]);
  await page.goto('/catalogue/product');
  await addFilter(page, 'sku', 'eq', s, 'text');
  const row = rows(page, ti).filter({ hasText: s });
  await expect(row).toHaveCount(1);
  await expect(row).toContainText(refs.brand);
  await expect(row).toContainText(refs.category);
  if (ti.project.name === 'phone') {
    await expect(row).toContainText('Brand name');
    await expect(row).toContainText('Category name');
  } else {
    await expect(page.getByTestId('sort-brand.name')).toContainText('Brand name');
    await expect(page.getByTestId('sort-category.name')).toContainText('Category name');
    await expect(row.locator('[data-col="brand.name"]')).toHaveText(refs.brand);
    await expect(row.locator('[data-col="category.name"]')).toHaveText(refs.category);
  }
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

test('filter the Products list by status and by SKU startsWith', async ({ page, request }, ti) => {
  const prefix = sku(ti, 'FLT');
  await seedProducts(request, ti, [
    { sku: `${prefix}-A`, status: 'Active' },
    { sku: `${prefix}-B`, status: 'Draft' },
    { sku: `${prefix}-C`, status: 'Active' },
  ]);
  await page.goto('/catalogue/product');
  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(page.getByTestId('filter-chip')).toHaveText([`Sku startsWith ${prefix}×`]);
  await expect(rows(page, ti)).toHaveCount(3);
  await expect(page.getByTestId('row-count')).toHaveText('3 rows');

  await addFilter(page, 'status', 'eq', 'Active', 'select');
  await expect(page.getByTestId('filter-chip')).toHaveText([`Sku startsWith ${prefix}×`, 'Status eq Active×']);
  await expect(rows(page, ti)).toHaveCount(2);
  await expect(rows(page, ti).filter({ hasText: `${prefix}-A` })).toHaveCount(1);
  await expect(rows(page, ti).filter({ hasText: `${prefix}-C` })).toHaveCount(1);
  await expect(rows(page, ti).filter({ hasText: `${prefix}-B` })).toHaveCount(0);

  // removing the SKU filter keeps the status filter only
  await page.getByTestId('filter-remove').first().click();
  await expect(page.getByTestId('filter-chip')).toHaveText(['Status eq Active×']);
  await expect(rows(page, ti).filter({ hasText: `${prefix}-B` })).toHaveCount(0);
});

test('open a product, change its price and save; the new price survives a reload and shows in the list', async ({ page, request }, ti) => {
  const s = sku(ti, 'EDIT');
  const { ids } = await seedProducts(request, ti, [{ sku: s, status: 'Draft', price: '1299.00' }]);
  await page.goto('/catalogue/product');
  await addFilter(page, 'sku', 'eq', s, 'text');
  await rows(page, ti).filter({ hasText: s }).click();
  await expect(page).toHaveURL(new RegExp(`/catalogue/product/${ids[s]}$`));
  await expect(page.getByTestId('detail-page')).toBeVisible();
  await expect(page.getByTestId('section-title')).toHaveText(['Identity', 'Pricing and warranty']);
  await expect(page.getByTestId('section')).toHaveCount(3);
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  await expect(page.getByTestId('field-price')).toHaveValue('1299.00');

  await page.getByTestId('field-price').fill('1499.50');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toHaveText('Saved');

  await page.reload();
  await expect(page.getByTestId('field-price')).toHaveValue('1499.50');
  await expect(page.getByTestId('field-sku')).toHaveValue(s);

  await page.getByTestId('cancel').click();
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  await addFilter(page, 'sku', 'eq', s, 'text');
  await expect(rows(page, ti).filter({ hasText: s })).toContainText('1,499.50');
});

test('phone layout has no horizontal scroll', async ({ page, request }, ti) => {
  test.skip(ti.project.name !== 'phone', 'phone only');
  const noScroll = () => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);
  const s = sku(ti, 'PHONE');
  const { ids } = await seedProducts(request, ti, [{ sku: s, status: 'Active' }]);
  await page.goto('/');
  await expect(page.getByTestId('grid')).toBeHidden();
  await expect(page.getByTestId('filter-bar')).toBeVisible();
  expect(await noScroll()).toBe(true);

  await addFilter(page, 'sku', 'startsWith', s, 'text');
  await expect(page.getByTestId('card')).toHaveCount(1);
  expect(await noScroll()).toBe(true);

  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  expect(await noScroll()).toBe(true);
});
