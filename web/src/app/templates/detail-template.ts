import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { FieldError, FieldMeta, MetadataService, PageMeta, RecordBase, isReadOnlyRecord } from '../core/metadata';
import { ChildGrid, addChildControls, childArray, childPayload, isCollectionReadOnly, loadChildRows, splitCollectionErrors } from './child-grid';
import { FieldsForm, FormFields, applyServerErrors, buildForm, formValue, sectionsOf, setEditable, updatePayload } from './form-fields';
import { ActionOutcome, RecordActions } from './record-actions';
import { RecordApprovals } from './record-approvals';
import { StateProgress } from './state-progress';

type Rec = RecordBase & Record<string, unknown>;
type State = 'loading' | 'ready' | 'notFound' | 'failed';

/**
 * Detail page (design D10): GET <dataEndpoint>/<id>, edit in the page's sections, PUT every field.
 * 200 shows the stored values and "Saved"; 422 places errors on fields; 404 shows not found and a link to `listPage`.
 * A record whose `_actions` lacks `update` is shown read-only (no Save); `readOnly` fields are never editable nor sent;
 * `stateField` draws the state progress above the sections (design D11). A page with `approvals` shows the record's
 * Approvals list below the sections (add-approvals-ui design D6); without it no approvals request is sent.
 */
