import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { ApprovalsClient, DecisionResult, RecordApprovalAssignment, RecordApprovalRequest, RecordApprovalStep } from '../core/approvals';
import { displayValue } from '../core/format';
import { ApprovalDefinitionMeta, ApprovalsMeta, FieldError, FieldMeta } from '../core/metadata';
import { DecisionButtons } from './approval-decision';

/**
 * Semantic status modifiers (design D6): pending/active are primary, approved success, rejected danger,
 * waiting/skipped/cancelled and unknown values neutral. Metadata carries no CSS class.
 */
const BADGE: Record<string, string> = {
  Pending: 'badge-primary',
  Active: 'badge-primary',
  Approved: 'badge-success',
  Rejected: 'badge-danger',
  Waiting: 'badge-neutral',
  Skipped: 'badge-neutral',
  Cancelled: 'badge-neutral',
};
export const badgeClass = (status: string) => 'badge ' + (Object.hasOwn(BADGE, status) ? BADGE[status] : 'badge-neutral');

/**
 * The Approvals list of a detail page (web-renderer: Approvals list on the record, design D6): GET
 * `<block.dataEndpoint>/<recordId>`, one block per request (newest first, as the server orders them) with its approval
 * label and status, then per step its label, status and an assignment table (cards below `md`) with the block's columns.
 * Requests or steps of a definition metadata does not list (a removed definition) show their raw names. Assignments
 * with `canDecide` get the decision buttons; a refused decision reloads the list once its dialog closes.
 */
@Component({
  selector: 'karu-record-approvals',
  imports: [DecisionButtons],
  template: `
    @let b = block();
    <section data-testid="record-approvals" class="mt-6 min-w-0" [attr.aria-label]="b.title.text">
      <h2 class="subsection-heading">{{ b.title.text }}</h2>

      @if (errors().length) {
        <ul role="alert" data-testid="record-approvals-errors" class="alert-error mt-3">
          @for (e of errors(); track $index) {
            <li>{{ e.message }}</li>
          }
        </ul>
      }

      @if (items(); as list) {
        @if (!list.length) {
          <p data-testid="record-approvals-empty" class="empty-state mt-3">No approvals on this record.</p>
        }
        <ol class="mt-3 flex flex-col gap-3">
          @for (r of list; track r.requestId) {
            <li data-testid="approval-request" [attr.data-request]="r.requestId" class="card min-w-0 p-3">
              <div class="flex flex-wrap items-center gap-2">
                <span class="text-strong break-words" data-testid="approval-request-label">{{ definitionText(r) }}</span>
                <span data-testid="approval-status" [attr.data-status]="r.status" [class]="badge(r.status)">{{ statusText(r.status) }}</span>
                <span class="text-subtle" data-testid="approval-request-meta">{{ r.requestedBy }} · {{ time(r.requestedAt) }}</span>
              </div>
              <ol class="mt-2 flex flex-col gap-2">
                @for (s of r.steps; track s.stepNo) {
                  <li data-testid="approval-step" [attr.data-step]="s.stepName" class="min-w-0">
                    <div class="text-small flex flex-wrap items-center gap-2">
                      <span class="text-medium break-words" data-testid="approval-step-label">{{ stepText(r, s) }}</span>
                      <span data-testid="approval-status" [attr.data-status]="s.status" [class]="badge(s.status)">{{ statusText(s.status) }}</span>
                    </div>
                    @if (s.assignments.length) {
                      <!-- md and up: a table with the block's columns -->
                      <div class="mt-2 hidden overflow-x-auto md:block">
                        <table class="data-table">
                          <thead>
                            <tr>
                              @for (c of columns(); track c.field) {
                                <th>{{ c.label.text }}</th>
                              }
                              @if (decidable(s)) {
                                <th><span class="sr-only">Decisions</span></th>
                              }
                            </tr>
                          </thead>
                          <tbody>
                            @for (a of s.assignments; track a.assignmentId) {
                              <tr data-testid="approval-assignment" [attr.data-assignment]="a.assignmentId">
                                @for (c of columns(); track c.field) {
                                  <td class="break-words" [attr.data-col]="c.field">
                                    @if (c.field === 'status') {
                                      <span [class]="badge(a.status)">{{ cell(c, a) }}</span>
                                    } @else {
                                      {{ cell(c, a) }}
                                    }
                                  </td>
                                }
                                @if (decidable(s)) {
                                  <td data-col="karu-decisions">
                                    @if (a.canDecide) {
                                      <karu-decision-buttons class="justify-end" [decisions]="b.decisions" [assignmentId]="a.assignmentId" (decided)="decided.emit($event)" (closed)="reload()" />
                                    }
                                  </td>
                                }
                              </tr>
                            }
                          </tbody>
                        </table>
                      </div>
                      <!-- below md: the same assignments as cards -->
                      <ul class="mt-2 flex flex-col gap-2 md:hidden">
                        @for (a of s.assignments; track a.assignmentId) {
                          <li data-testid="approval-assignment" [attr.data-assignment]="a.assignmentId" class="card min-w-0 p-3">
                            @for (c of columns(); track c.field) {
                              <div class="card-field" [attr.data-col]="c.field">
                                <span class="text-subtle">{{ c.label.text }}</span>
                                @if (c.field === 'status') {
                                  <span [class]="badge(a.status)">{{ cell(c, a) }}</span>
                                } @else {
                                  <span class="numeric-value min-w-0 break-words">{{ cell(c, a) }}</span>
                                }
                              </div>
                            }
                            @if (a.canDecide) {
                              <karu-decision-buttons class="mt-2" [decisions]="b.decisions" [assignmentId]="a.assignmentId" (decided)="decided.emit($event)" (closed)="reload()" />
                            }
                          </li>
                        }
                      </ul>
                    }
                  </li>
                }
              </ol>
            </li>
          }
        </ol>
      } @else if (loading()) {
        <p class="text-subtle mt-3">Loading…</p>
      }
    </section>
  `,
})
export class RecordApprovals implements OnInit {
  private client = inject(ApprovalsClient);

