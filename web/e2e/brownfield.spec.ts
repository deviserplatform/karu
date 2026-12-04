// The legacy-orders sample in the browser (add-storage-mapping design D16): serve.sh starts a third runtime on 5182 over a
// temp copy of samples/legacy-orders (a mapped SQLite database built from fixtures/sqlite.sql, Development). The main smoke
// runtime on 5180 is not used here. Runs in both viewport projects; both share the database, so the one test that writes
// creates and removes its own record.
import { type Page, expect, test } from '@playwright/test';

const RUNTIME = 'http://localhost:5182';
type Ti = { project: { name: string } };

test.use({ baseURL: RUNTIME });
test.beforeEach(async ({ request }) => {
  // serve.sh starts the runtimes in the background; wait until this one answers.
  await expect
    .poll(async () => (await request.get(`${RUNTIME}/api/session`).catch(() => null))?.status() ?? 0, { timeout: 60_000, intervals: [500, 1000, 2000] })
    .toBe(200);
});

/** Signs clerk.dev in for the page's browser context (the sample declares roles, so every /api call needs a session). */
async function signIn(page: Page) {
  const res = await page.request.post('/api/session', { data: { user: 'clerk.dev' } });
  expect(res.status(), await res.text()).toBe(200);
}

const rows = (page: Page, ti: Ti) => (ti.project.name === 'phone' ? page.getByTestId('card') : page.getByTestId('grid-row'));

test('order list shows customer names, not keys', async ({ page }, ti) => {
  await signIn(page);
  await page.goto('/sales/order');
  await expect(page.getByTestId('page-title')).toHaveText('Orders');
  // Four orders in the fixture, one of them cancelled (timestamp soft delete) and so not listed.
  await expect(rows(page, ti)).toHaveCount(3);
  await expect(rows(page, ti).filter({ hasText: 'Alfreds Futterkiste' })).toHaveCount(1);
  await expect(rows(page, ti).filter({ hasText: 'Ana Trujillo Emparedados' })).toHaveCount(1);
  await expect(rows(page, ti).filter({ hasText: 'Around the Horn' })).toHaveCount(1);
  await expect(rows(page, ti).filter({ hasText: 'Berlin' })).toHaveCount(1);
});

test('product detail opens with its mapped values and a flagged product is not listed', async ({ page }, ti) => {
  await signIn(page);
  await page.goto('/sales/product');
  await expect(rows(page, ti)).toHaveCount(5);
  await expect(rows(page, ti).filter({ hasText: 'Old Stock Tea' })).toHaveCount(0);
  await rows(page, ti).filter({ hasText: 'Chang' }).click();
  await expect(page).toHaveURL(/\/sales\/product\/2$/);
  await expect(page.getByTestId('field-name')).toHaveValue('Chang');
  await expect(page.getByTestId('field-category')).toHaveValue('Beverages');
  await expect(page.getByTestId('field-unitPrice')).toHaveValue('19.50');
  await expect(page.getByTestId('save')).toBeVisible();
});

test('ProductSales is read-only: no create button, no Save on the detail', async ({ page }, ti) => {
  await signIn(page);
  await page.goto('/sales/product-sales');
  await expect(rows(page, ti)).toHaveCount(6);
  await expect(page.getByTestId('action-create')).toHaveCount(0);
  await rows(page, ti).filter({ hasText: 'Chai' }).click();
  await expect(page.getByTestId('detail-page')).toBeVisible();
  await expect(page.getByTestId('detail-page')).toHaveAttribute('data-readonly', 'true');
  await expect(page.getByTestId('field-name')).toHaveValue('Chai');
  await expect(page.getByTestId('field-unitsSold')).toHaveValue('5');
  await expect(page.getByTestId('save')).toHaveCount(0);
});

test('Customer detail has Save but no Delete (delete is disabled)', async ({ page }, ti) => {
  await signIn(page);
  await page.goto('/sales/customer');
  await rows(page, ti).filter({ hasText: 'Around the Horn' }).click();
  await expect(page.getByTestId('field-companyName')).toHaveValue('Around the Horn');
  await expect(page.getByTestId('save')).toBeVisible();
  await expect(page.getByTestId('record-action-delete')).toHaveCount(0);
  // The API agrees: 405 deleteDisabled.
  const id = page.url().split('/').pop();
  expect((await page.request.delete(`/api/data/sales/Customer/${id}`)).status()).toBe(405);
});

test('hard delete of an order item the test created itself', async ({ page }, ti) => {
  await signIn(page);
  // A distinctive quantity picks this test's item out of the fixture's items.
  const quantity = ti.project.name === 'phone' ? 71 : 72;
  const created = await page.request.post('/api/data/sales/OrderItem', { data: { order: 1, product: 5, quantity } });
  expect(created.status(), await created.text()).toBe(201);
  const id = (await created.json()).id;

  await page.goto(`/sales/order-item/${id}`);
  await expect(page.getByTestId('field-quantity')).toHaveValue(String(quantity));
  await page.getByTestId('record-action-delete').click();
  await expect(page.getByTestId('confirm-dialog')).toBeVisible();
  await page.getByTestId('confirm-ok').click();

  // The row is gone for good (a hard delete, not a hidden record): the API no longer finds it and the list lost it.
  await expect.poll(async () => (await page.request.get(`/api/data/sales/OrderItem/${id}`)).status()).toBe(404);
  await page.goto('/sales/order-item');
  await expect(rows(page, ti)).toHaveCount(8);
});
