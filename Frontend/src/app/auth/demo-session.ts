import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of, tap } from 'rxjs';

type Role = 'Editor' | 'EconomicOperator';
interface SessionIdentity {
  id: string;
  role: Role;
}

/** Holds the current UI identity in memory and restores it using the server session cookie. */
@Injectable({ providedIn: 'root' })
export class DemoSession {
  private readonly http = inject(HttpClient);
  private identity: SessionIdentity | null = null;

  get id(): string | null {
    return this.identity?.id ?? null;
  }

  get role(): Role | null {
    return this.identity?.role ?? null;
  }

  login(username: string, password: string) {
    return this.http
      .post<SessionIdentity>('/api/session', { username, password })
      .pipe(tap((identity) => (this.identity = identity)));
  }

  /** Rechecks the cookie after a page reload or whenever a guard requires a fresh server identity. */
  restore() {
    return this.http.get<SessionIdentity>('/api/session').pipe(
      tap({
        next: (identity) => (this.identity = identity),
        error: () => (this.identity = null),
      }),
    );
  }

  logout() {
    return this.http.delete<void>('/api/session').pipe(tap(() => (this.identity = null)));
  }
}

/** Redirects requests for a reserved workspace when the session lacks its role. */
const requireRole =
  (role: Role, revalidate = false): CanActivateFn =>
  () => {
    const session = inject(DemoSession);
    const router = inject(Router);
    const home = router.createUrlTree(['/home']);
    if (!revalidate && session.id) return session.role === role ? true : home;
    return session.restore().pipe(
      map((identity) => (identity.id && identity.role === role ? true : home)),
      catchError(() => of(home)),
    );
  };

export const editorGuard = requireRole('Editor');
// Operator navigation revalidates the cookie with the API even if a UI identity is cached.
export const operatorGuard = requireRole('EconomicOperator', true);
