import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, output, signal } from '@angular/core';
import { ApprovalsClient, DecisionResult } from '../core/approvals';
import { FieldError, RecordActionMeta } from '../core/metadata';
import { InputDialog, intentClass } from './action-dialogs';
import { FieldsForm, applyServerErrors, buildForm } from './form-fields';

/**
 * The decision buttons of one assignment (web-renderer: Decision buttons and Decision dialog, design D6): one button per
 * decision of the approvals block, styled by intent. A button opens the input dialog with the decision's `comment`
 * input and its form rules; submitting posts `{ decision, comment }` to `/api/approvals/<assignmentId>/decision`,
 * cancelling or Escape sends nothing. 200 closes the dialog and emits `decided`. A refusal keeps the dialog open with its
 * messages (a `comment` error under the comment); once the user closes it, `closed` is emitted so the owner reloads.
 * Nothing is removed optimistically: the owner changes its rows only when it reloads.
 */
@Component({
  selector: 'karu-decision-buttons',
  imports: [InputDialog],
  host: {
    class: 'flex flex-wrap gap-2',
    'data-testid': 'decision-buttons',
    '(click)': '$event.stopPropagation()',
    '(keydown)': '$event.stopPropagation()',
  },
  template: `
    @for (d of decisions(); track d.name) {
      <button
        type="button"
        [attr.data-testid]="'decision-' + d.name"
        [attr.data-intent]="d.intent ?? 'neutral'"
        [disabled]="busy()"
        [class]="buttonClass(d)"
        (click)="start(d)"
      >{{ d.label.text }}</button>
    }
    @if (asking(); as d) {
      <karu-input-dialog [action]="d" [form]="form()!" [submitted]="submitted()" [busy]="busy()" [errors]="errors()" (sent)="send(d)" (dismissed)="close()" />
    }
  `,
})
export class DecisionButtons {
  private client = inject(ApprovalsClient);

  /** The approvals block's `decisions` (Approved, Rejected). */
  readonly decisions = input.required<RecordActionMeta[]>();
  readonly assignmentId = input.required<number>();
  readonly size = input<'row' | 'header'>('row');
  /** 200: the decision was recorded; the owner reloads its list (and record). */
  readonly decided = output<DecisionResult>();
  /** The dialog was closed after a refusal or failure; the owner reloads, since its rows may be stale. */
  readonly closed = output<void>();

  protected asking = signal<RecordActionMeta | null>(null);
  protected form = signal<FieldsForm | null>(null);
  protected submitted = signal(false);
  protected busy = signal(false);
  protected errors = signal<string[]>([]);
  private failed = false;

  protected buttonClass = (d: RecordActionMeta) =>
    'whitespace-nowrap rounded font-medium disabled:opacity-60 ' +
    (this.size() === 'row' ? 'px-2 py-1 text-xs ' : 'px-3 py-1.5 text-sm ') +
    intentClass(d.intent);

  protected start(d: RecordActionMeta) {
    if (this.busy()) return;
    this.form.set(buildForm(d.input ?? []));
    this.submitted.set(false);
    this.errors.set([]);
    this.failed = false;
    this.asking.set(d);
  }

  protected close() {
    if (this.busy()) return;
    this.asking.set(null);
    this.form.set(null);
    if (this.failed) {
      this.failed = false;
      this.closed.emit();
    }
  }

  protected async send(d: RecordActionMeta) {
    const fg = this.form();
    if (!fg || this.busy()) return;
    this.submitted.set(true);
    this.errors.set([]);
    if (fg.invalid) {
      fg.markAllAsTouched();
      return;
    }
    const value = fg.controls['comment']?.value;
    const comment = value === null || value === undefined ? '' : String(value);
    this.busy.set(true);
    try {
      const result = await this.client.decide(this.assignmentId(), d.name, comment);
      this.busy.set(false);
      this.failed = false;
      this.close();
      this.decided.emit(result);
    } catch (e) {
      this.busy.set(false);
      this.failed = true;
      const err = e as HttpErrorResponse;
      const list: FieldError[] = err.error?.errors ?? [{ field: null, code: 'error', message: err.message }];
      this.errors.set(applyServerErrors(fg, list));
    }
  }
}
