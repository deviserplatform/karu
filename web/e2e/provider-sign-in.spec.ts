// Mock-only cases for the provider sign-in (web-renderer: Provider sign-in page, Provider header, Signing in again
// after 401, XSRF header on unsafe calls). The real provider runs in oidc.spec.ts (group 12).
import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { mockApi, mockSession, product, test } from './fixtures';

const MARIA = [{ name: 'Maria Manager', roles: ['Manager', 'Sales'] }];

const provider = (page: Page, user: string | null = null) =>
  mockSession(page, { identity: 'oidc', devUsers: user ? MARIA : [], user });

test.describe('provider sign-in page', () => {
  test('Sign in button navigates with the encoded return URL and sends no POST', async ({ page }) => {
    await mockApi(page, []);
    const s = await provider(page);
    await page.goto('/catalogue/product?view=DraftProducts');
    await expect(page.getByText('Sign in with your organisation account.')).toBeVisible();
    await expect(page.getByTestId('dev-users')).toHaveCount(0);
    await expect(page.getByTestId('sign-in-errors')).toHaveCount(0);
    await page.getByTestId('sign-in-oidc').click();
    await expect.poll(() => s.signInUrls).toEqual(['/auth/sign-in?returnUrl=%2Fcatalogue%2Fproduct%3Fview%3DDraftProducts']);
    expect(s.posts).toHaveLength(0);
  });

  test('a failed sign-in is shown next to the Sign in button', async ({ page }) => {
    await mockApi(page, []);
    await provider(page);
    await page.goto('/?signInError=1');
    await expect(page.getByTestId('sign-in-errors')).toHaveText('Sign-in failed. Try again.');
    await expect(page.getByTestId('sign-in-oidc')).toHaveText('Sign in');
  });

  test('Sign out has no Switch user, sends one DELETE and shows the sign-in page', async ({ page }) => {
    await mockApi(page, []);
    const s = await provider(page, 'Maria Manager');
    await page.goto('/');
    await expect(page.getByTestId('user-name')).toHaveText('Maria Manager');
    await page.getByTestId('user-menu').click();
    await expect(page.getByTestId('user-roles')).toHaveText('Manager, Sales');
    await expect(page.getByTestId('user-menu-list')).not.toContainText('Switch user');
    await page.getByTestId('sign-out').click();
    await expect(page.getByTestId('sign-in-oidc')).toBeVisible();
    expect(s.deletes).toBe(1);
  });
});

test.describe('session without identity (today\'s runtime)', () => {
  test('dev users listed: dev sign-in page and Switch user', async ({ page }) => {
    await mockApi(page, [product(1, 'Alpha')]);
    let user: string | null = null;
    await mockSession(page);
    await page.route('**/api/session', (r) => {
      const m = r.request().method();
      if (m === 'POST') { user = 'manager.dev'; return r.fulfill({ json: {} }); }
      return r.fulfill({ json: { accessChecks: true, user: user && { name: user, roles: ['Manager', 'Sales'] }, devUsers: [{ name: 'manager.dev', roles: ['Manager', 'Sales'] }, { name: 'sales.dev', roles: ['Sales'] }] } });
    });
    await page.goto('/');
    await expect(page.getByTestId('sign-in-manager.dev')).toBeVisible();
    await expect(page.getByTestId('sign-in-oidc')).toHaveCount(0);
    await page.getByTestId('sign-in-manager.dev').click();
    await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
    await page.getByTestId('user-menu').click();
    await expect(page.getByTestId('switch-sales.dev')).toBeVisible();
  });

  test('404: access checks off', async ({ page }) => {
    await mockApi(page, []);
    await page.goto('/');
    await expect(page.getByTestId('sign-in-page')).toHaveCount(0);
    await expect(page.getByTestId('user-control')).toHaveCount(0);
  });
});

test.describe('signing in again after 401', () => {
  test('an expired provider session navigates to the provider exactly once', async ({ page }) => {
    await mockApi(page, []);
    const s = await provider(page, 'Maria Manager');
    // Registered last: the Products list answers 401, for every request of the page.
    await page.route('**/api/data/catalogue/Product**', (r) =>
      r.fulfill({ status: 401, json: { errors: [{ field: null, code: 'unauthenticated', message: 'Sign in to use this application.' }] } }));
    await page.goto('/catalogue/product');
    await expect.poll(() => s.signInUrls.length).toBeGreaterThan(0);
    await page.waitForTimeout(500);
    expect(s.signInUrls).toEqual(['/auth/sign-in?returnUrl=%2Fcatalogue%2Fproduct']);
  });

  test('without the provider a 401 does not navigate', async ({ page }) => {
    await mockApi(page, [], { approvals: true });
    const s = await mockSession(page, { identity: 'dev', user: 'manager.dev', metadata: { approvals: true } });
    await page.route('**/api/approvals/pending**', (r) =>
      r.fulfill({ status: 401, json: { errors: [{ field: null, code: 'unauthenticated', message: 'Sign in to use this application.' }] } }));
    await page.goto('/approvals');
    await expect(page.getByTestId('approvals-errors')).toHaveText('Sign in to use this application.');
    await page.waitForTimeout(300);
    expect(s.signInUrls).toHaveLength(0);
  });
});

test.describe('XSRF header', () => {
  test('POST carries X-XSRF-TOKEN, GET does not', async ({ page, context, baseURL }) => {
    const mock = await mockApi(page, []);
    await provider(page, 'Maria Manager');
    await context.addCookies([{ name: 'XSRF-TOKEN', value: 'abc', url: baseURL! }]);
    const seen: { method: string; url: string; token: string | undefined }[] = [];
    page.on('request', (r) => {
      if (new URL(r.url()).pathname.startsWith('/api/data/'))
        seen.push({ method: r.method(), url: r.url(), token: r.headers()['x-xsrf-token'] });
    });
    await page.goto('/catalogue/product/new');
    await page.getByTestId('field-sku').fill('TV-1');
    await page.getByTestId('field-name').fill('55" OLED TV');
    await page.getByTestId('field-brand').fill('son');
    await page.getByTestId('options-brand').getByRole('option', { name: 'Sonora', exact: true }).click();
    await page.getByTestId('field-category').fill('tele');
    await page.getByTestId('options-category').getByRole('option').first().click();
    await page.getByTestId('field-price').fill('1299.00');
    await page.getByTestId('save').click();
    await expect(page).toHaveURL(/\/catalogue\/product$/);
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    expect(mock.posts).toHaveLength(1);
    const posts = seen.filter((x) => x.method === 'POST');
    const gets = seen.filter((x) => x.method === 'GET');
    expect(posts).toHaveLength(1);
    expect(posts[0].token).toBe('abc');
    expect(gets.length).toBeGreaterThan(0);
    for (const g of gets) expect(g.token).toBeUndefined();
  });
});
