import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, signal, untracked } from '@angular/core';
import { IsActiveMatchOptions, NavigationCancel, NavigationEnd, NavigationError, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { KaruIcon } from './icons';
import { MetadataService, shortCommit } from './core/metadata';
import { NOTIFICATION_LABELS, NotificationsService, countText } from './core/notifications';
import { SessionService } from './core/session';
import { PANEL_ID, ShellState, focusPageHeading, trapTab } from './core/shell';
import { THEME_CHOICES, ThemeChoice, ThemeService } from './core/theme';

type MenuName = 'user' | 'theme';

const THEME_LABELS: Record<ThemeChoice, string> = { light: 'Light', dark: 'Dark', system: 'System' };
const THEME_ICONS: Record<ThemeChoice, string> = { light: 'sun', dark: 'moon', system: 'monitor' };

/**
 * The renderer shell (design D4/D5 of add-backoffice-shell): an activity bar with one button per navigation group and
 * the platform controls at the bottom, the selected group's panel (a column on desktop, a modal overlay below `md`),
 * a title row, the page and a status bar. Selection, collapse and overlay state live in {@link ShellState}.
 */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, KaruIcon],
  host: {
    class: 'renderer-shell flex min-h-screen',
    '(document:keydown)': 'onKey($event)',
    '(document:click)': 'onDocumentClick($event)',
  },
  template: `
    <div class="activity-bar sticky top-0 z-40 flex h-screen w-14 flex-none flex-col items-center py-2" data-testid="activity-bar" [attr.inert]="shell.modal() ? '' : null">
      @if (groups().length) {
        <nav aria-label="Navigation groups" class="flex min-h-0 flex-1 flex-col items-center gap-1 overflow-y-auto">
          @for (g of groups(); track g.label.key) {
            <button
              type="button"
              data-testid="activity-group"
              [attr.data-group-key]="g.label.key"
              [attr.aria-pressed]="g.label.key === selectedKey()"
              [attr.aria-expanded]="g.label.key === selectedKey() && panelVisible()"
              [attr.aria-controls]="panelId"
              [attr.title]="g.label.text"
              class="activity-item flex h-10 w-10 flex-none items-center justify-center"
              (click)="onGroup($event, g.label.key)"
            >
              <karu-icon [name]="g.icon" [label]="g.label.text" />
              <span class="sr-only" data-testid="nav-group">{{ g.label.text }}</span>
            </button>
          }
        </nav>
      } @else {
        <div class="flex-1"></div>
      }
      <div class="flex flex-none flex-col items-center gap-1">
        @if (bellRoute(); as route) {
          <a [routerLink]="'/' + route" data-testid="notification-bell" [attr.aria-label]="bellLabel" class="activity-item relative flex h-10 w-10 items-center justify-center">
            <karu-icon control="bell" />
            @if (unread() > 0) {
              <span data-testid="notification-count" class="count-badge absolute top-0 right-0">{{ countLabel() }}</span>
            }
          </a>
        }
        <div class="relative" data-menu-root>
          <button
            type="button"
            data-testid="theme-toggle"
            aria-haspopup="menu"
            aria-label="Colour mode"
            [attr.aria-expanded]="openMenu() === 'theme'"
            class="activity-item flex h-10 w-10 items-center justify-center"
            (click)="toggleMenu('theme')"
          >
            <karu-icon [control]="themeIcon()" />
          </button>
          @if (openMenu() === 'theme') {
            <div role="menu" aria-label="Colour mode" data-testid="theme-options" class="menu absolute bottom-0 left-full z-40 ml-2 w-44" (keydown)="onMenuKey($event)">
              @for (c of themeChoices; track c) {
                <button
                  type="button"
                  role="menuitemradio"
                  [attr.data-testid]="'theme-' + c"
                  [attr.aria-checked]="theme.choice() === c"
                  class="menu-item flex items-center gap-2"
                  (click)="pickTheme(c)"
                >
                  <karu-icon [control]="themeIcons[c]" />
                  {{ themeLabels[c] }}
                </button>
              }
            </div>
          }
        </div>
        @if (user(); as u) {
          <div class="relative" data-testid="user-control" data-menu-root>
            <button
              type="button"
              data-testid="user-menu"
              aria-haspopup="menu"
              aria-label="User menu"
              [attr.aria-expanded]="openMenu() === 'user'"
              class="activity-item flex h-10 w-10 items-center justify-center"
              (click)="toggleMenu('user')"
            >
              <karu-icon control="user" />
              <span class="sr-only" data-testid="user-name">{{ u.name }}</span>
            </button>
            @if (openMenu() === 'user') {
              <div role="menu" data-testid="user-menu-list" aria-label="User menu" class="menu absolute bottom-0 left-full z-40 ml-2 w-64" (keydown)="onMenuKey($event)">
                <p class="text-label px-3 py-1" data-testid="user-roles">{{ u.roles.join(', ') }}</p>
                @if (others().length) {
                  <p class="menu-heading px-3 pt-2 pb-1">Switch user</p>
                  @for (o of others(); track o.name) {
                    <button type="button" role="menuitem" [attr.data-testid]="'switch-' + o.name" class="menu-item" (click)="switchTo(o.name)">
                      {{ o.name }} <span class="text-label">{{ o.roles.join(', ') }}</span>
                    </button>
                  }
                }
                <button type="button" role="menuitem" data-testid="sign-out" class="menu-item" (click)="signOut()">Sign out</button>
              </div>
            }
          </div>
        }
      </div>
    </div>
    @if (showNav()) {
      @if (shell.modal()) {
        <div class="scrim fixed inset-y-0 right-0 left-14 z-20" data-testid="sidebar-backdrop" aria-hidden="true" (click)="closeOverlay(true)"></div>
      }
      <aside
        id="sidebar-panel"
        data-testid="sidebar-panel"
        class="panel fixed inset-y-0 left-14 z-30 flex w-64 flex-col md:sticky md:top-0 md:bottom-auto md:left-auto md:z-auto md:h-screen md:w-56 md:flex-none md:self-start"
        [hidden]="!panelVisible()"
        [attr.role]="shell.modal() ? 'dialog' : null"
        [attr.aria-modal]="shell.modal() ? 'true' : null"
        [attr.aria-label]="shell.modal() ? (selected()?.label?.text ?? null) : null"
        (keydown)="onPanelKey($event)"
      >
        <div class="flex items-center justify-between gap-2 px-3 py-3">
          <p id="sidebar-title" data-testid="sidebar-title" class="nav-heading">{{ selected()?.label?.text }}</p>
          <button type="button" data-testid="sidebar-collapse" aria-label="Collapse sidebar" class="btn btn-ghost btn-icon btn-sm" (click)="collapse()">
            <karu-icon control="panel-left-close" />
          </button>
        </div>
        <nav data-testid="nav" aria-labelledby="sidebar-title" class="flex min-h-0 flex-1 flex-col gap-1 overflow-y-auto px-2 pb-2">
          @for (i of items(); track i.page + '?' + (i.view ?? '')) {
            <a
              [routerLink]="'/' + i.route"
              [queryParams]="i.view ? { view: i.view } : null"
              routerLinkActive="nav-item-active"
              [routerLinkActiveOptions]="activeOptions"
              ariaCurrentWhenActive="page"
              [attr.data-view]="i.view ?? null"
              class="nav-item"
              (click)="onItem()"
              >{{ i.label.text }}</a
            >
          }
        </nav>
      </aside>
    }
    <div class="flex min-w-0 flex-1 flex-col" [attr.inert]="shell.modal() ? '' : null">
      <header class="title-row flex items-center gap-2 px-4 py-2">
        <span class="text-medium" data-testid="app-title">{{ meta()?.app?.label?.text ?? 'Karu' }}</span>
        <span class="text-subtle" aria-hidden="true">/</span>
        <span class="text-strong" data-testid="shell-page-title">{{ pageTitle() }}</span>
      </header>
      @if (needsSignIn()) {
        <main class="min-w-0 flex-1 p-3 md:p-6">
          <router-outlet />
        </main>
      } @else if (loadError(); as err) {
        <div role="alert" data-testid="load-error" class="alert-error m-4 flex-1">{{ err }}</div>
      } @else {
        <main class="min-w-0 flex-1 p-3 md:p-6">
          <router-outlet />
        </main>
      }
      <footer class="status-bar flex flex-wrap items-center gap-x-4 px-4 py-2">
        @if (meta(); as m) {
          <span data-testid="footer-commit" [attr.title]="m.modelCommit">model {{ stamp() }}</span>
        }
        @if (user(); as u) {
          <span data-testid="status-roles" title="Roles">{{ u.roles.join(', ') }}</span>
        }
      </footer>
    </div>
  `,
})
export class App {
  private md = inject(MetadataService);
  private session = inject(SessionService);
  private router = inject(Router);
  private injector = inject(Injector);
  private host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected shell = inject(ShellState);
  protected theme = inject(ThemeService);
  protected user = this.session.user;
  protected needsSignIn = this.session.needsSignIn;
  protected openMenu = signal<MenuName | null>(null);
  private notifications = inject(NotificationsService);
  protected unread = this.notifications.unread;
  protected countLabel = computed(() => countText(this.unread()));
  protected readonly bellLabel = NOTIFICATION_LABELS.bell.text;
  protected readonly panelId = PANEL_ID;
  protected readonly themeChoices = THEME_CHOICES;
  protected readonly themeLabels = THEME_LABELS;
  protected readonly themeIcons = THEME_ICONS;
  protected themeIcon = computed(() => THEME_ICONS[this.theme.choice()]);
  /** The notifications page route when the bell shows: a signed-in user, the metadata block and no 401 so far. */
  protected bellRoute = computed(() => {
    const m = this.md.meta();
    const n = m?.notifications;
    if (!m || !n || !this.session.user() || !this.notifications.available()) return null;
    return m.pages.find((p) => p.name === n.page)?.route ?? null;
  });
  private readonly startBell = effect(() => {
    const n = this.md.meta()?.notifications;
    if (n && this.session.user()) untracked(() => this.notifications.start(n));
  });
  /** The dev users the switch offers: everyone but the signed-in user. */
  protected others = computed(() => (this.session.identity() !== 'dev' ? [] : this.session.devUsers().filter((u) => u.name !== this.user()?.name)));
  protected meta = this.md.meta;
  protected loadError = this.md.loadError;
  protected stamp = computed(() => shortCommit(this.meta()?.modelCommit));
  protected groups = this.shell.groups;
  protected selectedKey = this.shell.selectedKey;
  protected selected = this.shell.selected;
  protected panelVisible = this.shell.panelVisible;
  /** The metadata is loaded and shown: the panel exists (hidden when collapsed or without groups). */
  protected showNav = computed(() => !!this.meta() && !this.needsSignIn() && !this.loadError());
  /** The actual server title of the current page; never inferred from the selected group or the URL. */
  protected pageTitle = computed(() => this.shell.route().title);
  /**
   * An item is current on its route and below it (a product's detail keeps `Products` current), and only with exactly
   * its query parameters, so `Products` is not current while a view is shown (design D10).
   */
  protected readonly activeOptions: IsActiveMatchOptions = { paths: 'subset', queryParams: 'exact', matrixParams: 'ignored', fragment: 'ignored' };
  /** The selected group's links with their routes: the only page links in the document. */
  protected items = computed(() => {
    const m = this.meta();
    const g = this.selected();
    if (!m || !g) return [];
    return g.items.map((i) => ({ ...i, route: m.pages.find((p) => p.name === i.page)?.route ?? '' }));
  });

