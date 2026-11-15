// The real provider sign-in (web-renderer: "Manager signs in through the development server", add-oidc-sign-in group 12):
// serve.sh starts the development identity server on 5190 and a second runtime on 5181 (--identity oidc); the main smoke
// runtime on 5180 is not used here. Runs in both viewport projects.
import { expect, test } from '@playwright/test';

const RUNTIME = 'http://localhost:5181';

test('manager signs in through the development server and signs out again', async ({ page, request }) => {
  test.setTimeout(120_000);
  // serve.sh starts the runtimes in the background; wait until the provider runtime answers.
  await expect
    .poll(async () => (await request.get(`${RUNTIME}/api/session`).catch(() => null))?.status() ?? 0, { timeout: 60_000, intervals: [500, 1000, 2000] })
    .toBe(200);

  await page.goto(`${RUNTIME}/`);
  await expect(page.getByTestId('sign-in-page')).toBeVisible();
  await page.getByTestId('sign-in-oidc').click();

  // The development server's page: pick manager.dev.
  await page.waitForURL(/localhost:5190\/connect\/authorize/);
  await page.locator('button[name="karu_user"][value="manager.dev"]').click();

  // Back on the app with a session.
  await page.waitForURL(new RegExp(`^${RUNTIME}/(?!connect)`));
  await expect(page.getByTestId('user-name')).toHaveText('manager.dev');
  await expect(page.getByTestId('nav-group')).toHaveText(['Catalogue', 'Customers', 'Approvals']);

  // Sign out: the sign-in page with the Sign in button, and the data is 401 for this browser context.
  await page.getByTestId('user-menu').click();
  await page.getByTestId('sign-out').click();
  await expect(page.getByTestId('sign-in-oidc')).toBeVisible();
  const status = await page.evaluate(async (url) => (await fetch(url, { credentials: 'include' })).status, `${RUNTIME}/api/data/catalogue/Product`);
  expect(status).toBe(401);
});
