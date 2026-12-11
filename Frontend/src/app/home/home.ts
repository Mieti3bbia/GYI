import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthSession, UserRole } from '../auth/auth-session';

@Component({
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './home.html',
})
export class Home {
  protected readonly session = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly form = inject(NonNullableFormBuilder).group({ email: '', password: '' });
  protected readonly error = signal<string | null>(null);
  protected readonly signingIn = signal(false);
  protected readonly signingOut = signal(false);
  protected readonly restoring = signal(false);
  protected readonly roleLabels: Record<UserRole, string> = {
    Editor: 'Editor',
    EconomicOperator: 'Operatore economico',
    Tourist: 'Turista',
  };

  constructor() {
    if (!this.session.user()) {
      this.restoring.set(true);
      this.session
        .restore()
        .pipe(
          takeUntilDestroyed(this.destroyRef),
          finalize(() => this.restoring.set(false)),
        )
        .subscribe({
          error: (error: HttpErrorResponse) => {
            if (error.status === 403) this.session.notice.set('Accesso non autorizzato.');
            else if (error.status !== 401)
              this.session.notice.set('Impossibile verificare la sessione. Riprova.');
          },
        });
    }
  }

  protected login(): void {
    if (this.signingIn()) return;
    const { email, password } = this.form.getRawValue();
    this.error.set(null);
    this.session.notice.set(null);
    this.signingIn.set(true);
    this.session
      .login(email, password)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.signingIn.set(false)),
      )
      .subscribe({
        next: (user) => {
          this.form.controls.password.reset();
          if (user.role === 'Editor') void this.router.navigate(['/editor']);
        },
        error: (error: HttpErrorResponse) =>
          this.error.set(
            error.status === 401
              ? 'Email o password non validi.'
              : error.status === 403
                ? 'Accesso non autorizzato.'
                : 'Servizio non disponibile. Riprova.',
          ),
      });
  }

  protected logout(): void {
    if (this.signingOut()) return;
    this.signingOut.set(true);
    this.session
      .logout()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.signingOut.set(false)),
      )
      .subscribe({
        error: () => this.session.notice.set('Impossibile terminare la sessione. Riprova.'),
      });
  }
}
