import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { Router, RouterLink, UrlTree } from '@angular/router';
import { ApprovalsClient, PendingItem, PendingPage } from '../core/approvals';
import { displayValue } from '../core/format';
import { ApprovalDefinitionMeta, FieldError, FieldMeta, MetadataService, PageMeta, RecordActionMeta } from '../core/metadata';
import { DecisionButtons } from './approval-decision';

export const APPROVALS_PAGE_SIZE = 25;

/**
 * The My approvals page (template `approvals`, design D6): the caller's pending assignments from the block's data
 * endpoint with `page` and `size=25`, as cards below `md` and a table from `md`. Approval and step labels come from the
 * block's definitions; an item whose definition or detail page metadata does not name shows its raw names and no link.
 * Each row has the decision buttons; after a decision (or a refused one, once its dialog closes) the current page is
 * loaded again (design D7).
 */
@Component({
  selector: 'karu-my-approvals',
  imports: [RouterLink, DecisionButtons],
  template: `
    @let p = page();
    <section data-testid="approvals-page" class="min-w-0">
      <div class="flex flex-wrap items-center gap-2">
        <h1 class="page-heading" data-testid="page-title">{{ p.title.text }}</h1>
        @if (result(); as r) {
          <span class="text-subtle" data-testid="approvals-total">{{ r.total }} waiting</span>
        }
      </div>

      @if (errors().length) {
        <ul role="alert" data-testid="approvals-errors" class="alert-error mt-3">
          @for (e of errors(); track $index) {
            <li>{{ e.message }}</li>
          }
        </ul>
      }

      @if (result(); as r) {
        @if (!r.items.length) {
          <p data-testid="approvals-empty" class="empty-state mt-4">No approvals are waiting for you.</p>
        } @else {
          <!-- md and up: a table with the block's columns -->
          <div class="card mt-4 hidden overflow-x-auto md:block">
            <table class="data-table" data-testid="approvals-grid">
              <thead>
                <tr>
                  @for (c of columns(); track c.field) {
                    <th>{{ c.label.text }}</th>
                  }
                  @if (decisions().length) {
                    <th><span class="sr-only">Decisions</span></th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (item of r.items; track item.assignmentId) {
                  <tr data-testid="approval-row" [attr.data-assignment]="item.assignmentId">
                    @for (c of columns(); track c.field) {
                      <td class="break-words" [attr.data-col]="c.field">
                        @if (c.field === 'record') {
                          @if (recordUrl(item); as url) {
                            <a [routerLink]="url" data-testid="approval-record-link" class="text-link">{{ item.display }}</a>
                          } @else {
                            {{ item.display }}
                          }
                        } @else {
                          {{ cell(c, item) }}
                        }
                      </td>
                    }
                    @if (decisions().length) {
                      <td data-col="karu-decisions">
                        <karu-decision-buttons class="justify-end" [decisions]="decisions()" [assignmentId]="item.assignmentId" (decided)="reload()" (closed)="reload()" />
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>

          <!-- below md: the same items as cards -->
          <ul class="mt-4 flex flex-col gap-2 md:hidden" data-testid="approval-cards">
            @for (item of r.items; track item.assignmentId) {
              <li data-testid="approval-card" [attr.data-assignment]="item.assignmentId" class="card min-w-0 p-3">
                <div class="text-strong break-words" data-col="record">
                  @if (recordUrl(item); as url) {
                    <a [routerLink]="url" data-testid="approval-record-link" class="text-link">{{ item.display }}</a>
                  } @else {
                    {{ item.display }}
                  }
                </div>
                @for (c of columns(); track c.field) {
                  @if (c.field !== 'record') {
                    <div class="card-field mt-1" [attr.data-col]="c.field">
                      <span class="text-subtle">{{ c.label.text }}</span>
                      <span class="numeric-value min-w-0 break-words">{{ cell(c, item) }}</span>
                    </div>
                  }
                }
                @if (decisions().length) {
                  <karu-decision-buttons class="mt-2" [decisions]="decisions()" [assignmentId]="item.assignmentId" (decided)="reload()" (closed)="reload()" />
                }
              </li>
            }
          </ul>
        }

        <div class="pager mt-3" data-testid="approvals-pager">
          <span data-testid="approvals-pager-status">{{ rangeText() }}</span>
          <span class="flex items-center gap-2">
            <button type="button" data-testid="approvals-prev" class="btn btn-secondary" [disabled]="pageNo() <= 1 || loading()" (click)="load(pageNo() - 1)">Previous</button>
            <button type="button" data-testid="approvals-next" class="btn btn-secondary" [disabled]="pageNo() * pageSize >= r.total || loading()" (click)="load(pageNo() + 1)">Next</button>
          </span>
        </div>
      }

      @if (loading()) {
        <p class="text-subtle mt-2">Loading…</p>
      }
    </section>
  `,
})
export class MyApprovalsTemplate implements OnInit {
  private client = inject(ApprovalsClient);
  private md = inject(MetadataService);
  private router = inject(Router);
  /** Parsed link targets, kept stable between change detections. A string `routerLink` would escape the key's `%` again. */
  private links = new Map<string, UrlTree>();
  private link(url: string): UrlTree {
    let t = this.links.get(url);
    if (!t) this.links.set(url, (t = this.router.parseUrl(url)));
    return t;
  }

