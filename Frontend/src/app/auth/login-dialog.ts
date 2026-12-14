import { Component, ElementRef, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { bindRequest } from '../api/request';
import { DialogClose } from '../ui/dialog-close';
import { DemoSession } from './demo-session';

@Component({
  selector: 'dialog[appLogin]',
  imports: [ReactiveFormsModule, DialogClose],
  templateUrl: './login-dialog.html',
  styleUrl: './login-dialog.css',
})
export class LoginDialog {
  protected readonly dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  private readonly session = inject(DemoSession);
  private readonly router = inject(Router);
  protected readonly form = inject(NonNullableFormBuilder).group({ username: '', password: '' });
  protected readonly failed = signal(false);
  protected readonly signingIn = signal(false);
  private readonly signIn = bindRequest(this.signingIn);

  showModal(): void {
    this.dialog.showModal();
  }

  protected login(): void {
    if (this.signingIn()) return;
    const { username, password } = this.form.getRawValue();
    this.failed.set(false);
    this.signIn(this.session.login(username, password), {
      next: ({ id, role }) =>
        void this.router.navigate(role === 'EconomicOperator' ? ['/operatore'] : ['/editor', id]),
      error: () => this.failed.set(true),
    });
  }
}
