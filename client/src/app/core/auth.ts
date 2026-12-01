import { inject, Injectable, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Router } from '@angular/router';
import { catchError, firstValueFrom, from, switchMap, throwError } from 'rxjs';

export interface Session { accessToken: string; refreshToken: string; role: 'Admin' | 'Customer'; }
const key = 'minishop-session';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly current = signal<Session | null>(this.restore());
  readonly session = this.current.asReadonly();
  private refreshing?: Promise<Session>;

  private restore(): Session | null {
    try { return JSON.parse(sessionStorage.getItem(key) ?? 'null'); }
    catch { return null; }
  }

  private set(session: Session | null) {
    this.current.set(session);
    if (session) sessionStorage.setItem(key, JSON.stringify(session));
    else sessionStorage.removeItem(key);
  }

  async login(email: string, password: string) {
    this.set(await firstValueFrom(this.http.post<Session>('/api/auth/login', { email, password })));
  }

  refresh(previous: string): Promise<Session> {
    const session = this.session();
    if (!session) return Promise.reject(new Error('Oturum sona erdi.'));
    if (session.accessToken !== previous) return Promise.resolve(session);
    if (this.refreshing) return this.refreshing;
    this.refreshing = firstValueFrom(this.http.post<Session>('/api/auth/refresh', { token: session.refreshToken }))
      .then(next => {
        if (this.session() !== session) {
          void this.revoke(next.refreshToken);
          throw new Error('Oturum değişti.');
        }
        this.set(next);
        return next;
      })
      .catch(error => {
        if (this.session() === session && error instanceof HttpErrorResponse && error.status === 401) this.set(null);
        throw error;
      })
      .finally(() => { this.refreshing = undefined; });
    return this.refreshing;
  }

  async logout() {
    const session = this.session();
    this.set(null);
    if (session) await this.revoke(session.refreshToken);
  }

  private async revoke(token: string) {
    try { await firstValueFrom(this.http.post('/api/auth/logout', { token })); }
    catch { /* Local session has already ended. */ }
  }
}

export const jwtInterceptor: HttpInterceptorFn = (request, next) => {
  const session = inject(AuthService).session();
  return next(session && request.url.startsWith('/api/') && !request.url.startsWith('/api/auth/')
    ? request.clone({ setHeaders: { Authorization: 'Bearer ' + session.accessToken } }) : request);
};

export const refreshInterceptor: HttpInterceptorFn = (request, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const token = request.headers.get('Authorization')?.slice(7);
  return next(request).pipe(catchError((error: HttpErrorResponse) => {
    if (!token || error.status !== 401) return throwError(() => error);
    return from(auth.refresh(token)).pipe(
      catchError(refreshError => {
        if (!auth.session()) void router.navigate(['/auth/login'], { queryParams: { returnUrl: router.url } });
        return throwError(() => refreshError);
      }),
      switchMap(session => next(request.clone({ setHeaders: { Authorization: 'Bearer ' + session.accessToken } }))),
    );
  }));
};

export const authGuard = (_: unknown, state: { url: string }) => inject(AuthService).session()
  ? true : inject(Router).createUrlTree(['/auth/login'], { queryParams: { returnUrl: state.url } });
export const adminGuard = () => inject(AuthService).session()?.role === 'Admin'
  ? true : inject(Router).createUrlTree(['/products']);
