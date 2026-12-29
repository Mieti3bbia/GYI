import {
  afterNextRender,
  Component,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { fromEvent, interval, merge } from 'rxjs';
import type { EconomicStop, ExperiencePackage } from '../api/itinerary';
import type { RatingUpdate } from '../api/ratings';
import { LoginDialog } from '../auth/login-dialog';
import { RouteMap } from '../map/route-map';
import { RatingTrigger } from '../ratings/rating-trigger';
import { RatingsDialog } from '../ratings/ratings-dialog';
import { StopLinks } from '../stops/stop-links';
import { ExperienceTiming } from '../stops/experience-timing';
import { euros, experiencePrice, formatPrice } from '../ui/format';
import { Navbar } from '../ui/navbar';
import { DialogClose } from '../ui/dialog-close';
import { UiIcon } from '../ui/ui-icon';
import { ItineraryCatalog } from './itinerary-catalog';
import { PublicCatalog } from './public-catalog';
import { RouteShare } from './route-share';
import { RouteSummary } from './route-summary';
import { VisitDate } from './visit-date';
import { VisitPlan } from './visit-plan';
import { VisitSchedule } from './visit-schedule';

/** Displays confirmed itineraries and keeps experience selection in the visitor's current view. */
@Component({
  imports: [
    DialogClose,
    ExperienceTiming,
    ItineraryCatalog,
    LoginDialog,
    Navbar,
    RatingTrigger,
    RatingsDialog,
    RouteMap,
    RouteShare,
    RouteSummary,
    StopLinks,
    UiIcon,
    VisitDate,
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
  private readonly injector = inject(Injector);
  private readonly timelineBody = viewChild<ElementRef<HTMLElement>>('timelineBody');
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('summaryDialog');
  private readonly sharing = viewChild(RouteShare);
  protected readonly plan = new VisitPlan();
  protected readonly schedule = new VisitSchedule();
  protected readonly euros = euros;
  protected readonly experiencePrice = experiencePrice;
  protected readonly formatPrice = formatPrice;
  protected readonly catalog = new PublicCatalog(this.plan, () => this.resetSelection());
  protected readonly activeStopId = signal<string | null>(null);
  protected readonly detailStopId = signal<string | null>(null);

  constructor() {
    merge(fromEvent(window, 'focus'), interval(30_000))
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.refreshVisibleCatalog());
    this.catalog.search();
  }

  private refreshVisibleCatalog(): void {
    if (document.hidden || this.catalog.checkingAvailability()) return;
    const detail = this.plan.itinerary();
    // An empty ranked leg may acquire its first approved experience between visits.
    if (
      detail?.variants?.length ||
      detail?.segments?.some((leg) => leg.rankingEnabled) ||
      this.plan.unavailablePackages().length
    ) {
      this.checkAvailability();
    }
  }

  private resetSelection(): void {
    this.schedule.reset();
    this.focusStop(null);
  }

  private focusStop(id: string | null): void {
    this.activeStopId.set(id);
    this.closeStopCard();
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
    if (this.plan.experienceCount()) this.checkAvailability(true);
    else this.sharing()?.prepare();
  }

  protected updateRating(update: RatingUpdate): void {
    if (this.plan.updateRating(update)) this.checkAvailability();
  }

  /** Recheck a live selection on return to the tab and before a link is created. */
  private checkAvailability(opening = false): void {
    const previous = this.plan.mappedStops();
    this.catalog.refreshAvailability((changed) => {
      if (changed) {
        const active = new Set(this.plan.mappedStops().map((stop) => stop.id));
        this.schedule.forget(
          ...previous.filter((stop) => !active.has(stop.id)).map((stop) => stop.id),
        );
        if (!active.has(this.activeStopId() ?? '')) this.activeStopId.set(null);
        // Wait until the updated selection has reached the share component.
        afterNextRender(() => this.prepareOpenSummary(), { injector: this.injector });
      } else if (opening) this.prepareOpenSummary();
    });
  }

  private prepareOpenSummary(): void {
    if (this.dialog()?.nativeElement.open) this.sharing()?.prepare();
  }

  protected togglePackage(offer: ExperiencePackage, checked: boolean): void {
    this.schedule.selectionChanged(checked ? [] : offer.experiences);
    this.plan.selectPackage(offer.id, checked);
    this.focusStop(null);
    if (!this.plan.experienceCount()) this.catalog.availabilityError.set(false);
  }

  protected toggleVariant(variant: EconomicStop, checked: boolean): void {
    const id = variant.id;
    this.schedule.selectionChanged(checked ? [] : [variant]);
    this.plan.select(id, checked);
    if (!this.plan.experienceCount()) this.catalog.availabilityError.set(false);
    if (checked) this.focusStop(id);
    else if (this.activeStopId() === id) this.focusStop(null);
  }
}
