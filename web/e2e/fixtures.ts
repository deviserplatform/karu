import { APIRequestContext, Page, expect, test as base } from '@playwright/test';

export const COMMIT = '3f9c2a1b7d4e5f60718293a4b5c6d7e8f9012345';
const L = (key: string, text: string) => ({ key, text });

/**
 * Product form fields, in section order; the detail page has the same fields (ui-metadata: Detail page content).
 * `readOnlyStatus` marks `status` `readOnly: true`, as metadata does for a state field on a detail page (design D10).
 */
const productFields = (readOnlyStatus = false) => [
  { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', required: true, maxLength: 32 },
  { field: 'name', label: L('f.name', 'Name'), type: 'string', required: true, maxLength: 120 },
  { field: 'brand', label: L('catalogue.Product.brand', 'Brand'), type: 'ref', required: true, lookup: '/api/lookup/catalogue/Brand' },
  { field: 'category', label: L('catalogue.Product.category', 'Category'), type: 'ref', lookup: '/api/lookup/catalogue/Category' },
  { field: 'price', label: L('f.price', 'Price'), type: 'decimal', required: true, min: '0', scale: 2 },
  { field: 'warrantyMonths', label: L('f.warranty', 'Warranty months'), type: 'int', min: 0, max: 120 },
  {
    field: 'status', label: L('catalogue.Product.status', 'Status'), type: 'enum',
    values: STATUS_VALUES, ...(readOnlyStatus ? { readOnly: true } : {}),
  },
];

/** The sections of ProductDetail and ProductCreate (design D11), with the trailing untitled section. */
export const PRODUCT_SECTIONS = [
  { title: L('catalogue.pages.ProductDetail.sections.1', 'Identity'), fields: ['sku', 'name', 'brand', 'category'] },
  { title: L('catalogue.pages.ProductDetail.sections.2', 'Pricing and warranty'), fields: ['price', 'warrantyMonths'], layout: 'stacked' },
  { title: null, fields: ['status'] },
];

export interface MetadataOptions {
  /** false: pages carry no `sections` (today's runtime). Default true. */
  sections?: boolean;
  /** false: ProductList names no `detailPage`, so its rows stay inert. Default true. */
  detailPage?: boolean;
  /**
   * true: metadata as a Manager receives it with the sample's ProductApproval (design D2): the platform page
   * `karu.MyApprovals` and the `Approvals` navigation group last, and the `approvals` block on ProductDetail.
   */
  approvals?: boolean;
  /** Replaces the approval definitions of both blocks (with `approvals`); default `[PRODUCT_APPROVAL]`. */
  approvalDefinitions?: ApprovalDefinition[];
  /**
   * true: ProductList is the query-based list page (ui-metadata: List page on a query), with path columns, no default
   * sort and the user `filters`; its data comes from /api/list/catalogue/ProductList. Default false (today's runtime).
   */
  queryList?: boolean;
  /** Query list only: also offer a `price` filter that the server does not allow (stale metadata -> 400). */
  staleFilter?: boolean;
  /**
   * true: the Product state machine is in the model (design D10): ProductDetail's `status` has `readOnly: true` and the
   * page carries `stateField`; ProductList and ProductDetail carry `recordActions`. The mock PUT then answers 422
   * `readOnly` to a body with `status`. Default false (today's runtime).
   */
  lifecycle?: boolean;
  /** true: a Brands list page and navigation item (for per-user navigation). Default false. */
  brands?: boolean;
  /** Record action names that metadata marks `hidden: true` (ui-overrides `actions`), e.g. ['PublishProduct']. */
  hiddenActions?: string[];
  /**
   * true: an Orders feature (folder `orders`) with an OrderList page whose `recordActions` hold SubmitOrder and
   * CancelOrder (danger, confirm, required input `reason`), served by /api/data/orders/Order. Default false.
   */
  orders?: boolean;
  /**
   * true: the query-based ProductList (implies `queryList`) carries `views` DraftProducts, ActiveProducts and
   * DiscontinuedProducts (design D8), and its list mock applies them (`VIEW_TESTS`). Default false (today's runtime).
   */
  views?: boolean;
  /** true: navigation items `Draft products`, `Active products`, `Discontinued products` after `Products` (D11). */
  viewNav?: boolean;
  /** Enables mock Customer pages with billing value-object fields and an `addresses` child collection. */
  customers?: boolean;
  /** With `customers`: false leaves `children` off the Customer pages (a runtime without child metadata). Default true. */
  customerChildren?: boolean;
  /** The envelope's `startRoute`; default `catalogue/product`. */
  startRoute?: string;
  /** Navigation group `icon`s by group label key (e.g. `{ 'catalogue.label': 'package' }`); a group not named has none. */
  icons?: Record<string, string>;
  /** Parameters (`withParams`) of ProductList, e.g. `[MAX_PRICE_PARAM]`; default none (today's runtime). */
  params?: ParamMeta[];
  /** true: the report page BrandSummaryReport (`reportPage`) and a `Brand summary report` navigation item. Default false. */
  report?: boolean | ReportPageOptions;
  /** true: a Sales feature with string-keyed `Territory` pages (list, create, detail; `id` has `key: true`) and a uuid-keyed Shipper lookup. */
  territories?: boolean;
}

/** A parameter as `params` carries it: the FieldMeta shape (`field` is the name). */
export interface ParamMeta {
  field: string;
  label: { key: string; text: string };
  type: 'string' | 'int' | 'decimal' | 'bool' | 'date' | 'datetime' | 'ref';
  required?: true;
  lookup?: string;
  targetLabel?: { key: string; text: string };
}
export const MAX_PRICE_PARAM: ParamMeta = { field: 'maxPrice', label: L('catalogue.queries.AllProducts.params.maxPrice', 'Max price'), type: 'decimal' };
export const MIN_PRICE_PARAM: ParamMeta = { field: 'minPrice', label: L('catalogue.queries.BrandSummary.params.minPrice', 'Min price'), type: 'decimal', required: true };

/** Metadata `meta` (from `metadata()`) with `params` on the page `pageName`. */
export function withParams<M extends { pages: unknown[] }>(meta: M, pageName: string, params: ParamMeta[]): M {
  return { ...meta, pages: meta.pages.map((p) => ((p as { name: string }).name === pageName ? { ...(p as object), params } : p)) };
}

export interface ReportPageOptions {
  /** Default `[MIN_PRICE_PARAM]`. */
  params?: ParamMeta[];
  maxRows?: number;
}
/** The report page of design D12: template `report`, no entity, actions, detail page, filters or views; columns without `sortable`. */
export const reportPage = (o: ReportPageOptions = {}) => ({
  name: 'BrandSummaryReport', template: 'report', route: 'catalogue/brand-summary-report',
  title: L('catalogue.pages.BrandSummaryReport', 'Brand summary report'), isDefault: false,
  dataEndpoint: '/api/list/catalogue/BrandSummaryReport', query: 'Catalogue.BrandSummary', maxRows: o.maxRows ?? 500,
  params: o.params ?? [MIN_PRICE_PARAM],
  columns: [
    { field: 'brand', label: L('catalogue.queries.BrandSummary.columns.brand', 'Brand'), type: 'string' },
    { field: 'products', label: L('catalogue.queries.BrandSummary.columns.products', 'Products'), type: 'int' },
    { field: 'averagePrice', label: L('catalogue.queries.BrandSummary.columns.averagePrice', 'Average price'), type: 'decimal', scale: 2 },
  ],
});
/** A report row as the server sends it: keyed by column name, decimals as strings with the column scale. */
export const reportRow = (brand: string, products: number, averagePrice: string) => ({ brand, products, averagePrice });

const STATUS_VALUES = ['Draft', 'Active', 'Discontinued'].map((v) => ({ value: v, label: L(`catalogue.ProductStatus.${v}`, v) }));

/** ProductDetail's `stateField` (ui-metadata: State fields in metadata). */
export const PRODUCT_STATE_FIELD = { field: 'status', values: STATUS_VALUES };

/** Product's record actions for a caller with every role, in `_actions` order (design D10). */
export const PRODUCT_RECORD_ACTIONS = [
  { name: 'update', label: L('karu.actions.update', 'Edit') },
  { name: 'delete', label: L('karu.actions.delete', 'Delete'), intent: 'danger', confirm: true },
  { name: 'PublishProduct', label: L('catalogue.commands.PublishProduct', 'Publish product'), intent: 'primary' },
  { name: 'DiscontinueProduct', label: L('catalogue.commands.DiscontinueProduct', 'Discontinue product'), intent: 'danger', confirm: true },
];

/** The `_actions` the runtime would compute for a product in a state, for a caller with every role (design D8). */
export const actionsFor = (status: Status | null, readonlyWhenDiscontinued = true): string[] => [
  ...(readonlyWhenDiscontinued && status === 'Discontinued' ? [] : ['update']),
  'delete',
  ...(status === 'Draft' ? ['PublishProduct'] : status === 'Active' ? ['DiscontinueProduct'] : []),
];

/** Brand's record actions (with the lifecycle): update and delete. */
export const BRAND_RECORD_ACTIONS = [
  { name: 'update', label: L('karu.actions.update', 'Edit') },
  { name: 'delete', label: L('karu.actions.delete', 'Delete'), intent: 'danger', confirm: true },
];

/** The `_actions` of every mock brand row (design D8): delete is listed without the reference check. */
export const BRAND_ACTIONS = ['update', 'delete'];

/** Marks the named record actions `hidden: true`. */
const hide = <T extends { name: string }>(actions: T[], hidden: string[] = []) => actions.map((a) => (hidden.includes(a.name) ? { ...a, hidden: true } : a));

/** The default BrandList page (ui-metadata), linked from navigation when `brands` is on. */
const brandList = (o: MetadataOptions = {}) => ({
  name: 'BrandList', template: 'list', route: 'catalogue/brand', title: L('catalogue.pages.BrandList', 'Brands'),
  isDefault: true, entity: 'catalogue/Brand', dataEndpoint: '/api/data/catalogue/Brand', defaultSort: { field: 'id', dir: 'asc' },
  columns: [{ field: 'name', label: L('catalogue.Brand.name', 'Name'), type: 'string', sortable: true }],
  ...(o.lifecycle ? { recordActions: hide(BRAND_RECORD_ACTIONS, o.hiddenActions) } : {}),
});

export type OrderStatus = 'Draft' | 'Submitted' | 'Cancelled';
export interface Order { id: number; number: string; status: OrderStatus; reason: string | null; _actions?: string[] }

/** Order's record actions (design D10 example): SubmitOrder, and CancelOrder with a required input `reason`. */
export const ORDER_RECORD_ACTIONS = [
  { name: 'update', label: L('karu.actions.update', 'Edit') },
  { name: 'delete', label: L('karu.actions.delete', 'Delete'), intent: 'danger', confirm: true },
  { name: 'SubmitOrder', label: L('orders.commands.SubmitOrder', 'Submit order'), intent: 'primary' },
  {
    name: 'CancelOrder', label: L('orders.commands.CancelOrder', 'Cancel order'), intent: 'danger', confirm: true,
    input: [{ field: 'reason', label: L('orders.CancelOrder.reason', 'Reason'), type: 'string', required: true, maxLength: 200 }],
  },
];

/** The `_actions` of an order in a state (CancelOrder from Draft or Submitted). */
export const orderActionsFor = (status: OrderStatus): string[] =>
  status === 'Draft' ? ['update', 'delete', 'SubmitOrder', 'CancelOrder'] : status === 'Submitted' ? ['CancelOrder'] : [];

export const order = (id: number, status: OrderStatus = 'Draft'): Order => ({ id, number: `SO-${1000 + id}`, status, reason: null, _actions: orderActionsFor(status) });

const ORDER_STATUS_VALUES = ['Draft', 'Submitted', 'Cancelled'].map((v) => ({ value: v, label: L(`orders.OrderStatus.${v}`, v) }));

/** The default OrderList page of the `orders` feature. */
const orderList = (o: MetadataOptions) => ({
  name: 'OrderList', template: 'list', route: 'orders/order', title: L('orders.pages.OrderList', 'Orders'),
  isDefault: true, entity: 'orders/Order', dataEndpoint: '/api/data/orders/Order', defaultSort: { field: 'id', dir: 'asc' },
  columns: [
    { field: 'number', label: L('orders.Order.number', 'Number'), type: 'string', sortable: true },
    { field: 'status', label: L('orders.Order.status', 'Status'), type: 'enum', values: ORDER_STATUS_VALUES, sortable: true },
    { field: 'reason', label: L('orders.Order.reason', 'Reason'), type: 'string', sortable: true },
  ],
  recordActions: hide(ORDER_RECORD_ACTIONS, o.hiddenActions),
});

/** ProductList's user filters, as GET /api/metadata sends them for `userFilters: [sku, name, brand, category, status]`. */
export const PRODUCT_FILTERS = [
  { field: 'sku', label: L('f.sku', 'Sku'), type: 'string', required: true, ops: ['contains', 'startsWith', 'eq', 'ne'] },
  { field: 'name', label: L('f.name', 'Name'), type: 'string', required: true, ops: ['contains', 'startsWith', 'eq', 'ne'] },
  { field: 'brand', label: L('catalogue.Product.brand', 'Brand'), type: 'ref', required: true, lookup: '/api/lookup/catalogue/Brand', ops: ['eq'] },
  { field: 'category', label: L('catalogue.Product.category', 'Category'), type: 'ref', lookup: '/api/lookup/catalogue/Category', ops: ['eq', 'isNull'] },
  { field: 'status', label: L('catalogue.Product.status', 'Status'), type: 'enum', values: STATUS_VALUES, ops: ['eq', 'ne', 'isNull'] },
];
/** ProductList's views as metadata serves them (design D8, D11), in declaration order. */
export const PRODUCT_VIEWS = (['Draft', 'Active', 'Discontinued'] as const).map((s) => ({
  name: `${s}Products`,
  label: L(`catalogue.pages.ProductList.views.${s}Products`, `${s} products`),
  where: { field: 'status', op: 'eq', value: s },
}));
/** The navigation item of a ProductList view (ui-metadata: View navigation items). */
const viewNavItem = (v: (typeof PRODUCT_VIEWS)[number]) => ({ label: v.label, page: 'ProductList', view: v.name });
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
  ...(o.views ? { views: PRODUCT_VIEWS } : {}),
});

