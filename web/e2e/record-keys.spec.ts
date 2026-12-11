// Mock-only cases for record keys in the renderer (web-renderer: Record keys in the renderer, Assigned key inputs,
// Record links on My approvals). Angular's router writes `,` unescaped in the address bar, so these tests assert the
// decoded last path segment and the API request path, not the address bar text.
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { COMMIT, DEV_USERS, PRODUCT_APPROVAL, SHIPPERS, metadata, mockApi, mockPending, mockSession, mockTerritories, pendingItem, product, territory, test } from './fixtures';
import type { ApprovalDefinition } from './fixtures';

type TI = { project: { name: string } };
const isPhone = (ti: TI) => ti.project.name === 'phone';
const rows = (page: Page, ti: TI) => (isPhone(ti) ? page.getByTestId('card') : page.getByTestId('grid-row'));
const lastSegment = (page: Page) => decodeURIComponent(new URL(page.url()).pathname.split('/').pop()!);

const KEYS = [
  { key: 'EU/WEST,2', path: '/api/data/sales/Territory/EU%2FWEST%2C2' },
  { key: 'A B', path: '/api/data/sales/Territory/A%20B' },
  { key: '50%', path: '/api/data/sales/Territory/50%25' },
];
const TERRITORY_APPROVAL: ApprovalDefinition = {
  ...PRODUCT_APPROVAL, name: 'Sales.TerritoryApproval', entity: 'Sales.Territory', detailPage: 'TerritoryDetail',
};

