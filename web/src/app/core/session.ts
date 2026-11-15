import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { catchError, firstValueFrom, throwError } from 'rxjs';
import { FieldError } from './metadata';

/** A development user (design D5): the signed-in user or one of the users the sign-in page offers. */
export interface SessionUser {
  name: string;
  roles: string[];
}
/** A user offered by the sign-in page and the user switch; same shape as the signed-in user. */
export type DevUser = SessionUser;
/** Body of `GET /api/session`, `POST /api/session` (design D5). */
export interface SessionInfo {
  accessChecks: boolean;
  /** Which identity the runtime uses; a body without it means `'dev'` when dev users are listed, else null. */
  identity: 'dev' | 'oidc' | null;
  user: SessionUser | null;
  devUsers: DevUser[];
}

/** What a runtime without `/api/session` (404) means: access checks off, nobody signed in. */
export const NO_SESSION: SessionInfo = { accessChecks: false, identity: null, user: null, devUsers: [] };

/**
 * The development session (design D11). `load()` runs in the app initializer before the metadata; a 404 (a runtime
 * without sessions) counts as access checks off. Signing in, switching and signing out reload the page, so metadata,
 * routes and caches are rebuilt for the new roles.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  private http = inject(HttpClient);

  readonly session = signal<SessionInfo>(NO_SESSION);
  readonly accessChecks = computed(() => this.session().accessChecks);
  readonly user = computed(() => this.session().user);
  readonly devUsers = computed(() => this.session().devUsers);
  readonly identity = computed(() => this.session().identity);
  /** Access checks on and nobody signed in: the app shows only the sign-in page. */
  readonly needsSignIn = computed(() => this.accessChecks() && !this.user());

  async load(): Promise<SessionInfo> {
    try {
      const s = await firstValueFrom(this.http.get<SessionInfo>('/api/session'));
      this.session.set(normalise(s));
    } catch {
      // 404: the runtime has no sessions. Any other failure is treated the same; the metadata load reports it.
      this.session.set(NO_SESSION);
    }
    return this.session();
  }

  /**
   * `POST /api/session` with `{ user: name }`, then a reload of the current URL (`home`: of the start page). Resolves to the server's errors (422 `unknownUser`) when
   * the sign-in is refused; on success the page reloads and the promise does not matter.
   */
  async signIn(name: string, home = false): Promise<FieldError[]> {
    try {
      const s = await firstValueFrom(this.http.post<SessionInfo>('/api/session', { user: name }));
      this.session.set(normalise(s));
    } catch (e) {
      const err = e as HttpErrorResponse;
      return err.error?.errors ?? [{ field: null, message: err.message }];
    }
    this.reload(home);
    return [];
  }

  /** Switching user is a sign-in as another dev user; the app reopens at its start page, which the new roles may change. */
  switchTo(name: string): Promise<FieldError[]> {
    return this.signIn(name, true);
  }

  /** `DELETE /api/session`, then a reload (the app opens on the sign-in page). */
  async signOut(): Promise<void> {
    try {
      await firstValueFrom(this.http.delete('/api/session'));
    } finally {
      this.reload(true);
    }
  }

  /**
   * Full reload: rebuilds metadata, routes and caches for the new user. `home` reopens the app at its base URL (the
   * start page) instead of the current URL.
   */
  reload(home = false): void {
    if (home) location.assign(document.baseURI);
    else location.reload();
  }
}

function normalise(s: Partial<SessionInfo> | null): SessionInfo {
  const devUsers = s?.devUsers ?? [];
  const identity = s?.identity === 'dev' || s?.identity === 'oidc' ? s.identity : s?.identity === undefined && devUsers.length ? 'dev' : null;
  return { accessChecks: !!s?.accessChecks, identity, user: s?.user ?? null, devUsers };
}

let redirected = false;

/** `/auth/sign-in?returnUrl=<current path and query, encoded>` (design D12); `signInError` is not carried over. */
export function signInUrl(): string {
  const q = new URLSearchParams(location.search);
  q.delete('signInError');
  const rest = q.toString();
  return '/auth/sign-in?returnUrl=' + encodeURIComponent(location.pathname + (rest ? '?' + rest : ''));
}

/** Opens the provider sign-in in the same tab. */
export function goToProviderSignIn(): void {
  location.assign(signInUrl());
}

/**
 * A 401 from an `/api` call other than `/api/session` while a provider user is signed in means the provider session
 * expired: navigate to the provider sign-in once per page load. The error still reaches the caller.
 */
export const sessionExpiry: HttpInterceptorFn = (req, next) => {
  const sessions = inject(SessionService); // inject() only works synchronously, not inside catchError
  return next(req).pipe(
    catchError((e) => {
      const path = req.url.split('?')[0];
      if (e instanceof HttpErrorResponse && e.status === 401 && path.startsWith('/api/') && path !== '/api/session' && !redirected) {
        const session = sessions.session();
        if (session.identity === 'oidc' && session.user) {
          redirected = true;
          goToProviderSignIn();
        }
      }
      return throwError(() => e);
    }),
  );
};
