import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, DOCUMENT, inject, input, OnChanges, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { Subscription } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { EconomicStop, ExperiencePackage, PackageChange } from '../api/itinerary';
import { timestampFormatter } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';
import { originalRevisions } from './visit-packages';

@Component({
  selector: 'app-route-share',
  imports: [UiIcon],
  templateUrl: './route-share.html',
  styleUrl: './route-share.css',
})
export class RouteShare implements OnChanges {
  readonly itineraryId = input.required<string>();
  readonly experiences = input.required<readonly EconomicStop[]>();
  readonly packages = input<readonly ExperiencePackage[]>([]);
  readonly changes = input<ReadonlyMap<string, PackageChange>>(new Map());
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);
  private readonly formatExpiry = timestampFormatter('short');
  private request?: Subscription;
  private selectionKey = '';
  protected readonly link = signal<{
    url: string;
    encoded: string;
    expiry: string;
    expiresAt: number;
  } | null>(null);
  protected readonly creating = signal(false);
  protected readonly error = signal('');
  protected readonly copyStatus = signal<'idle' | 'copied' | 'manual' | 'instagram'>('idle');

  // A change in order also creates a different route, even if the total stays the same.
  ngOnChanges(): void {
    // Deadlines are read on consultation. Updating them alone keeps the existing anonymous link.
    const key = JSON.stringify([
      this.itineraryId(),
      this.experiences().map((item) => item.id),
      this.packages().map(({ id, revision }) => [id, revision]),
      originalRevisions(this.packages(), this.changes()),
    ]);
    if (key === this.selectionKey) return;
    this.selectionKey = key;
    this.request?.unsubscribe();
    this.link.set(null);
    this.creating.set(false);
    this.error.set('');
    this.copyStatus.set('idle');
  }

  /** Create a link only when the summary opens. Reopening an unchanged plan reuses it. */
  prepare(): void {
    this.copyStatus.set('idle');
    if (this.creating() || (this.link()?.expiresAt ?? 0) > Date.now()) return;
    this.link.set(null);
    this.creating.set(true);
    this.error.set('');
    const ids = this.experiences().map(({ id }) => id);
    this.request = this.api
      .share(
        this.itineraryId(),
        ids,
        this.packages().map(({ id }) => id),
        originalRevisions(this.packages(), this.changes()),
      )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ reference, expiresAt }) => {
          const url = new URL('riepilogo/' + reference, this.document.baseURI).href;
          this.link.set({
            url,
            encoded: encodeURIComponent(url),
            expiresAt: Date.parse(expiresAt),
            expiry: this.formatExpiry(expiresAt),
          });
          this.creating.set(false);
        },
        error: (error: HttpErrorResponse) => {
          this.error.set(error.error?.detail ?? 'Impossibile creare il link. Riprova.');
          this.creating.set(false);
        },
      });
  }

  protected async copy(address: HTMLInputElement, instagram = false): Promise<void> {
    const current = this.link();
    try {
      await navigator.clipboard.writeText(address.value);
      if (current === this.link()) this.copyStatus.set(instagram ? 'instagram' : 'copied');
    } catch {
      if (current !== this.link()) return;
      address.select();
      this.copyStatus.set('manual');
    }
  }
}
