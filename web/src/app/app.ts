import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { IsActiveMatchOptions, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MetadataService, shortCommit } from './core/metadata';
import { NOTIFICATION_LABELS, NotificationsService, countText } from './core/notifications';
import { SessionService } from './core/session';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  host: { class: 'flex min-h-screen flex-col bg-canvas text-ink font-sans', '(document:keydown.escape)': 'menuOpen.set(false)' },
  template: `
    <header class="bg-primary-700 text-on-primary">
      <div class="flex items-center gap-2 px-4 py-3">
        <span class="text-lg font-semibold" data-testid="app-title">{{ meta()?.app?.label?.text ?? 'Karu' }}</span>
        @if (bellRoute(); as route) {
          <a
            [routerLink]="'/' + route"
            data-testid="notification-bell"
            [attr.aria-label]="bellLabel"
            class="relative ml-auto flex items-center rounded px-3 py-1.5 hover:bg-primary-600"
          >
            <span aria-hidden="true">🔔</span>
            @if (unread() > 0) {
              <span data-testid="notification-count" class="ml-1 rounded-full bg-danger px-1.5 text-xs font-semibold text-on-primary">{{ countLabel() }}</span>
            }
          </a>
        }
        @if (user(); as u) {
          <div class="relative" [class.ml-auto]="!bellRoute()" data-testid="user-control">
            <button
              type="button"
              data-testid="user-menu"
              aria-haspopup="menu"
              [attr.aria-expanded]="menuOpen()"
              class="flex items-center gap-1 rounded px-3 py-1.5 text-sm font-medium hover:bg-primary-600"
              (click)="menuOpen.set(!menuOpen())"
            >
              <span data-testid="user-name">{{ u.name }}</span>
              <span aria-hidden="true">▾</span>
            </button>
            @if (menuOpen()) {
              <div role="menu" data-testid="user-menu-list" class="absolute right-0 z-20 mt-1 w-64 rounded-card border border-line bg-surface py-1 text-ink shadow-lg">
                <p class="px-3 py-1 text-xs text-muted" data-testid="user-roles">{{ u.roles.join(', ') }}</p>
                @if (others().length) {
                  <p class="border-t border-line px-3 pt-2 pb-1 text-xs font-semibold tracking-wide text-muted uppercase">Switch user</p>
                  @for (o of others(); track o.name) {
                    <button type="button" role="menuitem" [attr.data-testid]="'switch-' + o.name" class="block w-full px-3 py-2 text-left text-sm hover:bg-primary-50" (click)="switchTo(o.name)">
                      {{ o.name }} <span class="text-xs text-muted">{{ o.roles.join(', ') }}</span>
                    </button>
                  }
                }
                <button type="button" role="menuitem" data-testid="sign-out" class="block w-full border-t border-line px-3 py-2 text-left text-sm hover:bg-primary-50" (click)="signOut()">Sign out</button>
              </div>
            }
          </div>
        }
      </div>
    </header>
    @if (needsSignIn()) {
      <main class="flex-1 p-3 md:p-6">
        <router-outlet />
      </main>
    } @else if (loadError(); as err) {
      <div role="alert" data-testid="load-error" class="m-4 rounded-card border border-danger bg-danger-soft p-4 text-danger">{{ err }}</div>
    } @else {
      <div class="flex-1 md:flex">
        <nav data-testid="nav" class="flex flex-col gap-1 border-b border-line bg-surface px-2 py-2 md:w-56 md:flex-none md:border-r md:border-b-0">
          @for (g of nav(); track g.label.key) {
            <div class="flex flex-wrap items-center gap-x-2 gap-y-1 md:flex-col md:items-stretch">
              <span class="px-3 pt-1 text-xs font-semibold tracking-wide text-muted uppercase" data-testid="nav-group">{{ g.label.text }}</span>
              @for (i of g.items; track i.page + '?' + (i.view ?? '')) {
                <a
                  [routerLink]="'/' + i.route"
                  [queryParams]="i.view ? { view: i.view } : null"
                  routerLinkActive="bg-primary-100 text-primary-700 font-semibold"
                  [routerLinkActiveOptions]="activeOptions"
                  ariaCurrentWhenActive="page"
                  [attr.data-view]="i.view ?? null"
                  class="rounded px-3 py-2 text-sm whitespace-nowrap hover:bg-primary-50"
                  >{{ i.label.text }}</a
                >
              }
            </div>
          }
        </nav>
        <main class="min-w-0 flex-1 p-3 md:p-6">
          <router-outlet />
        </main>
      </div>
    }
    <footer class="border-t border-line bg-surface px-4 py-2 text-xs text-muted">
      @if (meta(); as m) {
        <span data-testid="footer-commit" [attr.title]="m.modelCommit">model {{ stamp() }}</span>
      }
    </footer>
  `,
})
export class App {
  private md = inject(MetadataService);
  private session = inject(SessionService);
  protected user = this.session.user;
  protected needsSignIn = this.session.needsSignIn;
  protected menuOpen = signal(false);
  private notifications = inject(NotificationsService);
  protected unread = this.notifications.unread;
  protected countLabel = computed(() => countText(this.unread()));
  protected readonly bellLabel = NOTIFICATION_LABELS.bell.text;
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
  protected others = computed(() => this.session.identity() !== 'dev' ? [] : this.session.devUsers().filter((u) => u.name !== this.user()?.name));
  protected switchTo(name: string) {
    this.menuOpen.set(false);
    void this.session.switchTo(name);
  }
  protected signOut() {
    this.menuOpen.set(false);
    void this.session.signOut();
  }
  protected meta = this.md.meta;
  protected loadError = this.md.loadError;
  protected stamp = computed(() => shortCommit(this.meta()?.modelCommit));
  /**
   * An item is current on its route and below it (a product's detail keeps `Products` current), and only with exactly
   * its query parameters, so `Products` is not current while a view is shown (design D10).
   */
  protected readonly activeOptions: IsActiveMatchOptions = { paths: 'subset', queryParams: 'exact', matrixParams: 'ignored', fragment: 'ignored' };
  protected nav = computed(() => {
    const m = this.meta();
    if (!m) return [];
    return m.navigation.map((g) => ({
      ...g,
      items: g.items.map((i) => ({ ...i, route: m.pages.find((p) => p.name === i.page)?.route ?? '' })),
    }));
  });
}
