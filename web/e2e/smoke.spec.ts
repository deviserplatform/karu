import { type APIRequestContext, type Page, expect, test } from '@playwright/test';
import { decide, publishSampleProduct } from './fixtures';
import { clickNav, closePanel, navLink, openGroup } from './navigation-helpers';

// Real runtime, freshly migrated pilot database (see serve.sh). Both projects share the database,
// so every test uses its own SKU, brand and category names.
// The sample declares roles (design D13): every /api call but /api/session needs a signed-in dev user. Tests sign in
// through `page.request`, which shares its cookie jar with the page, so the app and the seeding calls act as the same
// user; the first test signs in through the sign-in page itself.
type Ti = { project: { name: string } };

test('sample navigation uses declared package/users icons and generated Approvals fallback', async ({ page }) => {
  await signIn(page);
  await page.goto('/catalogue/product');
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  const groups = page.getByTestId('activity-group');
  await expect(groups).toHaveCount(3);
  for (const [index, name] of ['Catalogue', 'Customers', 'Approvals'].entries())
    await expect(groups.nth(index)).toHaveAccessibleName(name);
  for (const index of [0, 1]) {
    await expect(groups.nth(index).locator('svg[data-icon-glyph]')).toHaveCount(1);
    await expect(groups.nth(index).locator('[data-icon-fallback]')).toHaveCount(0);
  }
  await expect(groups.nth(2).locator('[data-icon-fallback]')).toHaveText('A');
  await expect(groups.nth(2).locator('svg[data-icon-glyph]')).toHaveCount(0);
  const metadata = await (await page.request.get('/api/metadata')).json();
  expect(metadata.navigation.map((group: { icon?: string }) => group.icon)).toEqual(['package', 'users', undefined]);
});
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
/** The sample's navigation for a Manager: group label to its page links, in order. */
const MANAGER_NAV: Record<string, string[]> = {
  Catalogue: ['Products', 'Draft products', 'Active products', 'Discontinued products', 'Brands', 'Categories', 'Brand summary report'],
  Customers: ['Customers'],
  Approvals: ['My approvals'],
};