  readonly page = input.required<PageMeta>();
  protected readonly pageSize = APPROVALS_PAGE_SIZE;

  protected result = signal<PendingPage | null>(null);
  protected pageNo = signal(1);
  protected loading = signal(false);
  protected errors = signal<FieldError[]>([]);
  /** Only the newest load may set the result, so a slow earlier page never replaces a later one. */
  private sequence = 0;

  protected columns = computed<FieldMeta[]>(() => this.page().approvals?.columns ?? []);
  /** Every row is the caller's own decidable assignment, so every row gets the block's decision buttons. */
  protected decisions = computed<RecordActionMeta[]>(() => this.page().approvals?.decisions ?? []);
  protected rangeText = computed(() => {
    const t = this.result()?.total ?? 0;
    if (!t) return 'No approvals';
    const from = (this.pageNo() - 1) * APPROVALS_PAGE_SIZE + 1;
    return `Approvals ${from}–${Math.min(t, from + APPROVALS_PAGE_SIZE - 1)} of ${t}`;
  });

  ngOnInit() {
    void this.load(1);
  }

  /** Loads page `n` (design D6). Never removes a row optimistically: rows change only with a server answer. */
  async load(n: number): Promise<PendingPage | null> {
    const block = this.page().approvals;
    if (!block) return null;
    const seq = ++this.sequence;
    this.pageNo.set(n);
    this.loading.set(true);
    try {
      const r = await this.client.pending(block.dataEndpoint, n, APPROVALS_PAGE_SIZE);
      if (seq !== this.sequence) return null;
      this.result.set(r);
      this.errors.set([]);
      return r;
    } catch (e) {
      if (seq !== this.sequence) return null;
      const err = e as HttpErrorResponse;
      this.errors.set(err.error?.errors ?? [{ field: null, code: 'error', message: err.message }]);
      return null;
    } finally {
      if (seq === this.sequence) this.loading.set(false);
    }
  }

  /** Reloads the current page; when it comes back empty and is not page 1, goes back one page (design D7). */
  async reload(): Promise<void> {
    const r = await this.load(this.pageNo());
    if (r && !r.items.length && this.pageNo() > 1) await this.load(this.pageNo() - 1);
  }

  protected definition(i: PendingItem): ApprovalDefinitionMeta | undefined {
    return this.page().approvals?.definitions.find((d) => d.name === i.definition);
  }

  /** The approval label, or the raw definition name for one metadata does not list (a removed definition). */
  protected definitionText(i: PendingItem): string {
    return this.definition(i)?.label.text ?? i.definition;
  }

  /** The step label, or the raw step name when the definition or the step is not in metadata. */
  protected stepText(i: PendingItem): string {
    return this.definition(i)?.steps.find((s) => s.name === i.stepName)?.label.text ?? i.stepName;
  }

  protected cell(c: FieldMeta, i: PendingItem): string {
    switch (c.field) {
      case 'record':
        return i.display;
      case 'definition':
        return this.definitionText(i);
      case 'stepName':
        return this.stepText(i);
      default:
        return displayValue(c, (i as unknown as Record<string, unknown>)[c.field]);
    }
  }

  /** The detail page route with the record id, when the item's definition names a detail page metadata has. */
  protected recordUrl(i: PendingItem): UrlTree | null {
    const name = this.definition(i)?.detailPage;
    const target = name ? this.md.page(name) : undefined;
    return target ? this.link('/' + target.route.replace(':id', encodeURIComponent(i.recordKey ?? String(i.recordId)))) : null;
  }
}
