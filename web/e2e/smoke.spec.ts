import { type APIRequestContext, type Page, expect, test } from '@playwright/test';
import { decide } from './fixtures';

// Real runtime, freshly migrated pilot database (see serve.sh). Both projects share the database,
// so every test uses its own SKU, brand and category names.
// The sample declares roles (design D13): every /api call but /api/session needs a signed-in dev user. Tests sign in
// through `page.request`, which shares its cookie jar with the page, so the app and the seeding calls act as the same
// user; the first test signs in through the sign-in page itself.
type Ti = { project: { name: string } };
const unique = (ti: Ti, tag: string) => `${tag}-${ti.project.name}-${Date.now()}`;
const sku = unique;

/** Signs `user` in for the page's browser context (the `karu_dev_user` cookie) and returns its API context. */
async function signIn(page: Page, user = 'manager.dev'): Promise<APIRequestContext> {
  const res = await page.request.post('/api/session', { data: { user } });
  expect(res.status(), await res.text()).toBe(200);
  return page.request;
}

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

/** Fills the create form. There is no Status control: a new product starts as Draft (state fields change only
 * through commands). */
async function fill(page: Page, refs: { brand: string; category: string }, sku: string, name = '55" OLED TV') {
  await page.getByTestId('field-sku').fill(sku);
  await page.getByTestId('field-name').fill(name);
  await pick(page, 'brand', refs.brand);
  await pick(page, 'category', refs.category);
  await page.getByTestId('field-price').fill('1299.00');
  await page.getByTestId('field-warrantyMonths').fill('24');
}

const navLinks = (page: Page) => page.getByTestId('nav').getByRole('link');
const navLink = (page: Page, name: string) => page.getByTestId('nav').getByRole('link', { name, exact: true });

test('sign in as manager.dev; the start page shows Products and navigation', async ({ page }) => {
  // No session yet: the sign-in page lists the sample's six dev users.
  await page.goto('/');
  await expect(page.getByTestId('sign-in-page')).toBeVisible();
  await expect(page.getByTestId('dev-users').getByRole('button')).toHaveCount(6);
  await expect(page.getByTestId('sign-in-manager.dev').getByTestId('dev-user-roles')).toHaveText('Manager, Sales');
  await page.getByTestId('sign-in-manager.dev').click();
  await expect(page.getByTestId('user-name')).toHaveText('manager.dev');

  // The sample's declared navigation (catalogue.ui.yaml, add-views design D11): the product list first, so the start
  // page stays Products, then its three views in lifecycle order, then brands and categories.
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue', 'Approvals']);
  for (const name of ['Products', 'Draft products', 'Active products', 'Discontinued products', 'Brands', 'Categories', 'My approvals'])
    await expect(navLink(page, name)).toBeVisible();
  await expect(navLinks(page)).toHaveText(['Products', 'Draft products', 'Active products', 'Discontinued products', 'Brands', 'Categories', 'My approvals']);
  await expect(navLink(page, 'Products')).toHaveAttribute('aria-current', 'page');
  await page.getByTestId('nav').getByRole('link', { name: 'Brands' }).click();
  await expect(page).toHaveURL(/\/catalogue\/brand$/);
  await expect(page.getByTestId('page-title')).toHaveText('Brands');
});

type Seeded = { sku: string; status?: 'Draft' | 'Active' | 'Discontinued'; price?: string };

/** Creates a brand, a category and the given products through the data API; returns the product ids by SKU. Products
 * start as Draft with a pending ProductApproval; Active is reached by approving it (PublishProduct is [System]), and
 * Discontinued then through the DiscontinueProduct command. */