test('sign in as manager.dev; the start page shows Products and navigation', async ({ page }) => {
  // No session yet: the sign-in page lists the sample's seven dev users.
  await page.goto('/');
  await expect(page.getByTestId('sign-in-page')).toBeVisible();
  await expect(page.getByTestId('dev-users').getByRole('button')).toHaveCount(7);
  await expect(page.getByTestId('sign-in-manager.dev').getByTestId('dev-user-roles')).toHaveText('Manager, Sales');
  await page.getByTestId('sign-in-manager.dev').click();
  await expect(page.getByTestId('user-name')).toHaveText('manager.dev');

  // The sample's declared navigation (catalogue.ui.yaml, add-views design D11): the product list first, so the start
  // page stays Products, then its three views in lifecycle order, then brands and categories.
  await expect(page).toHaveURL(/\/catalogue\/product$/);
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue', 'Customers', 'Approvals']);
  // One group's links at a time (add-backoffice-shell): each group is opened from the activity bar and lists only its own pages.
  for (const [group, names] of Object.entries(MANAGER_NAV)) {
    await openGroup(page, group);
    for (const name of names) await expect(page.getByTestId('nav').getByRole('link', { name, exact: true })).toBeVisible();
    await expect(navLinks(page)).toHaveText(names);
  }
  await expect(await navLink(page, 'Products', 'Catalogue')).toHaveAttribute('aria-current', 'page');
  await clickNav(page, 'Brands', 'Catalogue');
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
    if (p.status === 'Active' || p.status === 'Discontinued') expect((await publishSampleProduct(request, id)).status).toBe('Approved');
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
  const history = await (await request.get(`/api/approvals/record/catalogue/Product/${ids[s]}`)).json();
  const finance = history.items[0].steps.some((step: { stepName: string }) => step.stepName === 'FinanceReview');
  if (finance) { await signIn(page, 'finance.dev'); await signIn(page); }
  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(page.getByTestId('field-sku')).toHaveValue(s);
  const progress = page.getByTestId('state-progress');
  await expect(progress.getByTestId('state-step-label')).toHaveText(['Draft', 'Active', 'Discontinued']);
  await expect(current(page)).toHaveAttribute('data-value', 'Draft');
  await expect(header(page).getByTestId('record-action-DiscontinueProduct')).toHaveCount(0);
  await expect(header(page).getByTestId('record-action-PublishProduct')).toHaveCount(0);

  await decideInList(page, 'Approved', '');
  if (finance) {
    await expect(current(page)).toHaveAttribute('data-value', 'Draft');
    await signIn(page, 'finance.dev');
    try { expect((await decide(request, ids[s], 'Approved', 'Finance confirmed')).status).toBe('Approved'); }
    finally { await signIn(page); }
    await page.reload();
  }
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
  await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue', 'Customers', 'Approvals']);
  for (const [group, names] of Object.entries(MANAGER_NAV)) {
    await openGroup(page, group);
    await expect(navLinks(page)).toHaveText(names);
  }
  await closePanel(page);

  await page.getByTestId('user-menu').click();
  const reloaded = page.waitForEvent('load');
  await page.getByTestId('switch-warehouse.dev').click();
  await reloaded;
  await expect(page.getByTestId('user-name')).toHaveText('warehouse.dev');
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  // the four product items only (add-views): the views stay, since warehouse.dev may read products
  await openGroup(page);
  await expect(navLinks(page)).toHaveText(['Products', 'Draft products', 'Active products', 'Discontinued products']);
  await expect(page.getByTestId('nav').getByRole('link', { name: 'Brands' })).toHaveCount(0);
  await expect(page.getByTestId('nav').getByRole('link', { name: 'Categories' })).toHaveCount(0);
  await clickNav(page, 'Discontinued products');
  await expect(page).toHaveURL(/\/catalogue\/product\?view=DiscontinuedProducts$/);
  await expect(await navLink(page, 'Discontinued products')).toHaveAttribute('aria-current', 'page');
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
  await clickNav(page, 'Draft products');
  await expect(page).toHaveURL(/\/catalogue\/product\?view=DraftProducts$/);
  await expect(await navLink(page, 'Draft products')).toHaveAttribute('aria-current', 'page');
  await expect(await navLink(page, 'Products')).not.toHaveAttribute('aria-current', /.*/);
  await closePanel(page);
  await expect(page.getByTestId('view-picker').getByTestId('view-DraftProducts')).toHaveAttribute('aria-current', 'page');

  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(rows(page, ti)).toHaveCount(1);
  const draft = rows(page, ti).filter({ hasText: `${prefix}-D` });
  await expect(draft).toHaveCount(1);
  await expect(draft.getByTestId('record-action-PublishProduct')).toHaveCount(0);
  // approving publishes it (through the approval API, design D9); re-applying the filter reloads the view: the
  // published product left it
  expect((await publishSampleProduct(request, ids[`${prefix}-D`])).status).toBe('Approved');
  await page.getByTestId('filter-remove').first().click();
  await addFilter(page, 'sku', 'startsWith', prefix, 'text');
  await expect(rows(page, ti)).toHaveCount(0);
  await expect(page.getByTestId('empty')).toHaveText('No records match the filters.');

  // switching the view clears the filters
  await clickNav(page, 'Active products');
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
  const history = await (await request.get(`/api/approvals/record/catalogue/Product/${ids[s]}`)).json();
  const finance = history.items[0].steps.some((step: { stepName: string }) => step.stepName === 'FinanceReview');
  if (finance) { await signIn(page, 'finance.dev'); await signIn(page); }
  const display = `Product ${s}`;
  await page.goto('/');
  await clickNav(page, 'My approvals', 'Approvals');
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
  if (finance) {
    await expect(current(page)).toHaveAttribute('data-value', 'Draft');
    await signIn(page, 'finance.dev');
    expect((await decide(request, ids[s], 'Approved', 'Finance confirmed')).status).toBe('Approved');
    await signIn(page);
    await page.reload();
  }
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

  await clickNav(page, 'My approvals', 'Approvals');
  await expect(page).toHaveURL(/\/approvals$/);
  expect(await findApproval(page, ti, display)).toBeNull();

  // row filter (ProductsForRole): warehouse.dev no longer sees the Draft product at all
  await signIn(page, 'warehouse.dev');
  expect((await request.get(`/api/data/catalogue/Product/${ids[s]}`)).status()).toBe(404);

  // warehouse.dev may read the published products: the Approvals list is there, but no My approvals and no decision buttons
  await signIn(page);
  const published = sku(ti, 'REJPUB');
  const seeded = await seedProducts(request, ti, [{ sku: published }]);
  expect((await publishSampleProduct(request, seeded.ids[published], 'Looks fine')).status).toBe('Approved');
  await signIn(page, 'warehouse.dev');
  await page.goto(`/catalogue/product/${seeded.ids[published]}`);
  await expect(page.getByTestId('user-name')).toHaveText('warehouse.dev');
  await expect(page.getByTestId('record-approvals')).toBeVisible();
  await expect(assignments(page).filter({ hasText: 'manager.dev' }).locator('[data-col="comment"]')).toContainText('Looks fine');
  await expect(page.getByTestId('record-approvals').getByTestId('decision-buttons')).toHaveCount(0);
  await expect(await navLink(page, 'My approvals')).toHaveCount(0);
  await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue']);
});

