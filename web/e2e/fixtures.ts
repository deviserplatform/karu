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
        { field: 'brand', label: L('catalogue.Product.brand', 'Brand'), type: 'ref', sortable: true },
        { field: 'category', label: L('catalogue.Product.category', 'Category'), type: 'ref', sortable: true },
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
        { field: 'brand', label: L('catalogue.Product.brand', 'Brand'), type: 'ref', required: true, lookup: '/api/lookup/catalogue/Brand' },
        { field: 'category', label: L('catalogue.Product.category', 'Category'), type: 'ref', lookup: '/api/lookup/catalogue/Category' },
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

export interface Ref { id: number; display: string }
export interface Product { id: number; sku: string; name: string; brand: Ref | null; category: Ref | null; price: string; warrantyMonths: number }

/** Records the lookup endpoints offer, ordered by display (data-api lookup). */
export const BRANDS: Ref[] = [{ id: 3, display: 'Lumina' }, { id: 5, display: 'Sonora' }];
export const CATEGORIES: Ref[] = [{ id: 7, display: 'Audio' }, { id: 8, display: 'Televisions' }];

export const product = (id: number, name: string, price = '10.00', sku = `SKU-${id}`, brand: Ref | null = BRANDS[0]): Product => ({
  id, sku, name, brand, category: CATEGORIES[1], price, warrantyMonths: 24,
});

export interface Mock {
  products: Product[];
  brands: Ref[];
  categories: Ref[];
  listRequests: URL[];
  lookupRequests: URL[];
  posts: Record<string, unknown>[];
}

const sortKey = (v: unknown) => (v !== null && typeof v === 'object' ? (v as Ref).display : v) as string | number;

/** Mocks /api/* the way the runtime answers (design §11, data-api spec). */
export async function mockApi(page: Page, products: Product[], opts: { metadataStatus?: number; commit?: string } = {}): Promise<Mock> {
  const mock: Mock = { products: [...products], brands: [...BRANDS], categories: [...CATEGORIES], listRequests: [], lookupRequests: [], posts: [] };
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
      // References post the id; a missing target is a 422 `reference` error on the field (data-api).
      const refErrors = [['brand', mock.brands, 'Brand'], ['category', mock.categories, 'Category']].flatMap(([f, list, label]) =>
        body[f as string] != null && !(list as Ref[]).some((x) => x.id === body[f as string])
          ? [{ field: f, code: 'reference', message: `${label} ${body[f as string]} does not exist.` }] : []);
      if (refErrors.length) return r.fulfill({ status: 422, json: { errors: refErrors } });
      const ref = (list: Ref[], id: unknown) => list.find((x) => x.id === id) ?? null;
      const rec = { id: mock.products.length + 1, ...body, brand: ref(mock.brands, body.brand), category: ref(mock.categories, body.category), warrantyMonths: body.warrantyMonths ?? null };
      mock.products.push(rec);
      return r.fulfill({ status: 201, json: rec });
    }
    mock.listRequests.push(url);
    const sort = (url.searchParams.get('sort') ?? 'id') as keyof Product;
    const dir = url.searchParams.get('dir') === 'desc' ? -1 : 1;
    const size = Number(url.searchParams.get('size') ?? 20);
    const pg = Number(url.searchParams.get('page') ?? 1);
    const items = [...mock.products].sort((a, b) => {
      const x = sortKey(a[sort]), y = sortKey(b[sort]);
      return x < y ? -dir : x > y ? dir : 0;
    });
    return r.fulfill({ json: { items: items.slice((pg - 1) * size, pg * size), total: items.length, page: pg, size } });
  });
  // GET {lookup}?q=&size= -> { items: [{ id, display }], total }, ordered by display.
  for (const [entity, list] of [['Brand', () => mock.brands], ['Category', () => mock.categories]] as const) {
    await page.route(`**/api/lookup/catalogue/${entity}**`, (r) => {
      const url = new URL(r.request().url());
      mock.lookupRequests.push(url);
      const q = (url.searchParams.get('q') ?? '').toLowerCase();
      const size = Number(url.searchParams.get('size') ?? 10);
      const hits = list().filter((x) => x.display.toLowerCase().includes(q)).sort((a, b) => a.display.localeCompare(b.display));
      return r.fulfill({ json: { items: hits.slice(0, size), total: hits.length } });
    });
  }
  return mock;
}

export { base as test };
