import { type APIRequestContext, type Page, expect, test } from '@playwright/test';
import { publishSampleProduct } from './fixtures';

// add-handlers-and-events task 9.5: the real runtime over the sample with its built extension project (serve.sh).
// RepriceProduct (Active products only, input `percent`) runs the handler ApplyPriceChange and emits ProductRepriced,
// whose subscriber RecordPriceChange creates a PriceChange in the same transaction. Both projects share the database,
// so every test uses its own SKU prefix.
type Ti = { project: { name: string } };
const unique = (ti: Ti, tag: string) => `${tag}-${ti.project.name}-${Date.now()}`;

async function signIn(page: Page, user = 'manager.dev'): Promise<APIRequestContext> {
  const res = await page.request.post('/api/session', { data: { user } });
  expect(res.status(), await res.text()).toBe(200);
  return page.request;
}

/** Creates a brand, a category and one product with `price` through the data API, published to Active by approving
 * its ProductApproval (PublishProduct is [System]). */
async function activeProduct(request: APIRequestContext, ti: Ti, sku: string, price: string) {
  const refs: Record<string, number> = {};
  for (const entity of ['Brand', 'Category']) {
    const res = await request.post(`/api/data/catalogue/${entity}`, { data: { name: unique(ti, `Ev${entity}`) } });
    expect(res.status(), await res.text()).toBe(201);
    refs[entity] = (await res.json()).id;
  }
  const res = await request.post('/api/data/catalogue/Product', {
    data: { sku, name: `Product ${sku}`, brand: refs['Brand'], category: refs['Category'], price, warrantyMonths: 12 },
  });
  expect(res.status(), await res.text()).toBe(201);
  const id: number = (await res.json()).id;
  expect((await publishSampleProduct(request, id)).status).toBe('Approved');
  return id;
}

const header = (page: Page) => page.getByTestId('detail-page').getByTestId('record-actions');

test('a Manager reprices an Active product by 10 percent and the price change is recorded', async ({ page }, ti) => {
  const request = await signIn(page);
  const sku = `${unique(ti, 'EV')}-1`; // EV-phone-<ms>-1 stays within sku's 32 characters
  const id = await activeProduct(request, ti, sku, '200.00');

  await page.goto(`/catalogue/product/${id}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(sku);
  await expect(page.getByTestId('field-price')).toHaveValue('200.00');

  await header(page).getByTestId('record-action-RepriceProduct').click();
  const dialog = page.getByTestId('input-dialog');
  await expect(dialog).toBeVisible();
  await expect(dialog.getByTestId('input-title')).toHaveText('Reprice product');
  await dialog.getByTestId('field-percent').fill('10');
  const posted = page.waitForResponse((r) => r.url().endsWith(`/api/command/catalogue/RepriceProduct/${id}`) && r.request().method() === 'POST');
  await dialog.getByTestId('input-submit').click();
  const res = await posted;
  expect(res.status(), await res.text()).toBe(200);
  expect(res.request().postDataJSON()).toEqual({ percent: '10' }); // decimals travel as strings

  await expect(dialog).toHaveCount(0);
  await expect(page.getByTestId('field-price')).toHaveValue('220.00');
  await page.reload();
  await expect(page.getByTestId('field-price')).toHaveValue('220.00');

  // The subscriber's PriceChange was committed with the reprice: one for this product id.
  const list = await request.get('/api/data/catalogue/PriceChange?size=100');
  expect(list.status(), await list.text()).toBe(200);
  const changes = ((await list.json()).items as Array<{ product: { id: number }; price: string; percent: string }>)
    .filter((c) => c.product.id === id);
  expect(changes).toHaveLength(1);
  expect(changes[0]).toMatchObject({ price: '220.00', percent: '10.00' });
});
