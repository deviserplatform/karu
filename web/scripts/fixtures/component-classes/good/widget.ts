import { Component } from '@angular/core';

/** A comment may mention bg-red-500 or hover:bg-blue-500 and stays harmless to the semantic check's string scan. */
const BUTTON = 'btn btn-primary md:w-64';
const PLAIN_WORDS = 'Sign-in failed. Try again.';
const KIND = 'list';

@Component({
  selector: 'karu-widget',
  host: { class: 'flex min-h-screen flex-col', '[class.hidden]': 'collapsed()' },
  template: `
    <section class="card flex flex-wrap items-center gap-2 p-4 md:w-1/2" data-testid="widget">
      <h1 class="text-subtle" [class.btn]="x" [class]="BUTTON + ' ' + (open ? 'grid grid-cols-2' : 'hidden')">{{ title }} text-red-500</h1>
      <!-- bg-black in a comment is ignored by the semantic extraction -->
      <button type="button" class="btn btn-primary w-[min(28rem,calc(100vw-2rem))] sr-only" [ngClass]="{ 'btn': ok }">OK</button>
      <table class="data-table w-full"><tr><th class="px-3">Name</th></tr></table>
    </section>
  `,
})
export class Widget {
  protected readonly BUTTON = BUTTON;
  protected readonly labels = { done: PLAIN_WORDS, kind: KIND };
}
