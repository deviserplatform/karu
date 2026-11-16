import { CdkTableModule } from '@angular/cdk/table';
import { HttpErrorResponse, httpResource } from '@angular/common/http';
import { Component, computed, input, linkedSignal } from '@angular/core';
import { displayValue, isNumeric } from '../core/format';
import { FieldError, FieldMeta, PageMeta } from '../core/metadata';
import { ParamForm, missingRequired, paramKey, paramQuery } from './param-form';

type Row = Record<string, unknown>;
interface ReportResult {
  items: Row[];
  truncated: boolean;
}

export const FILL_IN_MESSAGE = 'Fill in the required parameters to see rows.';

/**
 * Report page (design D13): title, parameter form and a read-only grid of the columns in the order the server returns
 * the rows. The request carries only `p.<name>` values: no paging, sort, filters or view.
 */
@Component({
  selector: 'karu-report-template',
  imports: [CdkTableModule, ParamForm],
  template: `
    @let p = page();
    <div class="flex flex-wrap items-center gap-2">
      <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">{{ p.title.text }}</h1>
    </div>

    @if (p.params?.length) {
      @for (k of [epoch()]; track k) {
        <karu-param-form [params]="p.params!" [errors]="errors()" (apply)="values.set($event)" />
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
      <p data-testid="params-required" class="mt-4 rounded-card border border-line bg-surface p-4 text-muted">{{ fillIn }}</p>
    }
    @if (empty()) {
      <p data-testid="empty" class="mt-4 rounded-card border border-line bg-surface p-4 text-muted">No rows.</p>
    }

    <!-- md and up: CDK table -->
    <div class="mt-4 hidden overflow-x-auto rounded-card border border-line bg-surface md:block">
      <table cdk-table [dataSource]="rows()" data-testid="grid" class="w-full text-left text-sm">
        @for (c of p.columns; track c.field) {
          <ng-container [cdkColumnDef]="c.field">
            <th cdk-header-cell *cdkHeaderCellDef class="border-b border-line px-3 py-2 font-semibold text-muted" [class.text-right]="num(c)">{{ c.label.text }}</th>
            <td cdk-cell *cdkCellDef="let r" class="border-b border-line px-3 py-2" [class.text-right]="num(c)" [class.tabular-nums]="num(c)" [attr.data-col]="c.field">{{ show(c, r[c.field]) }}</td>
          </ng-container>
        }
        <tr cdk-header-row *cdkHeaderRowDef="displayed()"></tr>
        <tr cdk-row *cdkRowDef="let r; columns: displayed()" data-testid="grid-row"></tr>
      </table>
    </div>

    <!-- below md: the same rows as cards -->
    <ul class="mt-4 flex flex-col gap-2 md:hidden" data-testid="cards">
      @for (r of rows(); track $index) {
        <li class="rounded-card border border-line bg-surface p-3" data-testid="card">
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
        </li>
      }
    </ul>

    @if (data.isLoading()) {
      <p class="mt-2 text-sm text-muted">Loading…</p>
    }
    @if (truncated()) {
      <p data-testid="truncated" class="mt-3 text-sm text-muted">Showing the first {{ rows().length }} rows.</p>
    }
  `,
})
export class ReportTemplate {
  readonly page = input.required<PageMeta>();
  protected readonly fillIn = FILL_IN_MESSAGE;

  /** Applied values by parameter name; empty again whenever the page changes. */
  protected values = linkedSignal<Record<string, string>>(() => (this.page(), {}));
  /** A new object per page: the form is recreated, so its controls start empty too. */
  protected epoch = linkedSignal<object>(() => (this.page(), {}));
  protected waiting = computed(() => missingRequired(this.page().params, this.values()));

  protected data = httpResource<ReportResult>(() =>
    this.waiting() ? undefined : { url: this.page().dataEndpoint, params: paramQuery(this.values()) },
  );

  protected rows = computed(() => (this.data.hasValue() ? this.data.value().items : []));
  protected truncated = computed(() => this.data.hasValue() && this.data.value().truncated === true);
  protected empty = computed(() => !this.waiting() && this.data.hasValue() && this.rows().length === 0);
  protected errors = computed<FieldError[]>(() => {
    const e = this.data.error() as HttpErrorResponse | undefined;
    return e ? (e.error?.errors ?? [{ field: null, message: e.message }]) : [];
  });
  /** Errors not tied to a parameter control. */
  protected listErrors = computed(() => {
    const names = new Set((this.page().params ?? []).map((q) => paramKey(q.field)));
    return this.errors().filter((e) => !e.field || !names.has(e.field));
  });
  protected displayed = computed(() => (this.page().columns ?? []).map((c) => c.field));

  protected show = (c: FieldMeta, v: unknown) => displayValue(c, v);
  protected num = isNumeric;
}