  /** The activity button that opened the phone overlay; focus returns to it on dismissal. */
  private invoker: HTMLElement | null = null;
  private headingUntil = 0;

  constructor() {
    this.router.events.subscribe((e) => {
      // Navigation that did not come from a sidebar link (browser back/forward, a programmatic redirect) while the
      // phone overlay is open: the overlay closes and the new page's heading takes focus (D4/D5). Sidebar links have
      // already closed it in onItem.
      if (e instanceof NavigationEnd && this.shell.modal()) {
        this.shell.closeOverlay();
        this.invoker = null;
        this.headingUntil = 0;
        void focusPageHeading(this.mainElement());
        return;
      }
      if ((e instanceof NavigationEnd || e instanceof NavigationCancel || e instanceof NavigationError) && performance.now() < this.headingUntil) {
        this.headingUntil = 0;
        void focusPageHeading(this.mainElement());
      }
    });
  }

  private mainElement(): HTMLElement | null {
    return this.host.nativeElement.querySelector('main');
  }
  private query<T extends HTMLElement>(selector: string): T | null {
    return this.host.nativeElement.querySelector<T>(selector);
  }
  private panelElement(): HTMLElement | null {
    return this.query('[data-testid="sidebar-panel"]');
  }

  protected toggleMenu(name: MenuName) {
    this.openMenu.update((m) => (m === name ? null : name));
    if (this.openMenu()) afterNextRender(() => this.query<HTMLElement>('[role="menu"] [role^="menuitem"]')?.focus(), { injector: this.injector });
  }
  private closeMenu(restoreFocus: boolean) {
    const name = this.openMenu();
    if (!name) return;
    this.openMenu.set(null);
    if (restoreFocus) this.query<HTMLElement>(name === 'user' ? '[data-testid="user-menu"]' : '[data-testid="theme-toggle"]')?.focus();
  }
  protected pickTheme(c: ThemeChoice) {
    this.theme.select(c);
    this.closeMenu(true);
  }
  protected switchTo(name: string) {
    this.openMenu.set(null);
    void this.session.switchTo(name);
  }
  protected signOut() {
    this.openMenu.set(null);
    void this.session.signOut();
  }