/** The request, step and assignment statuses with their labels, in the order of design D2. */
export const APPROVAL_STATUSES = ['Pending', 'Waiting', 'Active', 'Approved', 'Rejected', 'Skipped', 'Cancelled'].map((v) => ({
  value: v, label: L(`karu.approvals.status.${v}`, v),
}));
const commentInput = [{ field: 'comment', label: L('karu.approvals.comment', 'Comment'), type: 'string', maxLength: 2000 }];
/** The two decisions of every approvals block (design D2), reusing the record action shape. */
export const APPROVAL_DECISIONS = [
  { name: 'Approved', label: L('karu.approvals.approve', 'Approve'), intent: 'primary', input: commentInput },
  { name: 'Rejected', label: L('karu.approvals.reject', 'Reject'), intent: 'danger', input: commentInput },
];
export interface ApprovalDefinition {
  name: string;
  label: { key: string; text: string };
  entity: string;
  detailPage?: string;
  steps: { name: string; label: { key: string; text: string } }[];
}
/** The sample's `Catalogue.ProductApproval` with its one step `ManagerReview`, as a Manager receives it. */
export const PRODUCT_APPROVAL: ApprovalDefinition = {
  name: 'Catalogue.ProductApproval', label: L('catalogue.approvals.ProductApproval', 'Product approval'),
  entity: 'Catalogue.Product', detailPage: 'ProductDetail',
  steps: [{ name: 'ManagerReview', label: L('catalogue.approvals.ProductApproval.steps.ManagerReview', 'Manager review') }],
};
const approvalColumn = (field: string, text: string, type: string, extra: object = {}) => ({
  field, label: L(`karu.approvals.columns.${field}`, text), type, ...extra,
});
/** The `approvals` block of the My approvals page (design D2). */
export const myApprovalsBlock = (definitions: ApprovalDefinition[] = [PRODUCT_APPROVAL]) => ({
  dataEndpoint: '/api/approvals/pending',
  title: L('karu.pages.MyApprovals', 'My approvals'),
  columns: [
    approvalColumn('record', 'Record', 'string'), approvalColumn('definition', 'Approval', 'string'),
    approvalColumn('stepName', 'Step', 'string'), approvalColumn('requestedAt', 'Requested', 'datetime'),
  ],
  definitions, decisions: APPROVAL_DECISIONS, statuses: APPROVAL_STATUSES,
});
/** The `approvals` block of ProductDetail (design D2); the record id is appended to `dataEndpoint`. */
export const productApprovalsBlock = (definitions: ApprovalDefinition[] = [PRODUCT_APPROVAL]) => ({
  dataEndpoint: '/api/approvals/record/catalogue/Product',
  title: L('karu.approvals.title', 'Approvals'),
  columns: [
    approvalColumn('approver', 'Approver', 'string'), approvalColumn('status', 'Status', 'enum', { values: APPROVAL_STATUSES }),
    approvalColumn('comment', 'Comment', 'string'), approvalColumn('decidedAt', 'Decided', 'datetime'),
  ],
  definitions, decisions: APPROVAL_DECISIONS, statuses: APPROVAL_STATUSES,
});
/** The platform page `karu.MyApprovals` (no `entity`) and its navigation group. */
export const myApprovalsPage = (definitions: ApprovalDefinition[] = [PRODUCT_APPROVAL]) => ({
  name: 'karu.MyApprovals', template: 'approvals', route: 'approvals', title: L('karu.pages.MyApprovals', 'My approvals'),
  isDefault: true, dataEndpoint: '/api/approvals/pending', approvals: myApprovalsBlock(definitions),
});
export const APPROVALS_NAV_GROUP = {
  label: L('karu.navigation.approvals', 'Approvals'), items: [{ label: L('karu.pages.MyApprovals', 'My approvals'), page: 'karu.MyApprovals' }],
};

