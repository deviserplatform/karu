import { Component, input } from '@angular/core';
import { PageMeta } from '../core/metadata';

@Component({
  selector: 'karu-unknown-template',
  template: `
    <div role="alert" data-testid="unknown-template" class="rounded-card border border-danger bg-danger-soft p-4 text-danger">
      @if (page(); as p) {
        Page <strong>{{ p.title.text }}</strong> asks for template <code>{{ p.template }}</code>, which this renderer does not have.
      } @else {
        Page not found.
      }
    </div>
  `,
})
export class UnknownTemplate {
  readonly page = input<PageMeta | null>(null);
}
