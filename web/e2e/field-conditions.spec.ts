// requiredWhen on forms and read-only fields on detail pages (web-renderer), against mocked metadata and records.
// Own mock helpers: fixtures.ts is not touched. Both specs must also pass against a backend that sends none of the
// new keys, so every key here is optional in the renderer.
import { Page, expect, test } from '@playwright/test';

const L = (key: string, text: string) => ({ key, text });
const BUSINESS = { field: 'segment', op: 'eq', value: 'Business' };

const customerFields = (o: { requiredWhen?: boolean } = {}) => [
  { field: 'name', label: L('customers.Customer.name', 'Name'), type: 'string', required: true, maxLength: 80 },
  { field: 'segment', label: L('customers.Customer.segment', 'Segment'), type: 'enum', required: true,
    values: ['Consumer', 'Business'].map((v) => ({ value: v, label: L('customers.Customer.segment.' + v, v) })) },
  o.requiredWhen === false
    ? { field: 'taxNumber', label: L('customers.Customer.taxNumber', 'Tax number'), type: 'string', maxLength: 30 }
    : { field: 'taxNumber', label: L('customers.Customer.taxNumber', 'Tax number'), type: 'string', requiredWhen: BUSINESS, maxLength: 30 },
];
const productFields = () => [
  { field: 'name', label: L('catalogue.Product.name', 'Name'), type: 'string', required: true, maxLength: 120 },
  { field: 'price', label: L('catalogue.Product.price', 'Price'), type: 'decimal', required: true, min: '0', scale: 2 },
];

interface Mocked { posts: Record<string, unknown>[]; puts: Record<string, unknown>[] }
interface Options { customers?: Record<string, unknown>[]; products?: Record<string, unknown>[]; requiredWhen?: boolean }

/** Metadata plus /api/data for Customer (taxNumber requiredWhen segment = Business) and Product (price). */
async function mock(page: Page, o: Options = {}): Promise<Mocked> {
  const m: Mocked = { posts: [], puts: [] };
  const customers = [...(o.customers ?? [])];
  const products = [...(o.products ?? [])];
  const list = (title: string, route: string, entity: string) => ({
    name: title + 'List', template: 'list', route, title: L('p.' + title + 'List', title + 's'), isDefault: true, entity,
    dataEndpoint: '/api/data/' + entity, defaultSort: { field: 'id', dir: 'asc' }, detailPage: title + 'Detail',
    columns: [{ field: 'name', label: L('f.name', 'Name'), type: 'string', sortable: true }],
  });
  await page.route('**/api/session', (r) => r.fulfill({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: 'Not found.' }] } }));
  await page.route('**/api/metadata', (r) => r.fulfill({
    json: {
      app: { name: 'fc', label: L('app.label', 'Field conditions') }, modelCommit: 'f'.repeat(40), startRoute: 'customers/customer',
      navigation: [{ label: L('n', 'Menu'), items: [{ label: L('n.c', 'Customers'), page: 'CustomerList' }] }],
      pages: [
        list('Customer', 'customers/customer', 'customers/Customer'),
        { name: 'CustomerCreate', template: 'form', route: 'customers/customer/new', title: L('p.cc', 'New customer'), isDefault: true,
          entity: 'customers/Customer', dataEndpoint: '/api/data/customers/Customer', fields: customerFields(o) },
        { name: 'CustomerDetail', template: 'detail', route: 'customers/customer/:id', title: L('p.cd', 'Customer'), isDefault: false,
          entity: 'customers/Customer', dataEndpoint: '/api/data/customers/Customer', listPage: 'CustomerList', fields: customerFields(o) },
        list('Product', 'catalogue/product', 'catalogue/Product'),
        { name: 'ProductDetail', template: 'detail', route: 'catalogue/product/:id', title: L('p.pd', 'Product'), isDefault: false,
          entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product', listPage: 'ProductList', fields: productFields() },
      ],
    },
  }));
  const data = (feature: string, store: Record<string, unknown>[]) =>
    page.route(`**/api/data/${feature}**`, (r) => {
      const req = r.request();
      const id = new URL(req.url()).pathname.match(/\/(\d+)$/)?.[1];
      if (req.method() === 'GET')
        return id ? r.fulfill({ json: store.find((x) => x['id'] === Number(id)) ?? {} }) : r.fulfill({ json: { items: store, total: store.length, page: 1, size: 20 } });
      const body = req.postDataJSON() as Record<string, unknown>;
      if (req.method() === 'POST') {
        m.posts.push(body);
        return r.fulfill({ status: 201, json: { ...body, id: 99 } });
      }
      m.puts.push(body);
      const at = store.findIndex((x) => x['id'] === Number(id));
      // A field left out of the body keeps its stored value; `_readOnly` and `_actions` stay, as the runtime sends them.
      store[at] = { ...store[at], ...body, id: Number(id) };
      return r.fulfill({ json: store[at] });
    });
  await data('customers/Customer', customers);
  await data('catalogue/Product', products);
  return m;
}