test.describe('record keys', () => {
  for (const { key, path } of KEYS) {
    test(`open the territory ${key} from the list`, async ({ page }, ti) => {
      await mockApi(page, [], { territories: true });
      const mock = await mockTerritories(page, KEYS.map((k) => territory(k.key, `Territory ${k.key}`)));
      await page.goto('/sales/territory');
      await expect(rows(page, ti)).toHaveCount(KEYS.length);
      await rows(page, ti).filter({ hasText: `Territory ${key}` }).click();
      await expect(page.getByTestId('field-description')).toHaveValue(`Territory ${key}`);
      expect(lastSegment(page)).toBe(key);
      expect(mock.reads).toEqual([path]);
      await expect(page.getByTestId('field-id')).toHaveValue(key);
    });

    test(`open the territory ${key} by its URL`, async ({ page }) => {
      await mockApi(page, [], { territories: true });
      const mock = await mockTerritories(page, KEYS.map((k) => territory(k.key, `Territory ${k.key}`)));
      await page.goto(`/sales/territory/${encodeURIComponent(key)}`);
      await expect(page.getByTestId('field-description')).toHaveValue(`Territory ${key}`);
      expect(mock.reads).toEqual([path]);
    });
  }

  test('a lookup with a uuid reference shows its option as selected', async ({ page }) => {
    await mockApi(page, [], { territories: true });
    await mockTerritories(page, [territory('EU/WEST', 'West', SHIPPERS[1])]);
    await page.goto('/sales/territory/EU%2FWEST');
    const shipper = page.getByTestId('field-shipper');
    await expect(shipper).toHaveValue('Blue Line');
    await shipper.focus();
    const options = page.getByTestId('options-shipper').getByRole('option');
    await expect(options).toHaveCount(1);
    await expect(options.first()).toHaveText('Blue Line');
    await expect(options.first()).toHaveAttribute('aria-selected', 'true');
    // Another shipper (a different uuid) is not selected.
    await shipper.fill('');
    await expect(options).toHaveCount(SHIPPERS.length);
    await expect(options.filter({ hasText: 'Acme Freight' })).toHaveAttribute('aria-selected', 'false');
  });

  test('a My approvals row with a recordKey links to the territory; one with only recordId links to the product', async ({ page }, ti) => {
    await mockApi(page, [product(7, 'Phone')], { approvals: true, territories: true, approvalDefinitions: [PRODUCT_APPROVAL, TERRITORY_APPROVAL] });
    const mock = await mockTerritories(page, [territory('EU/WEST,2', 'West two')]);
    await mockPending(page, [
      pendingItem(1, 'EU/WEST,2', 'West two', { definition: 'Sales.TerritoryApproval', entity: 'Sales.Territory', recordKey: 'EU/WEST,2' }),
      pendingItem(2, 7, 'Phone'),
    ]);
    await page.goto('/approvals');
    const approvals = isPhone(ti) ? page.getByTestId('approval-card') : page.getByTestId('approval-row');
    await expect(approvals).toHaveCount(2);
    const territoryLink = approvals.filter({ hasText: 'West two' }).getByTestId('approval-record-link');
    const productLink = approvals.filter({ hasText: 'Phone' }).getByTestId('approval-record-link');
    await expect(productLink).toHaveAttribute('href', '/catalogue/product/7');
    await territoryLink.click();
    await expect(page.getByTestId('field-description')).toHaveValue('West two');
    expect(lastSegment(page)).toBe('EU/WEST,2');
    expect(mock.reads).toEqual(['/api/data/sales/Territory/EU%2FWEST%2C2']);
  });

  test('a notification link with a string record id opens the territory', async ({ page }, ti) => {
    await mockApi(page, [], { territories: true });
    const mock = await mockTerritories(page, [territory('EU/WEST,2', 'West two')]);
    await mockSession(page, { user: 'manager.dev', devUsers: DEV_USERS });
    await page.route('**/api/metadata', (r) => {
      const base = metadata(COMMIT, { territories: true });
      return r.fulfill({
        json: {
          ...base,
          pages: [...base.pages, { name: 'karu.MyNotifications', template: 'notifications', route: 'notifications', title: { key: 'karu.pages.MyNotifications', text: 'My notifications' }, isDefault: true, dataEndpoint: '/api/notifications' }],
          notifications: { page: 'karu.MyNotifications', unreadEndpoint: '/api/notifications/unread', readAllEndpoint: '/api/notifications/read-all' },
        },
      });
    });
    const items = [{
      id: 1, definition: 'Sales.TerritoryChanged', message: { key: 'sales.notifications.changed', text: 'Territory changed' },
      createdAt: '2026-11-11T10:01:00.000Z', readAt: null, record: { entity: 'Sales.Territory', id: 'EU/WEST,2', detailPage: 'TerritoryDetail' },
    }];
    await page.route('**/api/notifications**', (r) => {
      const path = new URL(r.request().url()).pathname;
      if (path === '/api/notifications/unread') return r.fulfill({ json: { count: 1 } });
      if (path === '/api/notifications') return r.fulfill({ json: { items, total: 1, unread: 1, page: 1, size: 25 } });
      return r.fulfill({ json: { id: 1, readAt: '2026-11-11T11:00:00.000Z' } });
    });
    await page.goto('/notifications');
    const link = (isPhone(ti) ? page.getByTestId('notification-card') : page.getByTestId('notification-row')).getByTestId('notification-link');
    await expect(link).toHaveText('Territory changed');
    await expect(link).toHaveAttribute('href', /^\/sales\/territory\/EU%2FWEST(%2C|,)2$/);
    await link.click();
    await expect(page.getByTestId('field-description')).toHaveValue('West two');
    expect(lastSegment(page)).toBe('EU/WEST,2');
    expect(mock.reads).toEqual(['/api/data/sales/Territory/EU%2FWEST%2C2']);
  });

  test('create a territory with its code, then the edit form shows the key read-only', async ({ page }) => {
    await mockApi(page, [], { territories: true });
    const mock = await mockTerritories(page, []);
    await page.goto('/sales/territory/new');
    const code = page.getByTestId('field-id');
    await expect(code).toBeEnabled();
    await expect(code).toBeEditable();
    await code.fill('EU/WEST');
    await page.getByTestId('field-description').fill('Western Europe');
    await page.getByTestId('save').click();
    // The detail route comes after the POST and the read; wait for it before checking what was sent.
    await expect.poll(() => new URL(page.url()).pathname).toBe('/sales/territory/EU%2FWEST');
    await expect(page.getByTestId('field-description')).toHaveValue('Western Europe');
    await expect.poll(() => mock.reads).toEqual(['/api/data/sales/Territory/EU%2FWEST']);
    expect(mock.posts).toEqual([{ id: 'EU/WEST', description: 'Western Europe' }]);
    expect(lastSegment(page)).toBe('EU/WEST');
    // Edit keeps the key read-only, and a save leaves it out of the body.
    await expect(code).toHaveValue('EU/WEST');
    await expect(code).toBeDisabled();
    await page.getByTestId('field-description').fill('West');
    await page.getByTestId('save').click();
    await expect(page.getByTestId('saved')).toBeVisible();
    expect(mock.puts).toHaveLength(1);
    expect(mock.puts[0].path).toBe('/api/data/sales/Territory/EU%2FWEST');
    expect(mock.puts[0].body).toEqual({ description: 'West', shipper: null });
  });
});
