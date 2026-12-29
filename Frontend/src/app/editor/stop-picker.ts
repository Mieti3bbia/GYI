import { Component, computed, inject, input, model, OnInit, output, signal } from '@angular/core';
import { ItinerariesApi } from '../api/itineraries-api';
import type { CatalogStop, DraftStopChange, FixedStop, StopDetails } from '../api/itinerary';
import { bindRequest } from '../api/request';
import { UiIcon } from '../ui/ui-icon';
import { StopForm } from './stop-form';
import { indexStops, searchStops } from './stop-search';

/** A selected stop with any unsaved change attached to its local editor state. */
export interface EditorStop extends FixedStop {
  change?: DraftStopChange;
}

const pageSize = 8;

function sameDetails(original: FixedStop, details: StopDetails): boolean {
  return (
    original.name === details.name &&
    original.description === details.description &&
    original.latitude === details.latitude &&
    original.longitude === details.longitude &&
    original.cap === details.cap &&
    original.price === details.price &&
    original.municipality === details.municipality &&
    original.province === details.province &&
    original.sourceUrl === details.sourceUrl &&
    (original.coverImageUrl ?? null) === details.coverImageUrl
  );
}

/** Searches eligible catalog stops and maintains the editor's ordered visit selection. */
@Component({
  selector: 'app-stop-picker',
  imports: [StopForm, UiIcon],
  templateUrl: './stop-picker.html',
  styleUrl: './stop-picker.css',
})
export class StopPicker implements OnInit {
  readonly selected = model.required<EditorStop[]>();
  readonly error = input<string | null>(null);
  readonly editing = model(false);
  readonly allowEditExisting = input(true);
  readonly previewedId = input<string | null>(null);
  readonly previewed = output<CatalogStop>();

  private readonly api = inject(ItinerariesApi);
  private readonly catalog = signal<CatalogStop[]>([]);
  private readonly visibleCount = signal(pageSize);
  private nextTemporaryId = 0;
  private readonly editingIndex = signal<number | null>(null);
  protected readonly catalogError = signal(false);
  protected readonly loading = signal(false);
  private readonly load = bindRequest(this.loading);
  protected readonly editingStop = computed(() => {
    const index = this.editingIndex();
    return index === null ? null : this.selected()[index];
  });

  protected readonly query = signal('');
  private readonly indexedCatalog = computed(() => indexStops(this.catalog()));
  private readonly searchResults = computed(() => searchStops(this.indexedCatalog(), this.query()));
  protected readonly matches = computed(() => {
    const selectedIds = new Set(this.selected().map(({ id }) => id));
    return this.searchResults().filter(({ id }) => !selectedIds.has(id));
  });
  protected readonly shown = computed(() => this.matches().slice(0, this.visibleCount()));

  ngOnInit(): void {
    this.loadCatalog();
  }

  protected loadCatalog(): void {
    this.catalogError.set(false);
    this.load(this.api.stops(), {
      next: (stops) => this.catalog.set(stops),
      error: () => this.catalogError.set(true),
    });
  }

  protected search(value: string): void {
    this.query.set(value);
    this.visibleCount.set(pageSize);
  }

  protected showMore(): void {
    this.visibleCount.update((count) => count + pageSize);
  }

  protected add(stop: CatalogStop): void {
    if (this.selected().some(({ id }) => id === stop.id)) return;
    this.selected.update((stops) => [...stops, stop]);
  }

  protected edit(index: number | null): void {
    if (index !== null && !this.canEdit(this.selected()[index])) return;
    this.editingIndex.set(index);
    this.editing.set(true);
  }

  protected apply(details: StopDetails): void {
    const index = this.editingIndex();
    const original = this.editingStop();
    if (!original || !sameDetails(original, details)) {
      // Local IDs keep unsaved stops selectable while change carries the persistence payload.
      const stop: EditorStop = {
        id: original?.id ?? `new-${++this.nextTemporaryId}`,
        ...details,
        change: { stopId: original?.change ? original.change.stopId : original?.id, details },
      };
      this.selected.update((stops) =>
        index === null
          ? [...stops, stop]
          : stops.map((previous, current) => (current === index ? stop : previous)),
      );
    }
    this.editing.set(false);
  }

  protected remove(index: number): void {
    this.selected.update((stops) => stops.filter((_, current) => current !== index));
  }

  protected move(index: number, direction: -1 | 1): void {
    const stops = this.selected().slice();
    const next = index + direction;
    if (next < 0 || next >= stops.length) return;
    [stops[index], stops[next]] = [stops[next], stops[index]];
    this.selected.set(stops);
  }

  protected canEdit(stop: EditorStop): boolean {
    return this.allowEditExisting() || !!stop.change?.details;
  }
}
