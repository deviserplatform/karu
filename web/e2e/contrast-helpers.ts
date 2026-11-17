import { type Locator, type Page, expect } from '@playwright/test';

/**
 * WCAG contrast helpers for real-browser colour measurements (add-backoffice-shell design D10).
 *
 * Browsers return computed colours in the authored colour space (`oklch(...)`, `color(srgb ...)`), so every colour is
 * resolved to sRGB through a canvas inside the page, alpha is composited over the real backing surface (the first
 * opaque ancestor background), and relative luminance/contrast follow WCAG 2.x. The helpers know nothing about the
 * application: later groups reuse them for the sample theme, shell and template pages.
 */

/** sRGB colour, channels 0-255, alpha 0-1. */
export interface Rgba { r: number; g: number; b: number; a: number }
export type Mode = 'light' | 'dark';

export const NORMAL_TEXT = 4.5;
export const LARGE_TEXT = 3;
export const FOCUS_INDICATOR = 3;

/** WCAG relative luminance of an (opaque) colour. */
export function relativeLuminance(c: Rgba): number {
  const f = (v: number) => {
    const s = v / 255;
    return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * f(c.r) + 0.7152 * f(c.g) + 0.0722 * f(c.b);
}

/** Alpha-composites `top` over an opaque `under`. */
export function composite(top: Rgba, under: Rgba): Rgba {
  const a = top.a;
  return { r: top.r * a + under.r * (1 - a), g: top.g * a + under.g * (1 - a), b: top.b * a + under.b * (1 - a), a: 1 };
}

/** WCAG contrast ratio between two colours; a translucent `fg` is composited over `bg` first. Always >= 1. */
export function contrastRatio(fg: Rgba, bg: Rgba): number {
  const opaqueBg = bg.a < 1 ? composite(bg, { r: 255, g: 255, b: 255, a: 1 }) : bg;
  const l1 = relativeLuminance(fg.a < 1 ? composite(fg, opaqueBg) : fg);
  const l2 = relativeLuminance(opaqueBg);
  return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
}

export const rgbaCss = (c: Rgba) => `rgba(${Math.round(c.r)}, ${Math.round(c.g)}, ${Math.round(c.b)}, ${+c.a.toFixed(3)})`;

/** Resolves any CSS colour (oklch, color-mix, var results, names) to sRGB in the page; throws on unparsable text. */
export async function resolveColour(page: Page, css: string): Promise<Rgba> {
  const rgba = await page.evaluate((text) => {
    const ctx = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!;
    const probe = (value: string) => {
      ctx.clearRect(0, 0, 1, 1);
      ctx.fillStyle = value;
      ctx.fillRect(0, 0, 1, 1);
      return Array.from(ctx.getImageData(0, 0, 1, 1).data);
    };
    // An unparsable colour leaves fillStyle unchanged: probing twice from different seeds exposes it.
    ctx.fillStyle = '#010203';
    const a = (ctx.fillStyle = text, probe(text));
    ctx.fillStyle = '#fdfcfb';
    const b = (ctx.fillStyle = text, probe(text));
    return a.join() === b.join() ? a : null;
  }, css);
  if (!rgba) throw new Error(`cannot resolve colour '${css}'`);
  return { r: rgba[0], g: rgba[1], b: rgba[2], a: rgba[3] / 255 };
}

/** Selects the colour mode as the renderer's first-paint script does (html data-theme; CSS sets color-scheme). */
export async function setMode(page: Page, mode: Mode): Promise<void> {
  await page.evaluate((m) => {
    document.documentElement.dataset['theme'] = m;
    document.documentElement.style.colorScheme = m;
  }, mode);
}

/** A custom property (e.g. `--color-ink`) of the document element, resolved to sRGB. */
export async function tokenColour(page: Page, name: string): Promise<Rgba> {
  const value = await page.evaluate((n) => getComputedStyle(document.documentElement).getPropertyValue(n).trim(), name);
  if (!value) throw new Error(`token ${name} is not defined`);
  return resolveColour(page, value);
}

interface RawStyle {
  color: string;
  backgrounds: string[];
  outlineColor: string;
  outlineStyle: string;
  outlineWidth: number;
  outlineOffset: number;
  focusVisible: boolean;
  placeholderColor: string;
}

/** Reads computed colours of the element, its ancestors' backgrounds (inner to outer) and its outline. */
async function rawStyle(locator: Locator, pseudo?: string): Promise<RawStyle> {
  return locator.evaluate((el, ps) => {
    const cs = getComputedStyle(el, ps ?? null);
    const backgrounds: string[] = [];
    for (let n: Element | null = el; n; n = n.parentElement) backgrounds.push(getComputedStyle(n).backgroundColor);
    const own = getComputedStyle(el);
    return {
      color: cs.color,
      backgrounds,
      outlineColor: own.outlineColor,
      outlineStyle: own.outlineStyle,
      outlineWidth: parseFloat(own.outlineWidth) || 0,
      outlineOffset: parseFloat(own.outlineOffset) || 0,
      focusVisible: el.matches(':focus-visible'),
      placeholderColor: getComputedStyle(el, '::placeholder').color,
    };
  }, pseudo);
}

/** The backing colour behind a list of backgrounds (inner to outer): composited down to the first opaque layer. */
async function backing(page: Page, backgrounds: string[], from = 0): Promise<Rgba> {
  const layers: Rgba[] = [];
  for (const css of backgrounds.slice(from)) {
    const c = await resolveColour(page, css);
    if (c.a > 0) layers.push(c);
    if (c.a >= 1) break;
  }
  let acc: Rgba = layers.length && layers[layers.length - 1].a >= 1 ? layers.pop()! : { r: 255, g: 255, b: 255, a: 1 };
  while (layers.length) acc = composite(layers.pop()!, acc);
  return acc;
}

export interface TextMeasure { fg: Rgba; bg: Rgba; ratio: number; fgCss: string }

/** Contrast of the element's text colour against the surface actually behind it (own background included). */
export async function measureText(locator: Locator, opts: { placeholder?: boolean } = {}): Promise<TextMeasure> {
  const page = locator.page();
  const raw = await rawStyle(locator);
  const fgCss = opts.placeholder ? raw.placeholderColor : raw.color;
  const bg = await backing(page, raw.backgrounds);
  const fgRaw = await resolveColour(page, fgCss);
  const fg = fgRaw.a < 1 ? composite(fgRaw, bg) : fgRaw;
  return { fg, bg, ratio: contrastRatio(fg, bg), fgCss };
}

/** Asserts a normal (4.5) or large (3) text contrast; pass `min` explicitly for other thresholds. Do not use for disabled controls. */
export async function expectTextContrast(locator: Locator, min: number = NORMAL_TEXT, label = ''): Promise<TextMeasure> {
  const m = await measureText(locator);
  expect(m.ratio, `${label || (await locator.evaluate((e) => e.outerHTML.slice(0, 80)))}: ${rgbaCss(m.fg)} on ${rgbaCss(m.bg)} = ${m.ratio.toFixed(2)}:1, need ${min}:1`).toBeGreaterThanOrEqual(min);
  return m;
}

export interface FocusMeasure { outline: Rgba; adjoining: Rgba; ratio: number; width: number; offset: number; focusVisible: boolean }

/**
 * Focuses the element and measures its focus outline against the colour that adjoins it: the parent's backing for an
 * outline drawn outside (offset >= 0), the element's own backing for an inset outline (offset < 0).
 */
export async function measureFocus(locator: Locator): Promise<FocusMeasure> {
  const page = locator.page();
  await locator.focus();
  const raw = await rawStyle(locator);
  if (raw.outlineStyle === 'none' || raw.outlineWidth === 0) throw new Error('focused element has no outline');
  const adjoining = await backing(page, raw.backgrounds, raw.outlineOffset < 0 ? 0 : 1);
  const outline = await resolveColour(page, raw.outlineColor);
  return { outline: composite(outline, adjoining), adjoining, ratio: contrastRatio(composite(outline, adjoining), adjoining), width: raw.outlineWidth, offset: raw.outlineOffset, focusVisible: raw.focusVisible };
}

export async function expectFocusIndicator(locator: Locator, min: number = FOCUS_INDICATOR, label = ''): Promise<FocusMeasure> {
  const m = await measureFocus(locator);
  const name = label || (await locator.evaluate((e) => e.outerHTML.slice(0, 80)));
  expect(m.focusVisible, `${name} should match :focus-visible when focused from the keyboard`).toBe(true);
  expect(m.width, `${name} outline width`).toBeGreaterThanOrEqual(2);
  expect(m.ratio, `${name}: outline ${rgbaCss(m.outline)} on ${rgbaCss(m.adjoining)} = ${m.ratio.toFixed(2)}:1, need ${min}:1`).toBeGreaterThanOrEqual(min);
  return m;
}

/** A pair to measure: `selector` is resolved inside `scope`; `min` defaults to normal text. */
export interface PairSpec { name: string; selector: string; min?: number; placeholder?: boolean; hover?: boolean }

/**
 * Measures many pairs and reports every failure together (one assertion with a readable table), so one run shows the
 * whole matrix. Hover pairs are measured only where the device supports hover (the phone project does not).
 */
export async function expectPairs(page: Page, specs: PairSpec[]): Promise<{ name: string; ratio: number }[]> {
  const canHover = await page.evaluate(() => matchMedia('(hover: hover)').matches);
  const rows: { name: string; ratio: number; min: number }[] = [];
  for (const s of specs) {
    if (s.hover && !canHover) continue;
    const loc = page.locator(s.selector).first();
    await expect(loc, `${s.name}: ${s.selector} must exist`).toHaveCount(1);
    if (s.hover) await loc.hover();
    const m = await measureText(loc, { placeholder: s.placeholder });
    if (s.hover) await page.mouse.move(0, 0);
    rows.push({ name: s.name, ratio: m.ratio, min: s.min ?? NORMAL_TEXT });
  }
  const failures = rows.filter((r) => r.ratio < r.min);
  expect(failures, `contrast failures:\n${failures.map((f) => `  ${f.name}: ${f.ratio.toFixed(2)}:1 < ${f.min}:1`).join('\n')}`).toEqual([]);
  return rows;
}
