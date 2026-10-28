import { Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MetadataService, shortCommit } from './core/metadata';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  host: { class: 'flex min-h-screen flex-col bg-canvas text-ink font-sans' },
  template: `
    <header class="bg-primary-700 text-on-primary">
      <div class="px-4 py-3">
        <span class="text-lg font-semibold" data-testid="app-title">{{ meta()?.app?.label?.text ?? 'Karu' }}</span>
      </div>
    </header>
    @if (loadError(); as err) {
      <div role="alert" data-testid="load-error" class="m-4 rounded-card border border-danger bg-danger-soft p-4 text-danger">{{ err }}</div>
    } @else {
      <div class="flex-1 md:flex">
        <nav data-testid="nav" class="flex flex-col gap-1 border-b border-line bg-surface px-2 py-2 md:w-56 md:flex-none md:border-r md:border-b-0">
          @for (g of nav(); track g.label.key) {
            <div class="flex flex-wrap items-center gap-x-2 gap-y-1 md:flex-col md:items-stretch">
              <span class="px-3 pt-1 text-xs font-semibold tracking-wide text-muted uppercase" data-testid="nav-group">{{ g.label.text }}</span>
              @for (i of g.items; track i.page) {
                <a
                  [routerLink]="'/' + i.route"
                  routerLinkActive="bg-primary-100 text-primary-700 font-semibold"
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
  protected meta = this.md.meta;
  protected loadError = this.md.loadError;
  protected stamp = computed(() => shortCommit(this.meta()?.modelCommit));
  protected nav = computed(() => {
    const m = this.meta();
    if (!m) return [];
    return m.navigation.map((g) => ({
      ...g,
      items: g.items.map((i) => ({ ...i, route: m.pages.find((p) => p.name === i.page)?.route ?? '' })),
    }));
  });
}
