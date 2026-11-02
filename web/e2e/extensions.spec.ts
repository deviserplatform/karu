import { type APIRequestContext, type Page, expect, test } from '@playwright/test';

// add-extension-sdk task 10.4: the real runtime over the sample with its built extension project
// (samples/backoffice/extensions/Catalogue.Extensions, built by serve.sh). Product has the stored calculation
// IsPremium (premium: price >= 1000) and the rule PremiumNeedsWarranty (a premium product needs 12 warranty months).
// Both projects share the database, so every test uses its own SKU prefix and narrows every list check by it.
type Ti = { project: { name: string } };
const unique = (ti: Ti, tag: string) => `${tag}-${ti.project.name}-${Date.now()}`;
const RULE_MESSAGE = 'Premium products need at least 12 warranty months.';

async function signIn(page: Page, user = 'manager.dev'): Promise<APIRequestContext> {
  const res = await page.request.post('/api/session', { data: { user } });
  expect(res.status(), await res.text()).toBe(200);
  return page.request;
}

async function seed(request: APIRequestContext, ti: Ti) {
  const brand = unique(ti, 'ExtBrand');
  const category = unique(ti, 'ExtCategory');
  for (const [entity, name] of [['Brand', brand], ['Category', category]]) {
    const res = await request.post(`/api/data/catalogue/${entity}`, { data: { name } });
    expect(res.status()).toBe(201);
  }
  return { brand, category };
}

async function pick(page: Page, field: string, option: string) {
  await page.getByTestId('field-' + field).fill(option);
  await page.getByTestId('options-' + field).getByRole('option', { name: option, exact: true }).click();
  await expect(page.getByTestId('field-' + field)).toHaveValue(option);
}

/** Opens the create form and fills it; there is no Premium control (computed fields stay off create pages). */
async function fillCreate(page: Page, refs: { brand: string; category: string }, sku: string, price: string, warranty: string) {
  await page.goto('/catalogue/product/new');
  await expect(page.getByTestId('field-sku')).toBeVisible();
  await expect(page.getByTestId('field-premium')).toHaveCount(0);
  await page.getByTestId('field-sku').fill(sku);
  await page.getByTestId('field-name').fill(`Premium ${sku}`);
  await pick(page, 'brand', refs.brand);
  await pick(page, 'category', refs.category);
  await page.getByTestId('field-price').fill(price);
  await page.getByTestId('field-warrantyMonths').fill(warranty);
}

/** The products whose SKU starts with this test's prefix, through the product list's data endpoint. */
async function productsWithPrefix(request: APIRequestContext, prefix: string) {
  const res = await request.get(`/api/list/catalogue/ProductList?f=${encodeURIComponent(`sku:startsWith:${prefix}`)}`);
  expect(res.status(), await res.text()).toBe(200);
  return (await res.json()).items as Array<{ id: number; sku: string }>;
}

const rows = (page: Page, ti: Ti) => (ti.project.name === 'phone' ? page.getByTestId('card') : page.getByTestId('grid-row'));

test('a premium product with 6 warranty months shows the rule message at the warranty field and is not saved', async ({ page }, ti) => {
  const request = await signIn(page);
  const refs = await seed(request, ti);
  const prefix = unique(ti, 'EXT-RULE');
  const sku = `${prefix}-1`;
  await fillCreate(page, refs, sku, '1500.00', '6');
  const posted = page.waitForResponse((r) => r.url().endsWith('/api/data/catalogue/Product') && r.request().method() === 'POST');
  await page.getByTestId('save').click();
  const res = await posted;
  expect(res.status()).toBe(422);
  expect(await res.json()).toEqual({ errors: [{ field: 'warrantyMonths', code: 'rule', message: RULE_MESSAGE }] });

  await expect(page.getByTestId('error-warrantyMonths')).toHaveText(RULE_MESSAGE);
  await expect(page.getByTestId('field-warrantyMonths')).toHaveAttribute('aria-invalid', 'true');
  await expect(page).toHaveURL(/\/catalogue\/product\/new$/);
  expect(await productsWithPrefix(request, prefix)).toEqual([]);
});

test('with 24 warranty months it saves, and the detail page shows Premium read-only and checked', async ({ page }, ti) => {
  const request = await signIn(page);
  const refs = await seed(request, ti);
  const prefix = unique(ti, 'EXT-OK');
  const sku = `${prefix}-1`;
  await fillCreate(page, refs, sku, '1500.00', '24');
  await page.getByTestId('save').click();
  await expect(page).toHaveURL(/\/catalogue\/product$/);

  const saved = await productsWithPrefix(request, prefix);
  expect(saved.map((p) => p.sku)).toEqual([sku]);

  // the list row of this test's SKU opens the detail page
  const bar = page.getByTestId('filter-bar');
  await bar.getByTestId('filter-field').selectOption('sku');
  await bar.getByTestId('filter-op').selectOption('startsWith');
  await bar.getByTestId('filter-value').fill(prefix);
  await bar.getByTestId('filter-add').click();
  const row = rows(page, ti).filter({ hasText: sku });
  await expect(rows(page, ti)).toHaveCount(1);
  await row.click();
  await expect(page).toHaveURL(new RegExp(`/catalogue/product/${saved[0].id}$`));

  // premium lands in the final untitled section after status, read-only and checked
  const premium = page.getByTestId('field-premium');
  await expect(premium).toBeVisible();
  await expect(premium).toBeDisabled();
  await expect(premium).toBeChecked();
  await expect(page.getByTestId('section').nth(2).getByTestId('field-premium')).toHaveCount(1);
  await expect(page.getByTestId('field-warrantyMonths')).toHaveValue('24');

  const body = await (await request.get(`/api/data/catalogue/Product/${saved[0].id}`)).json();
  expect(body).toMatchObject({ sku, price: '1500.00', warrantyMonths: 24, premium: true });
});
