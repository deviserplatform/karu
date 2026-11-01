// Mock-only cases for the development session (web-renderer: Sign-in and user switch).
import { expect } from '@playwright/test';
import { mockApi, mockSession, product, test } from './fixtures';

const nav = (page: import('@playwright/test').Page) => page.getByTestId('nav');

test.describe('sign-in and user switch', () => {
  test('sign in as a dev user', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    const s = await mockSession(page);
    await page.goto('/');
    // Access checks on and no session: only the sign-in page, and no metadata is asked for.
    await expect(page.getByTestId('sign-in-page')).toBeVisible();
    await expect(page.getByTestId('nav')).toHaveCount(0);
    await expect(page.getByTestId('user-control')).toHaveCount(0);
    const manager = page.getByTestId('sign-in-manager.dev');
    await expect(manager).toContainText('manager.dev');
    await expect(manager.getByTestId('dev-user-roles')).toHaveText('Manager, Sales');
    await expect(page.getByTestId('dev-users').getByRole('button')).toHaveCount(6);
    expect(s.metadataRequests).toHaveLength(0);

    await manager.click();
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    expect(s.posts).toEqual([{ user: 'manager.dev' }]);
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
    await expect(page.getByTestId('sign-in-page')).toHaveCount(0);
    expect(s.metadataRequests).toEqual(['manager.dev']);
  });

  test('an unknown user shows the server message and stays on sign-in', async ({ page }) => {
    await mockApi(page, []);
    const s = await mockSession(page, { devUsers: [{ name: 'ghost.dev', roles: ['Sales'] }] });
    // The server no longer knows the user the page lists.
    await page.route('**/api/session', (r) =>
      r.request().method() === 'POST'
        ? r.fulfill({ status: 422, json: { errors: [{ field: 'user', code: 'unknownUser', message: 'ghost.dev is not a development user.' }] } })
        : r.fallback());
    await page.goto('/');
    await page.getByTestId('sign-in-ghost.dev').click();
    await expect(page.getByTestId('sign-in-errors')).toHaveText('ghost.dev is not a development user.');
    await expect(page.getByTestId('sign-in-page')).toBeVisible();
    expect(s.user).toBeNull();
  });

  test('switch user reloads the metadata, and warehouse.dev sees no Brands', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    const s = await mockSession(page, { user: 'manager.dev' });
    await page.goto('/');
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
    await expect(nav(page).getByRole('link', { name: 'Brands' })).toBeVisible();

    await page.getByTestId('user-menu').click();
    await expect(page.getByTestId('user-menu-list')).toBeVisible();
    await expect(page.getByTestId('switch-manager.dev')).toHaveCount(0); // not offered to oneself
    const reloaded = page.waitForEvent('load');
    await page.getByTestId('switch-warehouse.dev').click();
    await reloaded;
    await expect(page.getByTestId('user-name')).toHaveText('warehouse.dev');
    expect(s.posts).toEqual([{ user: 'warehouse.dev' }]);
    await expect(nav(page).getByRole('link', { name: 'Products' })).toBeVisible();
    await expect(nav(page).getByRole('link', { name: 'Brands' })).toHaveCount(0);
    expect(s.metadataRequests).toEqual(['manager.dev', 'warehouse.dev']);
  });

  test('sign out sends DELETE /api/session and shows the sign-in page', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    const s = await mockSession(page, { user: 'manager.dev' });
    await page.goto('/catalogue/product');
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
    await page.getByTestId('user-menu').click();
    await page.getByTestId('sign-out').click();
    await expect(page.getByTestId('sign-in-page')).toBeVisible();
    expect(s.deletes).toBe(1);
    expect(s.user).toBeNull();
    await expect(page.getByTestId('user-control')).toHaveCount(0);
  });

  test('runtime without sessions: start page, no sign-in, no user', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    const s = await mockSession(page, { status: 404 });
    await page.goto('/');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('sign-in-page')).toHaveCount(0);
    await expect(page.getByTestId('user-control')).toHaveCount(0);
    expect(s.gets).toBe(1);
  });

  test('access checks off: no sign-in page and no user even with dev users', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    await mockSession(page, { accessChecks: false });
    await page.goto('/');
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    await expect(page.getByTestId('sign-in-page')).toHaveCount(0);
    await expect(page.getByTestId('user-control')).toHaveCount(0);
  });
});