const customerChildren = () => [{
  name: 'addresses', label: L('customers.Customer.addresses', 'Addresses'), entity: 'customers/CustomerAddress', fields: [
    { field: 'label', label: L('customers.CustomerAddress.label', 'Label'), type: 'string', required: true },
    { field: 'address', label: L('customers.CustomerAddress.address', 'Address'), type: 'value', fields: [
      { field: 'line1', label: L('customers.Address.line1', 'Line1'), type: 'string' },
      { field: 'city', label: L('customers.Address.city', 'City'), type: 'string' },
      { field: 'country', label: L('customers.Address.country', 'Country'), type: 'string' },
    ] },
    { field: 'formatted', label: L('customers.CustomerAddress.formatted', 'Formatted'), type: 'string', readOnly: true },
  ],
}];

const customerFields = () => [
  { field: 'name', label: L('customers.Customer.name', 'Name'), type: 'string', required: true, maxLength: 200 },
  { field: 'billing', label: L('customers.Customer.billing', 'Billing'), type: 'value', required: true, fields: [
    { field: 'line1', label: L('customers.Address.line1', 'Line1'), type: 'string', required: true, maxLength: 120 },
    { field: 'line2', label: L('customers.Address.line2', 'Line2'), type: 'string', maxLength: 120 },
    { field: 'city', label: L('customers.Address.city', 'City'), type: 'string', required: true, maxLength: 80 },
    { field: 'postalCode', label: L('customers.Address.postalCode', 'Postal code'), type: 'string', required: true, maxLength: 20 },
    { field: 'country', label: L('customers.Address.country', 'Country'), type: 'string', required: true, minLength: 2, maxLength: 2 },
  ] },
  { field: 'shipping', label: L('customers.Customer.shipping', 'Shipping'), type: 'value', fields: [
    { field: 'line1', label: L('customers.Address.line1', 'Line1'), type: 'string' },
    { field: 'city', label: L('customers.Address.city', 'City'), type: 'string' },
    { field: 'kind', label: L('customers.Address.kind', 'Kind'), type: 'enum', values: [
      { value: 'Home', label: L('customers.Address.kind.Home', 'Home') }, { value: 'Office', label: L('customers.Address.kind.Office', 'Office') },
    ] },
  ] },
];

/** Territory fields: the assigned string key `id` (`key: true`), a description and a reference to a uuid-keyed Shipper. */
const territoryFields = () => [
  { field: 'id', label: L('sales.Territory.id', 'Code'), type: 'string', required: true, maxLength: 20, key: true },
  { field: 'description', label: L('sales.Territory.description', 'Description'), type: 'string', required: true, maxLength: 100 },
  { field: 'shipper', label: L('sales.Territory.shipper', 'Shipper'), type: 'ref', lookup: '/api/lookup/sales/Shipper' },
];
const territoryPages = () => [
  {
    name: 'TerritoryList', template: 'list', route: 'sales/territory', title: L('sales.pages.TerritoryList', 'Territories'),
    isDefault: true, entity: 'sales/Territory', dataEndpoint: '/api/data/sales/Territory', defaultSort: { field: 'id', dir: 'asc' },
    detailPage: 'TerritoryDetail', actions: [{ name: 'create', label: L('sales.actions.create', 'New territory'), page: 'TerritoryCreate' }],
    columns: [
      { field: 'id', label: L('sales.Territory.id', 'Code'), type: 'string', sortable: true },
      { field: 'description', label: L('sales.Territory.description', 'Description'), type: 'string', sortable: true },
    ],
  },
  { name: 'TerritoryCreate', template: 'form', route: 'sales/territory/new', title: L('sales.pages.TerritoryCreate', 'New territory'), isDefault: true, entity: 'sales/Territory', dataEndpoint: '/api/data/sales/Territory', fields: territoryFields() },
  { name: 'TerritoryDetail', template: 'detail', route: 'sales/territory/:id', title: L('sales.pages.TerritoryDetail', 'Territory'), isDefault: false, entity: 'sales/Territory', dataEndpoint: '/api/data/sales/Territory', listPage: 'TerritoryList', fields: territoryFields() },
];

