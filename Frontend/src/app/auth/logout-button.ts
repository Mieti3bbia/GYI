import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { UiIcon } from '../ui/ui-icon';
import { DemoSession } from './demo-session';

@Component({
  selector: 'button[appLogout]',
  imports: [UiIcon],
  host: { type: 'button', class: 'secondary icon-button', '(click)': 'logout()' },
  template: '<app-ui-icon name="logout" /> Esci',
})
export class LogoutButton {
  private readonly session = inject(DemoSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly failed = signal(false);

  protected logout(): void {
    this.failed.set(false);
    this.session
      .logout()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => void this.router.navigate(['/home']),
        error: () => this.failed.set(true),
      });
  }
}
