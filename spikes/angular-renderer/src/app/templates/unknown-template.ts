import { Component, inject, input } from '@angular/core';
import { PageMeta, SessionService } from '../core/metadata';

@Component({
  selector: 'karu-unknown-template',
  template: `
    <div role="alert" data-testid="unknown-template" class="rounded-card border border-danger bg-danger-soft p-4 text-danger">
      @if (page(); as p) {
        Page <strong>{{ s.t(p.title) }}</strong> asks for template <code>{{ p.template }}</code>, which this renderer does not have.
      } @else {
        Page not found.
      }
    </div>
  `,
})
export class UnknownTemplate {
  protected s = inject(SessionService);
  readonly page = input<PageMeta | null>(null);
}