export const metadata = (modelCommit = COMMIT, o: MetadataOptions = {}) => ({
  app: { name: 'backoffice', label: L('app.label', 'Backoffice') },
  modelCommit,
  startRoute: o.startRoute ?? 'catalogue/product',
  navigation: [{
    label: L('catalogue.label', 'Catalogue'),
    items: [
      { label: L('catalogue.pages.ProductList', 'Products'), page: 'ProductList' },
      ...(o.viewNav ? PRODUCT_VIEWS.map(viewNavItem) : []),
      ...(o.brands ? [{ label: L('catalogue.pages.BrandList', 'Brands'), page: 'BrandList' }] : []),
      ...(o.report ? [{ label: L('catalogue.pages.BrandSummaryReport', 'Brand summary report'), page: 'BrandSummaryReport' }] : []),
    ],
  }, ...(o.orders ? [{ label: L('orders.label', 'Orders'), items: [{ label: L('orders.pages.OrderList', 'Orders'), page: 'OrderList' }] }] : []),
  ...(o.customers ? [{ label: L('customers.label', 'Customers'), items: [{ label: L('customers.pages.CustomerList', 'Customers'), page: 'CustomerList' }] }] : []),
  ...(o.territories ? [{ label: L('sales.label', 'Sales'), items: [{ label: L('sales.pages.TerritoryList', 'Territories'), page: 'TerritoryList' }] }] : []),
  ...(o.approvals ? [APPROVALS_NAV_GROUP] : [])].map((g) => {
    const icon = o.icons?.[g.label.key];
    return icon === undefined ? g : { ...g, icon };
  }),
  pages: [
    ...[o.queryList || o.views ? queryProductList(o) : {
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
      ...(o.lifecycle ? { recordActions: hide(PRODUCT_RECORD_ACTIONS, o.hiddenActions) } : {}),
    }].map((pg) => (o.params ? { ...pg, params: o.params } : pg)),
    {
      name: 'ProductCreate', template: 'form', route: 'catalogue/product/new', title: L('catalogue.pages.ProductCreate', 'New product'),
      isDefault: true, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
      fields: productFields(),
      ...(o.sections === false ? {} : { sections: PRODUCT_SECTIONS }),
    },
    {
      name: 'ProductDetail', template: 'detail', route: 'catalogue/product/:id', title: L('catalogue.pages.ProductDetail', 'Product'),
      isDefault: false, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product', listPage: 'ProductList',
      fields: productFields(!!o.lifecycle),
      ...(o.sections === false ? {} : { sections: PRODUCT_SECTIONS }),
      ...(o.lifecycle ? { recordActions: hide(PRODUCT_RECORD_ACTIONS, o.hiddenActions), stateField: PRODUCT_STATE_FIELD } : {}),
      ...(o.approvals ? { approvals: productApprovalsBlock(o.approvalDefinitions) } : {}),
    },
    ...(o.customers ? [
      { name: 'CustomerList', template: 'list', route: 'customers/customer', title: L('customers.pages.CustomerList', 'Customers'), isDefault: true, entity: 'customers/Customer', dataEndpoint: '/api/data/customers/Customer', defaultSort: { field: 'id', dir: 'asc' }, columns: [{ field: 'name', label: L('customers.Customer.name', 'Name'), type: 'string', sortable: true }], actions: [{ name: 'create', label: L('customers.actions.create', 'New customer'), page: 'CustomerCreate' }], detailPage: 'CustomerDetail' },
      { name: 'CustomerCreate', template: 'form', route: 'customers/customer/new', title: L('customers.pages.CustomerCreate', 'New customer'), isDefault: true, entity: 'customers/Customer', dataEndpoint: '/api/data/customers/Customer', fields: customerFields(), ...(o.customerChildren === false ? {} : { children: customerChildren() }) },
      { name: 'CustomerDetail', template: 'detail', route: 'customers/customer/:id', title: L('customers.pages.CustomerDetail', 'Customer'), isDefault: false, entity: 'customers/Customer', dataEndpoint: '/api/data/customers/Customer', listPage: 'CustomerList', fields: customerFields(), ...(o.customerChildren === false ? {} : { children: customerChildren() }) },
    ] : []),
    ...(o.brands ? [brandList(o)] : []),
    ...(o.territories ? territoryPages() : []),
    ...(o.report ? [reportPage(o.report === true ? {} : o.report)] : []),
    ...(o.orders ? [orderList(o)] : []),
    {
      name: 'MysteryPage', template: 'kanban', route: 'catalogue/mystery', title: L('p.mystery', 'Mystery'),
      isDefault: false, entity: 'catalogue/Product', dataEndpoint: '/api/data/catalogue/Product',
    },
    // The platform page comes after every feature page (design D3).
    ...(o.approvals ? [myApprovalsPage(o.approvalDefinitions)] : []),
  ],
});

export interface Ref { id: number; display: string }
export type Status = 'Draft' | 'Active' | 'Discontinued';
export interface Product {
  id: number; sku: string; name: string; brand: Ref | null; category: Ref | null; price: string; warrantyMonths: number | null; status: Status | null;
  /** The record actions available now (design D8); absent like today's runtime unless a test sets it. */
  _actions?: string[];
}

/** A product with `_actions` set (e.g. `withActions(product(8, 'X'), ['delete'])`). */
export const withActions = (p: Product, actions: string[]): Product => ({ ...p, _actions: actions });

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
  orders: Order[];
  /** POST /api/command/... requests, in order: path, feature, command, raw id and body. */
  commands: { path: string; feature: string; command: string; id: string; body: unknown }[];
  /** DELETE /api/data/... request paths, in order. */
  deletes: string[];
  /** One-shot canned answers, keyed `<METHOD> <path>` (see `reply`); checked before the mock's own logic. */
  replies: Map<string, Reply>;
  /** The customers served by /api/data/customers/Customer (`customers` option); tests may edit them before navigating. */
  customers: Record<string, unknown>[];
}

/** A canned HTTP answer for `reply`. */
export interface Reply { status: number; json?: unknown }
const err = (status: number, code: string, message: string, field: string | null = null): Reply => ({ status, json: { errors: [{ field, code, message }] } });
/** 403 as the runtime answers a refused role (design D10); `action` is read, create, update, delete or a command label. */
export const forbidden = (action: string, entityLabel: string) => err(403, 'forbidden', `Your roles do not allow ${action} on ${entityLabel}.`);
/** 409 `notAvailable` (design D7). */
export const notAvailable = (message: string) => err(409, 'notAvailable', message);
/** 409 `referenced` (data-api: Referenced records cannot be deleted). */
export const referenced = (message: string) => err(409, 'referenced', message);
/** Answers the next `method path` request (e.g. 'DELETE', '/api/data/catalogue/Product/7') with `r`, once. */
export const reply = (mock: Mock, method: string, path: string, r: Reply) => void mock.replies.set(`${method.toUpperCase()} ${path}`, r);

/** The canned reply for this request, if any (removed once used). */
function cannedReply(mock: Mock, method: string, path: string): Reply | undefined {
  const key = `${method} ${path}`;
  const r = mock.replies.get(key);
  if (r) mock.replies.delete(key);
  return r;
}
const fulfill = (r: { fulfill: (o: { status: number; json?: unknown }) => Promise<void> }, x: Reply) => (x.json === undefined ? r.fulfill({ status: x.status }) : r.fulfill({ status: x.status, json: x.json }));

export interface MockOptions extends MetadataOptions {
  metadataStatus?: number;
  commit?: string;
  /** The orders /api/data/orders/Order serves (with `orders: true`). */
  orderRecords?: Order[];
}

const sortKey = (v: unknown) => (v !== null && typeof v === 'object' ? (v as Ref).display : v) as string | number;