// ---- add-children-and-value-objects group 12: the sample's customers feature against the real runtime ----------------
// The shared smoke database keeps every customer of earlier runs, and number and email are both unique, so each call
// makes both unique (number: at most 20 characters).
let customerSeq = 0;
const customerKey = (ti: Ti) => `C${ti.project.name[0]}${Date.now().toString(36)}${(customerSeq++).toString(36)}`;
const emailOf = (key: string) => `${key.toLowerCase()}@example.test`;
const childRows = (page: Page) => page.getByTestId(/^child-(row|card)$/);
const billing = { line1: '1 Main St', line2: 'Flat 2', city: 'Berlin', postalCode: '10115', country: 'DE' };

type Addr = { label: string; city: string };
const addressOf = (city: string) => ({ line1: '2 Side St', line2: null, city, postalCode: '20095', country: 'DE' });

/** Creates a customer through the data API as the signed-in user; returns its id. */
async function seedCustomer(request: APIRequestContext, key: string, addresses: Addr[]) {
  const res = await request.post('/api/data/customers/Customer', {
    data: { number: key, name: `Customer ${key}`, email: emailOf(key), billing, addresses: addresses.map((a) => ({ label: a.label, address: addressOf(a.city) })) },
  });
  expect(res.status(), await res.text()).toBe(201);
  return ((await res.json()) as { id: number }).id;
}

/** Fills the address row `n` of the grid (label and the address parts). */
async function fillAddressRow(page: Page, n: number, a: Addr) {
  await page.getByTestId('field-label').nth(n).fill(a.label);
  await page.getByTestId('field-address.line1').nth(n).fill('2 Side St');
  await page.getByTestId('field-address.city').nth(n).fill(a.city);
  await page.getByTestId('field-address.postalCode').nth(n).fill('20095');
  await page.getByTestId('field-address.country').nth(n).fill('DE');
}

