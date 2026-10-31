import { Page, test as base } from '@playwright/test';

export const COMMIT = '3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345';
const L = (key: string, text: string) => ({ key, text });

/** Product form fields, in section order; the detail page has the same fields (ui-metadata: Detail page content). */
const productFields = () => [
  { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', required: true, maxLength: 32 },
  { field: 'name', label: L('f.name', 'Name'), type: 'string', required: true, maxLength: 120 },
  { field: 'brand', label: L('catalogue.Product.brand', 'Brand'), type: 'ref', required: true, lookup: '/api/lookup/catalogue/Brand' },
  { field: 'category', label: L('catalogue.Product.category', 'Category'), type: 'ref', lookup: '/api/lookup/catalogue/Category' },
  { field: 'price', label: L('f.price', 'Price'), type: 'decimal', required: true, min: '0', scale: 2 },
  { field: 'warrantyMonths', label: L('f.warranty', 'Warranty months'), type: 'int', min: 0, max: 120 },
  {
    field: 'status', label: L('catalogue.Product.status', 'Status'), type: 'enum',
    values: STATUS_VALUES,
  },
];

/** The sections of ProductDetail and ProductCreate (design D11), with the trailing untitled section. */
export const PRODUCT_SECTIONS = [
  { title: L('catalogue.pages.ProductDetail.sections.1', 'Identity'), fields: ['sku', 'name', 'brand', 'category'] },
  { title: L('catalogue.pages.ProductDetail.sections.2', 'Pricing and warranty'), fields: ['price', 'warrantyMonths'] },
  { title: null, fields: ['status'] },
];

export interface MetadataOptions {
  /** false: pages carry no `sections` (today's runtime). Default true. */
  sections?: boolean;
  /** false: ProductList names no `detailPage`, so its rows stay inert. Default true. */
  detailPage?: boolean;
  /**
   * true: ProductList is the query-based list page (ui-metadata: List page on a query), with path columns, no default
   * sort and the user `filters`; its data comes from /api/list/catalogue/ProductList. Default false (today's runtime).
   */
  queryList?: boolean;
  /** Query list only: also offer a `price` filter that the server does not allow (stale metadata -> 400). */
  staleFilter?: boolean;
}

const STATUS_VALUES = ['Draft', 'Active', 'Discontinued'].map((v) => ({ value: v, label: L(`catalogue.ProductStatus.${v}`, v) }));

/** ProductList's user filters, as GET /api/metadata sends them for `userFilters: [sku, name, brand, category, status]`. */
export const PRODUCT_FILTERS = [
  { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', required: true, ops: ['contains', 'startsWith', 'eq', 'ne'] },
  { field: 'name', label: L('f.name', 'Name'), type: 'string', required: true, ops: ['contains', 'startsWith', 'eq', 'ne'] },
  { field: 'brand', label: L('catalogue.Product.brand', 'Brand'), type: 'ref', required: true, lookup: '/api/lookup/catalogue/Brand', ops: ['eq'] },
  { field: 'category', label: L('catalogue.Product.category', 'Category'), type: 'ref', lookup: '/api/lookup/catalogue/Category', ops: ['eq', 'isNull'] },
  { field: 'status', label: L('catalogue.Product.status', 'Status'), type: 'enum', values: STATUS_VALUES, ops: ['eq', 'ne', 'isNull'] },
];
const STALE_FILTER = { field: 'price', label: L('f.price', 'Price'), type: 'decimal', required: true, scale: 2, ops: ['eq', 'ne', 'lt', 'le', 'gt', 'ge'] };

/** The query-based ProductList: grid on Catalogue.AllProducts (design D11). */
const queryProductList = (o: MetadataOptions) => ({
  name: 'ProductList', template: 'list', route: 'catalogue/product', title: L('catalogue.pages.ProductList', 'Products'),
  isDefault: false, entity: 'catalogue/Product', dataEndpoint: '/api/list/catalogue/ProductList', query: 'Catalogue.AllProducts',
  ...(o.detailPage === false ? {} : { detailPage: 'ProductDetail' }),
  actions: [{ name: 'create', label: L('catalogue.actions.create', 'New product'), page: 'ProductCreate' }],
  columns: [
    { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', sortable: true },
    { field: 'name', label: L('f.name', 'Name'), type: 'string', sortable: true },
    { field: 'brand.name', label: L('catalogue.Product.brand.name', 'Brand name'), type: 'string', sortable: true },
    { field: 'category.name', label: L('catalogue.Product.category.name', 'Category name'), type: 'string', sortable: true },
    { field: 'price', label: L('f.price', 'Price'), type: 'decimal', scale: 2, sortable: true },
    { field: 'status', label: L('catalogue.Product.status', 'Status'), type: 'enum', values: STATUS_VALUES, sortable: true },
  ],
  filters: [...PRODUCT_FILTERS, ...(o.staleFilter ? [STALE_FILTER] : [])],
});

export const metadata = (modelCommit = COMMIT, o: MetadataOptions = {}) => ({
  app: { name: 'backoffice', label: L('app.label', 'Backoffice') },
  modelCommit,
  startRoute: 'catalogue/product',
  navigation: [{ label: L('catalogue.label', 'Catalogue'), items: [{ label: L('catalogue.pages.ProductList', 'Products'), page: 'ProductList' }] }],
  pages: [
    o.queryList ? queryProductList(o) : {
      name: 'ProductList', template: 'list', route: 'catalogue/product', title: L('catalogue.pages.ProductList', 'Products'),
      isDefault: true, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
      defaultSort: { field: 'id', dir: 'asc' },
      ...(o.detailPage === false ? {} : { detailPage: 'ProductDetail' }),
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
      fields: productFields(),
      ...(o.sections === false ? {} : { sections: PRODUCT_SECTIONS }),
    },
    {
      name: 'ProductDetail', template: 'detail', route: 'catalogue/product/:id', title: L('catalogue.pages.ProductDetail', 'Product'),
      isDefault: false, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product', listPage: 'ProductList',
      fields: productFields(),
      ...(o.sections === false ? {} : { sections: PRODUCT_SECTIONS }),
    },
    {
      name: 'MysteryPage', template: 'kanban', route: 'catalogue/mystery', title: L('p.mystery', 'Mystery'),
      isDefault: false, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
    },
  ],
});

export interface Ref { id: number; display: string }
export type Status = 'Draft' | 'Active' | 'Discontinued';
export interface Product { id: number; sku: string; name: string; brand: Ref | null; category: Ref | null; price: string; warrantyMonths: number | null; status: Status | null }

/** Records the lookup endpoints offer, ordered by display (data-api lookup). */
export const BRANDS: Ref[] = [{ id: 3, display: 'Lumina' }, { id: 5, display: 'Sonora' }];
export const CATEGORIES: Ref[] = [{ id: 7, display: 'Audio' }, { id: 8, display: 'Televisions' }];

export const product = (id: number, name: string, price = '10.00', sku = `SKU-${id}`, brand: Ref | null = BRANDS[0]): Product => ({
  id, sku, name, brand, category: CATEGORIES[1], price, warrantyMonths: 24, status: 'Active',
});

export interface Mock {
  products: Product[];
  brands: Ref[];
  categories: Ref[];
  listRequests: URL[];
  lookupRequests: URL[];
  posts: Record<string, unknown>[];
  /** GET /api/data/catalogue/Product/<id> requests, by raw id segment. */
  reads: string[];
  /** PUT /api/data/catalogue/Product/<id> bodies, by raw id segment. */
  puts: { id: string; body: Record<string, unknown> }[];
}

export interface MockOptions extends MetadataOptions {
  metadataStatus?: number;
  commit?: string;
}

const sortKey = (v: unknown) => (v !== null && typeof v === 'object' ? (v as Ref).display : v) as string | number;

/** Mocks /api/* the way the runtime answers (design §11, data-api spec). */
export async function mockApi(page: Page, products: Product[], opts: MockOptions = {}): Promise<Mock> {
  const mock: Mock = { products: [...products], brands: [...BRANDS], categories: [...CATEGORIES], listRequests: [], lookupRequests: [], posts: [], reads: [], puts: [] };
  await page.route('**/api/metadata', (r) =>
    opts.metadataStatus && opts.metadataStatus !== 200
      ? r.fulfill({ status: opts.metadataStatus, json: { errors: [{ field: null, code: 'error', message: 'boom' }] } })
      : r.fulfill({ json: metadata(opts.commit, opts) }));
  await page.route('**/api/data/catalogue/Product**', async (r) => {
    const req = r.request();
    const url = new URL(req.url());
    const ref = (list: Ref[], id: unknown) => list.find((x) => x.id === id) ?? null;
    // References post the id; a missing target is a 422 `reference` error on the field (data-api).
    const refErrors = (body: Record<string, unknown>) => [['brand', mock.brands, 'Brand'], ['category', mock.categories, 'Category']].flatMap(([f, list, label]) =>
      body[f as string] != null && !(list as Ref[]).some((x) => x.id === body[f as string])
        ? [{ field: f, code: 'reference', message: `${label} ${body[f as string]} does not exist.` }] : []);
    const stored = (id: number, body: Record<string, unknown>) => ({
      ...body, id, brand: ref(mock.brands, body['brand']), category: ref(mock.categories, body['category']),
      warrantyMonths: body['warrantyMonths'] ?? null, status: body['status'] ?? null,
    }) as Product;
    const byId = url.pathname.match(/\/api\/data\/catalogue\/Product\/([^/]+)$/);
    if (byId) {
      // GET/PUT by id (data-api): a missing or non-numeric id is 404 in the error shape.
      const raw = decodeURIComponent(byId[1]);
      const id = /^[1-9][0-9]*$/.test(raw) ? Number(raw) : NaN;
      const at = mock.products.findIndex((p) => p.id === id);
      const notFound = () => r.fulfill({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: `catalogue/Product ${raw} was not found.` }] } });
      if (req.method() === 'PUT') {
        const body = req.postDataJSON() as Record<string, unknown>;
        mock.puts.push({ id: raw, body });
        if (at < 0) return notFound();
        if (mock.products.some((p) => p.id !== id && p.sku === body['sku']))
          return r.fulfill({ status: 422, json: { errors: [{ field: 'sku', code: 'unique', message: 'Sku is already used.' }] } });
        const errs = refErrors(body);
        if (errs.length) return r.fulfill({ status: 422, json: { errors: errs } });
        mock.products[at] = stored(id, body);
        return r.fulfill({ json: mock.products[at] });
      }
      mock.reads.push(raw);
      return at < 0 ? notFound() : r.fulfill({ json: mock.products[at] });
    }
    if (req.method() === 'POST') {
      const body = req.postDataJSON();
      mock.posts.push(body);
      if (mock.products.some((p) => p.sku === body.sku))
        return r.fulfill({ status: 422, json: { errors: [{ field: 'sku', code: 'unique', message: 'Sku is already used.' }] } });
      const errs = refErrors(body);
      if (errs.length) return r.fulfill({ status: 422, json: { errors: errs } });
      const rec = stored(mock.products.length + 1, body);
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
  // GET /api/list/catalogue/ProductList: the AllProducts rows keyed by path, filtered by repeated `f` (data-api).
  await page.route('**/api/list/catalogue/ProductList**', (r) => {
    const url = new URL(r.request().url());
    mock.listRequests.push(url);
    const res = queryList(mock.products, url);
    return 'errors' in res ? r.fulfill({ status: 400, json: res }) : r.fulfill({ json: res });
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

type QueryRow = { id: number } & Record<string, unknown>;
const ALLOWED = PRODUCT_FILTERS.map((f) => f.field);
const COLUMNS = ['sku', 'name', 'brand.name', 'category.name', 'price', 'status'];

/** A row of Catalogue.AllProducts: `id` plus one key per select path; a null reference gives a null path value. */
export const queryRow = (p: Product): QueryRow => ({
  id: p.id, sku: p.sku, name: p.name, 'brand.name': p.brand?.display ?? null, 'category.name': p.category?.display ?? null,
  price: p.price, status: p.status,
});

/** The list page endpoint over the mock products: `f` split at the first two colons, checked against the allow-list. */
function queryList(products: Product[], url: URL): { items: QueryRow[]; total: number; page: number; size: number } | { errors: unknown[] } {
  const errors: { field: string; code: string; message: string }[] = [];
  const tests: ((p: Product) => boolean)[] = [];
  for (const raw of url.searchParams.getAll('f')) {
    const a = raw.indexOf(':'), b = a < 0 ? -1 : raw.indexOf(':', a + 1);
    if (b < 0) { errors.push({ field: 'f', code: 'filterSyntax', message: `Filter '${raw}' must be <path>:<op>:<value>.` }); continue; }
    const [path, op, value] = [raw.slice(0, a), raw.slice(a + 1, b), raw.slice(b + 1)];
    const meta = PRODUCT_FILTERS.find((f) => f.field === path);
    if (!meta) { errors.push({ field: 'f', code: 'filterNotAllowed', message: `Filter '${path}' is not allowed; allowed filters: ${ALLOWED.join(', ')}.` }); continue; }
    if (!meta.ops.includes(op)) { errors.push({ field: 'f', code: 'filterOp', message: `Filter '${path}' does not offer '${op}'; offered: ${meta.ops.join(', ')}.` }); continue; }
    const get = (p: Product) => { const v = p[path as keyof Product]; return v !== null && typeof v === 'object' ? (v as Ref).id : v; };
    if (op === 'isNull') {
      if (value !== 'true' && value !== 'false') { errors.push({ field: 'f', code: 'filterValue', message: `Filter '${path}' takes true or false.` }); continue; }
      tests.push((p) => (get(p) == null) === (value === 'true'));
      continue;
    }
    if (meta.type === 'ref') {
      if (!/^[1-9][0-9]*$/.test(value)) { errors.push({ field: 'f', code: 'filterValue', message: `Filter '${path}' takes an id.` }); continue; }
      tests.push((p) => get(p) === Number(value));
      continue;
    }
    if (meta.type === 'enum' && !STATUS_VALUES.some((v) => v.value === value)) {
      errors.push({ field: 'f', code: 'filterValue', message: `Filter '${path}' takes one of: ${STATUS_VALUES.map((v) => v.value).join(', ')}.` });
      continue;
    }
    const lc = value.toLowerCase(), s = (p: Product) => String(get(p) ?? '').toLowerCase();
    tests.push(op === 'contains' ? (p) => s(p).includes(lc) : op === 'startsWith' ? (p) => s(p).startsWith(lc)
      : op === 'ne' ? (p) => get(p) !== value : (p) => get(p) === value);
  }
  const sort = url.searchParams.get('sort');
  if (sort !== null && !COLUMNS.includes(sort)) errors.push({ field: 'sort', code: 'notSelectable', message: `sort must be one of the selected paths: ${COLUMNS.join(', ')}.` });
  if (errors.length) return { errors };
  const dir = url.searchParams.get('dir') === 'desc' ? -1 : 1;
  const key = sort ?? 'name'; // AllProducts orders by name
  const size = Number(url.searchParams.get('size') ?? 20);
  const pg = Number(url.searchParams.get('page') ?? 1);
  const rows = products.filter((p) => tests.every((t) => t(p))).map(queryRow).sort((x, y) => {
    const a = (x[key] ?? '') as string, b = (y[key] ?? '') as string;
    return a < b ? -dir : a > b ? dir : x.id - y.id;
  });
  return { items: rows.slice((pg - 1) * size, pg * size), total: rows.length, page: pg, size };
}

export { base as test };