/** Mocks /api/* the way the runtime answers (design §11, data-api spec). */
export async function mockApi(page: Page, products: Product[], opts: MockOptions = {}): Promise<Mock> {
  const mock: Mock = {
    products: [...products], brands: [...BRANDS], categories: [...CATEGORIES], listRequests: [], lookupRequests: [], posts: [], reads: [], puts: [],
    orders: [...(opts.orderRecords ?? [])], commands: [], deletes: [], replies: new Map(),
    customers: [{ id: 4, name: 'Acme', billing: { line1: '1 Main', line2: null, city: 'Berlin', postalCode: '10115', country: 'DE' }, addresses: [
      { id: 10, label: 'Home', address: { line1: '2 Side St', city: 'Bonn', country: 'DE' }, formatted: '2 Side St, Bonn, DE' },
      { id: 11, label: 'Office', address: { line1: '3 Park Ave', city: 'Köln', country: 'DE' }, formatted: '3 Park Ave, Köln, DE' },
    ], _actions: ['update'] }],
  };
  // The model stylesheet: empty (no theme selected) unless a test registers its own `mockTheme`, which wins.
  await page.route('**/theme.css', (r) => r.fulfill({ status: 200, contentType: 'text/css; charset=utf-8', body: '' }));
  // A runtime without sessions by default (404 = access checks off); mockSession, registered later, takes precedence.
  await page.route('**/api/session', (r) => r.fulfill({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: 'Not found.' }] } }));
  await page.route('**/api/metadata', (r) =>
    opts.metadataStatus && opts.metadataStatus !== 200
      ? r.fulfill({ status: opts.metadataStatus, json: { errors: [{ field: null, code: 'error', message: 'boom' }] } })
      : r.fulfill({ json: metadata(opts.commit, opts) }));
  if (opts.customers) {
    const customers = mock.customers;
    let nextAddress = 100;
    const withIds = (items: Record<string, unknown>[]) => items.map((a) => ({ formatted: [(a['address'] as Record<string, unknown> | null)?.['line1'], (a['address'] as Record<string, unknown> | null)?.['city']].filter(Boolean).join(', '), ...a, id: a['id'] ?? nextAddress++ }));
    await page.route('**/api/data/customers/Customer**', async (r) => {
      const req = r.request(), url = new URL(req.url());
      const match = url.pathname.match(/\/(\d+)$/);
      if (req.method() === 'GET' && match) return r.fulfill({ json: customers.find(x => x.id === Number(match[1])) ?? {} });
      if (req.method() === 'GET') return r.fulfill({ json: { items: customers, total: customers.length, page: 1, size: 20 } });
      const body = req.postDataJSON() as Record<string, unknown>;
      const canned = cannedReply(mock, req.method(), url.pathname);
      if (req.method() === 'POST') {
        mock.posts.push(body);
        if (canned) return fulfill(r, canned);
        if ((body['billing'] as Record<string, unknown> | undefined)?.['country'] === 'XX') return r.fulfill({ status: 422, json: { errors: [{ field: 'billing.country', message: 'Country is invalid.' }] } });
        const created = { ...body, id: 5, addresses: withIds((body['addresses'] as Record<string, unknown>[] | undefined) ?? []), _actions: ['update'] };
        customers.push(created);
        return r.fulfill({ status: 201, json: created });
      }
      mock.puts.push({ id: match?.[1] ?? '', body });
      if (canned) return fulfill(r, canned);
      if (body['billing'] && (body['billing'] as Record<string, unknown>)['country'] === 'XX') return r.fulfill({ status: 422, json: { errors: [{ field: 'billing.country', message: 'Country is invalid.' }] } });
      const target = customers.find(x => x.id === Number(match?.[1])) ?? customers[0];
      const { addresses, ...rest } = body;
      Object.assign(target, rest);
      if (Array.isArray(addresses)) target['addresses'] = withIds(addresses as Record<string, unknown>[]);
      return r.fulfill({ json: target });
    });
  }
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
      if (req.method() === 'DELETE') {
        // DELETE (data-api: Delete a record): 204, or 404 for a missing record.
        mock.deletes.push(url.pathname);
        const canned = cannedReply(mock, 'DELETE', url.pathname);
        if (canned) return fulfill(r, canned);
        if (at < 0) return notFound();
        mock.products.splice(at, 1);
        return r.fulfill({ status: 204 });
      }
      if (req.method() === 'PUT') {
        const body = req.postDataJSON() as Record<string, unknown>;
        mock.puts.push({ id: raw, body });
        if (at < 0) return notFound();
        if (mock.products.some((p) => p.id !== id && p.sku === body['sku']))
          return r.fulfill({ status: 422, json: { errors: [{ field: 'sku', code: 'unique', message: 'Sku is already used.' }] } });
        const errs = refErrors(body);
        if (errs.length) return r.fulfill({ status: 422, json: { errors: errs } });
        // With the lifecycle, status is a state field: read-only on update (422 `readOnly`), and the stored state is kept.
        if (opts.lifecycle && 'status' in body)
          return r.fulfill({ status: 422, json: { errors: [{ field: 'status', code: 'readOnly', message: 'Status changes only through commands.' }] } });
        const prev = mock.products[at];
        mock.products[at] = { ...stored(id, body), ...('status' in body ? {} : { status: prev.status }), ...(prev._actions ? { _actions: prev._actions } : {}) };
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
  // Brands as records { id, name } (BrandList); DELETE refused with 409 `referenced` while a product uses the brand.
  await page.route('**/api/data/catalogue/Brand**', (r) => {
    const req = r.request();
    const url = new URL(req.url());
    const byId = url.pathname.match(/\/api\/data\/catalogue\/Brand\/([^/]+)$/);
    if (byId && req.method() === 'DELETE') {
      mock.deletes.push(url.pathname);
      const canned = cannedReply(mock, 'DELETE', url.pathname);
      if (canned) return fulfill(r, canned);
      const id = Number(byId[1]);
      const at = mock.brands.findIndex((b) => b.id === id);
      if (at < 0) return fulfill(r, err(404, 'notFound', `catalogue/Brand ${byId[1]} was not found.`));
      const uses = mock.products.filter((p) => p.brand?.id === id).length;
      if (uses) return fulfill(r, referenced(`Brand ${mock.brands[at].display} is used by ${uses} Products.`));
      mock.brands.splice(at, 1);
      return r.fulfill({ status: 204 });
    }
    mock.listRequests.push(url);
    const items = mock.brands.map((b) => ({ id: b.id, name: b.display, ...(opts.lifecycle ? { _actions: BRAND_ACTIONS } : {}) }));
    return r.fulfill({ json: { items, total: items.length, page: 1, size: 20 } });
  });
  // Orders (with `orders`): list and DELETE.
  await page.route('**/api/data/orders/Order**', (r) => {
    const req = r.request();
    const url = new URL(req.url());
    const byId = url.pathname.match(/\/api\/data\/orders\/Order\/([^/]+)$/);
    if (byId && req.method() === 'DELETE') {
      mock.deletes.push(url.pathname);
      const canned = cannedReply(mock, 'DELETE', url.pathname);
      if (canned) return fulfill(r, canned);
      const at = mock.orders.findIndex((o) => o.id === Number(byId[1]));
      if (at < 0) return fulfill(r, err(404, 'notFound', `orders/Order ${byId[1]} was not found.`));
      mock.orders.splice(at, 1);
      return r.fulfill({ status: 204 });
    }
    if (byId) {
      const o = mock.orders.find((x) => x.id === Number(byId[1]));
      return o ? r.fulfill({ json: o }) : fulfill(r, err(404, 'notFound', `orders/Order ${byId[1]} was not found.`));
    }
    mock.listRequests.push(url);
    return r.fulfill({ json: { items: mock.orders, total: mock.orders.length, page: 1, size: 20 } });
  });
  // POST /api/command/{feature}/{Command}/{id} (design D10): 200 with the record and its new `_actions`; 404 for a
  // missing record; 409 `notAvailable` in the wrong state; CancelOrder needs `reason` (422 on the field).
  await page.route('**/api/command/**', (r) => {
    const req = r.request();
    const url = new URL(req.url());
    const [feature, command, raw] = url.pathname.replace(/^\/api\/command\//, '').split('/').map(decodeURIComponent);
    const body = req.postDataJSON() as Record<string, unknown> | null;
    mock.commands.push({ path: url.pathname, feature, command, id: raw, body });
    const canned = cannedReply(mock, 'POST', url.pathname);
    if (canned) return fulfill(r, canned);
    const id = Number(raw);
    const moves: Record<string, { from: string[]; to: string; label: string }> = {
      PublishProduct: { from: ['Draft'], to: 'Active', label: 'Publish product' },
      DiscontinueProduct: { from: ['Active'], to: 'Discontinued', label: 'Discontinue product' },
      SubmitOrder: { from: ['Draft'], to: 'Submitted', label: 'Submit order' },
      CancelOrder: { from: ['Draft', 'Submitted'], to: 'Cancelled', label: 'Cancel order' },
    };
    const move = moves[command];
    if (!move) return fulfill(r, err(404, 'notFound', `Command ${feature}/${command} was not found.`));
    if (feature === 'catalogue') {
      const at = mock.products.findIndex((p) => p.id === id);
      if (at < 0) return fulfill(r, err(404, 'notFound', `catalogue/Product ${raw} was not found.`));
      const p = mock.products[at];
      if (!move.from.includes(p.status ?? '')) return fulfill(r, notAvailable(`${move.label} is not available for Product ${id} in state ${p.status}.`));
      mock.products[at] = { ...p, status: move.to as Status, _actions: actionsFor(move.to as Status) };
      return r.fulfill({ json: mock.products[at] });
    }
    const at = mock.orders.findIndex((o) => o.id === id);
    if (at < 0) return fulfill(r, err(404, 'notFound', `orders/Order ${raw} was not found.`));
    const o = mock.orders[at];
    if (!move.from.includes(o.status)) return fulfill(r, notAvailable(`${move.label} is not available for Order ${id} in state ${o.status}.`));
    const reason = typeof body?.['reason'] === 'string' ? (body['reason'] as string).trim() : '';
    if (command === 'CancelOrder' && !reason) return fulfill(r, err(422, 'required', 'Reason is required.', 'reason'));
    mock.orders[at] = { ...o, status: move.to as OrderStatus, ...(command === 'CancelOrder' ? { reason } : {}), _actions: orderActionsFor(move.to as OrderStatus) };
    return r.fulfill({ json: mock.orders[at] });
  });
  // GET /api/list/catalogue/ProductList: the AllProducts rows keyed by path, filtered by repeated `f` (data-api).
  await page.route('**/api/list/catalogue/ProductList**', (r) => {
    const url = new URL(r.request().url());
    mock.listRequests.push(url);
    const canned = cannedReply(mock, 'GET', url.pathname);
    if (canned) return fulfill(r, canned);
    const res = queryList(mock.products, url, !!opts.views);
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

export interface ReportMock {
  /** Every GET to the report endpoint, in order. */
  requests: URL[];
}
/**
 * Mocks GET /api/list/catalogue/BrandSummaryReport. `answer` is a canned reply or a function of the request URL;
 * the default is an empty report `{ items: [], truncated: false }`. Registered after `mockApi`, so it takes precedence.
 */
export async function mockReport(page: Page, answer: Reply | ((url: URL) => Reply) = { status: 200, json: { items: [], truncated: false } }): Promise<ReportMock> {
  const m: ReportMock = { requests: [] };
  await page.route('**/api/list/catalogue/BrandSummaryReport**', (r) => {
    const url = new URL(r.request().url());
    m.requests.push(url);
    return fulfill(r, typeof answer === 'function' ? answer(url) : answer);
  });
  return m;
}
/** 422 on a parameter, as the server answers `paramInvalid` (field `p.<name>`). */
export const paramInvalid = (name: string, message: string) => err(422, 'paramInvalid', message, `p.${name}`);

/** A development user as `/api/session` lists it (design D5). */
export interface DevUser { name: string; roles: string[] }

/** The pilot's six dev users (docs/design/pilot-model/infra/identity.yaml). */
export const DEV_USERS: DevUser[] = [
  { name: 'sales.dev', roles: ['Sales'] },
  { name: 'warehouse.dev', roles: ['Warehouse'] },
  { name: 'support.dev', roles: ['Support'] },
  { name: 'manager.dev', roles: ['Manager', 'Sales'] },
  { name: 'finance.dev', roles: ['Finance'] },
  { name: 'admin.dev', roles: ['Admin', 'Manager'] },
];

export interface SessionMockOptions {
  /** `/api/session` answers this status to GET, e.g. 404 for a runtime without sessions. Default 200. */
  status?: number;
  /** Default true. */
  accessChecks?: boolean;
  /** The `identity` the session reports; default 'dev'. */
  identity?: 'dev' | 'oidc' | null;
  /** The signed-in user's name at start; default null (no session). */
  user?: string | null;
  /** Default DEV_USERS. */
  devUsers?: DevUser[];
  /**
   * The metadata a signed-in user gets; default: the product metadata, plus Brands unless every role is Warehouse
   * (ui-metadata: Warehouse metadata). Without a user and with access checks on, /api/metadata answers 401.
   */
  metadataFor?: (u: DevUser) => MetadataOptions;
  /** Metadata options every user gets (e.g. `{ lifecycle: true }`); pass the same options as to mockApi. */
  metadata?: MetadataOptions;
}

export interface SessionMock {
  /** The signed-in user's name (the cookie), or null. */
  user: string | null;
  /** GET /api/session requests. */
  gets: number;
  /** POST /api/session bodies. */
  posts: Record<string, unknown>[];
  /** DELETE /api/session requests. */
  deletes: number;
  /** Requested `/auth/sign-in` URLs (path and query); the mock answers a blank page. */
  signInUrls: string[];
  /** /api/metadata requests, with the user signed in at that time. */
  metadataRequests: (string | null)[];
}

/**
 * Mocks /api/session (design D5) and the per-user /api/metadata. Call it AFTER mockApi: the later route wins. The
 * session state survives page reloads, like the dev cookie.
 */
export async function mockSession(page: Page, o: SessionMockOptions = {}): Promise<SessionMock> {
  const users = o.devUsers ?? DEV_USERS;
  // A runtime without sessions (status 404) has no access checks.
  const accessChecks = o.status && o.status !== 200 ? false : (o.accessChecks ?? true);
  const s: SessionMock = { user: o.user ?? null, gets: 0, posts: [], deletes: 0, signInUrls: [], metadataRequests: [] };
  const find = (name: string | null) => users.find((u) => u.name === name) ?? null;
  const identity = o.identity === undefined ? 'dev' : o.identity;
  const body = () => ({ accessChecks, identity, user: find(s.user), devUsers: users });
  await page.route('**/api/session', async (r) => {
    const req = r.request();
    if (req.method() === 'POST') {
      const b = req.postDataJSON() as Record<string, unknown>;
      s.posts.push(b);
      const u = find(String(b['user'] ?? ''));
      if (!u) return r.fulfill({ status: 422, json: { errors: [{ field: 'user', code: 'unknownUser', message: `${b['user']} is not a development user.` }] } });
      s.user = u.name;
      return r.fulfill({ json: body() });
    }
    if (req.method() === 'DELETE') {
      s.deletes++;
      s.user = null;
      return r.fulfill({ status: 204 });
    }
    s.gets++;
    if (o.status && o.status !== 200) return r.fulfill({ status: o.status, json: { errors: [{ field: null, code: 'notFound', message: 'Not found.' }] } });
    return r.fulfill({ json: body() });
  });
  await page.route('**/auth/sign-in**', (r) => {
    const u = new URL(r.request().url());
    s.signInUrls.push(u.pathname + u.search);
    return r.fulfill({ contentType: 'text/html', body: '<html><body>provider</body></html>' });
  });
  const metaFor = o.metadataFor ?? ((u: DevUser) => ({ brands: u.roles.some((x) => x !== 'Warehouse') }));
  const base = o.metadata ?? {};
  await page.route('**/api/metadata', (r) => {
    s.metadataRequests.push(s.user);
    const u = find(s.user);
    if (accessChecks && !u)
      return r.fulfill({ status: 401, json: { errors: [{ field: null, code: 'unauthenticated', message: 'Sign in to use this application.' }] } });
    return r.fulfill({ json: metadata(COMMIT, { ...base, ...(u ? metaFor(u) : {}) }) });
  });
  return s;
}

type QueryRow = { id: number } & Record<string, unknown>;
const ALLOWED = PRODUCT_FILTERS.map((f) => f.field);
const COLUMNS = ['sku', 'name', 'brand.name', 'category.name', 'price', 'status'];

/** A row of Catalogue.AllProducts: `id` plus one key per select path; a null reference gives a null path value. */
export const queryRow = (p: Product): QueryRow => ({
  id: p.id, sku: p.sku, name: p.name, 'brand.name': p.brand?.display ?? null, 'category.name': p.category?.display ?? null,
  price: p.price, status: p.status,
});

/** What each ProductList view keeps (design D11: `{ status: <State> }`). */
export const VIEW_TESTS: Record<string, (p: Product) => boolean> = {
  DraftProducts: (p) => p.status === 'Draft',
  ActiveProducts: (p) => p.status === 'Active',
  DiscontinuedProducts: (p) => p.status === 'Discontinued',
};

/**
 * The `view` parameter as the runtime reads it (design D9): at most one value, empty means none, and a name the page
 * does not declare is a 400 on the field `view`.
 */
function viewTest(url: URL, withViews: boolean): ((p: Product) => boolean) | { field: string; code: string; message: string } | null {
  const names = url.searchParams.getAll('view');
  if (names.length > 1) return { field: 'view', code: 'viewRepeated', message: `Give at most one view; this request names ${names.length}.` };
  const name = names[0] ?? '';
  if (!name) return null;
  if (!withViews) return { field: 'view', code: 'unknownView', message: "List page 'catalogue/ProductList' declares no views." };
  const t = VIEW_TESTS[name];
  return t ?? { field: 'view', code: 'unknownView', message: `Unknown view '${name}' of list page 'catalogue/ProductList'. Views: ${Object.keys(VIEW_TESTS).join(', ')}.` };
}

/**
 * The list page endpoint over the mock products: the view first (a bad one answers 400 alone, before the query), then
 * `f` split at the first two colons, checked against the allow-list.
 */
function queryList(products: Product[], url: URL, withViews = false): { items: QueryRow[]; total: number; page: number; size: number } | { errors: unknown[] } {
  const errors: { field: string; code: string; message: string }[] = [];
  const tests: ((p: Product) => boolean)[] = [];
  const view = viewTest(url, withViews);
  if (view && typeof view !== 'function') return { errors: [view] };
  if (view) tests.push(view);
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
  // p.maxPrice (the AllProducts parameter, design D14): keep the products priced at most that.
  const maxPrice = url.searchParams.get('p.maxPrice');
  if (maxPrice) tests.push((p) => Number(p.price) <= Number(maxPrice));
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

/**
 * Real runtime only (serve.sh): the sample's ProductApproval (add-approvals-engine) is the only way a product leaves
 * Draft for Active, since PublishProduct is [System]. Finds the signed-in caller's pending assignment on Product `id`
 * (paging, because the shared database keeps every earlier test's undecided Draft products pending) and decides it
 * through POST /api/approvals/{assignmentId}/decision. No renderer approval feature is involved.
 */
export async function decide(request: APIRequestContext, id: number, decision: 'Approved' | 'Rejected' = 'Approved', comment = '') {
  for (let page = 1; ; page++) {
    const res = await request.get(`/api/approvals/pending?page=${page}&size=100`);
    expect(res.status(), await res.text()).toBe(200);
    const body = (await res.json()) as { items: { assignmentId: number; entity: string; recordId: number }[]; total: number };
    const item = body.items.find((i) => i.entity === 'Catalogue.Product' && i.recordId === id);
    if (item) {
      const r = await request.post(`/api/approvals/${item.assignmentId}/decision`, { data: { decision, comment } });
      expect(r.status(), await r.text()).toBe(200);
      return (await r.json()) as { assignmentId: number; requestId: number; status: string };
    }
    expect(page * 100, `no pending approval for Product ${id}`).toBeLessThan(body.total);
  }
}

/** One item of GET /api/approvals/pending, for Product `recordId` on the sample's ProductApproval unless overridden. */
export const pendingItem = (assignmentId: number, recordId: number | string, display: string, o: Partial<PendingItemBody> = {}): PendingItemBody => ({
  assignmentId, requestId: 100 + assignmentId, definition: 'Catalogue.ProductApproval', entity: 'Catalogue.Product', recordId,
  stepName: 'ManagerReview', requestedAt: '2026-11-08T10:00:00.000Z', modelCommit: COMMIT, display, ...o,
});
export interface PendingItemBody {
  assignmentId: number; requestId: number; definition: string; entity: string; recordId: number | string; recordKey?: string;
  stepName: string; requestedAt: string; modelCommit: string; display: string;
}
export interface PendingMock {
  /** The items the endpoint serves, in order; tests may change it (e.g. remove a decided item) between requests. */
  items: PendingItemBody[];
  /** Every GET /api/approvals/pending URL, in order. */
  requests: URL[];
  /** One-shot error answers for the next requests, consumed in order (e.g. `{ status: 401, json: ... }`). */
  failures: Reply[];
}

/**
 * Mocks GET /api/approvals/pending as the runtime pages it (approvals: My pending approvals API): `page` and `size`
 * (default 1 and 25) slice `items`, `total` counts them all. Register after `mockApi`, which does not route approvals.
 */
export async function mockPending(page: Page, items: PendingItemBody[] = []): Promise<PendingMock> {
  const mock: PendingMock = { items: [...items], requests: [], failures: [] };
  await page.route('**/api/approvals/pending**', (r) => {
    const url = new URL(r.request().url());
    mock.requests.push(url);
    const failure = mock.failures.shift();
    if (failure) return fulfill(r, failure);
    const pg = Number(url.searchParams.get('page') ?? 1);
    const size = Number(url.searchParams.get('size') ?? 25);
    return r.fulfill({ json: { items: mock.items.slice((pg - 1) * size, pg * size), total: mock.items.length, page: pg, size } });
  });
  return mock;
}

export interface ApprovalAssignmentBody {
  assignmentId: number; approver: string; status: string; comment: string | null; decidedAt: string | null; canDecide: boolean;
}
export interface ApprovalStepBody {
  stepNo: number; stepName: string; status: string; rule: string; activatedAt: string | null; completedAt: string | null;
  assignments: ApprovalAssignmentBody[];
}
export interface ApprovalRequestBody {
  requestId: number; definition: string; status: string; requestedAt: string; completedAt: string | null;
  requestedBy: string; modelCommit: string; steps: ApprovalStepBody[];
}
/** An assignment of the record approvals body (design D4): Pending, undecided and not decidable unless overridden. */
export const approvalAssignment = (assignmentId: number, approver: string, o: Partial<ApprovalAssignmentBody> = {}): ApprovalAssignmentBody => ({
  assignmentId, approver, status: 'Pending', comment: null, decidedAt: null, canDecide: false, ...o,
});
/** A step of the record approvals body: the sample's Active `ManagerReview` step with rule any unless overridden. */
export const approvalStep = (assignments: ApprovalAssignmentBody[], o: Partial<ApprovalStepBody> = {}): ApprovalStepBody => ({
  stepNo: 1, stepName: 'ManagerReview', status: 'Active', rule: 'any', activatedAt: '2026-11-08T10:00:00.000Z', completedAt: null, assignments, ...o,
});
/** A request of the record approvals body: a Pending ProductApproval run unless overridden. */
export const approvalRequest = (requestId: number, steps: ApprovalStepBody[], o: Partial<ApprovalRequestBody> = {}): ApprovalRequestBody => ({
  requestId, definition: 'Catalogue.ProductApproval', status: 'Pending', requestedAt: '2026-11-08T10:00:00.000Z', completedAt: null,
  requestedBy: 'manager.dev', modelCommit: COMMIT, steps, ...o,
});
export interface RecordApprovalsMock {
  /** The runs each Product id serves (`items`), newest first; a missing id answers `items: []`. Tests may change it. */
  records: Map<number, ApprovalRequestBody[]>;
  /** Every GET /api/approvals/record/catalogue/Product/<id> URL, in order. */
  requests: URL[];
  /** One-shot error answers for the next requests, consumed in order. */
  failures: Reply[];
}

/**
 * Mocks GET /api/approvals/record/catalogue/Product/<id> (approvals: Record approvals API) with `{ items }` from
 * `records`. Register after `mockApi`, which does not route approvals.
 */
export async function mockRecordApprovals(page: Page, records: Record<number, ApprovalRequestBody[]> = {}): Promise<RecordApprovalsMock> {
  const mock: RecordApprovalsMock = { records: new Map(Object.entries(records).map(([id, items]) => [Number(id), items])), requests: [], failures: [] };
  await page.route('**/api/approvals/record/catalogue/Product/**', (r) => {
    const url = new URL(r.request().url());
    mock.requests.push(url);
    const failure = mock.failures.shift();
    if (failure) return fulfill(r, failure);
    const id = Number(url.pathname.split('/').pop());
    return r.fulfill({ json: { items: mock.records.get(id) ?? [] } });
  });
  return mock;
}

export interface DecisionMock {
  /** Every POST /api/approvals/<id>/decision, in order: the assignment id and the JSON body. */
  posts: { assignmentId: number; body: { decision?: string; comment?: string } }[];
  /** Canned answers per assignment id, used for every post to it (e.g. a 409); others answer 200. */
  answers: Map<number, Reply>;
  /** Holds every answer until `release()` is called (for checks while a decision is in flight). */
  hold: boolean;
  release: () => void;
}
export const approvalNotPending = () => err(409, 'approvalNotPending', 'This approval is no longer pending.');
export const decisionForbidden = () => err(403, 'forbidden', 'You may not decide this approval.');
export const invalidComment = () => err(422, 'invalidComment', 'Comment must be a string of at most 2000 characters.', 'comment');
export const modelChanged = () =>
  err(409, 'modelChanged', 'The model has changed since this approval was requested; cancel this run before starting another.');

/**
 * Mocks POST /api/approvals/<assignmentId>/decision (approvals: Decide an approval): records the bodies and answers 200
 * `{ assignmentId, requestId, status }` (status = the decision), or the canned `answers` entry. `onDecided` runs before a
 * 200 is sent, so a test can change the pending/record/product mocks the reload then reads. It may return
 * the request status (Pending for an intermediate review); otherwise status defaults to the decision.
 */
export async function mockDecisions(page: Page, onDecided: (assignmentId: number, decision: string) => string | void = () => {}): Promise<DecisionMock> {
  let waiting: (() => void)[] = [];
  const mock: DecisionMock = {
    posts: [], answers: new Map(), hold: false,
    release: () => { mock.hold = false; const w = waiting; waiting = []; w.forEach((f) => f()); },
  };
  await page.route('**/api/approvals/*/decision', async (r) => {
    const assignmentId = Number(new URL(r.request().url()).pathname.split('/')[3]);
    const body = (r.request().postDataJSON() ?? {}) as { decision?: string; comment?: string };
    mock.posts.push({ assignmentId, body });
    if (mock.hold) await new Promise<void>((resolve) => waiting.push(resolve));
    const canned = mock.answers.get(assignmentId);
    if (canned) return fulfill(r, canned);
    const status = onDecided(assignmentId, body.decision ?? '') ?? body.decision;
    return r.fulfill({ json: { assignmentId, requestId: 100 + assignmentId, status } });
  });
  return mock;
}

/** Records every request to an approvals endpoint (`/api/approvals/...`), for tests that expect none. */
export function approvalRequests(page: Page): string[] {
  const seen: string[] = [];
  page.on('request', (req) => {
    const path = new URL(req.url()).pathname;
    if (path.startsWith('/api/approvals')) seen.push(path);
  });
  return seen;
}

/** Answers GET /theme.css with `css` (call after mockApi: the later route wins). Returns the request count. */
export async function mockTheme(page: Page, css = '', status = 200): Promise<{ requests: number }> {
  const seen = { requests: 0 };
  await page.route('**/theme.css', (r) => {
    seen.requests++;
    return r.fulfill({ status, contentType: 'text/css; charset=utf-8', headers: { 'cache-control': 'no-store' }, body: css });
  });
  return seen;
}

export { base as test };

/** Real sample setup: each declared review is decided by its own persisted dev user. */
export async function publishSampleProduct(request: APIRequestContext, id: number, comment = '') {
  const history = await request.get(`/api/approvals/record/catalogue/Product/${id}`);
  expect(history.status(), await history.text()).toBe(200);
  const runs = (await history.json()).items as ApprovalRequestBody[];
  expect(runs).toHaveLength(1);
  const names = runs[0].steps.map((s) => s.stepName);
  expect([['ManagerReview'], ['ManagerReview', 'FinanceReview']]).toContainEqual(names);
  const finance = names.length === 2;
  async function signIn(user: string) {
    const response = await request.post('/api/session', { data: { user } });
    expect(response.status(), await response.text()).toBe(200);
  }
  if (finance) {
    try { await signIn('finance.dev'); }
    finally { await signIn('manager.dev'); }
  }
  let result = await decide(request, id, 'Approved', comment);
  if (finance) {
    expect(result.status).toBe('Pending');
    const intermediate = await request.get(`/api/data/catalogue/Product/${id}`);
    expect(intermediate.status()).toBe(200);
    expect((await intermediate.json()).status).toBe('Draft');
    try {
      await signIn('finance.dev');
      result = await decide(request, id, 'Approved', comment);
    } finally { await signIn('manager.dev'); }
  }
  expect(result.status).toBe('Approved');
  return result;
}

/** A Sales territory: string key, description and a reference to a uuid-keyed shipper. */
export interface UuidRef { id: string; display: string }
export interface Territory { id: string; description: string; shipper: UuidRef | null }
export const SHIPPERS: UuidRef[] = [
  { id: '0b8e6f5a-3c1d-4e7a-9a52-6d1f0c2b7e41', display: 'Acme Freight' },
  { id: '5d2a9c44-8e17-4f3b-b6a0-91c7e3d58f02', display: 'Blue Line' },
];
export const territory = (id: string, description: string, shipper: UuidRef | null = null): Territory => ({ id, description, shipper });

export interface TerritoryMock {
  territories: Territory[];
  /** Raw request paths (`/api/data/sales/Territory/<segment>`) of GET by key, in order. */
  reads: string[];
  puts: { path: string; body: Record<string, unknown> }[];
  posts: Record<string, unknown>[];
}

/** Mocks /api/data/sales/Territory and /api/lookup/sales/Shipper; register after `mockApi` (`territories` option). */
export async function mockTerritories(page: Page, initial: Territory[]): Promise<TerritoryMock> {
  const mock: TerritoryMock = { territories: [...initial], reads: [], puts: [], posts: [] };
  await page.route('**/api/data/sales/Territory**', (r) => {
    const req = r.request(), url = new URL(req.url());
    const byKey = url.pathname.match(/^\/api\/data\/sales\/Territory\/([^/]+)$/);
    if (byKey) {
      const key = decodeURIComponent(byKey[1]);
      const at = mock.territories.findIndex((t) => t.id === key);
      if (req.method() === 'PUT') {
        const body = req.postDataJSON() as Record<string, unknown>;
        mock.puts.push({ path: url.pathname, body });
        if (at < 0) return r.fulfill(err404(key));
        mock.territories[at] = { ...mock.territories[at], ...(body as object), id: key } as Territory;
        return r.fulfill({ json: mock.territories[at] });
      }
      mock.reads.push(url.pathname);
      return at < 0 ? r.fulfill(err404(key)) : r.fulfill({ json: mock.territories[at] });
    }
    if (req.method() === 'POST') {
      const body = req.postDataJSON() as Record<string, unknown>;
      mock.posts.push(body);
      const shipper = SHIPPERS.find((s) => s.id === body['shipper']) ?? null;
      const rec: Territory = { id: String(body['id']), description: String(body['description']), shipper };
      mock.territories.push(rec);
      return r.fulfill({ status: 201, json: rec });
    }
    const items = [...mock.territories].sort((a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
    return r.fulfill({ json: { items, total: items.length, page: 1, size: 20 } });
  });
  await page.route('**/api/lookup/sales/Shipper**', (r) => {
    const q = (new URL(r.request().url()).searchParams.get('q') ?? '').toLowerCase();
    const items = SHIPPERS.filter((s) => s.display.toLowerCase().includes(q));
    return r.fulfill({ json: { items, total: items.length } });
  });
  return mock;
}
const err404 = (key: string) => ({ status: 404, json: { errors: [{ field: null, code: 'notFound', message: `sales/Territory ${key} was not found.` }] } });
