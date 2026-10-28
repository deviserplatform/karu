import { Page, test as base } from '@playwright/test';

export const COMMIT = '3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345';
const L = (key: string, text: string) => ({ key, text });

export const metadata = (modelCommit = COMMIT) => ({
  app: { name: 'backoffice', label: L('app.label', 'Backoffice') },
  modelCommit,
  startRoute: 'catalogue/product',
  navigation: [{ label: L('catalogue.label', 'Catalogue'), items: [{ label: L('catalogue.pages.ProductList', 'Products'), page: 'ProductList' }] }],
  pages: [
    {
      name: 'ProductList', template: 'list', route: 'catalogue/product', title: L('catalogue.pages.ProductList', 'Products'),
      isDefault: true, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
      defaultSort: { field: 'id', dir: 'asc' },
      actions: [{ name: 'create', label: L('catalogue.actions.create', 'New product'), page: 'ProductCreate' }],
      columns: [
        { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', sortable: true },
        { field: 'name', label: L('f.name', 'Name'), type: 'string', sortable: true },
        { field: 'brand', label: L('f.brand', 'Brand'), type: 'string', sortable: true },
        { field: 'category', label: L('f.category', 'Category'), type: 'enum', sortable: true, values: [{ value: 'Televisions', label: L('c.tv', 'Televisions') }, { value: 'Audio', label: L('c.audio', 'Audio') }] },
        { field: 'price', label: L('f.price', 'Price'), type: 'decimal', scale: 2, sortable: true },
        { field: 'warrantyMonths', label: L('f.warranty', 'Warranty months'), type: 'int', sortable: true },
      ],
    },
    {
      name: 'ProductCreate', template: 'form', route: 'catalogue/product/new', title: L('catalogue.pages.ProductCreate', 'New product'),
      isDefault: true, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
      fields: [
        { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', required: true, maxLength: 32 },
        { field: 'name', label: L('f.name', 'Name'), type: 'string', required: true, maxLength: 120 },
        { field: 'brand', label: L('f.brand', 'Brand'), type: 'string', maxLength: 60 },
        { field: 'category', label: L('f.category', 'Category'), type: 'enum', required: true, values: [{ value: 'Televisions', label: L('c.tv', 'Televisions') }, { value: 'Audio', label: L('c.audio', 'Audio') }] },
        { field: 'price', label: L('f.price', 'Price'), type: 'decimal', required: true, min: '0', scale: 2 },
        { field: 'warrantyMonths', label: L('f.warranty', 'Warranty months'), type: 'int', min: 0, max: 120 },
      ],
    },
    {
      name: 'MysteryPage', template: 'kanban', route: 'catalogue/mystery', title: L('p.mystery', 'Mystery'),
      isDefault: false, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
    },
  ],
});

export interface Product { id: number; sku: string; name: string; brand: string; category: string; price: string; warrantyMonths: number }

export const product = (id: number, name: string, price = '10.00', sku = `SKU-${id}`): Product => ({
  id, sku, name, brand: 'Lumina', category: 'Televisions', price, warrantyMonths: 24,
});

export interface Mock {
  products: Product[];
  listRequests: URL[];
  posts: unknown[];
}

/** Mocks /api/* the way the runtime answers (design §11, data-api spec). */
export async function mockApi(page: Page, products: Product[], opts: { metadataStatus?: number; commit?: string } = {}): Promise<Mock> {
  const mock: Mock = { products: [...products], listRequests: [], posts: [] };
  await page.route('**/api/metadata', (r) =>
    opts.metadataStatus && opts.metadataStatus !== 200
      ? r.fulfill({ status: opts.metadataStatus, json: { errors: [{ field: null, code: 'error', message: 'boom' }] } })
      : r.fulfill({ json: metadata(opts.commit) }));
  await page.route('**/api/data/catalogue/Product**', async (r) => {
    const req = r.request();
    const url = new URL(req.url());
    if (req.method() === 'POST') {
      const body = req.postDataJSON();
      mock.posts.push(body);
      if (mock.products.some((p) => p.sku === body.sku))
        return r.fulfill({ status: 422, json: { errors: [{ field: 'sku', code: 'unique', message: 'Sku is already used.' }] } });
      const rec = { id: mock.products.length + 1, ...body, warrantyMonths: body.warrantyMonths ?? null };
      mock.products.push(rec);
      return r.fulfill({ status: 201, json: rec });
    }
    mock.listRequests.push(url);
    const sort = (url.searchParams.get('sort') ?? 'id') as keyof Product;
    const dir = url.searchParams.get('dir') === 'desc' ? -1 : 1;
    const size = Number(url.searchParams.get('size') ?? 20);
    const pg = Number(url.searchParams.get('page') ?? 1);
    const items = [...mock.products].sort((a, b) => (a[sort] < b[sort] ? -dir : a[sort] > b[sort] ? dir : 0));
    return r.fulfill({ json: { items: items.slice((pg - 1) * size, pg * size), total: items.length, page: pg, size } });
  });
  return mock;
}

export { base as test };