@Component({
  selector: 'karu-detail-template',
  imports: [ReactiveFormsModule, RouterLink, FormFields, ChildGrid, StateProgress, RecordActions, RecordApprovals],
  template: `
    @let p = page();
    @let fg = form();
    <div data-testid="detail-page" [attr.data-readonly]="readOnly()">
      <div class="flex flex-wrap items-center gap-2">
        <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>
        @if (state() === 'ready' && record(); as r) {
          <karu-record-actions class="ml-auto" [actions]="p.recordActions" [record]="r" [entity]="p.entity ?? ''" placement="header" (result)="actionDone($event)" />
        }
      </div>

      @if (actionErrors().length) {
        <ul role="alert" data-testid="action-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
          @for (e of actionErrors(); track $index) {
            <li>{{ e.message }}</li>
          }
        </ul>
      }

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
          @if (p.stateField; as sf) {
            <div class="mt-4">
              <karu-state-progress [stateField]="sf" [value]="stateValue()" [label]="stateLabel()" />
            </div>
          }
          <form [formGroup]="fg" (ngSubmit)="save()" novalidate class="mt-4 flex flex-col gap-4">
            <karu-form-fields [sections]="sections()" [form]="fg" [submitted]="submitted()" />
            @for (c of children(); track c.name) {
              <karu-child-grid [collection]="c" [array]="arrayOf(c.name)" [record]="record()" [submitted]="submitted()" [errors]="collectionErrors()[c.name] ?? []" />
            }

            <div class="flex flex-wrap gap-2" data-testid="form-actions">
              @if (!readOnly()) {
                <button type="submit" data-testid="save" [disabled]="saving()" class="rounded bg-primary-600 px-4 py-2 font-medium text-on-primary hover:bg-primary-700 disabled:opacity-60">Save</button>
              }
              <button type="button" data-testid="cancel" class="rounded border border-primary-600 px-4 py-2 font-medium text-primary-700 hover:bg-primary-50" (click)="back()">Back to list</button>
            </div>
          </form>
          @if (p.approvals; as block) {
            <karu-record-approvals [block]="block" [recordId]="id()" (decided)="approvalDecided()" />
          }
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
  /** Messages of the last refused record action (403, 409, ...), shown at the top of the page. */
  protected actionErrors = signal<FieldError[]>([]);
  /** The record shown, as last read, saved or returned by a command. */
  protected record = signal<Rec | null>(null);
  /** `_actions` present without `update`: every control disabled and no Save (records without `_actions` stay editable). */
  protected readOnly = computed(() => isReadOnlyRecord(this.record()));
  protected stateValue = computed(() => {
    const f = this.page().stateField?.field;
    const v = f ? this.record()?.[f] : null;
    return typeof v === 'string' ? v : null;
  });
  protected stateLabel = computed(() => {
    const p = this.page();
    return p.fields?.find((f) => f.field === p.stateField?.field)?.label.text ?? '';
  });
  protected sections = computed(() => sectionsOf(this.page()));
  protected children = computed(() => this.page().children ?? []);
  /** Server messages at a collection itself (a 409 at `addresses`), shown above its grid. */
  protected collectionErrors = signal<Record<string, string[]>>({});
  protected arrayOf = (name: string) => childArray(this.form(), name);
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
  private approvals = viewChild(RecordApprovals);

  /** Reads the record's Approvals list again (after a decision, design D7); a page without `approvals` has none. */
  reloadApprovals(): Promise<void> {
    return this.approvals()?.reload() ?? Promise.resolve();
  }

  /** After a decision: the record (fields, progress, `_actions` buttons) and its Approvals list load again (design D7). */
  protected approvalDecided() {
    this.saved.set(false);
    this.refresh();
    void this.reloadApprovals();
  }

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => this.load(id));
    });
    inject(DestroyRef).onDestroy(() => this.loading?.unsubscribe());
  }

  private build() {
    const fg = buildForm(this.page().fields ?? []);
    addChildControls(fg, this.page().children ?? []);
    fg.valueChanges.subscribe(() => {
      this.formErrors.set([]);
      this.collectionErrors.set({});
      this.saved.set(false);
    });
    return fg;
  }

  /**
   * The page's fields with the ones the record lists in `_readOnly` marked `readOnly` (disabled control, left out of the
   * PUT body); `_readOnly` also names read-only collections, which are no field. A record without it changes nothing.
   */
  private fieldsOf(r: Rec | null): FieldMeta[] {
    const fields = this.page().fields ?? [];
    const names = r?._readOnly;
    return names?.length ? fields.map((f) => (names.includes(f.field) && !f.readOnly ? { ...f, readOnly: true } : f)) : fields;
  }

  private url = (id: string) => `${this.page().dataEndpoint}/${encodeURIComponent(id)}`;

  private load(id: string) {
    this.loading?.unsubscribe();
    this.state.set('loading');
    this.record.set(null);
    this.saved.set(false);
    this.submitted.set(false);
    this.formErrors.set([]);
    this.actionErrors.set([]);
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

  /**
   * Puts a stored record into the form, pristine and untouched, and applies its edit mode and state. Also the place to
   * show a record that a command returned.
   */
  protected show(r: Rec) {
    const fg = this.form();
    const fields = this.fieldsOf(r);
    this.record.set(r);
    fg.reset(formValue(fields, r));
    setEditable(fg, fields, !isReadOnlyRecord(r));
    loadChildRows(fg, this.children(), r);
    this.formErrors.set([]);
    this.collectionErrors.set({});
  }

  protected save() {
    const fg = this.form();
    if (this.readOnly()) return;
    this.submitted.set(true);
    this.formErrors.set([]);
    this.saved.set(false);
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    this.saving.set(true);
    this.http.put<Rec>(this.url(this.id()), {
      ...updatePayload(this.fieldsOf(this.record()), fg),
      ...childPayload(this.children(), fg, (n) => isCollectionReadOnly(n, this.record())),
    }).subscribe({
      next: (r) => {
        this.saving.set(false);
        this.show(r);
        this.submitted.set(false);
        this.saved.set(true);
      },
      error: (e: HttpErrorResponse) => {
        this.saving.set(false);
        if (e.status === 404) this.state.set('notFound');
        else {
          const { byCollection, rest } = splitCollectionErrors(this.children(), e.error?.errors ?? [{ field: null, message: e.message }]);
          this.collectionErrors.set(byCollection);
          this.formErrors.set(applyServerErrors(fg, rest));
        }
      },
    });
  }

  /**
   * After a record action: a command shows the returned record (its state and new buttons); a delete returns to the
   * list page; a 404 shows not found; any other refusal shows its messages and reads the record again.
   */
  protected actionDone(o: ActionOutcome) {
    this.saved.set(false);
    if (o.ok) {
      this.actionErrors.set([]);
      if (o.record) {
        this.show(o.record as Rec);
        this.submitted.set(false);
      } else this.back();
      return;
    }
    if (o.status === 404) {
      this.state.set('notFound');
      return;
    }
    this.actionErrors.set(o.errors);
    this.refresh();
  }

  /** Reads the shown record again without the loading state, keeping the action messages. */
  private refresh() {
    this.loading?.unsubscribe();
    this.loading = this.http.get<Rec>(this.url(this.id())).subscribe({
      next: (r) => this.show(r),
      error: (e: HttpErrorResponse) => {
        if (e.status === 404) this.state.set('notFound');
      },
    });
  }

  protected back() {
    this.router.navigateByUrl('/' + (this.listRoute()?.route ?? this.md.meta()?.startRoute ?? ''));
  }
}
