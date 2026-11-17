/*
 * Icons of the renderer: the one compiled SVG data table and component (design D6 of add-backoffice-shell).
 *
 * PROVENANCE
 *   Source:    https://github.com/lucide-icons/lucide
 *   Revision:  release tag 1.73.0, commit 55782beff3a0133df79c417eb68f96e8f19e2404 (2026-11-14)
 *   Files:     icons/<name>.svg of that revision, retrieved from raw.githubusercontent.com at the revision above;
 *              the circle-help glyph is the upstream file icons/circle-question-mark.svg (circle-help is its alias).
 *   Copied:    only the child element geometry (path, circle, rect, line, polyline attributes). The wrapping <svg>
 *              attributes (24x24 viewBox, fill none, stroke currentColor, width 2, round caps and joins) are the
 *              Lucide defaults, rendered by the component below. Nothing is fetched at runtime and no icon package
 *              is installed.
 *   Feather:   per upstream LICENSE the following glyphs used here derive from the Feather project and carry the
 *              MIT notice below as well as ISC: check, chevron-down, circle-help (Feather help-circle), log-out,
 *              monitor, moon, x. All others are ISC only; panel-left-*, boxes, package and the rest were not
 *              listed by upstream as Feather-derived.
 *
 * The upstream LICENSE of that revision, verbatim (ISC for Lucide, MIT for the Feather-derived icons):
 *
 * ISC License
 *
 * Copyright (c) 2026 Lucide Icons and Contributors
 *
 * Permission to use, copy, modify, and/or distribute this software for any
 * purpose with or without fee is hereby granted, provided that the above
 * copyright notice and this permission notice appear in all copies.
 *
 * THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 * WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 * MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 * ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 * WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 * ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 * OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
 *
 *
 * ---
 *
 *
 * The following Lucide icons are derived from the Feather project:
 *
 * airplay, alert-circle, alert-octagon, alert-triangle, aperture, arrow-down-circle, arrow-down-left, arrow-down-right, arrow-down, arrow-left-circle, arrow-left, arrow-right-circle, arrow-right, arrow-up-circle, arrow-up-left, arrow-up-right, arrow-up, at-sign, calendar, cast, check, chevron-down, chevron-left, chevron-right, chevron-up, chevrons-down, chevrons-left, chevrons-right, chevrons-up, circle, clipboard, clock, code, columns, command, compass, corner-down-left, corner-down-right, corner-left-down, corner-left-up, corner-right-down, corner-right-up, corner-up-left, corner-up-right, crosshair, database, divide-circle, divide-square, dollar-sign, download, external-link, feather, frown, hash, headphones, help-circle, info, italic, key, layout, life-buoy, link-2, link, loader, lock, log-in, log-out, maximize, meh, minimize, minimize-2, minus-circle, minus-square, minus, monitor, moon, more-horizontal, more-vertical, move, music, navigation-2, navigation, octagon, pause-circle, percent, plus-circle, plus-square, plus, power, radio, rss, search, server, share, shopping-bag, sidebar, smartphone, smile, square, table-2, tablet, target, terminal, trash-2, trash, triangle, tv, type, upload, x-circle, x-octagon, x-square, x, zoom-in, zoom-out
 *
 * The MIT License (MIT) (for the icons listed above)
 *
 * Copyright (c) 2013-present Cole Bemis
 *
 * Permission is hereby granted, free of charge, to any person obtaining a copy
 * of this software and associated documentation files (the "Software"), to deal
 * in the Software without restriction, including without limitation the rights
 * to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 * copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all
 * copies or substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
 * IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
 * FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
 * AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
 * LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
 * OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
 * SOFTWARE.
 */

import { Component, computed, input } from '@angular/core';

/**
 * A drawing primitive of an icon. Only these five SVG elements with only these attributes are ever rendered, so icon
 * data can never carry markup, script, style or links.
 */
export type IconPrimitive =
  | { t: 'path'; d: string }
  | { t: 'circle'; cx: number; cy: number; r: number }
  | { t: 'rect'; x: number; y: number; width: number; height: number; rx?: number; ry?: number }
  | { t: 'line'; x1: number; y1: number; x2: number; y2: number }
  | { t: 'polyline'; points: string };

