import { Component } from '@angular/core';

@Component({
  selector: 'karu-binding',
  host: { class: 'flex min-h-screen bg-canvas text-ink font-sans', '[class.cursor-pointer]': 'x' },
  template: `
    <tr [class.cursor-pointer]="!!detail()" [class]="open ? 'row-x' : 'flex'" routerLinkActive="bg-primary-100 font-semibold"></tr>
    <li [ngClass]="{ 'shadow-lg': open }" class="dark:text-ink md:hover:bg-surface"></li>
  `,
})
export class Binding {}