// web-renderer "Customer with addresses end to end"
test('Customer with addresses end to end: create with billing and two addresses, reopen, edit rows, delete as admin', async ({ page }, ti) => {
  const request = await signIn(page);
  const key = customerKey(ti);
  await page.goto('/');
  await clickNav(page, 'Customers', 'Customers');
  await expect(page).toHaveURL(/\/customers\/customer$/);
  await expect(page.getByTestId('page-title')).toHaveText('Customers');
  await page.getByTestId('action-create').click();
  await expect(page).toHaveURL(/\/customers\/customer\/new$/);
  await expect(page.getByTestId('value-billing').locator('legend')).toHaveText('Billing');
  await expect(page.getByTestId('child-grid-addresses').locator('h2')).toHaveText('Addresses');
  await expect(childRows(page)).toHaveCount(0);
  // the state field has no control on create, the enum default is preselected
  await expect(page.getByTestId('field-status')).toHaveCount(0);

  await page.getByTestId('field-number').fill(key);
  await page.getByTestId('field-name').fill(`Customer ${key}`);
  await page.getByTestId('field-email').fill(emailOf(key));
  for (const [part, value] of Object.entries(billing)) await page.getByTestId(`field-billing.${part}`).fill(value);
  await page.getByTestId('child-add-addresses').click();
  await page.getByTestId('child-add-addresses').click();
  await expect(childRows(page)).toHaveCount(2);
  await fillAddressRow(page, 0, { label: 'Home', city: 'Hamburg' });
  await fillAddressRow(page, 1, { label: 'Office', city: 'Bremen' });
  await page.getByTestId('save').click();
  await expect(page).toHaveURL(/\/customers\/customer$/);

  // The default customer list has no filter bar and the shared database keeps older customers: find the new one
  // through the API (newest first) instead of paging, and check the list shows no value or collection column.
  await expect(page.getByTestId('page-title')).toHaveText('Customers');
  await expect(page.getByText('Billing', { exact: true })).toHaveCount(0);
  const listed = await (await request.get('/api/data/customers/Customer?sort=id&dir=desc&size=50')).json();
  const created = listed.items.find((c: { number: string }) => c.number === key);
  expect(created, `customer ${key} in the list`).toBeTruthy();
  expect(created.status).toBe('Active');
  expect(created).not.toHaveProperty('addresses');
  const id = created.id as number;
  await page.goto(`/customers/customer/${id}`);

  // reopened: the value fields and both rows round-trip
  await expect(page.getByTestId('field-number')).toHaveValue(key);
  for (const [part, value] of Object.entries(billing)) await expect(page.getByTestId(`field-billing.${part}`)).toHaveValue(value);
  await expect(page.getByTestId('field-segment')).toHaveValue('Consumer');
  await expect(page.getByTestId('field-status')).toBeDisabled();
  await expect(page.getByTestId('field-status')).toHaveValue('Active');
  await expect(childRows(page)).toHaveCount(2);
  await expect(page.getByTestId('field-label').nth(0)).toHaveValue('Home');
  await expect(page.getByTestId('field-address.city').nth(1)).toHaveValue('Bremen');
  await expect(page.getByTestId('child-add-addresses')).toBeVisible();

  // edit: change billing, rename the first row, remove the second, add a third
  await page.getByTestId('field-billing.city').fill('Munich');
  await page.getByTestId('field-label').nth(0).fill('Home 2');
  await page.getByTestId('child-remove').nth(1).click();
  await page.getByTestId('child-add-addresses').click();
  await expect(childRows(page)).toHaveCount(2);
  await fillAddressRow(page, 1, { label: 'Depot', city: 'Essen' });
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toHaveText('Saved');
  await page.reload();
  await expect(page.getByTestId('field-billing.city')).toHaveValue('Munich');
  await expect(childRows(page)).toHaveCount(2);
  await expect(page.getByTestId('field-label').nth(0)).toHaveValue('Home 2');
  await expect(page.getByTestId('field-label').nth(1)).toHaveValue('Depot');
  await expect(page.getByTestId('field-address.city').nth(1)).toHaveValue('Essen');

  const read = await (await request.get(`/api/data/customers/Customer/${id}`)).json();
  expect(read.addresses.map((a: { label: string }) => a.label)).toEqual(['Home 2', 'Depot']);
  expect(read.billing.city).toBe('Munich');

  // a server rule on a part: country has exactly two letters, shown under the part in the row
  await page.getByTestId('field-address.country').nth(1).fill('DEU');
  await page.getByTestId('save').click();
  await expect(childRows(page).nth(1).getByTestId('error-address.country')).toBeVisible();
  await expect(childRows(page).nth(0).getByTestId('error-address.country')).toHaveCount(0);

  // delete is for admin.dev only: manager.dev has no delete action, admin.dev's soft delete takes the addresses with it
  expect((await request.delete(`/api/data/customers/Customer/${id}`)).status()).toBe(403);
  await signIn(page, 'admin.dev');
  expect((await request.delete(`/api/data/customers/Customer/${id}`)).status()).toBe(204);
  expect((await request.get(`/api/data/customers/Customer/${id}`)).status()).toBe(404);
});

