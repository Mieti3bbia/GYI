import { Component, inject, input, signal } from '@angular/core';
import { packageStatus, type PackageHistoryEntry } from '../api/experiences';
import { PackagesApi } from '../api/packages-api';
import { bindRequest } from '../api/request';
import { euros, timestampFormatter } from '../ui/format';

@Component({
  selector: 'app-package-history',
  template: `
    <details #history (toggle)="history.open && load()">
      <summary>Storico versioni</summary>
      @if (loading()) {
        <p role="status">Caricamento delle versioni…</p>
      } @else if (failed()) {
        <p role="alert">Impossibile caricare lo storico.</p>
        <button type="button" class="secondary" (click)="load()">Riprova</button>
      }
      @for (entry of entries(); track entry.package.revision) {
        @let version = entry.package;
        <article>
          <div class="row">
            <strong>Versione {{ version.revision }} · {{ status[version.status] }}</strong>
            <b>{{ euros.format(version.price) }}</b>
          </div>
          <span>{{ version.name }} · {{ version.departureName }} → {{ version.arrivalName }}</span>
          <small>
            @for (item of version.experiences; track item.id; let last = $last) {
              {{ item.name }}{{ last ? '' : ' + ' }}
            }
          </small>
          <small>{{ entry.authorName }} · {{ timestamp(entry.createdAt) }}</small>
          @if (entry.reviewedAt) {
            <small>{{ status[entry.outcome] }} · {{ timestamp(entry.reviewedAt) }}</small>
          }
          @if (version.rejectionReason) {
            <p>{{ version.rejectionReason }}</p>
          }
        </article>
      }
    </details>
  `,
  styles: `
    summary {
      cursor: pointer;
      color: var(--ui-accent);
      font-weight: 650;
    }
    article {
      display: grid;
      gap: 0.25rem;
      padding-block: 0.7rem;
      border-bottom: 1px solid var(--ui-line);
    }
    small {
      color: var(--ui-muted);
    }
  `,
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
