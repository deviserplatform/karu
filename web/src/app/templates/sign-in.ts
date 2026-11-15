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
      <h1 class="text-xl font-semibold md:text-2xl" data-testid="page-title">Sign in</h1>
      @if (session.identity() === 'oidc') {
        <p class="mt-1 text-sm text-muted">Sign in with your organisation account.</p>
        @if (signInError) {
          <p role="alert" data-testid="sign-in-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">Sign-in failed. Try again.</p>
        }
        <button
          type="button"
          data-testid="sign-in-oidc"
          class="mt-4 rounded-card border border-primary-500 bg-primary-700 px-4 py-2 font-medium text-on-primary hover:bg-primary-600"
          (click)="signInWithProvider()"
        >Sign in</button>
      } @else {
        <p class="mt-1 text-sm text-muted">Pick a development user.</p>
        @if (errors().length) {
          <ul role="alert" data-testid="sign-in-errors" class="mt-3 rounded-card border border-danger bg-danger-soft p-3 text-sm text-danger">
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
                class="flex w-full flex-col items-start rounded-card border border-line bg-surface px-4 py-3 text-left hover:border-primary-500 hover:bg-primary-50 disabled:opacity-60"
                (click)="pick(u.name)"
              >
                <span class="font-medium">{{ u.name }}</span>
                <span class="text-sm text-muted" data-testid="dev-user-roles">{{ u.roles.join(', ') }}</span>
              </button>
            </li>
          } @empty {
            <li class="text-sm text-muted" data-testid="no-dev-users">No development users are declared.</li>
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
