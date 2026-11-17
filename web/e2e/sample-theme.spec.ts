import { expect, test } from '@playwright/test';
import { expectFocusIndicator, expectPairs, type PairSpec, resolveColour, tokenColour } from './contrast-helpers';

// The real sample/runtime, not mocked metadata or handwritten CSS. The default comparison removes only the
// external model resource; the production renderer stylesheet and its layered dark defaults are unchanged.
const surfaces = [
  ['canvas', 'renderer-shell'], ['card', 'card'], ['sidebar', 'panel'],
] as const;
const text = [
  ['ink', 'text-ink'], ['muted', 'text-subtle'], ['label', 'text-label'], ['link', 'text-link'], ['heading', 'page-heading'],
] as const;
const components = [
  ['primary', 'btn btn-primary'], ['secondary', 'btn btn-secondary'], ['danger', 'btn btn-danger'], ['ghost', 'btn btn-ghost'],
  ['primary-badge', 'badge badge-primary'], ['neutral-badge', 'badge badge-neutral'], ['danger-badge', 'badge badge-danger'],
  ['success-badge', 'badge badge-success'], ['warning-badge', 'badge badge-warning'], ['chip', 'chip'], ['chip-remove', 'chip-remove'],
  ['view', 'view-link'], ['current-view', 'view-link view-link-current'], ['progress', 'progress-step'],
  ['current-progress', 'progress-step progress-step-current'], ['done-progress', 'progress-step progress-step-done'],
  ['navigation', 'nav-item'], ['active-navigation', 'nav-item nav-item-active'], ['field-error', 'field-error'],
  ['empty', 'empty-state'], ['error', 'alert-error'], ['success', 'alert-success'], ['numeric', 'numeric-value'],
  ['menu', 'menu-item'], ['checked-menu', 'menu-item'], ['option', 'lookup-option'], ['selected-option', 'lookup-option'],
] as const;
const selector = (name: string) => `[data-sample-contrast="${name}"]`;
const pairs: PairSpec[] = [
  ...surfaces.flatMap(([surface]) => text.map(([name]) => ({ name: `${surface}/${name}`, selector: selector(`${surface}-${name}`) }))),
  ...components.map(([name]) => ({ name, selector: selector(name) })),
  ...['input', 'select', 'table-heading', 'table-cell', 'dialog', 'title', 'status', 'activity', 'pressed-activity', 'count'].map(name => ({ name, selector: selector(name) })),
  ...['primary', 'secondary', 'ghost', 'navigation', 'view', 'chip-remove', 'menu', 'option', 'activity'].map(name => ({ name: `${name} hover`, selector: selector(name), hover: true })),
];

for (const branding of ['default', 'backoffice'] as const) {
  for (const mode of ['light', 'dark'] as const) {
    test(`${branding} ${mode}: production precedence and actual sample/default contrast matrix`, async ({ page }, info) => {
      await page.emulateMedia({ colorScheme: mode });
      if (branding === 'default') await page.route('**/theme.css', route => route.fulfill({ contentType: 'text/css', body: '/* no selected theme */' }));
      const signIn = await page.request.post('/api/session', { data: { user: 'manager.dev' } });
      expect(signIn.status()).toBe(200);
      await page.goto('/catalogue/product');
      await expect(page.getByTestId('page-title')).toHaveText('Products');
      await expect(page.locator('html')).toHaveAttribute('data-theme', mode);
      const primary = await tokenColour(page, '--color-primary-600');
      if (branding === 'backoffice') expect(primary).toEqual({ r: 15, g: 118, b: 110, a: 1 });
      else expect(primary).not.toEqual({ r: 15, g: 118, b: 110, a: 1 });
      expect(await page.locator('link[rel=stylesheet]').evaluateAll(es => es.map(e => (e as HTMLLinkElement).href))).toEqual(expect.arrayContaining([expect.stringContaining('/theme.css')]));
      const realPrimary = page.locator('.btn-primary').first();
      await expect(realPrimary).toBeVisible();
      const realBackground = await realPrimary.evaluate(e => getComputedStyle(e).backgroundColor);
      // Compare a genuinely rendered control with the token from the external sample resource.

      expect(await resolveColour(page, realBackground)).toEqual(primary);
      await page.evaluate(({ surfaces, text, components }) => {
        const attr = (name: string) => `data-sample-contrast="${name}"`;
        const root = document.createElement('section');
        root.id = 'sample-theme-specimen';
        root.className = 'renderer-shell';
        root.style.padding = '12px';
        root.innerHTML = surfaces.map(([surface, cls]) => `<section class="${cls}" style="padding:12px">${text.map(([name, c]) => `<p class="${c}" ${attr(`${surface}-${name}`)}>Readable ${name}</p>`).join('')}</section>`).join('') +
          `<section class="card" style="padding:12px">${components.map(([name, cls]) => `<button class="${cls}" ${attr(name)} ${name === 'checked-menu' ? 'aria-checked="true"' : ''} ${name === 'selected-option' ? 'aria-selected="true"' : ''}>${name}</button>`).join('')}
          <input class="input" value="Text" ${attr('input')}><select class="select" ${attr('select')}><option>Choice</option></select>
          <table class="data-table"><thead><tr><th ${attr('table-heading')}>Heading</th></tr></thead><tbody><tr><td ${attr('table-cell')}>Cell</td></tr></tbody></table>
          <dialog open class="dialog" style="position:static"><p ${attr('dialog')}>Dialog</p></dialog></section>
          <div class="title-row" ${attr('title')}>Products</div><footer class="status-bar" ${attr('status')}>commit / roles</footer>
          <nav class="activity-bar" style="padding:12px"><button class="activity-item" ${attr('activity')}>C</button><button class="activity-item" aria-pressed="true" ${attr('pressed-activity')}>C</button><span class="count-badge" ${attr('count')}>3</span></nav>`;
        document.body.append(root);
      }, { surfaces: [...surfaces], text: [...text], components: [...components] });
      const rows = await expectPairs(page, pairs);
      expect(rows.length).toBeGreaterThanOrEqual(52);
      for (const name of ['primary', 'navigation', 'input', 'select']) await expectFocusIndicator(page.locator(selector(name)), 3, `${branding} ${mode} ${name}`);
      await info.attach('computed-contrast-matrix', { body: JSON.stringify({ branding, mode, primary, rows }, null, 2), contentType: 'application/json' });
    });
  }
}