const customer = (id: number, segment: string, taxNumber: string | null = null) =>
  ({ id, name: 'Acme', segment, taxNumber, _actions: ['update'] });
const product = (id: number, price: string, readOnly?: string[]) =>
  ({ id, name: 'OLED TV', price, ...(readOnly ? { _readOnly: readOnly } : {}), _actions: ['update'] });

test.describe('requiredWhen on CustomerCreate', () => {
  test('Business customer: the message shows and nothing is sent', async ({ page }) => {
    const m = await mock(page);
    await page.goto('/customers/customer/new');
    const tax = page.getByTestId('field-taxNumber');
    await expect(page.getByTestId('error-taxNumber')).toHaveCount(0);
    await expect(page.getByText('Tax number', { exact: true }).locator('span')).toHaveCount(0);

    await page.getByTestId('field-name').fill('Acme');
    await page.getByTestId('field-segment').selectOption('Business');
    // The field is marked required as soon as the condition holds, before any save.
    await expect(page.locator('label[for$="f-taxNumber"] span')).toHaveText('*');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-taxNumber')).toHaveText('Tax number is required.');
    await expect(tax).toHaveAttribute('aria-invalid', 'true');
    expect(m.posts).toHaveLength(0);

    // Filling it clears the message and the POST carries it.
    await tax.fill('DE123');
    await expect(page.getByTestId('error-taxNumber')).toHaveCount(0);
    await page.getByTestId('save').click();
    await expect.poll(() => m.posts.length).toBe(1);
    expect(m.posts[0]).toEqual({ name: 'Acme', segment: 'Business', taxNumber: 'DE123' });
  });

  test('Back to Consumer: the message and the marker are gone and the POST is sent', async ({ page }) => {
    const m = await mock(page);
    await page.goto('/customers/customer/new');
    await page.getByTestId('field-name').fill('Acme');
    await page.getByTestId('field-segment').selectOption('Business');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-taxNumber')).toHaveText('Tax number is required.');
    expect(m.posts).toHaveLength(0);

    await page.getByTestId('field-segment').selectOption('Consumer');
    await expect(page.getByTestId('error-taxNumber')).toHaveCount(0);
    await expect(page.locator('label[for$="f-taxNumber"] span')).toHaveCount(0);
    await expect(page.getByTestId('field-taxNumber')).not.toHaveAttribute('aria-invalid', 'true');
    await page.getByTestId('save').click();
    await expect.poll(() => m.posts.length).toBe(1);
    expect(m.posts[0]).toEqual({ name: 'Acme', segment: 'Consumer' });
  });

  test('Consumer saves without a tax number', async ({ page }) => {
    const m = await mock(page);
    await page.goto('/customers/customer/new');
    await page.getByTestId('field-name').fill('Solo');
    await page.getByTestId('field-segment').selectOption('Consumer');
    await page.getByTestId('save').click();
    await expect.poll(() => m.posts.length).toBe(1);
  });

  test('without the key the field stays optional for every segment', async ({ page }) => {
    const m = await mock(page, { requiredWhen: false });
    await page.goto('/customers/customer/new');
    await page.getByTestId('field-name').fill('Acme');
    await page.getByTestId('field-segment').selectOption('Business');
    await expect(page.locator('label[for$="f-taxNumber"] span')).toHaveCount(0);
    await page.getByTestId('save').click();
    await expect.poll(() => m.posts.length).toBe(1);
  });
});

