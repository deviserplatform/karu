import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { ActivatedRouteSnapshot, NavigationEnd, Router } from '@angular/router';
import { AppMeta, MetadataService, NavGroup, PageMeta } from './metadata';
import { storageGet, storageSet } from './theme';

/** localStorage key of the desktop panel preference: `true` collapsed, anything else open (design D4). */
export const COLLAPSE_KEY = 'karu.sidebar.collapsed';
/** Tailwind's `md` breakpoint: from here the panel is a column beside the page, below it an overlay. */
export const DESKTOP_QUERY = '(min-width: 48rem)';
/** The id the group buttons control. */
export const PANEL_ID = 'sidebar-panel';

/** What the shell needs to know about the current route. */
export interface RouteInfo {
  /** The route's PageMeta (route data `page`, set by `buildRoutes`); null for the sign-in, unknown and empty routes. */
  page: PageMeta | null;
  /** The `view` query parameter, or null. */
  view: string | null;
  /** The title to show: the page's server title, else the route's own title (e.g. `Sign in`), else empty. */
  title: string;
}

const NO_ROUTE: RouteInfo = { page: null, view: null, title: '' };

/** The deepest activated route's page, view and title. */
export function readRoute(router: Router): RouteInfo {
  let snap: ActivatedRouteSnapshot | null = router.routerState.snapshot.root;
  while (snap?.firstChild) snap = snap.firstChild;
  if (!snap) return NO_ROUTE;
  const page = (snap.data['page'] as PageMeta | null | undefined) ?? null;
  const view = snap.queryParamMap.get('view');
  const routeTitle = typeof snap.title === 'string' ? snap.title : '';
  return { page, view, title: page?.title?.text ?? routeTitle };
}

/** The key of the first group holding an item of `pageName`, preferring the item for `view`, then the plain item. */
function itemGroup(groups: NavGroup[], pageName: string, view: string | null): string | null {
  let plain: string | null = null;
  let any: string | null = null;
  for (const g of groups) {
    for (const i of g.items) {
      if (i.page !== pageName) continue;
      if (view && i.view === view) return g.label.key;
      if (!i.view && plain === null) plain = g.label.key;
      if (any === null) any = g.label.key;
    }
  }
  return plain ?? any;
}

/**
 * The group a page belongs to, from metadata relations only (never URL text): a page listed in navigation (the item
 * for its `view` first), else its list page (detail), else a page whose `detailPage` or action opens it (create,
 * detail), else a list page of its entity. `null` for pages no group leads to, such as the notifications page.
 */
export function resolveGroupKey(meta: AppMeta | null, page: PageMeta | null, view: string | null): string | null {
  if (!meta || !page) return null;
  const groups = meta.navigation;
  const own = itemGroup(groups, page.name, view);
  if (own) return own;
  const candidates: string[] = [];
  if (page.listPage) candidates.push(page.listPage);
  for (const q of meta.pages) {
    if (q.name === page.name) continue;
    if (q.detailPage === page.name || q.actions?.some((a) => a.page === page.name)) candidates.push(q.name);
  }
  if (page.entity) for (const q of meta.pages) if (q.template === 'list' && q.entity === page.entity) candidates.push(q.name);
  for (const name of candidates) {
    const k = itemGroup(groups, name, null);
    if (k) return k;
  }
  return null;
}

/**
 * Selection, collapse and responsive panel state of the shell (design D4).
 * - Selection is a group's stable `label.key`. A navigation to a page with a group selects it; otherwise the choice
 *   stays while its group exists; otherwise the route's group or the first.
 * - Desktop collapse is persisted (guarded storage); the mobile overlay is transient, starts closed and never writes.
 */
@Injectable({ providedIn: 'root' })
export class ShellState {
  private readonly md = inject(MetadataService);
  private readonly router = inject(Router);

  readonly route = signal<RouteInfo>(readRoute(this.router));
  private readonly chosen = signal<string | null>(null);
  readonly desktop = signal(true);
  /** The desktop preference. Mobile ignores it. */
  readonly collapsed = signal(storageGet(COLLAPSE_KEY) === 'true');
  readonly mobileOpen = signal(false);

