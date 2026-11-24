import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { Subscription } from 'rxjs';
import { displayValue } from '../core/format';
import { FieldMeta, RelatedGridMeta } from '../core/metadata';

interface RelatedPage { items: Record<string, unknown>[]; total: number; }

/** Read-only related rows. Authorization and row filtering remain on the normal query endpoint. */
@Component({
  selector: 'karu-related-grid',
  template: `
    <section class="card mt-4 p-4" data-testid="related-grid" [attr.aria-label]="block().title.text">
      <h2 class="text-lg font-semibold">{{ block().title.text }}</h2>
      @if (loading()) { <p role="status" class="text-subtle mt-3">Loading…</p> }
      @if (error()) {
        <p role="alert" class="alert-error mt-3">{{ error() }}</p>
        <button type="button" class="btn btn-secondary mt-2" (click)="load()">Retry</button>
      } @else if (!loading() && rows().length === 0) {
        <p class="text-subtle mt-3">No records to show.</p>
      } @else if (rows().length) {
        <div class="mt-3 overflow-x-auto" tabindex="0" role="region" [attr.aria-label]="block().title.text + ' table'">
          <table class="data-table">
            <caption class="sr-only">{{ block().title.text }}</caption>
            <thead><tr>@for (column of block().columns; track column.field) {
              <th scope="col">{{ column.label.text }}</th>
            }</tr></thead>
            <tbody>@for (row of rows(); track $index) {
              <tr>@for (column of block().columns; track column.field) {
                <td>{{ show(column, row[column.field]) }}</td>
              }</tr>
            }</tbody>
          </table>
        </div>
      }
      @if (!error() && total() > size) {
        <div class="mt-3 flex flex-wrap items-center gap-3" aria-label="Related records pagination">
          <button type="button" class="btn btn-secondary" [disabled]="loading() || page() === 1" (click)="move(-1)">Previous</button>
          <span aria-live="polite">Page {{ page() }} · {{ total() }} records</span>
          <button type="button" class="btn btn-secondary" [disabled]="loading() || page() * size >= total()" (click)="move(1)">Next</button>
        </div>
      }
    </section>
  `,
})
export class RelatedGrid {
  private http = inject(HttpClient);
  readonly block = input.required<RelatedGridMeta>();
  readonly recordId = input.required<string>();
  readonly revision = input(0);
  protected readonly size = 20;
  protected page = signal(1);
  protected total = signal(0);
  protected rows = signal<Record<string, unknown>[]>([]);
  protected loading = signal(false);
  protected error = signal('');
  private request?: Subscription;
  protected show = (column: FieldMeta, value: unknown) => displayValue(column, value);

  constructor() {
    effect(() => {
      this.block(); this.recordId(); this.revision();
      untracked(() => { this.page.set(1); this.load(); });
    });
    inject(DestroyRef).onDestroy(() => this.request?.unsubscribe());
  }

  protected move(delta: number) { this.page.update(page => page + delta); this.load(); }

  protected load() {
    this.request?.unsubscribe();
    this.rows.set([]);
    this.error.set('');
    this.loading.set(true);
    const block = this.block();
    const params = new HttpParams().set(`p.${block.parameter}`, this.recordId()).set('page', this.page()).set('size', this.size);
    this.request = this.http.get<RelatedPage>(block.dataEndpoint, { params }).subscribe({
      next: result => { this.rows.set(result.items); this.total.set(result.total); this.loading.set(false); },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        this.total.set(0);
        this.error.set(error.status === 403 ? 'You do not have access to these records.' : 'Unable to load these records. Try again.');
      },
    });
  }
}
