import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { DemoSession } from '../auth/demo-session';

@Component({
  imports: [ReactiveFormsModule],
  templateUrl: './home.html',
})
export class Home {
  private readonly session = inject(DemoSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly form = inject(NonNullableFormBuilder).group({ username: '', password: '' });
  protected readonly failed = signal(false);
  protected readonly signingIn = signal(false);

  protected login(): void {
    if (this.signingIn()) return;
    const { username, password } = this.form.getRawValue();
    this.failed.set(false);
    this.signingIn.set(true);
    this.session
      .login(username, password)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.signingIn.set(false)),
      )
      .subscribe({
        next: () => void this.router.navigate(['/editor']),
        error: () => this.failed.set(true),
      });
  }
}
