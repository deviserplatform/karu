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

// add-record-keys 16.3: the string-keyed Territory and the uuid-keyed Shipper on the real runtime. Both viewport projects
// share the database, so a test that creates or edits a record puts it back.
const lastSegment = (page: Page) => decodeURIComponent(new URL(page.url()).pathname.split('/').pop()!);
const UNITED_PACKAGE = '5e8c7a12-94d3-4b6f-8f20-a3b1c4d5e602';

test('open the territory EU/WEST,2 from the list and see it and its shipper', async ({ page }, ti) => {
  await signIn(page);
  await page.goto('/sales/territory');
  await expect(rows(page, ti)).toHaveCount(3);
  await expect(rows(page, ti).filter({ hasText: 'plus and a percent sign' })).toHaveCount(1);
  await rows(page, ti).filter({ hasText: 'Western Europe' }).click();
  await expect(page.getByTestId('field-description')).toHaveValue('Western Europe');
  await expect(page.getByTestId('field-id')).toHaveValue('EU/WEST,2');
  await expect(page.getByTestId('field-shipper')).toHaveValue('Speedy Express');
  expect(lastSegment(page)).toBe('EU/WEST,2');
});

test('create a territory with the code N/1,X and open it', async ({ page }, ti) => {
  await signIn(page);
  try {
    await page.goto('/sales/territory/new');
    await page.getByTestId('field-id').fill('N/1,X');
    await page.getByTestId('field-description').fill('North one');
    await page.getByTestId('field-shipper').fill('United');
    await page.getByTestId('options-shipper').getByRole('option', { name: 'United Package', exact: true }).click();
    await page.getByTestId('save').click();
    // Saving a new record opens it; the address bar carries the escaped key.
    await expect(page).toHaveURL(/\/sales\/territory\/N%2F1,X$/);
    await page.goto('/sales/territory');
    await expect(rows(page, ti)).toHaveCount(4);
    await rows(page, ti).filter({ hasText: 'North one' }).click();
    await expect(page.getByTestId('field-id')).toHaveValue('N/1,X');
    await expect(page.getByTestId('field-description')).toHaveValue('North one');
    await expect(page.getByTestId('field-shipper')).toHaveValue('United Package');
    expect(lastSegment(page)).toBe('N/1,X');
  } finally {
    await page.request.delete(`/api/data/sales/Territory/${encodeURIComponent('N/1,X')}`);
  }
});

test('edit a shipper', async ({ page }, ti) => {
  await signIn(page);
  const phone = ti.project.name === 'phone' ? '+44 20 555 0111' : '+44 20 555 0112';
  try {
    await page.goto('/sales/shipper');
    await expect(rows(page, ti)).toHaveCount(3);
    await rows(page, ti).filter({ hasText: 'United Package' }).click();
    await expect(page).toHaveURL(new RegExp(`/sales/shipper/${UNITED_PACKAGE}$`));
    await expect(page.getByTestId('field-companyName')).toHaveValue('United Package');
    await page.getByTestId('field-phone').fill(phone);
    await page.getByTestId('save').click();
    await expect.poll(async () => (await (await page.request.get(`/api/data/sales/Shipper/${UNITED_PACKAGE}`)).json()).phone).toBe(phone);
    await page.goto(`/sales/shipper/${UNITED_PACKAGE}`);
    await expect(page.getByTestId('field-phone')).toHaveValue(phone);
  } finally {
    await page.request.put(`/api/data/sales/Shipper/${UNITED_PACKAGE}`, { data: { companyName: 'United Package', phone: null } });
  }
});

// add-composite-keys 6.3: the composite-keyed OrderDetail ([order, product], mapped table order_details) on the real
// runtime. It is a child of Order: no route of its own, no id in its JSON, its owner (key part 0) left out; the lines are
// read and saved through the order's detail page. A key part with a comma and a slash is covered over HTTP by the
// runtime tests (the sample's product key is an integer), and the composite URL round trip by CompositeKeyRouteTests.
test('open an order and see its order_details lines, each keyed by order and product', async ({ page }, ti) => {
  await signIn(page);
  const order = await (await page.request.get('/api/data/sales/Order/1')).json();
  expect(order.details).toEqual([
    { product: { id: 1, display: 'Chai' }, quantity: 2 },
    { product: { id: 2, display: 'Chang' }, quantity: 1 },
  ]);
  // No direct route for a composite-keyed child.
  expect((await page.request.get('/api/data/sales/OrderDetail/1,1')).status()).toBe(404);
  await page.goto('/sales/order/1');
  await expect(page.getByTestId('child-grid-details')).toBeVisible();
  const lines = page.getByTestId(ti.project.name === 'phone' ? 'child-card' : 'child-row');
  await expect(lines).toHaveCount(2);
  await expect(page.getByTestId('field-product').nth(0)).toHaveValue('Chai');
  await expect(page.getByTestId('field-product').nth(1)).toHaveValue('Chang');
  await expect(page.getByTestId('field-quantity').nth(0)).toHaveValue('2');
  await expect(page.getByTestId('field-quantity').nth(1)).toHaveValue('1');
});

test('add an order_details line on the order page and remove it again', async ({ page }, ti) => {
  await signIn(page);
  // Order 3 has the products 4 and 5 (Gumbo Mix, Dried Pears); each project adds a different product, the line is soft-deleted again at the end.
  const [productId, product, quantity] = ti.project.name === 'phone' ? [3, 'Aniseed Syrup', 7] : [1, 'Chai', 8];
  const details = async () => (await (await page.request.get('/api/data/sales/Order/3')).json()).details as { product: { id: number }; quantity: number }[];
  const before = await (await page.request.get('/api/data/sales/Order/3')).json();
  const original = (before.details as { product: { id: number }; quantity: number }[]).map((d) => ({ product: d.product.id, quantity: d.quantity }));
  try {
    await page.goto('/sales/order/3');
    const lines = page.getByTestId(ti.project.name === 'phone' ? 'child-card' : 'child-row');
    await expect(lines).toHaveCount(original.length);
    await page.getByTestId('child-add-details').click();
    await expect(lines).toHaveCount(original.length + 1);
    await page.getByTestId('field-product').last().fill(product.slice(0, 4));
    await page.getByTestId('options-product').getByRole('option', { name: product, exact: true }).click();
    await page.getByTestId('field-quantity').last().fill(String(quantity));
    await page.getByTestId('save').click();
    await expect.poll(async () => (await details()).find((d) => d.product.id === productId)?.quantity).toBe(quantity);
    expect((await details()).length).toBe(original.length + 1);
  } finally {
    const restored = await page.request.put('/api/data/sales/Order/3', {
      data: { customer: before.customer.id, employee: before.employee?.id ?? null, orderDate: before.orderDate, shipCity: before.shipCity, details: original },
    });
    expect(restored.status(), await restored.text()).toBe(200);
  }
  expect((await details()).map((d) => d.product.id).sort()).toEqual(original.map((d) => d.product).sort());
});
