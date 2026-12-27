import {
  afterNextRender,
  Component,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  catchError,
  fromEvent,
  merge,
  of,
  Subject,
  switchMap,
  timer,
  type Subscription,
} from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { CatalogFilters, PublishedItinerary } from '../api/itinerary';
import { LoginDialog } from '../auth/login-dialog';
import { RouteMap } from '../map/route-map';
import { StopLinks } from '../stops/stop-links';
import { ExperienceTiming } from '../stops/experience-timing';
import { euros, experiencePrice, formatPrice } from '../ui/format';
import { Navbar } from '../ui/navbar';
import { DialogClose } from '../ui/dialog-close';
import { UiIcon } from '../ui/ui-icon';
import { ItineraryCatalog } from './itinerary-catalog';
import { RouteShare } from './route-share';
import { RouteSummary } from './route-summary';
import { VisitPlan } from './visit-plan';

/** Displays confirmed itineraries and keeps experience selection in the visitor's current view. */
@Component({
  imports: [
    DialogClose,
    ExperienceTiming,
    ItineraryCatalog,
    LoginDialog,
    Navbar,
    RouteMap,
    RouteShare,
    RouteSummary,
    StopLinks,
    UiIcon,
  ],
  templateUrl: './home.html',
  styleUrls: [
    './home.css',
    './route-total.css',
    './itinerary-route.css',
    './experiences.css',
    './button-effects.css',
  ],
})
export class Home {
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly timelineBody = viewChild<ElementRef<HTMLElement>>('timelineBody');
  private readonly detailRequests = new Subject<string>();
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('summaryDialog');
  private readonly sharing = viewChild(RouteShare);
  private availability?: Subscription;
  protected readonly plan = new VisitPlan();
  protected readonly euros = euros;
  protected readonly experiencePrice = experiencePrice;
  protected readonly formatPrice = formatPrice;
  private readonly searches = new Subject<CatalogFilters>();
  protected readonly itineraries = signal<PublishedItinerary[]>([]);
  protected readonly selectedId = signal('');
  protected readonly activeStopId = signal<string | null>(null);
  protected readonly detailStopId = signal<string | null>(null);
  protected readonly loadingCatalog = signal(false);
  protected readonly catalogError = signal(false);
  protected readonly loadingDetail = signal(false);
  protected readonly detailError = signal(false);
  protected readonly availabilityError = signal(false);

  constructor() {
    merge(fromEvent(window, 'focus'), timer(30000, 30000))
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (document.hidden || (this.availability && !this.availability.closed)) return;
        if (this.plan.itinerary()?.packages?.length || this.plan.unavailablePackages().length)
          this.checkPackages();
      });

    this.detailRequests
      .pipe(
        switchMap((id) => this.api.publicDetail(id).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => {
        const confirmed = detail?.status === 'confirmed';
        this.loadingDetail.set(false);
        this.detailError.set(!confirmed);
        this.plan.itinerary.set(confirmed ? detail : null);
      });

    // Cancel both the debounce and any previous HTTP request as soon as a filter changes.
    this.searches
      .pipe(
        switchMap((filters) =>
          (filters.q.trim() ? timer(220) : of(0)).pipe(
            switchMap(() => this.api.publicItineraries(filters)),
            catchError(() => of(null)),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((items) => {
        this.loadingCatalog.set(false);
        this.catalogError.set(items === null);
        const confirmed = items?.filter((item) => item.status === 'confirmed') ?? [];
        this.itineraries.set(confirmed);
        if (confirmed.length && !confirmed.some((item) => item.id === this.selectedId())) {
          this.selectItinerary(confirmed[0].id);
        }
      });
    this.loadCatalog();
  }

  protected loadCatalog(filters: CatalogFilters = { q: '', theme: '' }): void {
    this.catalogError.set(false);
    this.loadingCatalog.set(true);
    this.searches.next(filters);
  }

  /** Resets the visitor's optional selections and map focus for the newly selected route. */
  protected selectItinerary(id: string, retry = false): void {
    if ((!retry && id === this.selectedId()) || !this.itineraries().some((item) => item.id === id))
      return;
    this.selectedId.set(id);
    this.availability?.unsubscribe();
    this.availabilityError.set(false);
    this.plan.reset();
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

  protected openSummary(): void {
    this.dialog()?.nativeElement.showModal();
    if (this.plan.selectedPackages().length) this.checkPackages(true);
    else this.sharing()?.prepare();
  }

  /** Recheck a live selection on return to the tab and before a link is created. */
  private checkPackages(opening = false): void {
    this.availability?.unsubscribe();
    this.availability = this.api
      .publicDetail(this.selectedId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          this.availabilityError.set(false);
          const previous = this.plan.itinerary();
          this.plan.refresh(detail);
          if (previous !== this.plan.itinerary()) {
            if (!this.plan.mappedStops().some((stop) => stop.id === this.activeStopId()))
              this.activeStopId.set(null);
            afterNextRender(
              () => {
                if (this.dialog()?.nativeElement.open) this.sharing()?.prepare();
              },
              { injector: this.injector },
            );
          } else if (opening && this.dialog()?.nativeElement.open) this.sharing()?.prepare();
        },
        error: (error) => {
          if (error.status === 404 || error.status === 410) {
            this.plan.reset();
            this.detailError.set(true);
          } else this.availabilityError.set(this.plan.selectedPackages().length > 0);
        },
      });
  }

  protected togglePackage(id: string, checked: boolean): void {
    this.plan.selectPackage(id, checked);
    this.activeStopId.set(null);
    this.closeStopCard();
    if (!this.plan.selectedPackages().length) this.availabilityError.set(false);
  }

  protected toggleVariant(id: string, checked: boolean): void {
    this.plan.select(id, checked);
    if (checked) {
      this.activeStopId.set(id);
      this.closeStopCard();
    } else if (this.activeStopId() === id) {
      this.activeStopId.set(null);
      this.closeStopCard();
    }
  }
}
