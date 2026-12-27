import { computed, inject, signal } from '@angular/core';
import type { ItinerarySummary } from '../api/itinerary';
import { ItinerariesApi } from '../api/itineraries-api';
import { bindRequest } from '../api/request';
import { filterByTitle } from '../itineraries';

/** The list and the draft source picker share the unfiltered groups. */
export class EditorCatalog {
  private readonly api = inject(ItinerariesApi);
  private readonly itineraries = signal<ItinerarySummary[]>([]);
  readonly itineraryGroups = computed(() => {
    const groups = [
      { id: 'drafts', title: 'Bozze', status: 'pending', icon: 'edit' },
      { id: 'published', title: 'Pubblicati', status: 'confirmed', icon: 'check' },
      { id: 'withdrawn', title: 'Ritirati', status: 'withdrawn', icon: 'archive' },
    ] as const;
    return groups
      .map((group) => ({
        ...group,
        items: this.itineraries().filter((item) => item.status === group.status),
      }))
      .filter((group) => group.items.length);
  });
  readonly listQuery = signal('');
  readonly matchingGroups = computed(() => {
    return this.itineraryGroups()
      .map((group) => ({ ...group, items: filterByTitle(group.items, this.listQuery()) }))
      .filter((group) => group.items.length);
  });
  readonly loading = signal(false);
  readonly listError = signal(false);
  private readonly request = bindRequest(this.loading);

  load(): void {
    if (this.loading()) return;
    this.listError.set(false);
    this.request(this.api.mine(), {
      next: (items) => this.itineraries.set(items),
      error: () => this.listError.set(true),
    });
  }

  replace(updated: ItinerarySummary): void {
    this.itineraries.update((items) =>
      items.map((item) => (item.id === updated.id ? updated : item)),
    );
  }

  remove(id: string): void {
    this.itineraries.update((items) => items.filter((item) => item.id !== id));
  }
}
