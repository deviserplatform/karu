import { expect, test, type Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { expectTextContrast, resolveColour, tokenColour } from './contrast-helpers';
import { artifactHashes, withThemeRuntime } from './theme-runtime';

async function pick(page: Page, mode: 'light' | 'dark') {
  await page.getByTestId('theme-toggle').click();
  await page.getByTestId(`theme-${mode}`).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
}

async function reloadCss(page: Page, status: number) {
  const pending = page.waitForResponse(r => new URL(r.url()).pathname === '/theme.css');
  await page.reload();
  const response = await pending;
  expect(response.status()).toBe(status);
  expect(response.headers()['cache-control']).toBe('no-store');
  expect(response.headers()['x-content-type-options']).toBe('nosniff');
  await expect(page.getByTestId('page-title')).toHaveText('Products');
  return response;
}

test('isolated browser reload changes both mode colours on the same PID/build and invalid CSS falls back safely', async ({ page }, info) => {
  test.setTimeout(90_000);
  await withThemeRuntime(async runtime => {
    // The isolated host must not recursively watch the checkout (especially a Windows-mounted repository).
    expect(runtime.log()).toContain(`Content root path: ${runtime.model}`);
    const build = artifactHashes();
    const original = fs.readFileSync(runtime.css, 'utf8');
    const login = await page.request.post(`${runtime.url}/api/session`, { data: { user: 'manager.dev' } });
    expect(login.status()).toBe(200);
    await page.goto(`${runtime.url}/catalogue/product`);
    await expect(page.getByTestId('page-title')).toHaveText('Products');
    const observations: unknown[] = [];
    for (const mode of ['light', 'dark'] as const) {
      await pick(page, mode);
      expect(await tokenColour(page, '--color-primary-600')).toEqual({ r: 15, g: 118, b: 110, a: 1 });
      observations.push({ stage: 'before', mode, primary: await tokenColour(page, '--color-primary-600') });
    }
    // Two different, valid overrides demonstrate that the dark block, not :root or the layered default, wins.
    const changed = original.replace('--color-primary-600: #0f766e;', '--color-primary-600: #164e63;')
      .replace('--color-primary-600: #0f766e;', '--color-primary-600: #7c2d12;');
    expect(changed).not.toBe(original);
    expect(changed).not.toContain('--color-primary-600: #0f766e;');
    fs.writeFileSync(runtime.css, changed);
    for (const [mode, colour] of [['light', '#164e63'], ['dark', '#7c2d12']] as const) {
      await pick(page, mode);
      const response = await reloadCss(page, 200);
      expect(await response.text()).toBe(changed);
      const primary = await tokenColour(page, '--color-primary-600');
      expect(primary).toEqual(await resolveColour(page, colour));
      const button = page.locator('.btn-primary').first();
      expect(await resolveColour(page, await button.evaluate(e => getComputedStyle(e).backgroundColor))).toEqual(primary);
      const contrast = await expectTextContrast(button);
      observations.push({ stage: 'edited', mode, primary, contrast: contrast.ratio });
      runtime.assertRunning();
      expect(artifactHashes()).toEqual(build);
    }
    // Manifest edits are not a discovery/reselection endpoint: selection remains fixed until a restart.
    const manifest = path.join(runtime.model, 'app.yaml');
    const beforeManifest = fs.readFileSync(manifest, 'utf8');
    fs.writeFileSync(manifest, beforeManifest.replace('theme: backoffice', 'theme: other'));
    expect(await (await page.request.get(`${runtime.url}/theme.css?theme=other`)).text()).toBe(changed);
    fs.writeFileSync(runtime.css, 'body {\n  color: red;\n}\n');
    for (const mode of ['light', 'dark'] as const) {
      await pick(page, mode);
      const response = await reloadCss(page, 422);
      expect((await response.body()).length).toBe(0);
      const primary = await tokenColour(page, '--color-primary-600');
      expect(primary).not.toEqual(await resolveColour(page, mode === 'light' ? '#164e63' : '#7c2d12'));
      expect(primary).not.toEqual({ r: 15, g: 118, b: 110, a: 1 });
      await expect(page.locator('.btn-primary').first()).toBeEnabled();
      await expectTextContrast(page.locator('.btn-primary').first());
      observations.push({ stage: 'invalid/default', mode, primary });
    }
    fs.writeFileSync(manifest, beforeManifest);
    fs.writeFileSync(runtime.css, original);
    await reloadCss(page, 200);
    expect(await tokenColour(page, '--color-primary-600')).toEqual({ r: 15, g: 118, b: 110, a: 1 });
    runtime.assertRunning();
    expect(artifactHashes()).toEqual(build);
    expect(runtime.log()).toContain('KARU608');
    console.log(JSON.stringify({ project: info.project.name, pid: runtime.pid, unchangedBuild: build, observations }));
    await info.attach('same-process-reload-proof', { body: JSON.stringify({ pid: runtime.pid, build, observations }, null, 2), contentType: 'application/json' });
  });
});

test('isolated runtime and model are cleaned even when the browser callback fails', async () => {
  test.setTimeout(90_000);
  let model = '';
  let pid = 0;
  await expect(withThemeRuntime(async runtime => {
    model = runtime.model;
    pid = runtime.pid;
    throw new Error('deliberate callback failure');
  })).rejects.toThrow('deliberate callback failure');
  expect(model).not.toBe('');
  expect(fs.existsSync(model)).toBe(false);
  expect(() => process.kill(pid, 0)).toThrow();
});
