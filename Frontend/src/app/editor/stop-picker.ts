import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  model,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { CatalogStop, DraftStopChange, FixedStop, StopDetails } from '../api/itinerary';
import { UiIcon } from '../ui/ui-icon';
import { StopForm } from './stop-form';

/** A selected stop with any unsaved change attached to its local editor state. */
export interface EditorStop extends FixedStop {
  change?: DraftStopChange;
}

const pageSize = 8;
const italian = new Intl.Collator('it', { sensitivity: 'base', numeric: true });

/** Normalizes accents, case, and separators so Italian catalog names match typed terms. */
function searchText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLocaleLowerCase('it')
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim();
}

function nameMatch(name: string, query: string): number {
  if (name === query) return 3;
  if (name.startsWith(query)) return 2;
  return name.includes(query) ? 1 : 0;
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
  private readonly destroyRef = inject(DestroyRef);
  private readonly catalog = signal<CatalogStop[]>([]);
  private readonly visibleCount = signal(pageSize);
  private nextTemporaryId = 0;
  private readonly editingIndex = signal<number | null>(null);
  protected readonly catalogError = signal(false);
  protected readonly loading = signal(false);
  protected readonly editingStop = computed(() => {
    const index = this.editingIndex();
    return index === null ? null : this.selected()[index];
  });

  protected readonly query = signal('');
  private readonly indexedCatalog = computed(() =>
    this.catalog()
      .filter((stop) => stop.canAddToItinerary)
      .map((stop) => ({
        stop,
        name: searchText(stop.name),
        text: searchText([stop.name, stop.municipality, stop.province, stop.cap].join(' ')),
      }))
      .sort(
        (a, b) =>
          italian.compare(a.stop.name, b.stop.name) ||
          italian.compare(a.stop.municipality ?? '', b.stop.municipality ?? ''),
      ),
  );
  // Search across location fields and give exact and prefix name matches higher priority.
  private readonly searchResults = computed(() => {
    const query = searchText(this.query());
    const terms = query ? query.split(' ') : [];
    const matches = this.indexedCatalog().filter(({ text }) =>
      terms.every((term) => text.includes(term)),
    );
    if (query) matches.sort((a, b) => nameMatch(b.name, query) - nameMatch(a.name, query));
    return matches.map(({ stop }) => stop);
  });
  protected readonly matches = computed(() => {
    const selectedIds = new Set(this.selected().map(({ id }) => id));
    return this.searchResults().filter(({ id }) => !selectedIds.has(id));
  });
  protected readonly shown = computed(() => this.matches().slice(0, this.visibleCount()));

  ngOnInit(): void {
    this.loadCatalog();
  }

  protected loadCatalog(): void {
    this.loading.set(true);
    this.catalogError.set(false);
    this.api
      .stops()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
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
    const unchanged =
      original &&
      original.name === details.name &&
      original.description === details.description &&
      original.latitude === details.latitude &&
      original.longitude === details.longitude &&
      original.cap === details.cap &&
      original.price === details.price &&
      original.municipality === details.municipality &&
      original.province === details.province &&
      original.sourceUrl === details.sourceUrl &&
      (original.coverImageUrl ?? null) === details.coverImageUrl;
    if (!unchanged) {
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
