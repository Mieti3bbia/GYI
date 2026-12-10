import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of, tap } from 'rxjs';

export interface SessionIdentity {
  id: string;
  email: string;
  role: 'Editor' | 'Operator';
}

@Injectable({ providedIn: 'root' })
export class DemoSession {
  private readonly http = inject(HttpClient);
  private identity: SessionIdentity | null = null;

  get id(): string | null {
    return this.identity?.id ?? null;
  }

  get role(): SessionIdentity['role'] | null {
    return this.identity?.role ?? null;
  }

  login(email: string, password: string) {
    return this.http
      .post<SessionIdentity>('/api/session', { email, password })
      .pipe(tap((identity) => (this.identity = identity)));
  }

  register(input: { firstName: string; lastName: string; email: string; password: string }) {
    return this.http
      .post<SessionIdentity>('/api/session/register', input)
      .pipe(tap((identity) => (this.identity = identity)));
  }

  restore() {
    return this.http
      .get<SessionIdentity>('/api/session')
      .pipe(tap((identity) => (this.identity = identity)));
  }

  logout() {
    return this.http.delete<void>('/api/session').pipe(tap(() => (this.identity = null)));
  }
}

function roleGuard(role: SessionIdentity['role']): CanActivateFn {
  return () => {
    const session = inject(DemoSession);
    const router = inject(Router);
    if (session.id) return session.role === role ? true : router.createUrlTree(['/home']);
    return session.restore().pipe(
      map((identity) => (identity.role === role ? true : router.createUrlTree(['/home']))),
      catchError(() => of(router.createUrlTree(['/home']))),
    );
  };
}

export const editorGuard = roleGuard('Editor');
export const operatorGuard = roleGuard('Operator');
