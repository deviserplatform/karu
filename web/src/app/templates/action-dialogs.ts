import { Component, DestroyRef, Directive, ElementRef, afterNextRender, inject, input, output } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { ActionIntent, RecordActionMeta } from '../core/metadata';
import { FieldsForm, FormFields, singleSection } from './form-fields';

/** Semantic button modifier by intent (design D11); neutral/missing maps to secondary. Compose with `btn`. */
export function intentClass(intent: ActionIntent | undefined): string {
  switch (intent) {
    case 'primary':
      return 'btn-primary';
    case 'danger':
      return 'btn-danger';
    default:
      return 'btn-secondary';
  }
}

/**
 * Opens a native `<dialog>` as a modal once it is in the document (top layer, focus trap, backdrop), and turns the
 * browser's Escape `cancel` into the `dismiss` output so the owner can drop its state. Angular removal must close
 * the native modal and restore its available invoker; removing an open dialog alone leaves focus on the body.
 */
@Directive({
  selector: 'dialog[karuModal]',
  host: { '(cancel)': '$event.preventDefault(); dismiss.emit()' },
})
export class Modal {
  readonly dismiss = output<void>();
  constructor() {
    const el = inject(ElementRef<HTMLDialogElement>).nativeElement as HTMLDialogElement;
    const document = el.ownerDocument;
    let invoker: HTMLElement | null = null;
    afterNextRender(() => {
      if (el.isConnected && !el.open) {
        invoker = document.activeElement instanceof HTMLElement ? document.activeElement : null;
        el.showModal();
      }
    });
    inject(DestroyRef).onDestroy(() => {
      const active = document.activeElement;
      const restore = !active || active === document.body || el.contains(active);
      if (el.open) el.close();
      if (restore && invoker?.isConnected && !invoker.matches(':disabled') && !invoker.closest('[inert]')) {
        invoker.focus({ preventScroll: true });
      }
    });
  }
}

const DIALOG_CLASS = 'dialog';

/** Confirmation before an action with `confirm: true` and before every delete (web-renderer: Confirm and input dialogs). */
@Component({
  selector: 'karu-confirm-dialog',
  imports: [Modal],
  template: `
    <dialog karuModal (dismiss)="dismissed.emit()" data-testid="confirm-dialog" aria-labelledby="karu-confirm-title" [class]="dialogClass">
      <div class="flex flex-col gap-3 p-4">
        <h2 id="karu-confirm-title" class="section-heading" data-testid="confirm-title">{{ action().label.text }}</h2>
        <p class="text-small" data-testid="confirm-message">{{ message() }}</p>
        <div class="toolbar justify-end">
          <button type="button" data-testid="confirm-cancel" class="btn btn-secondary" (click)="dismissed.emit()">Cancel</button>
          <button type="button" data-testid="confirm-ok" [disabled]="busy()" [class]="'btn ' + okClass()" (click)="confirmed.emit()">{{ action().label.text }}</button>
        </div>
      </div>
    </dialog>
  `,
})
export class ConfirmDialog {
  readonly action = input.required<RecordActionMeta>();
  readonly busy = input(false);
  readonly confirmed = output<void>();
  readonly dismissed = output<void>();

  protected readonly dialogClass = DIALOG_CLASS;
  protected okClass = () => intentClass(this.action().name === 'delete' ? (this.action().intent ?? 'danger') : this.action().intent);
  protected message = () => (this.action().name === 'delete' ? 'Delete this record? It will no longer be listed.' : `Run ${this.action().label.text} on this record?`);
}

/**
 * The form of a command's `input` (web-renderer: Confirm and input dialogs), built by the owner with
 * `buildForm(action.input)` so it can place 422 errors on the fields. Submitting is the confirmation.
 */
@Component({
  selector: 'karu-input-dialog',
  imports: [Modal, ReactiveFormsModule, FormFields],
  template: `
    <dialog karuModal (dismiss)="dismissed.emit()" data-testid="input-dialog" aria-labelledby="karu-input-title" [class]="dialogClass">
      <form [formGroup]="form()" (ngSubmit)="sent.emit()" novalidate class="flex flex-col gap-3 p-4">
        <h2 id="karu-input-title" class="section-heading" data-testid="input-title">{{ action().label.text }}</h2>
        @if (errors().length) {
          <ul role="alert" data-testid="input-errors" class="alert-error">
            @for (e of errors(); track $index) {
              <li>{{ e }}</li>
            }
          </ul>
        }
        <karu-form-fields [sections]="sections()" [form]="form()" [submitted]="submitted()" />
        <div class="toolbar justify-end">
          <button type="button" data-testid="input-cancel" class="btn btn-secondary" (click)="dismissed.emit()">Cancel</button>
          <button type="submit" data-testid="input-submit" [disabled]="busy()" [class]="'btn ' + okClass()">{{ action().label.text }}</button>
        </div>
      </form>
    </dialog>
  `,
})
export class InputDialog {
  readonly action = input.required<RecordActionMeta>();
  readonly form = input.required<FieldsForm>();
  readonly submitted = input(false);
  readonly busy = input(false);
  /** Messages that belong to no input field. */
  readonly errors = input<string[]>([]);
  readonly sent = output<void>();
  readonly dismissed = output<void>();

  protected readonly dialogClass = DIALOG_CLASS;
  protected sections = () => singleSection(this.action().input ?? []);
  protected okClass = () => intentClass(this.action().intent);
}