async function seedProducts(request: APIRequestContext, ti: Ti, products: Seeded[]) {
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
      data: { sku: p.sku, name: `Product ${p.sku}`, brand: refs['brand'], category: refs['category'], price: p.price ?? '100.00', warrantyMonths: 12 },
    });
    expect(res.status(), await res.text()).toBe(201);
    const id = (await res.json()).id;
    ids[p.sku] = id;
    if (p.status === 'Active' || p.status === 'Discontinued') expect((await decide(request, id)).status).toBe('Approved');
    if (p.status === 'Discontinued') {
      const r = await request.post(`/api/command/catalogue/DiscontinueProduct/${id}`);
      expect(r.status(), await r.text()).toBe(200);
    }
  }
  return { ids, refIds: refs, ...names };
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

const current = (page: Page) => page.locator('[data-testid="state-step"][aria-current="step"]');
const header = (page: Page) => page.getByTestId('detail-page').getByTestId('record-actions');
const FIELDS = ['sku', 'name', 'brand', 'category', 'price', 'warrantyMonths', 'status', 'premium'];

/** The record's Approvals list assignments of the viewport (table rows from `md`, cards below; one copy is hidden). */
const assignments = (page: Page) => page.getByTestId('record-approvals').locator('[data-testid="approval-assignment"]:visible');
/** manager.dev's own assignment on the open record: the one with decision buttons (admin.dev may hold another). */
const ownAssignment = (page: Page) => assignments(page).filter({ has: page.getByTestId('decision-buttons') });

/** Decides the signed-in user's assignment in the open record's Approvals list through the decision dialog. */
async function decideInList(page: Page, decision: 'Approved' | 'Rejected', comment: string) {
  const own = ownAssignment(page);
  await expect(own).toHaveCount(1);
  await own.getByTestId(`decision-${decision}`).click();
  const dialog = page.getByTestId('input-dialog');
  await expect(dialog).toBeVisible();
  await dialog.getByTestId('field-comment').fill(comment);
  await dialog.getByTestId('input-submit').click();
  await expect(dialog).toHaveCount(0);
}

/** My approvals rows of the viewport. */
const approvalRows = (page: Page, ti: Ti) => (ti.project.name === 'phone' ? page.getByTestId('approval-card') : page.getByTestId('approval-row'));

/**
 * Pages through My approvals (design D8: the shared database holds many older pending products, oldest first) until
 * the row with `display` shows; returns it, or null when no page has it. Bounded by the total.
 */
async function findApproval(page: Page, ti: Ti, display: string) {
  await expect(page.getByTestId('approvals-total')).toBeVisible();
  const total = Number((await page.getByTestId('approvals-total').innerText()).split(' ')[0]);
  for (let n = 1; n <= Math.max(1, Math.ceil(total / 25)); n++) {
    await expect(page.getByTestId('approvals-pager-status')).toContainText(total ? `Approvals ${(n - 1) * 25 + 1}–` : 'No approvals');
    const row = approvalRows(page, ti).filter({ hasText: display });
    if (await row.count()) return row;
    if (await page.getByTestId('approvals-next').isDisabled()) break;
    await page.getByTestId('approvals-next').click();
  }
  return null;
}

