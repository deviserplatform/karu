import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { MetadataService, PageMeta } from '../core/metadata';
import { FieldsForm, FormFields, applyServerErrors, buildForm, formValue, sectionsOf, updatePayload } from './form-fields';

type Rec = { id: number } & Record<string, unknown>;
type State = 'loading' | 'ready' | 'notFound' | 'failed';

/**
 * Detail page (design D10): GET <dataEndpoint>/<id>, edit in the page's sections, PUT every field.
 * 200 shows the stored values and "Saved"; 422 places errors on fields; 404 shows not found and a link to `listPage`.
 */
@Component({
  selector: 'karu-detail-template',
  imports: [ReactiveFormsModule, RouterLink, FormFields],
  template: `
    @let p = page();
    @let fg = form();
    <div data-testid="detail-page">
      <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>

      @if (formErrors().length) {
        <ul role="alert" data-testid="form-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
          @for (e of formErrors(); track $index) {
            <li>{{ e }}</li>
          }
        </ul>
      }

      @switch (state()) {
        @case ('loading') {
          <p class="mt-4 text-sm text-muted" data-testid="detail-loading">Loading…</p>
        }
        @case ('notFound') {
          <div role="alert" data-testid="not-found" class="mt-4 rounded-card border border-line bg-surface p-4">
            <p>{{ p.title.text }} {{ id() }} was not found.</p>
            @if (listRoute(); as l) {
              <a [routerLink]="'/' + l.route" data-testid="back-to-list" class="mt-2 inline-block font-medium text-link underline">Back to {{ l.title }}</a>
            }
          </div>
        }
        @case ('ready') {
          @if (saved()) {
            <p role="status" data-testid="saved" class="mt-3 rounded-card border border-primary-500 bg-primary-50 p-3 text-sm text-primary-700">Saved</p>
          }
          <form [formGroup]="fg" (ngSubmit)="save()" novalidate class="mt-4 flex flex-col gap-4">
            <karu-form-fields [sections]="sections()" [form]="fg" [submitted]="submitted()" />

            <div class="flex flex-wrap gap-2" data-testid="form-actions">
              <button type="submit" data-testid="save" [disabled]="saving()" class="rounded bg-primary-600 px-4 py-2 font-medium text-on-primary hover:bg-primary-700 disabled:opacity-60">Save</button>
              <button type="button" data-testid="cancel" class="rounded border border-primary-600 px-4 py-2 font-medium text-primary-700 hover:bg-primary-50" (click)="back()">Back to list</button>
            </div>
          </form>
        }
      }
    </div>
  `,
})
export class DetailTemplate {
  private http = inject(HttpClient);
  private router = inject(Router);
  private md = inject(MetadataService);

  readonly page = input.required<PageMeta>();
  /** The route's `:id` (component input binding). */
  readonly id = input<string>('');

  protected state = signal<State>('loading');
  protected saved = signal(false);
  protected saving = signal(false);
  protected submitted = signal(false);
  protected formErrors = signal<string[]>([]);
  protected sections = computed(() => sectionsOf(this.page()));
  protected listRoute = computed(() => {
    const p = this.page();
    const list = (p.listPage ? this.md.page(p.listPage) : undefined) ?? this.md.meta()?.pages.find((x) => x.template === 'list' && x.entity === p.entity);
    return list ? { route: list.route, title: list.title.text } : null;
  });

  /** Built once from the page: the page input is fixed per instance; a new id only reloads the values. */
  protected form = (() => {
    let built: FieldsForm | null = null;
    return () => (built ??= this.build());
  })();

  private loading?: Subscription;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    inject(DestroyRef).onDestroy(() => this.loading?.unsubscribe());
  }

  private build() {
    const fg = buildForm(this.page().fields ?? []);
    fg.valueChanges.subscribe(() => {
      this.formErrors.set([]);
      this.saved.set(false);
    });
    return fg;
  }

  private url = (id: string) => `${this.page().dataEndpoint}/${encodeURIComponent(id)}`;

  private load(id: string) {
    this.loading?.unsubscribe();
    this.state.set('loading');
    this.saved.set(false);
    this.submitted.set(false);
    this.formErrors.set([]);
    this.loading = this.http.get<Rec>(this.url(id)).subscribe({
      next: (r) => {
        this.show(r);
        this.state.set('ready');
      },
      error: (e: HttpErrorResponse) => {
        if (e.status === 404) this.state.set('notFound');
        else {
          this.state.set('failed');
          this.formErrors.set((e.error?.errors ?? [{ message: e.message }]).map((x: { message: string }) => x.message));
        }
      },
    });
  }

  /** Puts a stored record into the form, pristine and untouched. */
  private show(r: Rec) {
    const fg = this.form();
    fg.reset(formValue(this.page().fields ?? [], r));
    this.formErrors.set([]);
  }

  protected save() {
    const fg = this.form();
    this.submitted.set(true);
    this.formErrors.set([]);
    this.saved.set(false);
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    this.saving.set(true);
    this.http.put<Rec>(this.url(this.id()), updatePayload(this.page().fields ?? [], fg)).subscribe({
      next: (r) => {
        this.saving.set(false);
        this.show(r);
        this.submitted.set(false);
        this.saved.set(true);
      },
      error: (e: HttpErrorResponse) => {
        this.saving.set(false);
        if (e.status === 404) this.state.set('notFound');
        else this.formErrors.set(applyServerErrors(fg, e.error?.errors ?? [{ field: null, message: e.message }]));
      },
    });
  }

  protected back() {
    this.router.navigateByUrl('/' + (this.listRoute()?.route ?? this.md.meta()?.startRoute ?? ''));
  }
}
