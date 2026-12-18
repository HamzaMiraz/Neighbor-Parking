import { HttpErrorResponse, HttpEvent, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Observable, catchError, throwError } from 'rxjs';
import { Api, ApiError } from './api';
import { User } from './models';

@Injectable({ providedIn: 'root' })
export class Auth {
  private readonly api = inject(Api);
  private readonly router = inject(Router);

  readonly user = signal<User | null>(null);
  readonly ready = signal(false);
  readonly signedIn = computed(() => this.user() !== null);
  private bootPromise: Promise<void> | null = null;

  /** Restores the session once per page load (also ensures the CSRF cookie exists). */
  boot(): Promise<void> {
    this.bootPromise ??= (async () => {
      try {
        // Anonymous-friendly: 200 with user null when signed out; the response also issues the CSRF cookie.
        // The API omits null properties, so an anonymous response is `{}`.
        const { user } = await this.api.session();
        this.user.set(user ?? null);
      } catch {
        this.user.set(null);
      } finally {
        this.ready.set(true);
      }
    })();
    return this.bootPromise;
  }

  async login(email: string, password: string): Promise<void> {
    const { user } = await this.api.login(email, password);
    this.user.set(user);
  }

  async register(body: Partial<User> & { password: string }): Promise<void> {
    const { user } = await this.api.register(body);
    this.user.set(user);
  }

  async logout(): Promise<void> {
    await this.api.logout().catch(() => undefined);
    this.user.set(null);
    await this.router.navigateByUrl('/login');
  }

  /** Called when the server reports that the session is no longer valid. */
  sessionEnded(): void {
    if (!this.user()) return;
    this.user.set(null);
    const returnUrl = this.router.url.startsWith('/login') ? undefined : this.router.url;
    void this.router.navigate(['/login'], { queryParams: { returnUrl, expired: 1 } });
  }
}

// inject() must run before the first await: after it, the injection context is gone (NG0203).
export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(Auth);
  const router = inject(Router);
  await auth.boot();
  return auth.signedIn() ? true : router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

export const guestGuard: CanActivateFn = async () => {
  const auth = inject(Auth);
  const router = inject(Router);
  await auth.boot();
  return auth.signedIn() ? router.createUrlTree(['/']) : true;
};

const UNSAFE = new Set(['POST', 'PUT', 'PATCH', 'DELETE']);

function readCookie(name: string): string | null {
  const match = document.cookie.split('; ').find(c => c.startsWith(name + '='));
  return match ? decodeURIComponent(match.substring(name.length + 1)) : null;
}

function withCsrf(req: HttpRequest<unknown>): HttpRequest<unknown> {
  if (!UNSAFE.has(req.method)) return req;
  const token = readCookie('np_xsrf');
  return token ? req.clone({ setHeaders: { 'X-XSRF-TOKEN': token } }) : req;
}

/**
 * Adds the double-submit CSRF header, retries once when the server rotated the token,
 * converts failures to ApiError, and ends the local session on 401.
 */
export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(Auth);
  const send = (attempt: number): Observable<HttpEvent<unknown>> =>
    next(withCsrf(req)).pipe(
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse) {
          const code = (error.error as { code?: string } | null)?.code;
          if (error.status === 403 && code === 'CSRF_TOKEN_INVALID' && attempt === 0) {
            return send(1); // the 403 response carried a fresh token cookie
          }
          if (error.status === 401 && !req.url.includes('/auth/login') && !req.url.endsWith('/me')) {
            auth.sessionEnded();
          }
        }
        return throwError(() => ApiError.from(error));
      }),
    );
  return send(0);
};