  readonly block = input.required<ApprovalsMeta>();
  /** The record id, appended to the block's data endpoint. */
  readonly recordId = input.required<string>();
  /** A decision returned 200; the owner reloads the record and this list (design D7). */
  readonly decided = output<DecisionResult>();

  protected items = signal<RecordApprovalRequest[] | null>(null);
  protected loading = signal(false);
  protected errors = signal<FieldError[]>([]);
  private sequence = 0;

  protected columns = computed<FieldMeta[]>(() => this.block().columns);

  ngOnInit() {
    void this.reload();
  }

  /** Loads the record's runs again; the list changes only with a server answer (design D7). */
  async reload(): Promise<void> {
    const seq = ++this.sequence;
    this.loading.set(true);
    try {
      const body = await this.client.forRecord(this.block().dataEndpoint, this.recordId());
      if (seq !== this.sequence) return;
      this.items.set(body.items);
      this.errors.set([]);
    } catch (e) {
      if (seq !== this.sequence) return;
      const err = e as HttpErrorResponse;
      this.items.set(null);
      this.errors.set(err.error?.errors ?? [{ field: null, code: 'error', message: err.message }]);
    } finally {
      if (seq === this.sequence) this.loading.set(false);
    }
  }

  protected badge = badgeClass;
  /** Decision buttons appear only on assignments with `canDecide: true` (ADR-0024). */
  protected decidable = (s: RecordApprovalStep) => s.assignments.some((a) => a.canDecide);

  private definition(r: RecordApprovalRequest): ApprovalDefinitionMeta | undefined {
    return this.block().definitions.find((d) => d.name === r.definition);
  }
  protected definitionText(r: RecordApprovalRequest): string {
    return this.definition(r)?.label.text ?? r.definition;
  }
  protected stepText(r: RecordApprovalRequest, s: RecordApprovalStep): string {
    return this.definition(r)?.steps.find((x) => x.name === s.stepName)?.label.text ?? s.stepName;
  }
  protected statusText(status: string): string {
    return this.block().statuses.find((x) => x.value === status)?.label.text ?? status;
  }
  protected time(v: string | null): string {
    return displayValue({ field: 'at', label: { key: '', text: '' }, type: 'datetime' } as FieldMeta, v);
  }
  /** An assignment cell; a null or empty comment or time is shown empty. */
  protected cell(c: FieldMeta, a: RecordApprovalAssignment): string {
    return displayValue(c, (a as unknown as Record<string, unknown>)[c.field]);
  }
}
