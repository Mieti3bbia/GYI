import { Component, inject, input, model, output, signal } from '@angular/core';
import type { ExperiencePackage } from '../api/packages';
import { PackagesApi } from '../api/packages-api';
import { bindRequest } from '../api/request';
import { PackageCard } from '../ui/package-card';

@Component({
  selector: 'app-package-review',
  imports: [PackageCard],
  templateUrl: './package-review.html',
  styles: ':host {display: grid; gap: 1rem; min-width: 0;}',
})
export class PackageReview {
  readonly packages = input.required<readonly ExperiencePackage[]>();
  readonly open = input.required<boolean>();
  readonly readOnly = input(false);
  readonly saving = model(false);
  readonly changed = output<void>();
  private readonly api = inject(PackagesApi);
  private readonly perform = bindRequest(this.saving);
  protected readonly rejecting = signal<string | null>(null);
  protected readonly message = signal('');
  protected readonly error = signal<{ id: string; text: string } | null>(null);

  protected decide(offer: ExperiencePackage, approve: boolean): void {
    if (this.saving() || this.readOnly() || (approve ? !this.open() : !this.message())) return;
    this.error.set(null);
    const request = this.api.reviewPackage(
      offer,
      approve ? { approve: true } : { approve: false, reason: this.message() },
    );
    this.perform(request, {
      next: () => {
        this.rejecting.set(null);
        this.message.set('');
        this.changed.emit();
      },
      error: (response) =>
        this.error.set({
          id: offer.id,
          text: response.error?.detail ?? 'Decisione non registrata. Riprova.',
        }),
    });
  }
}
