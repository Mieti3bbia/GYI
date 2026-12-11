import { HttpClient, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of, tap, throwError } from 'rxjs';

export type UserRole = 'Editor' | 'EconomicOperator' | 'Tourist';

export interface SessionUser {
  id: string;
  email: string;
  role: UserRole;
}

@Injectable({ providedIn: 'root' })
export class AuthSession {
  private readonly http = inject(HttpClient);
  readonly user = signal<SessionUser | null>(null);
  readonly notice = signal<string | null>(null);

  login(email: string, password: string) {
    return this.http.post<SessionUser>('/api/session', { email, password }).pipe(
      tap((user) => {
        this.user.set(user);
        this.notice.set(null);
      }),
    );
  }

  restore() {
    return this.http.get<SessionUser>('/api/session').pipe(tap((user) => this.user.set(user)));
  }

  logout() {
    return this.http.delete<void>('/api/session').pipe(tap(() => this.clear()));
  }

  clear(message: string | null = null): void {
    this.user.set(null);
    this.notice.set(message);
  }
}

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const session = inject(AuthSession);
  const router = inject(Router);
  const url = new URL(request.url, window.location.origin);
  const isApi = url.origin === window.location.origin && url.pathname.startsWith('/api/');
  const isSession = url.pathname === '/api/session';
  const user = session.user();
  return next(request).pipe(
    catchError((error: HttpErrorResponse) => {
      if (isApi && !isSession && user && error.status === 401 && session.user() === user) {
        session.clear('Sessione scaduta o non valida. Effettua di nuovo l’accesso.');
        void router.navigate(['/home']);
      } else if (isApi && !isSession && user && error.status === 403 && session.user() === user) {
        session.notice.set('Non sei autorizzato ad accedere a questa risorsa.');
        void router.navigate(['/home']);
      }
      return throwError(() => error);
    }),
  );
};

export const editorGuard: CanActivateFn = () => {
  const session = inject(AuthSession);
  const router = inject(Router);
  const home = router.createUrlTree(['/home']);
  const checkRole = (user: SessionUser) => {
    if (user.role === 'Editor') return true;
    session.notice.set('Accesso riservato agli editor.');
    return home;
  };
  const user = session.user();
  if (user) return checkRole(user);
  return session.restore().pipe(
    map(checkRole),
    catchError((error: HttpErrorResponse) => {
      if (error.status === 403) session.notice.set('Accesso non autorizzato.');
      else if (error.status !== 401)
        session.notice.set('Impossibile verificare la sessione. Riprova.');
      return of(home);
    }),
  );
};
