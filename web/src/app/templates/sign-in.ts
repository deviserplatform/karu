import { Component, inject, signal } from '@angular/core';
import { SessionService, goToProviderSignIn } from '../core/session';

/**
 * Sign-in page (design D11): shown for every route while access checks are on and nobody is signed in. Lists the
 * development users with their roles; picking one posts `/api/session` and reloads the app.
 */
@Component({
  selector: 'karu-sign-in',
  template: `
    <div data-testid="sign-in-page" class="mx-auto max-w-md">
      <h1 class="page-heading" data-testid="page-title">Sign in</h1>
      @if (session.identity() === 'oidc') {
        <p class="text-subtle mt-1">Sign in with your organisation account.</p>
        @if (signInError) {
          <p role="alert" data-testid="sign-in-errors" class="alert-error mt-3">Sign-in failed. Try again.</p>
        }
        <button
          type="button"
          data-testid="sign-in-oidc"
          class="btn btn-primary mt-4 px-4 py-2"
          (click)="signInWithProvider()"
        >Sign in</button>
      } @else {
        <p class="text-subtle mt-1">Pick a development user.</p>
        @if (errors().length) {
          <ul role="alert" data-testid="sign-in-errors" class="alert-error mt-3">
            @for (e of errors(); track $index) {
              <li>{{ e }}</li>
            }
          </ul>
        }
        <ul class="mt-4 flex flex-col gap-2" data-testid="dev-users">
          @for (u of session.devUsers(); track u.name) {
            <li>
              <button
                type="button"
                [attr.data-testid]="'sign-in-' + u.name"
                [disabled]="busy()"
                class="btn btn-secondary w-full flex-col items-start px-4 py-3"
                (click)="pick(u.name)"
              >
                <span class="text-medium">{{ u.name }}</span>
                <span class="text-subtle" data-testid="dev-user-roles">{{ u.roles.join(', ') }}</span>
              </button>
            </li>
          } @empty {
            <li class="text-subtle" data-testid="no-dev-users">No development users are declared.</li>
          }
        </ul>
      }
    </div>
  `,
})
export class SignIn {
  protected session = inject(SessionService);
  protected signInError = new URLSearchParams(location.search).get('signInError') === '1';
  protected signInWithProvider = goToProviderSignIn;
  protected busy = signal(false);
  protected errors = signal<string[]>([]);

  protected async pick(name: string) {
    this.busy.set(true);
    this.errors.set([]);
    const errs = await this.session.signIn(name);
    if (errs.length) {
      this.errors.set(errs.map((e) => e.message));
      this.busy.set(false);
    }
  }
}