  readonly groups = computed(() => this.md.meta()?.navigation ?? []);
  private readonly routeKey = computed(() => resolveGroupKey(this.md.meta(), this.route().page, this.route().view));
  /** The selected group's key; null when there are no groups. */
  readonly selectedKey = computed(() => {
    const keys = this.groups().map((g) => g.label.key);
    const chosen = this.chosen();
    if (chosen !== null && keys.includes(chosen)) return chosen;
    const fromRoute = this.routeKey();
    if (fromRoute !== null && keys.includes(fromRoute)) return fromRoute;
    return keys[0] ?? null;
  });
  readonly selected = computed(() => this.groups().find((g) => g.label.key === this.selectedKey()) ?? null);
  /** Whether the panel (the selected group's links) is showing. */
  readonly panelVisible = computed(() => this.selected() !== null && (this.desktop() ? !this.collapsed() : this.mobileOpen()));
  /** The phone overlay is open: a modal. */
  readonly modal = computed(() => !this.desktop() && this.panelVisible());

  private query: MediaQueryList | null = null;
  private readonly onMedia = (e: MediaQueryListEvent) => this.setDesktop(e.matches);

  constructor() {
    try {
      this.query = window.matchMedia(DESKTOP_QUERY);
      this.desktop.set(this.query.matches);
      this.query.addEventListener('change', this.onMedia);
    } catch {
      this.query = null;
    }
    this.followRoute();
    const sub = this.router.events.subscribe((e) => {
      if (e instanceof NavigationEnd) this.followRoute();
    });
    inject(DestroyRef).onDestroy(() => {
      sub.unsubscribe();
      this.query?.removeEventListener('change', this.onMedia);
      this.query = null;
    });
  }

  private followRoute(): void {
    const info = readRoute(this.router);
    this.route.set(info);
    const key = resolveGroupKey(this.md.meta(), info.page, info.view);
    if (key !== null) this.chosen.set(key);
  }

  private setDesktop(desktop: boolean): void {
    this.desktop.set(desktop);
    this.mobileOpen.set(false);
  }

  private persist(collapsed: boolean): void {
    this.collapsed.set(collapsed);
    storageSet(COLLAPSE_KEY, String(collapsed));
  }

  /**
   * A click on a group's activity button: a different group is selected and its panel opens without navigating; the
   * selected group's button toggles the panel. Returns whether the panel is open afterwards.
   */
  activate(key: string): boolean {
    if (key === this.selectedKey()) {
      if (this.desktop()) this.persist(!this.collapsed());
      else this.mobileOpen.update((o) => !o);
    } else {
      this.chosen.set(key);
      if (this.desktop()) this.persist(false);
      else this.mobileOpen.set(true);
    }
    return this.panelVisible();
  }

  /** The panel's collapse button: persists on desktop, closes the overlay on a phone. */
  collapse(): void {
    if (this.desktop()) this.persist(true);
    else this.mobileOpen.set(false);
  }

  /** Closes the phone overlay (Escape, backdrop, navigation). Never touches the desktop preference. */
  closeOverlay(): void {
    this.mobileOpen.set(false);
  }
}

const FOCUSABLE = 'a[href], button, input, select, textarea, [tabindex]:not([tabindex="-1"])';

/** The tabbable, visible, enabled descendants of `container` in document order. */
export function tabbables(container: HTMLElement): HTMLElement[] {
  return Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE)).filter(
    (el) => !el.hasAttribute('disabled') && el.tabIndex >= 0 && el.getClientRects().length > 0,
  );
}

/** Wraps Tab and Shift+Tab inside `container` (the modal phone overlay); other keys are left alone. */
export function trapTab(event: KeyboardEvent, container: HTMLElement): void {
  if (event.key !== 'Tab') return;
  const items = tabbables(container);
  if (items.length === 0) {
    event.preventDefault();
    return;
  }
  const first = items[0];
  const last = items[items.length - 1];
  const active = document.activeElement;
  if (!container.contains(active)) {
    event.preventDefault();
    (event.shiftKey ? last : first).focus();
  } else if (event.shiftKey && active === first) {
    event.preventDefault();
    last.focus();
  } else if (!event.shiftKey && active === last) {
    event.preventDefault();
    first.focus();
  }
}

/**
 * Moves focus to the page's heading (`page-title`, else the first h1 of the main region, else the region itself).
 * Retries for a few frames: the heading may render late, and the page is still `inert` until the overlay's closing
 * has been rendered, which makes focus() a no-op.
 */
export function focusPageHeading(main: HTMLElement | null, frames = 30): Promise<void> {
  return new Promise((resolve) => {
    const attempt = (left: number) => {
      const heading = main?.querySelector<HTMLElement>('[data-testid="page-title"], h1') ?? null;
      const target = heading ?? (left <= 0 ? main : null);
      if (target) {
        if (!target.hasAttribute('tabindex')) target.setAttribute('tabindex', '-1');
        target.focus();
        if (document.activeElement === target) return resolve();
      }
      if (left > 0) requestAnimationFrame(() => attempt(left - 1));
      else resolve();
    };
    attempt(frames);
  });
}
