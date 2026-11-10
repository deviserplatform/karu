import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { MetadataService, PageMeta } from '../core/metadata';
import { ChildGrid, addChildControls, childArray, childPayload, splitCollectionErrors } from './child-grid';
import { FieldsForm, FormFields, applyServerErrors, buildForm, createPayload, sectionsOf } from './form-fields';

/** Create form: the page's sections, POST to the data endpoint, back to the list on success. */
@Component({
  selector: 'karu-form-template',
  imports: [ReactiveFormsModule, FormFields, ChildGrid],
  template: `
    @let p = page();
    @let fg = form();
    <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>

    @if (formErrors().length) {
      <ul role="alert" data-testid="form-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
        @for (e of formErrors(); track $index) {
          <li>{{ e }}</li>
        }
      </ul>
    }

    <form [formGroup]="fg" (ngSubmit)="save()" novalidate class="mt-4 flex flex-col gap-4">
      <karu-form-fields [sections]="sections()" [form]="fg" [submitted]="submitted()" />
      @for (c of children(); track c.name) {
        <karu-child-grid [collection]="c" [array]="arrayOf(c.name)" [record]="record()" [submitted]="submitted()" [errors]="collectionErrors()[c.name] ?? []" />
      }

      <div class="flex flex-wrap gap-2" data-testid="form-actions">
        <button type="submit" data-testid="save" class="rounded bg-primary-600 px-4 py-2 font-medium text-on-primary hover:bg-primary-700">Save</button>
        <button type="button" data-testid="cancel" class="rounded border border-primary-600 px-4 py-2 font-medium text-primary-700 hover:bg-primary-50" (click)="back()">Cancel</button>
      </div>
    </form>
  `,
})
export class FormTemplate {
  private http = inject(HttpClient);
  private router = inject(Router);
  private md = inject(MetadataService);

  readonly page = input.required<PageMeta>();

  protected submitted = signal(false);
  protected formErrors = signal<string[]>([]);
  protected sections = computed(() => sectionsOf(this.page()));
  protected children = computed(() => this.page().children ?? []);
  protected record = signal(null);
  protected collectionErrors = signal<Record<string, string[]>>({});
  protected arrayOf = (name: string) => childArray(this.form(), name);

  /** Built once from the page: route reuse is off for different pages, and the page input is fixed per instance. */
  protected form = (() => {
    let built: FieldsForm | null = null;
    return () => (built ??= this.build());
  })();

  private build() {
    const fg = buildForm(this.page().fields ?? []);
    addChildControls(fg, this.page().children ?? []);
    fg.valueChanges.subscribe(() => {
      this.formErrors.set([]);
      this.collectionErrors.set({});
    });
    return fg;
  }

  protected save() {
    const fg = this.form();
    this.submitted.set(true);
    this.formErrors.set([]);
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    this.http.post(this.page().dataEndpoint, { ...createPayload(this.page().fields ?? [], fg), ...childPayload(this.children(), fg) }).subscribe({
      next: () => this.back(),
      error: (e: HttpErrorResponse) => {
        const { byCollection, rest } = splitCollectionErrors(this.children(), e.error?.errors ?? [{ field: null, message: e.message }]);
        this.collectionErrors.set(byCollection);
        this.formErrors.set(applyServerErrors(fg, rest));
      },
    });
  }

  protected back() {
    const entity = this.page().entity;
    const list = entity ? this.md.meta()?.pages.find((p) => p.template === 'list' && p.entity === entity) : undefined;
    this.router.navigateByUrl('/' + (list?.route ?? this.md.meta()?.startRoute ?? ''));
  }
}
