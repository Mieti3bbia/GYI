import { inject, signal, type WritableSignal } from '@angular/core';
import type { CatalogStop, StopDetails } from '../api/itinerary';
import { ItinerariesApi } from '../api/itineraries-api';
import { bindRequest } from '../api/request';
import type { MapStop } from '../map/map-stop';
import type { StopPreview } from './stop-form';

/** Lifecycle of a standalone catalog entry, separate from inline itinerary stops. */
export class CatalogStopEditor {
  private readonly api = inject(ItinerariesApi);
  private readonly performWrite: ReturnType<typeof bindRequest>;
  readonly preview = signal<MapStop[]>([]);
  readonly saved = signal<CatalogStop | null>(null);
  readonly error = signal<string | null>(null);

  constructor(private readonly busy: WritableSignal<boolean>) {
    this.performWrite = bindRequest(busy);
  }

  reset(): void {
    this.saved.set(null);
    this.error.set(null);
    this.preview.set([]);
  }

  showPreview(details: StopPreview | null): void {
    this.preview.set(
      details ? [{ ...details, id: 'preview', name: details.name || 'Nuova tappa' }] : [],
    );
  }

  save(details: StopDetails): void {
    if (this.busy()) return;
    this.error.set(null);
    this.performWrite(this.api.createStop(details), {
      next: (stop) => {
        this.saved.set(stop);
        this.preview.set([stop]);
      },
      error: (response) => {
        const errors = response.error?.errors as Record<string, string[]> | undefined;
        this.error.set(
          response.error?.detail ??
            Object.values(errors ?? {})[0]?.[0] ??
            (response.status === 401
              ? 'Accedi come editor per salvare la tappa.'
              : 'Impossibile salvare la tappa.'),
        );
      },
    });
  }
}