// web-renderer "Blocked customer end to end"
test('Blocked customer end to end: Block, the address grid turns read-only, other fields still save, Unblock reopens it', async ({ page }, ti) => {
  const request = await signIn(page);
  const key = customerKey(ti);
  const id = await seedCustomer(request, key, [{ label: 'Home', city: 'Hamburg' }, { label: 'Office', city: 'Bremen' }]);
  await page.goto(`/customers/customer/${id}`);
  await expect(childRows(page)).toHaveCount(2);
  await expect(page.getByTestId('child-add-addresses')).toBeVisible();
  await expect(page.getByTestId('field-label').first()).toBeEnabled();
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await expect(header(page).getByTestId('record-action-UnblockCustomer')).toHaveCount(0);

  // BlockCustomer asks for its reason in the input dialog
  await header(page).getByTestId('record-action-BlockCustomer').click();
  const dialog = page.getByTestId('input-dialog');
  await expect(dialog).toBeVisible();
  await dialog.getByTestId('input-submit').click();
  await expect(dialog.getByTestId('error-reason')).toBeVisible();
  await dialog.getByTestId('field-reason').fill('Fraud check');
  await dialog.getByTestId('input-submit').click();
  await expect(dialog).toHaveCount(0);

  // the same page now shows Blocked and the child grid read-only, with the rows still there
  await expect(current(page)).toHaveAttribute('data-value', 'Blocked');
  await expect(page.getByTestId('field-blockReason')).toHaveValue('Fraud check');
  await expect(childRows(page)).toHaveCount(2);
  await expect(page.getByTestId('child-add-addresses')).toHaveCount(0);
  await expect(page.getByTestId('child-remove')).toHaveCount(0);
  for (const f of ['field-label', 'field-address.line1', 'field-address.city', 'field-address.country']) {
    await expect(page.getByTestId(f).first()).toBeDisabled();
    await expect(page.getByTestId(f).last()).toBeDisabled();
  }
  await expect(page.getByTestId('field-name')).toBeEnabled();
  await expect(header(page).getByTestId('record-action-BlockCustomer')).toHaveCount(0);

  // other fields still save; the rows are untouched, also after a reload (the flag comes from the server)
  await page.getByTestId('field-name').fill(`Blocked ${key}`);
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toHaveText('Saved');
  await page.reload();
  await expect(page.getByTestId('field-name')).toHaveValue(`Blocked ${key}`);
  await expect(childRows(page)).toHaveCount(2);
  await expect(page.getByTestId('child-add-addresses')).toHaveCount(0);
  await expect(page.getByTestId('field-label').first()).toBeDisabled();
  const read = await (await request.get(`/api/data/customers/Customer/${id}`)).json();
  expect(read._readOnly).toEqual(['addresses']);
  expect(read.addresses.map((a: { label: string }) => a.label)).toEqual(['Home', 'Office']);

  // the server refuses a changed collection even when the client sends it
  const refused = await request.put(`/api/data/customers/Customer/${id}`, {
    data: { number: key, name: `Blocked ${key}`, email: emailOf(key), billing, addresses: [{ label: 'Sneaky', address: addressOf('Essen') }] },
  });
  expect(refused.status()).toBe(409);

  // Unblock: the grid is editable again on the same page
  await header(page).getByTestId('record-action-UnblockCustomer').click();
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await expect(page.getByTestId('child-add-addresses')).toBeVisible();
  await expect(page.getByTestId('field-label').first()).toBeEnabled();
  await page.getByTestId('child-add-addresses').click();
  await expect(childRows(page)).toHaveCount(3);
  await fillAddressRow(page, 2, { label: 'Depot', city: 'Essen' });
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toHaveText('Saved');
  await page.reload();
  await expect(childRows(page)).toHaveCount(3);
});