test.describe('requiredWhen on CustomerDetail', () => {
  test('a Business record without a tax number cannot be saved until it is filled in', async ({ page }) => {
    const m = await mock(page, { customers: [customer(4, 'Business')] });
    await page.goto('/customers/customer/4');
    await expect(page.getByTestId('field-segment')).toHaveValue('Business');
    await expect(page.locator('label[for$="f-taxNumber"] span')).toHaveText('*');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-taxNumber')).toHaveText('Tax number is required.');
    expect(m.puts).toHaveLength(0);

    // Back to Consumer: the message goes and the PUT is sent (the empty field as null).
    await page.getByTestId('field-segment').selectOption('Consumer');
    await expect(page.getByTestId('error-taxNumber')).toHaveCount(0);
    await expect(page.locator('label[for$="f-taxNumber"] span')).toHaveCount(0);
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(m.puts).toHaveLength(1);
    expect(m.puts[0]).toMatchObject({ segment: 'Consumer', taxNumber: null });
  });

  test('switching a Consumer record to Business requires the field', async ({ page }) => {
    const m = await mock(page, { customers: [customer(4, 'Consumer')] });
    await page.goto('/customers/customer/4');
    await expect(page.getByTestId('field-segment')).toHaveValue('Consumer');
    await expect(page.locator('label[for$="f-taxNumber"] span')).toHaveCount(0);
    await page.getByTestId('field-segment').selectOption('Business');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('error-taxNumber')).toHaveText('Tax number is required.');
    expect(m.puts).toHaveLength(0);
    await page.getByTestId('field-taxNumber').fill('DE999');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(m.puts[0]).toMatchObject({ segment: 'Business', taxNumber: 'DE999' });
  });

  test('a Business record with a tax number saves as before', async ({ page }) => {
    const m = await mock(page, { customers: [customer(4, 'Business', 'DE123')] });
    await page.goto('/customers/customer/4');
    await expect(page.getByTestId('field-taxNumber')).toHaveValue('DE123');
    await page.getByTestId('field-name').fill('Acme AG');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(m.puts[0]).toMatchObject({ name: 'Acme AG', taxNumber: 'DE123' });
  });
});

test.describe('read-only fields on ProductDetail', () => {
  test('Active product price: disabled control, PUT body without price', async ({ page }) => {
    const m = await mock(page, { products: [product(7, '1299.00', ['price'])] });
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-name')).toHaveValue('OLED TV');
    await expect(page.getByTestId('field-price')).toHaveValue('1299.00');
    await expect(page.getByTestId('field-price')).toBeDisabled();
    await expect(page.getByTestId('field-name')).toBeEditable();

    await page.getByTestId('field-name').fill('OLED TV 2026');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(m.puts).toHaveLength(1);
    expect(m.puts[0]).toEqual({ name: 'OLED TV 2026' });
    // The record that came back lists it again: still disabled and still shown.
    await expect(page.getByTestId('field-price')).toBeDisabled();
    await expect(page.getByTestId('field-price')).toHaveValue('1299.00');
  });

  test('a record without _readOnly fields behaves as before', async ({ page }) => {
    const m = await mock(page, { products: [product(8, '500.00')] });
    await page.goto('/catalogue/product/8');
    await expect(page.getByTestId('field-price')).toBeEditable();
    await page.getByTestId('field-price').fill('450.00');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(m.puts[0]).toEqual({ name: 'OLED TV', price: '450.00' });
  });

  test('_readOnly naming only a collection leaves every field editable and sent', async ({ page }) => {
    const m = await mock(page, { products: [product(9, '10.00', ['reviews'])] });
    await page.goto('/catalogue/product/9');
    await expect(page.getByTestId('field-price')).toBeEditable();
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(m.puts[0]).toEqual({ name: 'OLED TV', price: '10.00' });
  });

  test('the next record decides: Active then Draft product', async ({ page }) => {
    await mock(page, { products: [product(7, '1299.00', ['price']), product(8, '500.00')] });
    await page.goto('/catalogue/product/7');
    await expect(page.getByTestId('field-price')).toBeDisabled();
    await page.goto('/catalogue/product/8');
    await expect(page.getByTestId('field-price')).toHaveValue('500.00');
    await expect(page.getByTestId('field-price')).toBeEditable();
  });
});