// BEGIN ICON DATA (read as plain data by web/scripts/icon-coverage.test.mjs: keep it free of TypeScript-only syntax)

/**
 * The navigation vocabulary: exactly the names of the `icon` enum of schemas/ui.schema.json, in that order.
 * Adding a name requires the matching schema enum entry and vice versa (icon-coverage.test.mjs checks both ways).
 */
const NAV_ICON_DATA: Record<string, readonly IconPrimitive[]> = {
  'boxes': [
    { t: 'path', d: 'M2.97 12.92A2 2 0 0 0 2 14.63v3.24a2 2 0 0 0 .97 1.71l3 1.8a2 2 0 0 0 2.06 0L12 19v-5.5l-5-3-4.03 2.42Z' },
    { t: 'path', d: 'm7 16.5-4.74-2.85' },
    { t: 'path', d: 'm7 16.5 5-3' },
    { t: 'path', d: 'M7 16.5v5.17' },
    { t: 'path', d: 'M12 13.5V19l3.97 2.38a2 2 0 0 0 2.06 0l3-1.8a2 2 0 0 0 .97-1.71v-3.24a2 2 0 0 0-.97-1.71L17 10.5l-5 3Z' },
    { t: 'path', d: 'm17 16.5-5-3' },
    { t: 'path', d: 'm17 16.5 4.74-2.85' },
    { t: 'path', d: 'M17 16.5v5.17' },
    { t: 'path', d: 'M7.97 4.42A2 2 0 0 0 7 6.13v4.37l5 3 5-3V6.13a2 2 0 0 0-.97-1.71l-3-1.8a2 2 0 0 0-2.06 0l-3 1.8Z' },
    { t: 'path', d: 'M12 8 7.26 5.15' },
    { t: 'path', d: 'm12 8 4.74-2.85' },
    { t: 'path', d: 'M12 13.5V8' },
  ],
  'package': [
    { t: 'path', d: 'M11 21.73a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z' },
    { t: 'path', d: 'M12 22V12' },
    { t: 'polyline', points: '3.29 7 12 12 20.71 7' },
    { t: 'path', d: 'm7.5 4.27 9 5.15' },
  ],
  'users': [
    { t: 'path', d: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2' },
    { t: 'path', d: 'M16 3.128a4 4 0 0 1 0 7.744' },
    { t: 'path', d: 'M22 21v-2a4 4 0 0 0-3-3.87' },
    { t: 'circle', cx: 9, cy: 7, r: 4 },
  ],
  'contact': [
    { t: 'path', d: 'M16 2v2' },
    { t: 'path', d: 'M7 21v-2a2 2 0 012-2h6a2 2 0 012 2v2' },
    { t: 'path', d: 'M8 2v2' },
    { t: 'circle', cx: 12, cy: 10, r: 3 },
    { t: 'rect', x: 3, y: 3, width: 18, height: 18, rx: 2 },
  ],
  'shopping-cart': [
    { t: 'path', d: 'm2.05 2.05 1.099-.028a1 1 0 0 1 1.008.815l2.69 14.347A1 1 0 0 0 7.83 18H18' },
    { t: 'path', d: 'M4.563 5h16.435a1 1 0 0 1 .981 1.204l-1.026 6.226A2 2 0 0 1 18.962 14H6.25' },
    { t: 'circle', cx: 18, cy: 20, r: 2 },
    { t: 'circle', cx: 8, cy: 20, r: 2 },
  ],
  'receipt': [
    { t: 'path', d: 'M12 17V7' },
    { t: 'path', d: 'M16 8h-6a2 2 0 0 0 0 4h4a2 2 0 0 1 0 4H8' },
    { t: 'path', d: 'M4 3a1 1 0 0 1 1-1 1.3 1.3 0 0 1 .7.2l.933.6a1.3 1.3 0 0 0 1.4 0l.934-.6a1.3 1.3 0 0 1 1.4 0l.933.6a1.3 1.3 0 0 0 1.4 0l.933-.6a1.3 1.3 0 0 1 1.4 0l.934.6a1.3 1.3 0 0 0 1.4 0l.933-.6A1.3 1.3 0 0 1 19 2a1 1 0 0 1 1 1v18a1 1 0 0 1-1 1 1.3 1.3 0 0 1-.7-.2l-.933-.6a1.3 1.3 0 0 0-1.4 0l-.934.6a1.3 1.3 0 0 1-1.4 0l-.933-.6a1.3 1.3 0 0 0-1.4 0l-.933.6a1.3 1.3 0 0 1-1.4 0l-.934-.6a1.3 1.3 0 0 0-1.4 0l-.933.6a1.3 1.3 0 0 1-.7.2 1 1 0 0 1-1-1z' },
  ],
  'chart-no-axes-combined': [
    { t: 'path', d: 'M12 16v5' },
    { t: 'path', d: 'M16 14.639V21' },
    { t: 'path', d: 'M20 10.656V21' },
    { t: 'path', d: 'm22 3-8.646 8.646a.5.5 0 0 1-.708 0L9.354 8.354a.5.5 0 0 0-.707 0L2 15' },
    { t: 'path', d: 'M4 18.463V21' },
    { t: 'path', d: 'M8 14.656V21' },
  ],
  'clipboard-check': [
    { t: 'rect', x: 8, y: 2, width: 8, height: 4, rx: 1, ry: 1 },
    { t: 'path', d: 'M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2' },
    { t: 'path', d: 'm9 14 2 2 4-4' },
  ],
  'calendar-days': [
    { t: 'path', d: 'M8 2v3' },
    { t: 'path', d: 'M16 2v3' },
    { t: 'rect', x: 3, y: 3, width: 18, height: 18, rx: 2 },
    { t: 'path', d: 'M3 9h18' },
    { t: 'path', d: 'M8 13h.01' },
    { t: 'path', d: 'M12 13h.01' },
    { t: 'path', d: 'M16 13h.01' },
    { t: 'path', d: 'M8 17h.01' },
    { t: 'path', d: 'M12 17h.01' },
    { t: 'path', d: 'M16 17h.01' },
  ],
  'warehouse': [
    { t: 'path', d: 'M18 21V10a1 1 0 0 0-1-1H7a1 1 0 0 0-1 1v11' },
    { t: 'path', d: 'M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V8a2 2 0 0 1 1.132-1.803l7.95-3.974a2 2 0 0 1 1.837 0l7.948 3.974A2 2 0 0 1 22 8z' },
    { t: 'path', d: 'M6 13h12' },
    { t: 'path', d: 'M6 17h12' },
  ],
  'truck': [
    { t: 'path', d: 'M14 18V6a2 2 0 0 0-2-2H4a2 2 0 0 0-2 2v11a1 1 0 0 0 1 1h2' },
    { t: 'path', d: 'M15 18H9' },
    { t: 'path', d: 'M19 18h2a1 1 0 0 0 1-1v-3.65a1 1 0 0 0-.22-.624l-3.48-4.35A1 1 0 0 0 17.52 8H14' },
    { t: 'circle', cx: 17, cy: 18, r: 2 },
    { t: 'circle', cx: 7, cy: 18, r: 2 },
  ],
  'settings': [
    { t: 'path', d: 'M9.671 4.136a2.34 2.34 0 0 1 4.659 0 2.34 2.34 0 0 0 3.319 1.915 2.34 2.34 0 0 1 2.33 4.033 2.34 2.34 0 0 0 0 3.831 2.34 2.34 0 0 1-2.33 4.033 2.34 2.34 0 0 0-3.319 1.915 2.34 2.34 0 0 1-4.659 0 2.34 2.34 0 0 0-3.32-1.915 2.34 2.34 0 0 1-2.33-4.033 2.34 2.34 0 0 0 0-3.831A2.34 2.34 0 0 1 6.35 6.051a2.34 2.34 0 0 0 3.319-1.915' },
    { t: 'circle', cx: 12, cy: 12, r: 3 },
  ],
  'file-text': [
    { t: 'path', d: 'M6 22a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h8a2.4 2.4 0 0 1 1.704.706l3.588 3.588A2.4 2.4 0 0 1 20 8v12a2 2 0 0 1-2 2z' },
    { t: 'path', d: 'M14 2v5a1 1 0 0 0 1 1h5' },
    { t: 'path', d: 'M10 9H8' },
    { t: 'path', d: 'M16 13H8' },
    { t: 'path', d: 'M16 17H8' },
  ],
  'folder-open': [
    { t: 'path', d: 'm6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2' },
  ],
  'circle-help': [
    { t: 'circle', cx: 12, cy: 12, r: 10 },
    { t: 'path', d: 'M9 9.5a3 2.5 0 016 0c0 2-2 2-3 3.5' },
    { t: 'path', d: 'M12 17h.01' },
  ],
  'layout-dashboard': [
    { t: 'rect', x: 3, y: 3, width: 7, height: 9, rx: 1 },
    { t: 'rect', x: 14, y: 3, width: 7, height: 5, rx: 1 },
    { t: 'rect', x: 14, y: 12, width: 7, height: 9, rx: 1 },
    { t: 'rect', x: 3, y: 16, width: 7, height: 5, rx: 1 },
  ],
};

/** Glyphs of the platform controls of the shell (bell, mode picker, user menu, panel collapse, dialogs). */
const PLATFORM_ICON_DATA: Record<string, readonly IconPrimitive[]> = {
  'bell': [
    { t: 'path', d: 'M10.268 21a2 2 0 0 0 3.464 0' },
    { t: 'path', d: 'M3.262 15.326A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.673C19.41 13.956 18 12.499 18 8A6 6 0 0 0 6 8c0 4.499-1.411 5.956-2.738 7.326' },
  ],
  'sun': [
    { t: 'circle', cx: 12, cy: 12, r: 4 },
    { t: 'path', d: 'M12 2v2' },
    { t: 'path', d: 'M12 20v2' },
    { t: 'path', d: 'm4.93 4.93 1.41 1.41' },
    { t: 'path', d: 'm17.66 17.66 1.41 1.41' },
    { t: 'path', d: 'M2 12h2' },
    { t: 'path', d: 'M20 12h2' },
    { t: 'path', d: 'm6.34 17.66-1.41 1.41' },
    { t: 'path', d: 'm19.07 4.93-1.41 1.41' },
  ],
  'moon': [
    { t: 'path', d: 'M20.985 12.486a9 9 0 1 1-9.473-9.472c.405-.022.617.46.402.803a6 6 0 0 0 8.268 8.268c.344-.215.825-.004.803.401' },
  ],
  'monitor': [
    { t: 'rect', x: 2, y: 3, width: 20, height: 14, rx: 2 },
    { t: 'line', x1: 8, y1: 21, x2: 16, y2: 21 },
    { t: 'line', x1: 12, y1: 17, x2: 12, y2: 21 },
  ],
  'user': [
    { t: 'path', d: 'M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2' },
    { t: 'circle', cx: 12, cy: 7, r: 4 },
  ],
  'log-out': [
    { t: 'path', d: 'm16 17 5-5-5-5' },
    { t: 'path', d: 'M21 12H9' },
    { t: 'path', d: 'M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4' },
  ],
  'chevron-down': [
    { t: 'path', d: 'm6 9 6 6 6-6' },
  ],
  'panel-left-close': [
    { t: 'rect', x: 3, y: 3, width: 18, height: 18, rx: 2 },
    { t: 'path', d: 'M9 3v18' },
    { t: 'path', d: 'm16 15-3-3 3-3' },
  ],
  'panel-left-open': [
    { t: 'rect', x: 3, y: 3, width: 18, height: 18, rx: 2 },
    { t: 'path', d: 'M9 3v18' },
    { t: 'path', d: 'm14 9 3 3-3 3' },
  ],
  'x': [
    { t: 'path', d: 'M18 6 6 18' },
    { t: 'path', d: 'm6 6 12 12' },
  ],
  'check': [
    { t: 'path', d: 'M20 6 9 17l-5-5' },
  ],
};

// END ICON DATA

/** Name to primitives for the schema vocabulary. A Map, so that a name such as `constructor` or `__proto__` finds nothing. */
export const NAV_ICONS: ReadonlyMap<string, readonly IconPrimitive[]> = new Map(Object.entries(NAV_ICON_DATA));

/** Name to primitives for the platform controls. These names are not part of the metadata vocabulary. */
export const PLATFORM_ICONS: ReadonlyMap<string, readonly IconPrimitive[]> = new Map(Object.entries(PLATFORM_ICON_DATA));

/** The text shown when a group has no usable icon and its label gives no usable first character. */
export const ICON_PLACEHOLDER = '\u2022';

/**
 * The fallback of a navigation group without a (known) icon: the first Unicode character (code point) of the label,
 * without trimming, filtering or changing case (design D6). A missing or empty label gives {@link ICON_PLACEHOLDER}.
 * The character is only ever rendered as text.
 */
export function iconFallbackChar(label: string | null | undefined): string {
  if (typeof label !== 'string') return ICON_PLACEHOLDER;
  return Array.from(label)[0] ?? ICON_PLACEHOLDER;
}

/**
 * Decorative icon, rendered from the fixed data table above (no HTML injection, no package, no runtime fetch).
 *
 * Selector `karu-icon`, standalone. Inputs (all optional, any value accepted):
 * - `name`: a navigation group's `icon` from metadata. A name outside the schema vocabulary, including a platform
 *   glyph name, a prototype key or a non-string, renders the fallback character instead; so does an absent name.
 * - `label`: the group's label text, source of the fallback character (see {@link iconFallbackChar}); absent or
 *   empty gives the placeholder.
 * - `control`: a platform glyph name (`bell`, `sun`, `moon`, `monitor`, `user`, `log-out`, `chevron-down`,
 *   `panel-left-close`, `panel-left-open`, `x`, `check`). Wins over `name` and `label`; an unknown value renders
 *   nothing (it is a programming error, never metadata).
 *
 * The output is always `aria-hidden`: the enclosing button or link carries the accessible name. Strokes use
 * `currentColor` and the size is `1em`, so colour and size come from the surrounding element.
 */
@Component({
  selector: 'karu-icon',
  host: { 'aria-hidden': 'true', style: 'display:inline-flex;align-items:center;justify-content:center;line-height:1' },
  template: `
    @if (shape(); as prims) {
      <svg
        viewBox="0 0 24 24"
        width="1em"
        height="1em"
        fill="none"
        stroke="currentColor"
        stroke-width="2"
        stroke-linecap="round"
        stroke-linejoin="round"
        aria-hidden="true"
        focusable="false"
        data-icon-glyph
      >
        @for (p of prims; track $index) {
          @switch (p.t) {
            @case ('path') {
              <svg:path [attr.d]="p.d" />
            }
            @case ('circle') {
              <svg:circle [attr.cx]="p.cx" [attr.cy]="p.cy" [attr.r]="p.r" />
            }
            @case ('rect') {
              <svg:rect [attr.x]="p.x" [attr.y]="p.y" [attr.width]="p.width" [attr.height]="p.height" [attr.rx]="p.rx" [attr.ry]="p.ry" />
            }
            @case ('line') {
              <svg:line [attr.x1]="p.x1" [attr.y1]="p.y1" [attr.x2]="p.x2" [attr.y2]="p.y2" />
            }
            @case ('polyline') {
              <svg:polyline [attr.points]="p.points" />
            }
          }
        }
      </svg>
    } @else if (!control()) {
      <span aria-hidden="true" data-icon-fallback>{{ fallback() }}</span>
    }
  `,
})
export class KaruIcon {
  /** Group icon name from metadata (`NavGroup.icon`); unknown or absent falls back to the label's first character. */
  readonly name = input<string | null | undefined>();
  /** Group label text, source of the fallback character. */
  readonly label = input<string | null | undefined>();
  /** Platform glyph name; takes precedence over `name`. */
  readonly control = input<string | null | undefined>();

  protected readonly shape = computed(() => {
    const control = this.control();
    if (control) return typeof control === 'string' ? (PLATFORM_ICONS.get(control) ?? null) : null;
    const name = this.name();
    return typeof name === 'string' ? (NAV_ICONS.get(name) ?? null) : null;
  });
  protected readonly fallback = computed(() => iconFallbackChar(this.label()));
}
