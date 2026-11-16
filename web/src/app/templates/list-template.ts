import { CdkTableModule } from '@angular/cdk/table';
import { HttpErrorResponse, HttpParams, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { Router } from '@angular/router';
import { displayValue, isNumeric } from '../core/format';
import { FieldError, FieldMeta, MetadataService, PageMeta } from '../core/metadata';
import { ActiveFilter, FilterBar, filterParam } from './filter-bar';
import { ParamForm, missingRequired, paramKey, paramQuery } from './param-form';
import { ActionOutcome, RecordActions } from './record-actions';
import { ViewPicker } from './view-picker';

type Row = { id: number; _actions?: string[] } & Record<string, unknown>;
interface QueryResult {
  items: Row[];
  total: number;
  page: number;
  size: number;
}

const PAGE_SIZE = 20;

@Component({
  selector: 'karu-list-template',
  imports: [CdkTableModule, FilterBar, ParamForm, RecordActions, ViewPicker],
  template: `
    @let p = page();
    <div class="flex flex-wrap items-center gap-2">
      <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>
      <span class="text-sm text-muted" data-testid="row-count">{{ total() }} rows</span>
      <span class="ml-auto flex gap-2">
        @for (a of p.actions ?? []; track a.name) {
          <button type="button" [attr.data-testid]="'action-' + a.name" class="rounded bg-primary-600 px-3 py-1.5 text-sm font-medium text-on-primary hover:bg-primary-700" (click)="open(a.page)">{{ a.label.text }}</button>
        }
      </span>
    </div>

    @if (p.views?.length) {
      <karu-view-picker [views]="p.views!" [route]="p.route" [view]="viewName()" />
    }

    @if (p.filters?.length) {
      <karu-filter-bar [filters]="p.filters!" [active]="filters()" (activeChange)="setFilters($event)" />
    }

    @if (p.params?.length) {
      @for (k of [formEpoch()]; track k) {
        <karu-param-form [params]="p.params!" [errors]="errors()" (apply)="applyParams($event)" />
      }
    }

    @if (listErrors().length) {
      <ul role="alert" data-testid="list-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
        @for (e of listErrors(); track $index) {
          <li>{{ e.message }}</li>
        }
      </ul>
    }

    @if (waiting()) {
      <p data-testid="params-required" class="mt-4 rounded-card border border-line bg-surface p-4 text-muted">Fill in the required parameters to see rows.</p>
    }
    @if (empty()) {
      <p data-testid="empty" class="mt-4 rounded-card border border-line bg-surface p-4 text-muted">{{ filters().length || viewName() ? 'No records match the filters.' : 'No records yet. Use the create action to add the first one.' }}</p>
    }

    <!-- md and up: CDK table -->
    <div class="mt-4 hidden overflow-x-auto rounded-card border border-line bg-surface md:block">
      <table cdk-table [dataSource]="rows()" [trackBy]="trackById" data-testid="grid" class="w-full text-left text-sm">
        @for (c of p.columns; track c.field) {
          <ng-container [cdkColumnDef]="c.field">
            <th cdk-header-cell *cdkHeaderCellDef class="border-b border-line px-3 py-2 font-semibold text-muted" [class.text-right]="num(c)" [attr.aria-sort]="ariaSort(c.field)">
              @if (c.sortable) {
                <button type="button" class="inline-flex items-center gap-1 hover:text-primary-700" [attr.data-testid]="'sort-' + c.field" (click)="toggleSort(c.field)">
                  {{ c.label.text }}
                  <span aria-hidden="true">{{ sortField() === c.field ? (sortDir() === 'asc' ? '▲' : '▼') : '↕' }}</span>
                </button>
              } @else {
                {{ c.label.text }}
              }
            </th>
            <td cdk-cell *cdkCellDef="let r" class="border-b border-line px-3 py-2" [class.text-right]="num(c)" [class.tabular-nums]="num(c)" [attr.data-col]="c.field">{{ show(c, r[c.field]) }}</td>
          </ng-container>
        }
        @if (hasRecordActions()) {
          <ng-container cdkColumnDef="karu-actions">
            <th cdk-header-cell *cdkHeaderCellDef class="border-b border-line px-3 py-2 font-semibold text-muted"><span class="sr-only">Actions</span></th>
            <td cdk-cell *cdkCellDef="let r" class="border-b border-line px-3 py-2" data-col="karu-actions">
              <karu-record-actions class="justify-end" [actions]="p.recordActions" [record]="r" [entity]="p.entity ?? ''" placement="row" (result)="actionDone($event)" />
            </td>
          </ng-container>
        }
        <tr cdk-header-row *cdkHeaderRowDef="displayed()"></tr>
        <tr
          cdk-row
          *cdkRowDef="let r; columns: displayed()"
          class="hover:bg-primary-50 focus-visible:outline-2 focus-visible:outline-primary-500"
          [class.cursor-pointer]="!!detail()"
          [attr.tabindex]="detail() ? 0 : null"
          [attr.data-detail]="detail() ? detailUrl(r) : null"
          (click)="openRow(r)"
          (keydown.enter)="openRow(r)"
          data-testid="grid-row"
        ></tr>
      </table>
    </div>

    <!-- below md: the same rows as cards -->
    <ul class="mt-4 flex flex-col gap-2 md:hidden" data-testid="cards">
      @for (r of rows(); track r.id) {
        <li
          class="rounded-card border border-line bg-surface p-3 focus-visible:outline-2 focus-visible:outline-primary-500"
          [class.cursor-pointer]="!!detail()"
          [attr.tabindex]="detail() ? 0 : null"
          [attr.data-detail]="detail() ? detailUrl(r) : null"
          (click)="openRow(r)"
          (keydown.enter)="openRow(r)"
          data-testid="card"
        >
          @for (c of p.columns; track c.field; let first = $first) {
            @if (first) {
              <div class="font-semibold break-words">{{ show(c, r[c.field]) }}</div>
            } @else {
              <div class="mt-1 flex justify-between gap-4 text-sm">
                <span class="text-muted">{{ c.label.text }}</span>
                <span class="min-w-0 text-right break-words" [class.tabular-nums]="num(c)">{{ show(c, r[c.field]) }}</span>
              </div>
            }
          }
          @if (hasRecordActions()) {
            <karu-record-actions class="mt-2" [actions]="p.recordActions" [record]="r" [entity]="p.entity ?? ''" placement="row" (result)="actionDone($event)" />
          }
        </li>
      }
    </ul>

    @if (data.isLoading()) {
      <p class="mt-2 text-sm text-muted">Loading…</p>
    }

    <div class="mt-3 flex flex-wrap items-center justify-between gap-2 text-sm" data-testid="pager">
      <span data-testid="pager-status">{{ rangeText() }}</span>
      <span class="flex items-center gap-2">
        <button type="button" data-testid="prev" class="rounded border border-line px-3 py-1 disabled:opacity-40" [disabled]="pageNo() <= 1" (click)="pageNo.set(pageNo() - 1)">Previous</button>
        <button type="button" data-testid="next" class="rounded border border-line px-3 py-1 disabled:opacity-40" [disabled]="pageNo() * pageSize >= total()" (click)="pageNo.set(pageNo() + 1)">Next</button>
      </span>
    </div>
  `,
})
export class ListTemplate {
  private router = inject(Router);
  private md = inject(MetadataService);

  readonly page = input.required<PageMeta>();
  /** The `view` query parameter (component input binding); sent as `view` on every list request. */
  readonly view = input<string | null | undefined>();
  /** The view to send: empty or absent means none. */
  protected viewName = computed(() => this.view() || '');

  protected readonly pageSize = PAGE_SIZE;
  /** A query list page has no default sort (its `orderBy` applies) and cannot sort by an unselected `id`. */
  protected sortField = linkedSignal<string | null>(() => this.page().defaultSort?.field ?? (this.page().query ? null : 'id'));
  protected sortDir = linkedSignal<'asc' | 'desc'>(() => this.page().defaultSort?.dir ?? 'asc');
  /** Page 1 and no user filters again whenever the page or the view changes (web-renderer: Switching the view clears filters). */
  protected pageNo = linkedSignal<number>(() => (this.page(), this.viewName(), 1));
  protected filters = linkedSignal<ActiveFilter[]>(() => (this.page(), this.viewName(), []));

  /** Applied parameter values by name (API text form); like the filters, cleared when the page or the view changes. */
  protected paramValues = linkedSignal<Record<string, string>>(() => (this.page(), this.viewName(), {}));
  /** A new object whenever the values are cleared: the parameter form is recreated and starts empty. */
  protected formEpoch = linkedSignal<object>(() => (this.page(), this.viewName(), {}));
  /** While a required parameter has no value no request is made (the resource request is `undefined`). */
  protected waiting = computed(() => missingRequired(this.page().params, this.paramValues()));

  /** Server-side sort and paging; re-fetches whenever a signal changes. */
  protected data = httpResource<QueryResult>(() =>
    this.waiting() ? undefined : { url: this.page().dataEndpoint, params: this.params() },
  );

  /**
   * `view` (when one is shown), sort, paging and one repeated `f=<path>:<op>:<value>` per applied filter (data-api: User
   * filter parameters), so the view and the user's filters combine on the server.
   */
  private params() {
    let params = new HttpParams();
    const view = this.viewName();
    if (view) params = params.set('view', view);
    for (const [k, v] of Object.entries(paramQuery(this.paramValues()))) params = params.set(k, v);
    const sort = this.sortField();
    if (sort) params = params.set('sort', sort).set('dir', this.sortDir());
    params = params.set('page', this.pageNo()).set('size', PAGE_SIZE);
    for (const f of this.filters()) params = params.append('f', filterParam(f));
    return params;
  }

  /** Adding or removing a filter returns to page 1. */
  protected setFilters(f: ActiveFilter[]) {
    this.filters.set(f);
    this.pageNo.set(1);
  }

  /** Apply on the parameter form: the new values replace the old ones and the list returns to page 1. */
  protected applyParams(values: Record<string, string>) {
    this.paramValues.set(values);
    this.pageNo.set(1);
  }

  protected rows = computed(() => (this.data.hasValue() ? this.data.value().items : []));
  protected total = computed(() => (this.data.hasValue() ? this.data.value().total : 0));
  protected empty = computed(() => this.data.hasValue() && this.total() === 0);
  /** Messages of the last refused record action (403, 409, 404, ...), kept across the reload that follows it. */
  protected actionErrors = signal<FieldError[]>([]);
  protected errors = computed<FieldError[]>(() => {
    const e = this.data.error() as HttpErrorResponse | undefined;
    return [...this.actionErrors(), ...(e ? (e.error?.errors ?? [{ field: null, message: e.message }]) : [])];
  });
  /** Errors not tied to a parameter control (those on `p.<name>` show in the form). */
  protected listErrors = computed(() => {
    const names = new Set((this.page().params ?? []).map((q) => paramKey(q.field)));
    return this.errors().filter((e) => !e.field || !names.has(e.field));
  });
  /** A column (and a card strip) of record action buttons when the page has any action other than `update`. */
  protected hasRecordActions = computed(() => (this.page().recordActions ?? []).some((a) => a.name !== 'update' && !a.hidden));
  protected displayed = computed(() => [...(this.page().columns ?? []).map((c) => c.field), ...(this.hasRecordActions() ? ['karu-actions'] : [])]);

  /** After any action result: show a refusal's messages above the list (a success clears them) and load the page again. */
  protected actionDone(o: ActionOutcome) {
    this.actionErrors.set(o.ok ? [] : o.errors);
    this.data.reload();
  }
  protected rangeText = computed(() => {
    const t = this.total();
    if (!t) return 'No rows';
    const from = (this.pageNo() - 1) * PAGE_SIZE + 1;
    return `Rows ${from}–${Math.min(t, from + PAGE_SIZE - 1)} of ${t}`;
  });

  protected trackById = (_: number, r: Row) => r.id;
  protected show = (c: FieldMeta, v: unknown) => displayValue(c, v);
  protected num = isNumeric;
  protected ariaSort = (f: string) => (this.sortField() === f ? (this.sortDir() === 'asc' ? 'ascending' : 'descending') : 'none');

  protected toggleSort(f: string) {
    if (this.sortField() === f) this.sortDir.set(this.sortDir() === 'asc' ? 'desc' : 'asc');
    else {
      this.sortField.set(f);
      this.sortDir.set('asc');
    }
    this.pageNo.set(1);
  }

  /** The page a row opens, when the list names a `detailPage`; rows stay inert otherwise. */
  protected detail = computed(() => {
    const name = this.page().detailPage;
    return name ? this.md.page(name) : undefined;
  });
  protected detailUrl = (r: Row) => '/' + this.detail()!.route.replace(':id', encodeURIComponent(String(r.id)));

  protected openRow(r: Row) {
    if (this.detail()) this.router.navigateByUrl(this.detailUrl(r));
  }

  protected open(pageName: string) {
    const target = this.md.page(pageName);
    if (target) this.router.navigateByUrl('/' + target.route);
  }
}