test('Products list shows the Brand name column from its query', async ({ page }, ti) => {
  const request = await signIn(page);
  const s = sku(ti, 'COL');
  const refs = await seedProducts(request, ti, [{ sku: s }]);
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

test('create a product (no Status control) and see it in the list as Draft', async ({ page }, ti) => {
  const request = await signIn(page);
  const refs = await seed(request, ti);
  const s = sku(ti, 'NEW');
  await page.goto('/');
  await page.getByTestId('action-create').click();
  await expect(page).toHaveURL(/\/catalogue\/product\/new$/);
  await expect(page.getByTestId('field-sku')).toBeVisible();
  await expect(page.getByTestId('field-status')).toHaveCount(0);
  await fill(page, refs, s);
  await page.getByTestId('save').click();
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  const row = rows(page, ti).filter({ hasText: s });
  await expect(row).toBeVisible();
  await expect(row).toContainText('1,299.00');
  await expect(row).toContainText(refs.brand);
  await expect(row).toContainText(refs.category);
  await expect(row).toContainText('Draft');
  if (ti.project.name !== 'phone') await expect(row.locator('[data-col="status"]')).toHaveText('Draft');
  // publication is the [System] completion of the product's approval: no Publish button for anyone
  await expect(row.getByTestId('record-action-PublishProduct')).toHaveCount(0);
});

test('duplicate SKU shows the server message under Sku and clears on edit', async ({ page }, ti) => {
  const request = await signIn(page);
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
  await signIn(page);
  await page.goto('/catalogue/product/new');
  await page.getByTestId('save').click();
  await expect(page.getByTestId('error-sku')).toHaveText('Sku is required.');
});

test('footer stamp equals the X-Karu-Model-Commit header', async ({ page }) => {
  const request = await signIn(page);
  const res = await request.get('/api/metadata');
  expect(res.status()).toBe(200);
  const commit = res.headers()['x-karu-model-commit'];
  expect(commit).toBeTruthy();
  await page.goto('/');
  const footer = page.getByTestId('footer-commit');
  await expect(footer).toHaveText(`model ${commit.slice(0, 12)}`);
  await expect(footer).toHaveAttribute('title', commit);
});

test('filter the Products list by status and by SKU startsWith', async ({ page }, ti) => {
  const request = await signIn(page);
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

// web-renderer "Edit a product end to end"
test('open a product, change its price and save; the new price survives a reload and shows in the list', async ({ page }, ti) => {
  const request = await signIn(page);
  const s = sku(ti, 'EDIT');
  const { ids } = await seedProducts(request, ti, [{ sku: s, price: '1299.00' }]);
  await page.goto('/catalogue/product');
  await addFilter(page, 'sku', 'eq', s, 'text');
  await rows(page, ti).filter({ hasText: s }).click();
  await expect(page).toHaveURL(new RegExp(`/catalogue/product/${ids[s]}$`));
  await expect(page.getByTestId('detail-page')).toBeVisible();
  await expect(page.getByTestId('section-title')).toHaveText(['Identity', 'Pricing and warranty']);
  await expect(page.getByTestId('section')).toHaveCount(3);
  // the final untitled section holds status and the computed premium (add-extension-sdk D14), both read-only
  for (const f of ['status', 'premium']) await expect(page.getByTestId('section').nth(2).getByTestId('field-' + f)).toBeDisabled();
  await expect(page.getByTestId('field-premium')).toBeChecked();
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  await expect(page.getByTestId('field-price')).toHaveValue('1299.00');
  // the state field is shown read-only and is not sent
  await expect(page.getByTestId('field-status')).toBeDisabled();
  await expect(page.getByTestId('field-status')).toHaveValue('Draft');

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

// web-renderer "Product lifecycle end to end": publication is the approval, decided in the record's Approvals list
test('product lifecycle: approve to publish, then discontinue with confirm, then read-only', async ({ page }, ti) => {
  const request = await signIn(page);
  const s = sku(ti, 'LIFE');
  const { ids } = await seedProducts(request, ti, [{ sku: s }]);
  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  const progress = page.getByTestId('state-progress');
  await expect(progress.getByTestId('state-step-label')).toHaveText(['Draft', 'Active', 'Discontinued']);
  await expect(current(page)).toHaveAttribute('data-value', 'Draft');
  await expect(header(page).getByTestId('record-action-DiscontinueProduct')).toHaveCount(0);
  await expect(header(page).getByTestId('record-action-PublishProduct')).toHaveCount(0);

  await decideInList(page, 'Approved', '');
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await page.reload();
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await expect(page.getByTestId('field-status')).toHaveValue('Active');
  await expect(header(page).getByTestId('record-action-PublishProduct')).toHaveCount(0);
  await expect(page.getByTestId('save')).toBeVisible();

  // Discontinue asks first; cancelling sends nothing
  await header(page).getByTestId('record-action-DiscontinueProduct').click();
  const dialog = page.getByTestId('confirm-dialog');
  await expect(dialog).toBeVisible();
  await dialog.getByTestId('confirm-cancel').click();
  await expect(dialog).toHaveCount(0);
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await header(page).getByTestId('record-action-DiscontinueProduct').click();
  await page.getByTestId('confirm-dialog').getByTestId('confirm-ok').click();
  await expect(current(page)).toHaveAttribute('data-value', 'Discontinued');

  // readonlyWhen { status: Discontinued }: manager.dev may no longer update it, and no command starts there
  for (const f of FIELDS) await expect(page.getByTestId('field-' + f)).toBeDisabled();
  await expect(page.getByTestId('save')).toHaveCount(0);
  await expect(page.locator('[data-testid^="record-action-"]')).toHaveCount(0);

  await page.reload();
  await expect(current(page)).toHaveAttribute('data-value', 'Discontinued');
  await expect(page.getByTestId('field-price')).toBeDisabled();
  await expect(page.getByTestId('save')).toHaveCount(0);
});

// web-renderer "Switch user"
test('switch to warehouse.dev: no Brands in the navigation and no create button', async ({ page }) => {
  await signIn(page);
  await page.goto('/');
  await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
  await expect(page.getByTestId('action-create')).toBeVisible();
  await expect(navLinks(page)).toHaveText(['Products', 'Draft products', 'Active products', 'Discontinued products', 'Brands', 'Categories', 'My approvals']);

  await page.getByTestId('user-menu').click();
  const reloaded = page.waitForEvent('load');
  await page.getByTestId('switch-warehouse.dev').click();
  await reloaded;
  await expect(page.getByTestId('user-name')).toHaveText('warehouse.dev');
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  // the four product items only (add-views): the views stay, since warehouse.dev may read products
  await expect(navLinks(page)).toHaveText(['Products', 'Draft products', 'Active products', 'Discontinued products']);
  await expect(page.getByTestId('nav').getByRole('link', { name: 'Brands' })).toHaveCount(0);
  await expect(page.getByTestId('nav').getByRole('link', { name: 'Categories' })).toHaveCount(0);
  await navLink(page, 'Discontinued products').click();
  await expect(page).toHaveURL(/\/catalogue\/product\?view=DiscontinuedProducts$/);
  await expect(navLink(page, 'Discontinued products')).toHaveAttribute('aria-current', 'page');
  await expect(page.getByTestId('action-create')).toHaveCount(0);
});

// web-renderer "Views end to end" (add-views): both projects share the database, so the view is narrowed to this
// test's SKUs with a user filter, which the view keeps (views and user filters only narrow).
test('views end to end: approve the Draft product; it leaves Draft products and Active products lists both', async ({ page }, ti) => {
  const request = await signIn(page);
  const prefix = sku(ti, 'VIEW');
  const { ids } = await seedProducts(request, ti, [
    { sku: `${prefix}-A`, status: 'Active' },
    { sku: `${prefix}-D`, status: 'Draft' },
  ]);
  await page.goto('/');
  await navLink(page, 'Draft products').click();
  await expect(page).toHaveURL(/\/catalogue\/product\?view=DraftProducts$/);
  await expect(navLink(page, 'Draft products')).toHaveAttribute('aria-current', 'page');
  await expect(navLink(page, 'Products')).not.toHaveAttribute('aria-current', /.*/);
  await expect(page.getByTestId('view-picker').getByTestId('view-DraftProducts')).toHaveAttribute('aria-current', 'page');

  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(rows(page, ti)).toHaveCount(1);
  const draft = rows(page, ti).filter({ hasText: `${prefix}-D` });
  await expect(draft).toHaveCount(1);
  await expect(draft.getByTestId('record-action-PublishProduct')).toHaveCount(0);
  // approving publishes it (through the approval API, design D9); re-applying the filter reloads the view: the
  // published product left it
  expect((await decide(request, ids[`${prefix}-D`])).status).toBe('Approved');
  await page.getByTestId('filter-remove').first().click();
  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(rows(page, ti)).toHaveCount(0);
  await expect(page.getByTestId('empty')).toHaveText('No records match the filters.');

  // switching the view clears the filters
  await navLink(page, 'Active products').click();
  await expect(page).toHaveURL(/\/catalogue\/product\?view=ActiveProducts$/);
  await expect(page.getByTestId('filter-chip')).toHaveCount(0);
  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(rows(page, ti)).toHaveCount(2);
  for (const s of [`${prefix}-A`, `${prefix}-D`]) await expect(rows(page, ti).filter({ hasText: s })).toHaveCount(1);
});

// web-renderer "Views and user filters combine", against the runtime: a filter inside a view narrows it, and a filter
// that contradicts the view returns nothing
test('a user filter inside the Draft products view', async ({ page }, ti) => {
  const request = await signIn(page);
  const prefix = sku(ti, 'VFLT');
  await seedProducts(request, ti, [
    { sku: `${prefix}-D1`, status: 'Draft' },
    { sku: `${prefix}-D2`, status: 'Draft' },
    { sku: `${prefix}-A`, status: 'Active' },
  ]);
  await page.goto('/catalogue/product?view=DraftProducts');
  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(rows(page, ti)).toHaveCount(2);
  await expect(rows(page, ti).filter({ hasText: `${prefix}-A` })).toHaveCount(0);
  await expect(page.getByTestId('view-picker').getByTestId('view-DraftProducts')).toHaveAttribute('aria-current', 'page');

  await addFilter(page, 'sku', 'eq', `${prefix}-D2`, 'text');
  await expect(rows(page, ti)).toHaveCount(1);
  await expect(rows(page, ti).filter({ hasText: `${prefix}-D2` })).toHaveCount(1);

  await page.getByTestId('filter-remove').last().click();
  await addFilter(page, 'status', 'eq', 'Active', 'select');
  await expect(rows(page, ti)).toHaveCount(0);
  await expect(page.getByTestId('empty')).toHaveText('No records match the filters.');
});

// web-renderer "Referenced brand", against the runtime
test('as admin.dev, deleting a referenced brand shows the referenced message', async ({ page }, ti) => {
  // manager.dev seeds the brand and its product; only Admin may delete brands (delete: [Admin])
  const request = await signIn(page);
  const s = sku(ti, 'REF');
  const refs = await seedProducts(request, ti, [{ sku: s }]);
  await signIn(page, 'admin.dev');

  await page.goto('/catalogue/brand');
  await expect(page.getByTestId('user-name')).toHaveText('admin.dev');
  // Brands are listed by id, 20 to a page, and both projects share the database: page on until the brand shows.
  const row = rows(page, ti).filter({ hasText: refs.brand });
  await expect(rows(page, ti).first()).toBeVisible();
  for (let i = 0; i < 10 && !(await row.count()); i++) {
    await page.getByTestId('next').click();
    await page.waitForTimeout(300);
  }
  await expect(row).toHaveCount(1);

  await row.getByTestId('record-action-delete').click();
  await expect(page.getByTestId('confirm-dialog')).toBeVisible();
  await page.getByTestId('confirm-dialog').getByTestId('confirm-ok').click();
  await expect(page.getByTestId('list-errors')).toHaveText(`Brand ${refs.brand} is used by 1 Products.`);
  await expect(row).toHaveCount(1);

  // the brand is still live
  const read = await page.request.get(`/api/data/catalogue/Brand/${refs.refIds['brand']}`);
  expect(read.status()).toBe(200);
});

// web-renderer "My approvals page", "Decision dialog", "Record follows the approval" against the runtime
test('approve from My approvals: find the row, open the record, approve with a comment; the product is Active', async ({ page }, ti) => {
  const request = await signIn(page);
  const s = sku(ti, 'APPR');
  const { ids } = await seedProducts(request, ti, [{ sku: s }]);
  const display = `Product ${s}`;
  await page.goto('/');
  await navLink(page, 'My approvals').click();
  await expect(page).toHaveURL(/\/approvals$/);
  await expect(page.getByTestId('page-title')).toHaveText('My approvals');
  const row = await findApproval(page, ti, display);
  expect(row, `no My approvals row for ${display}`).not.toBeNull();
  await expect(row!).toContainText('Product approval');
  await expect(row!).toContainText('Manager review');
  await row!.getByTestId('approval-record-link').click();
  await expect(page).toHaveURL(new RegExp(`/catalogue/product/${ids[s]}$`));
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  await expect(current(page)).toHaveAttribute('data-value', 'Draft');

  await decideInList(page, 'Approved', 'Ready');
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await expect(page.getByTestId('field-status')).toHaveValue('Active');
  const request0 = page.getByTestId('approval-request').first();
  await expect(request0.getByTestId('approval-status').first()).toHaveText('Approved');
  const mine = assignments(page).filter({ hasText: 'manager.dev' });
  await expect(mine.locator('[data-col="status"]')).toContainText('Approved');
  await expect(mine.locator('[data-col="comment"]')).toContainText('Ready');
  await expect(page.getByTestId('record-approvals').getByTestId('decision-buttons')).toHaveCount(0);
});

// approvals "Reject without publication" through the browser, and "Warehouse still sees the record list"
test('reject in the record Approvals list: stays Draft, Rejected with the comment, gone from My approvals', async ({ page }, ti) => {
  const request = await signIn(page);
  const s = sku(ti, 'REJ');
  const { ids } = await seedProducts(request, ti, [{ sku: s }]);
  const display = `Product ${s}`;
  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  await expect(page.getByTestId('approval-request').first().getByTestId('approval-status').first()).toHaveText('Pending');

  await decideInList(page, 'Rejected', 'Not ready');
  await expect(page.getByTestId('approval-request').first().getByTestId('approval-status').first()).toHaveText('Rejected');
  const mine = assignments(page).filter({ hasText: 'manager.dev' });
  await expect(mine.locator('[data-col="status"]')).toContainText('Rejected');
  await expect(mine.locator('[data-col="comment"]')).toContainText('Not ready');
  await page.reload();
  await expect(current(page)).toHaveAttribute('data-value', 'Draft');
  await expect(page.getByTestId('approval-request').first().getByTestId('approval-status').first()).toHaveText('Rejected');

  await navLink(page, 'My approvals').click();
  await expect(page).toHaveURL(/\/approvals$/);
  expect(await findApproval(page, ti, display)).toBeNull();

  // warehouse.dev may read products: the Approvals list is there, but no My approvals and no decision buttons
  await signIn(page, 'warehouse.dev');
  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(page.getByTestId('user-name')).toHaveText('warehouse.dev');
  await expect(page.getByTestId('record-approvals')).toBeVisible();
  await expect(assignments(page).filter({ hasText: 'manager.dev' }).locator('[data-col="comment"]')).toContainText('Not ready');
  await expect(page.getByTestId('record-approvals').getByTestId('decision-buttons')).toHaveCount(0);
  await expect(navLink(page, 'My approvals')).toHaveCount(0);
  await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue']);
});

test('phone layout has no horizontal scroll', async ({ page }, ti) => {
  test.skip(ti.project.name !== 'phone', 'phone only');
  const request = await signIn(page);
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

  // the view picker of a view opened from the navigation
  await page.goto('/catalogue/product?view=ActiveProducts');
  await expect(page.getByTestId('view-picker')).toBeVisible();
  await addFilter(page, 'sku', 'startsWith', s, 'text');
  await expect(page.getByTestId('card')).toHaveCount(1);
  expect(await noScroll()).toBe(true);

  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  expect(await noScroll()).toBe(true);
});
