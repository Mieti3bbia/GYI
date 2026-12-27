import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  catchError,
  distinctUntilChanged,
  EMPTY,
  finalize,
  map,
  startWith,
  Subject,
  switchMap,
} from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type {
  CatalogStop,
  EconomicStop,
  ItineraryDetail,
  ItinerarySummary,
  StopDetails,
} from '../api/itinerary';
import { bindRequest } from '../api/request';
import { DemoSession } from '../auth/demo-session';
import { LogoutButton } from '../auth/logout-button';
import { filterByTitle, findSegment } from '../itineraries';
import type { MapStop } from '../map/map-stop';
import { RouteMap } from '../map/route-map';
import { timestampFormatter } from '../ui/format';
import { Navbar } from '../ui/navbar';
import { UiIcon } from '../ui/ui-icon';
import { ItineraryForm } from './itinerary-form';
import { ProposalReview } from './proposal-review';
import { PackageReview } from './package-review';
import { PublicationDialog } from './publication-dialog';
import { StopForm, type StopPreview } from './stop-form';

/** Coordinates the editor's saved routes, published revisions, and catalog stop creation. */
@Component({
  imports: [
    LogoutButton,
    ItineraryForm,
    RouterLink,
    StopForm,
    RouteMap,
    ProposalReview,
    PackageReview,
    PublicationDialog,
    Navbar,
    UiIcon,
  ],
  templateUrl: './editor-dashboard.html',
  styleUrls: ['./editor-dashboard.css', './map-card.css', './ordered-stops.css'],
})
export class EditorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly session = inject(DemoSession);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reloadDetail = new Subject<void>();
  private readonly editingRoute = this.route.snapshot.data['edit'] === true;

  protected readonly itineraries = signal<ItinerarySummary[]>([]);
  protected readonly formatTimestamp = timestampFormatter('medium');
  protected readonly activeTab = signal<'itineraries' | 'create' | 'stop'>('itineraries');
  protected readonly itineraryGroups = computed(() => {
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
  protected readonly listQuery = signal('');
  protected readonly matchingGroups = computed(() => {
    return this.itineraryGroups()
      .map((group) => ({ ...group, items: filterByTitle(group.items, this.listQuery()) }))
      .filter((group) => group.items.length);
  });
  protected readonly loading = signal(false);
  protected readonly listError = signal(false);
  protected readonly saving = signal(false);
  private readonly performWrite = bindRequest(this.saving);
  protected readonly detail = signal<ItineraryDetail | null>(null);
  protected readonly proposalPreview = signal<EconomicStop | null>(null);
  // Route changes can leave archived proposals on segments that no longer exist.
  protected readonly previewSegment = computed(() => {
    const stop = this.proposalPreview();
    return stop ? (findSegment(this.detail()?.segments ?? [], stop) ?? null) : null;
  });
  protected readonly confirmError = signal<string | null>(null);
  protected readonly opening = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly detailId = signal<string | null>(null);
  protected readonly dashboardLink = ['/editor', this.session.id];
  protected readonly editing = signal(false);
  protected readonly saved = signal(false);
  protected readonly catalogStopPreview = signal<MapStop[]>([]);
  protected readonly catalogStopSaved = signal<CatalogStop | null>(null);
  protected readonly catalogStopError = signal<string | null>(null);
  protected readonly deleteTarget = signal<ItinerarySummary | null>(null);
  protected readonly deleteError = signal<string | null>(null);
  protected readonly deletedTitle = signal<string | null>(null);
  protected readonly publicationNotice = signal<string | null>(null);

  constructor() {
    // The editor's own route parameter opens the workspace list. An itinerary ID loads its detail.
    this.route.paramMap
      .pipe(
        map((params) => params.get('id')),
        distinctUntilChanged(),
        switchMap((id) => {
          this.resetEdit();
          this.saved.set(false);
          this.publicationNotice.set(null);
          this.confirmError.set(null);
          if (id === null || id === this.session.id) {
            this.clearDetail();
            this.detailId.set(null);
            this.loadItineraries();
            return EMPTY;
          }
          this.deletedTitle.set(null);
          this.detailId.set(id);
          return this.reloadDetail.pipe(
            startWith(undefined),
            switchMap(() => this.loadDetail(id)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((itinerary) => {
        this.detail.set(itinerary);
        if (this.editingRoute) this.editItinerary();
      });
  }

  private clearDetail(): void {
    this.proposalPreview.set(null);
    this.detail.set(null);
    this.detailError.set(null);
  }

  private loadDetail(id: string) {
    this.clearDetail();
    this.opening.set(true);
    return this.api.detail(id).pipe(
      catchError((error: HttpErrorResponse) => {
        this.detailError.set(
          error.status === 404 ? 'Itinerario non trovato.' : 'Impossibile aprire l’itinerario.',
        );
        return EMPTY;
      }),
      finalize(() => this.opening.set(false)),
    );
  }

  protected loadItineraries(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.listError.set(false);
    this.api
      .mine()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (itineraries) => this.itineraries.set(itineraries),
        error: () => this.listError.set(true),
      });
  }

  protected publicationChanged(updated: ItinerarySummary, heading: HTMLElement): void {
    this.itineraries.update((items) =>
      items.map((item) => (item.id === updated.id ? updated : item)),
    );
    if (this.detailId() && this.detailId() !== updated.id) return;
    this.saved.set(false);
    this.deletedTitle.set(null);
    this.publicationNotice.set(
      updated.status === 'withdrawn'
        ? `«${updated.title}» ritirato. Le tappe e le proposte sono conservate.`
        : `«${updated.title}» ripubblicato. La partecipazione degli operatori resta chiusa.`,
    );
    if (this.detailId() === updated.id) this.reloadDetail.next();
    heading.focus();
  }

  protected requestDeletion(itinerary: ItinerarySummary, dialog: HTMLDialogElement): void {
    if (this.saving()) return;
    this.deleteError.set(null);
    this.deleteTarget.set(itinerary);
    dialog.showModal();
  }

  protected deleteItinerary(dialog: HTMLDialogElement, heading: HTMLElement): void {
    const itinerary = this.deleteTarget();
    if (!itinerary || !dialog.open || this.saving()) return;

    this.deleteError.set(null);
    this.performWrite(this.api.deleteItinerary(itinerary.id), {
      next: () => {
        dialog.close();
        this.itineraries.update((items) => items.filter(({ id }) => id !== itinerary.id));
        this.deletedTitle.set(itinerary.title);
        this.publicationNotice.set(null);
        if (this.detailId() === itinerary.id) {
          void this.router.navigate(this.dashboardLink).then(() => heading.focus());
        } else {
          heading.focus();
        }
      },
      error: (response) => {
        this.deleteError.set(
          response.status === 404
            ? 'L’itinerario non è più disponibile.'
            : (response.error?.detail ?? 'Impossibile eliminare l’itinerario. Riprova.'),
        );
      },
    });
  }

  protected newDraft(): void {
    this.cancelEdit();
    this.saved.set(false);
    this.activeTab.set('create');
  }

  protected afterSave(draft: ItinerarySummary | null): void {
    if (draft) {
      void this.router.navigate(['/editor', draft.id]);
      return;
    }
    this.confirmError.set(null);
    if (this.editingRoute) {
      void this.router.navigate(['/editor', this.detailId()], { replaceUrl: true });
      return;
    }
    this.editing.set(false);
    this.saved.set(true);
    this.reloadDetail.next();
  }

  protected editItinerary(): void {
    this.publicationNotice.set(null);
    this.saved.set(false);
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    const id = this.detailId();
    if (this.editingRoute && id) {
      void this.router.navigate(['/editor', id], { replaceUrl: true });
      return;
    }
    this.resetEdit();
  }

  private resetEdit(): void {
    this.activeTab.set('itineraries');
    this.editing.set(false);
  }

  protected showCatalogStopForm(): void {
    this.cancelEdit();
    this.activeTab.set('stop');
    this.catalogStopSaved.set(null);
    this.catalogStopError.set(null);
    this.catalogStopPreview.set([]);
  }

  protected openEdit(id: string): void {
    void this.router.navigate(['/editor', id, 'modifica']);
  }

  protected previewCatalogStop(details: StopPreview | null): void {
    this.catalogStopPreview.set(
      details ? [{ ...details, id: 'preview', name: details.name || 'Nuova tappa' }] : [],
    );
  }

  protected saveCatalogStop(details: StopDetails): void {
    if (this.saving()) return;
    this.catalogStopError.set(null);
    this.performWrite(this.api.createStop(details), {
      next: (stop) => {
        this.catalogStopSaved.set(stop);
        this.catalogStopPreview.set([stop]);
      },
      error: (response) => {
        const errors = response.error?.errors as Record<string, string[]> | undefined;
        this.catalogStopError.set(
          response.error?.detail ??
            Object.values(errors ?? {})[0]?.[0] ??
            (response.status === 401
              ? 'Accedi come editor per salvare la tappa.'
              : 'Impossibile salvare la tappa.'),
        );
      },
    });
  }

  protected confirmItinerary(itinerary: ItineraryDetail): void {
    if (this.saving() || this.editing() || itinerary.status !== 'pending') return;
    this.confirmError.set(null);
    this.saved.set(false);
    this.performWrite(this.api.confirm(itinerary.id), {
      next: () => {
        if (this.detailId() === itinerary.id) this.reloadDetail.next();
      },
      error: (response) => {
        if (this.detailId() === itinerary.id)
          this.confirmError.set(
            response.error?.detail ?? 'Impossibile confermare l’itinerario. Riprova.',
          );
      },
    });
  }

  protected retryDetail(): void {
    this.reloadDetail.next();
  }

  protected invalidatePackages(experienceId: string): void {
    if (this.detail()?.packages?.some((offer) => offer.experienceIds.includes(experienceId))) {
      this.reloadDetail.next();
    }
  }

  protected revealProposalOnMap(map: HTMLElement): void {
    map.scrollIntoView?.({ block: 'nearest' });
  }
}
