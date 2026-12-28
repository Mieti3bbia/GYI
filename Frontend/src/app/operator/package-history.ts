import { Component, inject, input, signal } from '@angular/core';
import { packageStatus, type PackageHistoryEntry } from '../api/packages';
import { PackagesApi } from '../api/packages-api';
import { bindRequest } from '../api/request';
import { euros, timestampFormatter } from '../ui/format';

@Component({
  selector: 'app-package-history',
  templateUrl: './package-history.html',
  styleUrl: './package-history.css',
})
export class PackageHistory {
  readonly id = input.required<string>();
  private readonly api = inject(PackagesApi);
  protected readonly euros = euros;
  protected readonly timestamp = timestampFormatter('medium');
  protected readonly status = packageStatus;
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly entries = signal<PackageHistoryEntry[]>([]);
  private readonly request = bindRequest(this.loading);

  protected load(): void {
    if (this.loading() || this.entries().length) return;
    this.failed.set(false);
    this.request(this.api.history(this.id()), {
      next: (entries) => this.entries.set(entries),
      error: () => this.failed.set(true),
    });
  }
}