// field-conditions "Tax number on the real runtime": Customer.taxNumber requiredWhen { segment: Business }
test('Business customer: Tax number is required until it is filled in, then the customer saves', async ({ page }, ti) => {
  const request = await signIn(page);
  const key = customerKey(ti);
  await page.goto('/customers/customer/new');
  await page.getByTestId('field-number').fill(key);
  await page.getByTestId('field-name').fill(`Customer ${key}`);
  await page.getByTestId('field-email').fill(emailOf(key));
  for (const [part, value] of Object.entries(billing)) await page.getByTestId(`field-billing.${part}`).fill(value);

  // a Consumer needs no tax number; a Business customer does
  await expect(page.getByTestId('error-taxNumber')).toHaveCount(0);
  await page.getByTestId('field-segment').selectOption('Business');
  await page.getByTestId('save').click();
  await expect(page).toHaveURL(/\/customers\/customer\/new$/);
  await expect(page.getByTestId('error-taxNumber')).toHaveText('Tax number is required.');

  await page.getByTestId('field-taxNumber').fill('DE123456789');
  await expect(page.getByTestId('error-taxNumber')).toHaveCount(0);
  await page.getByTestId('save').click();
  await expect(page).toHaveURL(/\/customers\/customer$/);

  const listed = await (await request.get('/api/data/customers/Customer?sort=id&dir=desc&size=50')).json();
  const created = listed.items.find((c: { number: string }) => c.number === key);
  expect(created, `customer ${key} in the list`).toBeTruthy();
  expect(created.segment).toBe('Business');
  expect(created.taxNumber).toBe('DE123456789');
});

