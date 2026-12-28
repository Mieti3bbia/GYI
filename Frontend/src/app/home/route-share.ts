import { Component, DOCUMENT, inject, input, OnChanges, signal } from '@angular/core';
import { ItinerariesApi } from '../api/itineraries-api';
import { LatestRequest } from '../api/request';
import { timestampFormatter } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';
import type { ShareSelection } from './visit-route';

@Component({
  selector: 'app-route-share',
  imports: [UiIcon],
  templateUrl: './route-share.html',
  styleUrl: './route-share.css',
})
export class RouteShare implements OnChanges {
  readonly itineraryId = input.required<string>();
  readonly selection = input.required<ShareSelection>();
  private readonly api = inject(ItinerariesApi);
  private readonly document = inject(DOCUMENT);
  private readonly formatExpiry = timestampFormatter('short');
  private readonly request = new LatestRequest();
  protected readonly link = signal<{
    url: string;
    encoded: string;
    expiry: string;
    expiresAt: number;
  } | null>(null);
  protected readonly creating = this.request.busy;
  protected readonly error = signal('');
  protected readonly copyStatus = signal<'idle' | 'copied' | 'manual' | 'instagram'>('idle');

  // VisitPlan keeps the same selection when only the cancellation terms change.
  ngOnChanges(): void {
    this.request.cancel();
    this.link.set(null);
    this.error.set('');
    this.copyStatus.set('idle');
  }

  /** Create a link only when the summary opens. Reopening an unchanged plan reuses it. */
  prepare(): void {
    this.copyStatus.set('idle');
    if (this.creating() || (this.link()?.expiresAt ?? 0) > Date.now()) return;
    this.link.set(null);
    this.error.set('');
    this.request.start(this.api.share(this.itineraryId(), this.selection()), {
      next: ({ reference, expiresAt }) => {
        const url = new URL('riepilogo/' + reference, this.document.baseURI).href;
        this.link.set({
          url,
          encoded: encodeURIComponent(url),
          expiresAt: Date.parse(expiresAt),
          expiry: this.formatExpiry(expiresAt),
        });
      },
      error: (error) => {
        this.error.set(error.error?.detail ?? 'Impossibile creare il link. Riprova.');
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
