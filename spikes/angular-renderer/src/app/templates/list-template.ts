import { CdkTableModule } from '@angular/cdk/table';
import { HttpClient, HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { displayValue, isNumeric } from '../core/format';
import { FieldError, FieldMeta, PageMeta, SessionService } from '../core/metadata';

interface Row {
  id: number;
  _actions: string[];
  [k: string]: unknown;
}
interface QueryResult {
  total: number;
  page: number;
  size: number;
  rows: Row[];
}
interface Filter {
  field: string;
  op: string;
  value: string;
}

const OP_LABEL: Record<string, string> = {
  eq: '=', ne: '≠', lt: '<', le: '≤', gt: '>', ge: '≥', contains: 'contains', startsWith: 'starts with', in: 'in', isNull: 'is empty',
};

@Component({
  selector: 'karu-list-template',
  imports: [CdkTableModule, FormsModule],
  template: `
    @let p = page();
    <div class="flex flex-wrap items-baseline gap-2">
      <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ s.t(p.title) }}</h1>
      @if (p.isDefault) {
        <span class="rounded bg-primary-100 px-2 py-0.5 text-xs text-primary-700" data-testid="default-badge">default UI</span>
      }
      <span class="ml-auto text-sm text-muted" data-testid="row-count">{{ total() }} rows</span>
    </div>

    <!-- User filters: only on the columns the UI model allows -->
    @if (p.userFilters?.length) {
      <form class="mt-4 flex flex-col gap-2 rounded-card border border-line bg-surface p-3 sm:flex-row sm:flex-wrap sm:items-end" (ngSubmit)="addFilter()" data-testid="filter-bar">
        <label class="flex flex-col text-xs text-muted">Field
          <select name="ff" data-testid="filter-field" class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm text-ink" [ngModel]="draftField()" (ngModelChange)="draftField.set($event)">
            @for (f of p.userFilters; track f.field) {
              <option [value]="f.field">{{ s.t(f.label) }}</option>
            }
          </select>
        </label>
        <label class="flex flex-col text-xs text-muted">Operator
          <select name="fo" data-testid="filter-op" class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm text-ink" [ngModel]="draftOp()" (ngModelChange)="draftOp.set($event)">
            @for (o of draftMeta()?.ops ?? []; track o) {
              <option [value]="o">{{ opLabel(o) }}</option>
            }
          </select>
        </label>
        <label class="flex flex-1 flex-col text-xs text-muted">Value
          @if (draftMeta()?.type === 'enum') {
            <select name="fv" data-testid="filter-value" class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm text-ink" [ngModel]="draftValue()" (ngModelChange)="draftValue.set($event)">
              @for (v of draftMeta()?.values ?? []; track v.value) {
                <option [value]="v.value">{{ s.t(v.label) }}</option>
              }
            </select>
          } @else {
            <input name="fv" data-testid="filter-value" class="mt-1 rounded border border-line bg-surface px-2 py-1.5 text-sm text-ink" [ngModel]="draftValue()" (ngModelChange)="draftValue.set($event)" />
          }
        </label>
        <button type="submit" data-testid="filter-add" class="rounded bg-primary-600 px-3 py-1.5 text-sm font-medium text-on-primary hover:bg-primary-700">Add filter</button>
      </form>
      @if (filters().length) {
        <ul class="mt-2 flex flex-wrap gap-2" data-testid="filter-chips">
          @for (f of filters(); track $index) {
            <li class="flex items-center gap-1 rounded-full bg-primary-100 px-3 py-1 text-xs text-primary-700">
              {{ fieldLabel(f.field) }} {{ opLabel(f.op) }} "{{ f.value }}"
              <button type="button" class="ml-1 font-bold" [attr.aria-label]="'Remove filter ' + f.field" (click)="removeFilter($index)">×</button>
            </li>
          }
        </ul>
      }
    }

    @if (errors().length) {
      <ul role="alert" data-testid="list-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
        @for (e of errors(); track $index) {
          <li>{{ e.message }}</li>
        }
      </ul>
    }

    <!-- Desktop: CDK table -->
    <div class="mt-4 hidden overflow-x-auto rounded-card border border-line bg-surface md:block">
      <table cdk-table [dataSource]="rows()" [trackBy]="trackById" data-testid="grid" class="w-full text-left text-sm">
        @for (c of p.columns; track c.field) {
          <ng-container [cdkColumnDef]="c.field">
            <th cdk-header-cell *cdkHeaderCellDef class="border-b border-line px-3 py-2 font-semibold text-muted"
                [class.text-right]="num(c)" [attr.aria-sort]="ariaSort(c.field)">
              @if (c.sortable) {
                <button type="button" class="inline-flex items-center gap-1 hover:text-primary-700" [attr.data-testid]="'sort-' + c.field" (click)="toggleSort(c.field)">
                  {{ s.t(c.label) }}
                  <span aria-hidden="true">{{ sortField() === c.field ? (sortDir() === 'asc' ? '▲' : '▼') : '↕' }}</span>
                </button>
              } @else {
                {{ s.t(c.label) }}
              }
            </th>
            <td cdk-cell *cdkCellDef="let r" class="border-b border-line px-3 py-2" [class.text-right]="num(c)" [class.tabular-nums]="num(c)"
                [class]="c.cssClass ?? ''" [attr.data-col]="c.field">
              @if ($first && p.rowLink) {
                <a class="font-medium text-primary-700 underline-offset-2 hover:underline" [attr.href]="link(r)" (click)="open($event, r)">{{ show(c, r[c.field]) }}</a>
              } @else {
                {{ show(c, r[c.field]) }}
              }
            </td>
          </ng-container>
        }
        <ng-container cdkColumnDef="_actions">
          <th cdk-header-cell *cdkHeaderCellDef class="border-b border-line px-3 py-2"><span class="sr-only">Actions</span></th>
          <td cdk-cell *cdkCellDef="let r" class="border-b border-line px-3 py-2 text-right">
            @for (a of p.actions ?? []; track a.command) {
              @if (r._actions.includes(a.command)) {
                <button type="button" [attr.data-testid]="'action-' + a.command" class="rounded bg-primary-600 px-2 py-1 text-xs font-medium text-on-primary hover:bg-primary-700" (click)="run(a.command, r)">{{ s.t(a.label) }}</button>
              }
            }
          </td>
        </ng-container>
        <tr cdk-header-row *cdkHeaderRowDef="displayed()"></tr>
        <tr cdk-row *cdkRowDef="let r; columns: displayed()" class="hover:bg-primary-50" data-testid="grid-row"></tr>
      </table>
    </div>

    <!-- Phone: the same rows as cards -->
    <ul class="mt-4 flex flex-col gap-2 md:hidden" data-testid="cards">
      @for (r of rows(); track r.id) {
        <li class="rounded-card border border-line bg-surface p-3" data-testid="card">
          @for (c of p.columns; track c.field; let first = $first) {
            @if (first) {
              <div class="flex items-center justify-between">
                @if (p.rowLink) {
                  <a class="font-semibold text-primary-700" [attr.href]="link(r)" (click)="open($event, r)">{{ show(c, r[c.field]) }}</a>
                } @else {
                  <span class="font-semibold">{{ show(c, r[c.field]) }}</span>
                }
                <span class="flex gap-1">
                  @for (a of p.actions ?? []; track a.command) {
                    @if (r._actions.includes(a.command)) {
                      <button type="button" [attr.data-testid]="'action-' + a.command" class="rounded bg-primary-600 px-2 py-1 text-xs font-medium text-on-primary" (click)="run(a.command, r)">{{ s.t(a.label) }}</button>
                    }
                  }
                </span>
              </div>
            } @else {
              <div class="mt-1 flex justify-between gap-4 text-sm">
                <span class="text-muted">{{ s.t(c.label) }}</span>
                <span class="text-right" [class.tabular-nums]="num(c)" [class]="c.cssClass ?? ''">{{ show(c, r[c.field]) }}</span>
              </div>
            }
          }
        </li>
      }
    </ul>

    @if (data.isLoading()) {
      <p class="mt-2 text-sm text-muted">Loading…</p>
    }

    <!-- Pager -->
    <div class="mt-3 flex flex-wrap items-center justify-between gap-2 text-sm" data-testid="pager">
      <span data-testid="pager-status">{{ rangeText() }}</span>
      <span class="flex items-center gap-2">
        <select aria-label="Rows per page" class="rounded border border-line bg-surface px-2 py-1" [ngModel]="size()" (ngModelChange)="size.set(+$event); pageNo.set(1)">
          <option [ngValue]="5">5</option>
          <option [ngValue]="10">10</option>
          <option [ngValue]="25">25</option>
        </select>
        <button type="button" data-testid="prev" class="rounded border border-line px-3 py-1 disabled:opacity-40" [disabled]="pageNo() <= 1" (click)="pageNo.set(pageNo() - 1)">Previous</button>
        <button type="button" data-testid="next" class="rounded border border-line px-3 py-1 disabled:opacity-40" [disabled]="pageNo() * size() >= total()" (click)="pageNo.set(pageNo() + 1)">Next</button>
      </span>
    </div>
  `,
})
export class ListTemplate {
  protected s = inject(SessionService);
  private http = inject(HttpClient);
  private router = inject(Router);

  readonly page = input.required<PageMeta>();

  protected sortField = linkedSignal(() => this.page().defaultSort?.field ?? this.page().columns?.[0]?.field ?? '');
  protected sortDir = linkedSignal<'asc' | 'desc'>(() => this.page().defaultSort?.dir ?? 'asc');
  protected pageNo = signal(1);
  protected size = linkedSignal(() => this.page().pageSize ?? 10);
  protected filters = signal<Filter[]>([]);
  protected commandErrors = signal<FieldError[]>([]);

  protected draftField = linkedSignal(() => this.page().userFilters?.[0]?.field ?? '');
  protected draftMeta = computed(() => this.page().userFilters?.find((f) => f.field === this.draftField()));
  protected draftOp = linkedSignal(() => this.draftMeta()?.ops?.[0] ?? 'eq');
  protected draftValue = linkedSignal(() => (this.draftMeta()?.type === 'enum' ? this.draftMeta()?.values?.[0]?.value ?? '' : ''));

  /** Server-side sort, paging and filtering; re-fetches whenever a signal changes. */
  protected data = httpResource<QueryResult>(() => ({
    url: `/api/queries/${this.page().query}`,
    headers: this.s.headers(),
    params: {
      sort: this.sortField(),
      dir: this.sortDir(),
      page: this.pageNo(),
      size: this.size(),
      f: this.filters().map((f) => `${f.field}:${f.op}:${f.value}`),
    },
  }));

  protected rows = computed(() => (this.data.hasValue() ? this.data.value().rows : []));
  protected total = computed(() => (this.data.hasValue() ? this.data.value().total : 0));
  protected errors = computed<FieldError[]>(() => {
    const e = this.data.error() as HttpErrorResponse | undefined;
    const fromQuery: FieldError[] = e ? (e.error?.errors ?? [{ field: null, message: e.message }]) : [];
    return [...fromQuery, ...this.commandErrors()];
  });
  protected displayed = computed(() => [
    ...(this.page().columns ?? []).map((c) => c.field),
    ...(this.page().actions?.length ? ['_actions'] : []),
  ]);
  protected rangeText = computed(() => {
    const t = this.total();
    if (!t) return 'No rows';
    const from = (this.pageNo() - 1) * this.size() + 1;
    return `Rows ${from}–${Math.min(t, from + this.size() - 1)} of ${t}`;
  });

  protected trackById = (_: number, r: Row) => r.id;
  protected show = (c: FieldMeta, v: unknown) => displayValue(this.s, c, v);
  protected num = isNumeric;
  protected opLabel = (o: string) => OP_LABEL[o] ?? o;
  protected fieldLabel = (f: string) => this.s.t(this.page().userFilters?.find((x) => x.field === f)?.label);
  protected ariaSort = (f: string) => (this.sortField() === f ? (this.sortDir() === 'asc' ? 'ascending' : 'descending') : 'none');
  protected link = (r: Row) => '/' + (this.page().rowLink ?? '').replace(':id', String(r.id));

  protected toggleSort(f: string) {
    if (this.sortField() === f) this.sortDir.set(this.sortDir() === 'asc' ? 'desc' : 'asc');
    else {
      this.sortField.set(f);
      this.sortDir.set('asc');
    }
    this.pageNo.set(1);
  }
  protected addFilter() {
    if (!this.draftField() || this.draftValue() === '') return;
    this.filters.update((f) => [...f, { field: this.draftField(), op: this.draftOp(), value: String(this.draftValue()) }]);
    this.pageNo.set(1);
    if (this.draftMeta()?.type !== 'enum') this.draftValue.set('');
  }
  protected removeFilter(i: number) {
    this.filters.update((f) => f.filter((_, j) => j !== i));
    this.pageNo.set(1);
  }
  protected open(ev: Event, r: Row) {
    ev.preventDefault();
    this.router.navigateByUrl(this.link(r));
  }
  protected run(command: string, r: Row) {
    this.commandErrors.set([]);
    this.http.post(`/api/commands/${command}`, { id: r.id }, { headers: this.s.headers() }).subscribe({
      next: () => this.data.reload(),
      error: (e: HttpErrorResponse) =>
        this.commandErrors.set(
          (e.error?.errors ?? [{ field: null, message: e.message }]).map((x: FieldError) => ({
            ...x,
            message: `${r['number'] ?? r.id}: ${x.message}`,
          })),
        ),
    });
  }
}
