import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, finalize, of, Subject, switchMap } from 'rxjs';
import {
  EconomicStop,
  ItinerariesApi,
  ItineraryDetail,
  ItinerarySummary,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { RouteMap } from '../map/route-map';
import { Navbar } from '../ui/navbar';
import { UiIcon } from '../ui/ui-icon';
import { StopLinks } from './stop-links';

/** Displays confirmed itineraries and keeps experience selection in the visitor's current view. */
@Component({
  imports: [ReactiveFormsModule, Navbar, RouteMap, StopLinks, UiIcon],
  templateUrl: './home.html',
  styleUrls: [
    './home.css',
    './catalog.css',
    './itinerary-route.css',
    './experiences.css',
    './button-effects.css',
  ],
})
export class Home {
  private readonly session = inject(DemoSession);
  private readonly api = inject(ItinerariesApi);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly timelineBody = viewChild<ElementRef<HTMLElement>>('timelineBody');
  private readonly detailRequests = new Subject<string>();
  private readonly selectedVariants = signal(new Set<string>());

  protected readonly form = inject(NonNullableFormBuilder).group({ username: '', password: '' });
  protected readonly failed = signal(false);
  protected readonly signingIn = signal(false);
  protected readonly itineraries = signal<ItinerarySummary[]>([]);
  protected readonly catalogQuery = signal('');
  protected readonly visibleItineraries = computed(() => {
    const query = this.catalogQuery().trim().toLocaleLowerCase('it');
    return this.itineraries().filter(({ title }) => title.toLocaleLowerCase('it').includes(query));
  });
  protected readonly itinerary = signal<ItineraryDetail | null>(null);
  protected readonly selectedId = signal('');
  protected readonly experienceCount = computed(() => this.selectedVariants().size);
  protected readonly activeStopId = signal<string | null>(null);
  protected readonly detailStopId = signal<string | null>(null);
  protected readonly loadingCatalog = signal(false);
  protected readonly catalogError = signal(false);
  protected readonly loadingDetail = signal(false);
  protected readonly detailError = signal(false);
  // Match both endpoints to place each optional experience on its directed fixed-stop segment.
  private readonly legs = computed(() => {
    const detail = this.itinerary();
    if (!detail) return [];
    const variantsByDeparture = new Map<string, EconomicStop[]>();
    for (const variant of detail.variants ?? []) {
      const variants = variantsByDeparture.get(variant.departureStopId);
      if (variants) variants.push(variant);
      else variantsByDeparture.set(variant.departureStopId, [variant]);
    }
    return detail.stops.map((stop, index) => {
      const next = detail.stops[index + 1];
      const variants =
        variantsByDeparture
          .get(stop.id)
          ?.filter(({ arrivalStopId }) => arrivalStopId === next?.id) ?? [];
      return { stop, next, variants };
    });
  });
  protected readonly route = computed(() => {
    const selection = this.selectedVariants();
    return this.legs().map((leg) => ({
      ...leg,
      selected: leg.variants.filter(({ id }) => selection.has(id)),
    }));
  });
  // Interleave selected experiences with fixed stops in the same visit order used by the summary.
  protected readonly mappedStops = computed(() =>
    this.route().flatMap(({ stop, selected }) => [
      stop,
      ...selected.map((variant) => ({ ...variant, optional: true })),
    ]),
  );
  // Sum integer cents and use paid selections as the denominator of the per-experience average.
  protected readonly economicStopCosts = computed(() => {
    const selected = this.route().flatMap(({ selected }) => selected);
    const paid = selected.filter(({ price }) => price > 0);
    const cents = paid.reduce((total, stop) => total + Math.round(stop.price * 100), 0);
    const total = cents / 100;
    const averagePaid = paid.length ? cents / paid.length / 100 : 0;
    return { total, average: selected.length ? averagePaid : null };
  });
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

  protected experiencePrice(price: number): string {
    return price === 0 ? 'Gratuita' : this.euros.format(price) + ' a persona';
  }

  constructor() {
    this.detailRequests
      .pipe(
        switchMap((id) => this.api.publicDetail(id).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => {
        const confirmed = detail?.status === 'confirmed';
        this.loadingDetail.set(false);
        this.detailError.set(!confirmed);
        this.itinerary.set(confirmed ? detail : null);
      });

    this.loadCatalog();
  }

  protected loadCatalog(): void {
    if (this.loadingCatalog()) return;
    this.loadingCatalog.set(true);
    this.catalogError.set(false);
    this.api
      .publicItineraries()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loadingCatalog.set(false)),
      )
      .subscribe({
        next: (itineraries) => {
          const confirmed = itineraries.filter(({ status }) => status === 'confirmed');
          this.itineraries.set(confirmed);
          if (confirmed.length) this.selectItinerary(confirmed[0].id);
        },
        error: () => this.catalogError.set(true),
      });
  }

  /** Resets the visitor's optional selections and map focus for the newly selected route. */
  protected selectItinerary(id: string, retry = false): void {
    if ((!retry && id === this.selectedId()) || !this.itineraries().some((item) => item.id === id))
      return;
    this.selectedId.set(id);
    this.itinerary.set(null);
    this.selectedVariants.set(new Set());
    this.activeStopId.set(null);
    this.closeStopCard();
    this.detailError.set(false);
    this.loadingDetail.set(true);
    this.detailRequests.next(id);
  }

  protected selectTimelineStop(id: string): void {
    if (this.detailStopId() === id) {
      this.closeStopCard();
      return;
    }
    this.activeStopId.set(id);
    this.detailStopId.set(id);
    afterNextRender(
      () => {
        const list = this.timelineBody()?.nativeElement;
        const card = list?.querySelector<HTMLElement>('.stop-panel.open');
        if (list && card) this.revealRow(list, card);
      },
      { injector: this.injector },
    );
  }

  protected closeStopCard(): void {
    if (this.detailStopId() === this.activeStopId()) this.activeStopId.set(null);
    this.detailStopId.set(null);
  }

  protected selectMapStop(id: string, list: HTMLElement): void {
    this.closeStopCard();
    this.activeStopId.set(id);
    const item = Array.from(list.querySelectorAll<HTMLElement>('[data-stop-id]')).find(
      (row) => row.dataset['stopId'] === id,
    );
    if (item) this.revealRow(list, item);
  }

  private revealRow(list: HTMLElement, item: HTMLElement): void {
    const viewport = list.getBoundingClientRect();
    const row = item.getBoundingClientRect();
    if (row.top < viewport.top || row.height > viewport.height) {
      list.scrollTop += row.top - viewport.top - 8;
    } else if (row.bottom > viewport.bottom) {
      list.scrollTop += row.bottom - viewport.bottom + 8;
    }
  }

  protected toggleVariant(id: string, checked: boolean): void {
    const selected = new Set(this.selectedVariants());
    if (checked) {
      selected.add(id);
      this.activeStopId.set(id);
      this.closeStopCard();
    } else {
      selected.delete(id);
      if (this.activeStopId() === id) {
        this.activeStopId.set(null);
        this.closeStopCard();
      }
    }
    this.selectedVariants.set(selected);
  }

  /** Changes display order inside the leg's selected experiences using the original variant identities. */
  protected moveVariant(selected: readonly EconomicStop[], index: number, direction: -1 | 1): void {
    const variant = selected[index];
    const adjacent = selected[index + direction];
    if (!variant || !adjacent) return;

    this.itinerary.update((detail) => {
      if (!detail?.variants) return detail;
      const from = detail.variants.indexOf(variant);
      const to = detail.variants.indexOf(adjacent);
      if (from < 0 || to < 0) return detail;

      const variants = [...detail.variants];
      [variants[from], variants[to]] = [variants[to], variants[from]];
      return { ...detail, variants };
    });
  }

  protected login(): void {
    if (this.signingIn()) return;
    const { username, password } = this.form.getRawValue();
    this.failed.set(false);
    this.signingIn.set(true);
    this.session
      .login(username, password)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.signingIn.set(false)),
      )
      .subscribe({
        next: ({ id, role }) =>
          void this.router.navigate(role === 'EconomicOperator' ? ['/operatore'] : ['/editor', id]),
        error: () => this.failed.set(true),
      });
  }
}