  /** Arrow keys, Home and End move between the items of an open menu; Tab leaves it and closes it. */
  protected onMenuKey(e: KeyboardEvent) {
    const items = Array.from((e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>('[role^="menuitem"]'));
    const at = items.indexOf(document.activeElement as HTMLElement);
    const go = (i: number) => {
      e.preventDefault();
      items[(i + items.length) % items.length]?.focus();
    };
    if (e.key === 'ArrowDown') go(at + 1);
    else if (e.key === 'ArrowUp') go(at < 0 ? -1 : at - 1);
    else if (e.key === 'Home') go(0);
    else if (e.key === 'End') go(-1);
    else if (e.key === 'Tab') this.openMenu.set(null);
  }

  protected onKey(e: KeyboardEvent) {
    if (e.key === 'Escape') {
      // One thing at a time: an open menu closes alone; the overlay only when no menu is open.
      if (this.openMenu()) this.closeMenu(true);
      else if (this.shell.modal()) this.closeOverlay(true);
    } else if (e.key === 'Tab' && this.shell.modal()) {
      const panel = this.panelElement();
      // Inside the panel its own handler wraps; focus that strayed outside (the body) comes back in.
      if (panel && !panel.contains(e.target as Node)) trapTab(e, panel);
    }
  }
  protected onDocumentClick(e: MouseEvent) {
    if (this.openMenu() && !(e.target as Element | null)?.closest('[data-menu-root]')) this.openMenu.set(null);
  }
  protected onPanelKey(e: KeyboardEvent) {
    const panel = this.panelElement();
    if (panel && this.shell.modal()) trapTab(e, panel);
  }

  protected onGroup(e: Event, key: string) {
    const button = e.currentTarget as HTMLElement;
    this.openMenu.set(null);
    const open = this.shell.activate(key);
    if (this.shell.modal() && open) {
      this.invoker = button;
      afterNextRender(
        () => {
          const panel = this.panelElement();
          (panel?.querySelector<HTMLElement>('a[aria-current="page"], nav a') ?? panel?.querySelector<HTMLElement>('[data-testid="sidebar-collapse"]'))?.focus();
        },
        { injector: this.injector },
      );
    } else {
      this.invoker = null;
    }
  }
  /** Closes the phone overlay; `restore` returns focus to the activity button that opened it. */
  protected closeOverlay(restore: boolean) {
    const wasModal = this.shell.modal();
    this.shell.closeOverlay();
    if (wasModal && restore) {
      const invoker = this.invoker;
      this.invoker = null;
      afterNextRender(() => (invoker?.isConnected ? invoker : this.query<HTMLElement>('[data-testid="activity-group"][aria-pressed="true"]'))?.focus(), { injector: this.injector });
    }
  }
  protected collapse() {
    if (this.shell.modal()) this.closeOverlay(true);
    else this.shell.collapse();
  }
  /** A page link was chosen: on a phone the overlay closes (even for the current route) and the page heading takes focus. */
  protected onItem() {
    if (!this.shell.modal()) return;
    this.shell.closeOverlay();
    this.invoker = null;
    this.headingUntil = performance.now() + 2000;
    setTimeout(() => {
      if (performance.now() < this.headingUntil && !this.router.currentNavigation()) {
        this.headingUntil = 0;
        void focusPageHeading(this.mainElement());
      }
    }, 0);
  }
}
