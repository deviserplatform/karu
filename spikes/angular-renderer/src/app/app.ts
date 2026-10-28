import { Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MetadataService, SessionService } from './core/metadata';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  host: { class: 'block min-h-screen bg-canvas text-ink font-sans' },
  template: `
    <header class="bg-primary-700 text-on-primary">
      <div class="flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3">
        <span class="text-lg font-semibold" data-testid="app-title">{{ s.t(meta()?.app?.title) }}</span>
        <div class="ml-auto flex flex-wrap items-center gap-2 text-sm">
          <label class="flex items-center gap-1">
            <span class="hidden sm:inline">Role</span>
            <select data-testid="role" class="rounded bg-primary-600 px-2 py-1" [value]="s.role()" (change)="s.role.set($any($event.target).value)">
              <option>Sales</option>
              <option>Manager</option>
            </select>
          </label>
          <label class="flex items-center gap-1">
            <span class="hidden sm:inline">Theme</span>
            <select data-testid="theme" class="rounded bg-primary-600 px-2 py-1" (change)="s.theme.set($any($event.target).value)">
              @for (t of s.themes(); track t) {
                <option [value]="t" [selected]="t === s.theme()">{{ t }}</option>
              }
            </select>
          </label>
          <label class="flex items-center gap-1">
            <span class="hidden sm:inline">Language</span>
            <select data-testid="lang" class="rounded bg-primary-600 px-2 py-1" [value]="s.lang()" (change)="s.lang.set($any($event.target).value)">
              <option value="en">en</option>
              <option value="de">de</option>
            </select>
          </label>
        </div>
      </div>
    </header>
    <div class="md:flex">
      <nav data-testid="nav" class="flex gap-1 overflow-x-auto border-b border-line bg-surface px-2 py-2 md:min-h-[calc(100vh-3.5rem)] md:w-56 md:flex-none md:flex-col md:border-r md:border-b-0">
        @for (n of nav(); track n.page) {
          <a
            [routerLink]="'/' + n.route"
            routerLinkActive="bg-primary-100 text-primary-700 font-semibold"
            class="whitespace-nowrap rounded px-3 py-2 text-sm hover:bg-primary-50"
            >{{ s.t(n.label) }}</a
          >
        }
      </nav>
      <main class="min-w-0 flex-1 p-3 md:p-6">
        <router-outlet />
      </main>
    </div>
  `,
})
export class App {
  protected s = inject(SessionService);
  private md = inject(MetadataService);
  protected meta = this.md.meta;
  protected nav = computed(() => {
    const m = this.meta();
    if (!m) return [];
    return m.navigation.map((n) => ({ ...n, route: m.pages[n.page]?.route ?? '' }));
  });
}