// field-conditions "Price of an active product on the real runtime": Product.price readonlyWhen { status: Active }
test('Active product: the price control is disabled and a new name still saves', async ({ page }, ti) => {
  const request = await signIn(page);
  const s = sku(ti, 'ACTP');
  const { ids } = await seedProducts(request, ti, [{ sku: s, status: 'Active', price: '250.00' }]);
  await page.goto(`/catalogue/product/${ids[s]}`);
  await expect(current(page)).toHaveAttribute('data-value', 'Active');
  await expect(page.getByTestId('field-price')).toBeDisabled();
  await expect(page.getByTestId('field-price')).toHaveValue('250.00');
  await expect(page.getByTestId('field-name')).toBeEnabled();

  await page.getByTestId('field-name').fill(`Renamed ${s}`);
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toHaveText('Saved');
  await page.reload();
  await expect(page.getByTestId('field-name')).toHaveValue(`Renamed ${s}`);
  await expect(page.getByTestId('field-price')).toBeDisabled();
  await expect(page.getByTestId('field-price')).toHaveValue('250.00');
  const read = await (await request.get(`/api/data/catalogue/Product/${ids[s]}`)).json();
  expect(read.price).toBe('250.00');
  expect(read._readOnly).toContain('price');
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

// web-renderer "Notification on the real runtime" (add-notifications): the sample rule ProductAwaitsApproval tells every
// signed-in Manager. Both viewport projects share one database (and one manager.dev inbox), so the test starts from
// "everything read" through the API, creates a product with a test-unique SKU and asserts on the row with that SKU.
test('notification on the real runtime: a new product shows in the bell and My notifications; opening it marks it read', async ({ page }, ti) => {
  const request = await signIn(page);
  const marked = await request.post('/api/notifications/read-all');
  expect(marked.status(), await marked.text()).toBe(200);
  const s = sku(ti, 'NOTE');
  const { ids } = await seedProducts(request, ti, [{ sku: s }]);

  await page.goto('/');
  const count = page.getByTestId('notification-count');
  await expect(count).toBeVisible();
  expect(Number.parseInt((await count.textContent()) ?? '0', 10)).toBeGreaterThanOrEqual(1);
  await page.getByTestId('notification-bell').click();
  await expect(page).toHaveURL(/\/notifications$/);
  await expect(page.getByTestId('page-title')).toHaveText('My notifications');

  // The row of this test's SKU: newest first, so it is on page one; follow the pager if other rows came in between.
  const row = (phone: boolean) => (phone ? page.getByTestId('notification-card') : page.getByTestId('notification-row')).filter({ hasText: `Product ${s} (` });
  const mine = row(ti.project.name === 'phone');
  for (let guard = 0; guard < 20 && (await mine.count()) === 0; guard++) {
    const next = page.getByTestId('notifications-next');
    if ((await next.count()) === 0 || (await next.isDisabled())) break;
    await next.click();
  }
  await expect(mine).toHaveCount(1);
  await expect(mine.getByTestId('notification-text')).toHaveText(`Product ${s} (Product ${s}) awaits your approval`);
  await expect(mine.getByTestId('notification-unread')).toHaveCount(1);

  await mine.getByTestId('notification-link').click();
  await expect(page).toHaveURL(new RegExp(`/catalogue/product/${ids[s]}$`));
  await expect(page.getByTestId('field-sku')).toHaveValue(s);

  // The row is read on the server: no unread row for this SKU remains, and the bell lost its count (only this product was unread).
  await expect.poll(async () => {
    const list = await (await request.get('/api/notifications?size=100')).json();
    return list.items.filter((i: { message: { text: string }; readAt: string | null }) => i.message.text.includes(`Product ${s} (`)).map((i: { readAt: string | null }) => i.readAt !== null);
  }).toEqual([true]);
  await expect(page.getByTestId('notification-count')).toHaveCount(0);
  await expect(page.getByTestId('notification-bell')).toBeVisible();
});

// ---- add-connector-ports group 12: the sample's VerifyTaxNumber command against the real runtime --------------------
// The sample binds Customers.TaxRegistry to FakeTaxRegistry, which needs no setting or secret (design D14).
test('Verify a tax number on the real runtime', async ({ page }, ti) => {
  const request = await signIn(page);
  const key = customerKey(ti);
  const res = await request.post('/api/data/customers/Customer', {
    data: { number: key, name: `Customer ${key}`, email: emailOf(key), segment: 'Business', taxNumber: 'de 123 456 789', billing },
  });
  expect(res.status(), await res.text()).toBe(201);
  const id = ((await res.json()) as { id: number }).id;

  await page.goto(`/customers/customer/${id}`);
  await expect(page.getByTestId('field-taxNumber')).toHaveValue('de 123 456 789');
  const verify = header(page).getByTestId('record-action-VerifyTaxNumber');
  await expect(verify).toHaveText('Verify tax number');
  await verify.click();

  // the handler called the port; the registry's normalised form replaces the typed one, on the page and on the server
  await expect(page.getByTestId('field-taxNumber')).toHaveValue('DE123456789');
  const read = await (await request.get(`/api/data/customers/Customer/${id}`)).json();
  expect(read.taxNumber).toBe('DE123456789');
});

// ---- add-jobs-and-escalation group 15: owner.dev (Admin only) is the sample's escalation approver ----------------------
// Escalation needs two days of waiting (no test clock here), so owner.dev has nothing to decide, but the escalation role
// still gets the My approvals page.
test('owner.dev signs in and sees My approvals empty', async ({ page }) => {
  await signIn(page, 'owner.dev');
  await page.goto('/');
  await expect(page.getByTestId('user-name')).toHaveText('owner.dev');
  await clickNav(page, 'My approvals', 'Approvals');
  await expect(page).toHaveURL(/\/approvals$/);
  await expect(page.getByTestId('page-title')).toHaveText('My approvals');
  await expect(page.getByTestId('approvals-empty')).toHaveText('No approvals are waiting for you.');
});
