import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink, type UrlSegment } from '@angular/router';
import {
  catchError,
  combineLatest,
  map,
  type Observable,
  of,
  Subject,
  startWith,
  switchMap,
} from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import { LoginDialog } from '../auth/login-dialog';
import { RouteMap } from '../map/route-map';
import { timestampFormatter } from '../ui/format';
import { Navbar } from '../ui/navbar';
import { UiIcon } from '../ui/ui-icon';
import { RouteSummary } from './route-summary';
import { VisitPlan } from './visit-plan';

const validReference = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const invalidLink = 'Il link del riepilogo non è valido o è scaduto.';

type SummaryView =
  | { state: 'loading' }
  | { state: 'ready'; plan: VisitPlan; unavailable: string[]; expiry: string }
  | { state: 'error'; message: string; retryable?: boolean };

function loadError(error: HttpErrorResponse): SummaryView {
  if (error.status === 404) return { state: 'error', message: invalidLink };
  if (error.status === 410) {
    return {
      state: 'error',
      message: error.error?.detail ?? 'Questo itinerario non è più disponibile.',
    };
  }
  return {
    state: 'error',
    message: 'Impossibile caricare il riepilogo. Riprova tra poco.',
    retryable: true,
  };
}

@Component({
  imports: [Navbar, LoginDialog, RouterLink, UiIcon, RouteMap, RouteSummary],
  template: `
    <app-navbar>
      <button
        nav-actions
        class="icon-button login-trigger"
        type="button"
        (click)="loginDialog.showModal()"
      >
        <app-ui-icon name="login" /> <span>Accedi</span>
      </button>
    </app-navbar>
    @let view = summary();
    <main class="page-width" id="main-content" tabindex="-1">
      <div class="row">
        <a routerLink="/home"><app-ui-icon name="arrowLeft" /> Esplora gli itinerari</a>
        @if (view.state === 'ready') {
          <small>Link valido fino al {{ view.expiry }}</small>
        }
      </div>
      <article class="panel">
        <h1>Riepilogo itinerario</h1>
        @if (view.state === 'ready') {
          <app-route-summary [visitPlan]="view.plan" [unavailable]="view.unavailable">
            <app-route-map
              [stops]="view.plan.mappedStops()"
              [area]="view.plan.itinerary()?.geographicArea || 'Italia'"
              [fitExperiences]="true"
            />
          </app-route-summary>
        } @else if (view.state === 'error') {
          <p role="alert">{{ view.message }}</p>
          @if (view.retryable) {
            <button type="button" (click)="retry.next()">Riprova</button>
          }
        } @else {
          <p role="status">Caricamento del riepilogo…</p>
        }
      </article>
    </main>
    <dialog
      appLogin
      #loginDialog
      class="modal-dialog login-dialog"
      aria-labelledby="login-title"
    ></dialog>
  `,
  styles: `
    main {
      max-width: 55rem;
      padding-block: clamp(1rem, 4vw, 2rem);
    }
    .row {
      margin-bottom: 1rem;
      color: var(--ui-muted);
    }
    a {
      display: inline-flex;
      gap: 0.45rem;
      align-items: center;
      font-weight: 650;
      color: var(--ui-accent);
    }
    h1 {
      font-size: clamp(1.5rem, 4vw, 2rem);
    }
    article {
      grid-template-columns: minmax(0, 1fr);
    }
    app-route-map {
      --route-map-min-height: clamp(20rem, 46dvh, 30rem);
      display: grid;
      grid-template-rows: var(--route-map-min-height) auto;
      border-radius: 1rem;
      border: 1px solid var(--ui-line);
      overflow: hidden;
    }
    article button {
      justify-self: start;
    }
  `,
})
export class SharedRoute {
  private readonly api = inject(ItinerariesApi);
  private readonly formatExpiry = timestampFormatter('short');
  protected readonly retry = new Subject<void>();

  // Replace the previous summary immediately, even when the next reference is malformed.
  protected readonly summary = toSignal(
    combineLatest([inject(ActivatedRoute).url, this.retry.pipe(startWith(undefined))]).pipe(
      switchMap(([segments]) => this.load(segments).pipe(startWith({ state: 'loading' } as const))),
    ),
    { requireSync: true },
  );

  private load(segments: UrlSegment[]): Observable<SummaryView> {
    if (segments.length !== 1 || !validReference.test(segments[0].path)) {
      return of({ state: 'error', message: invalidLink });
    }
    return this.api.sharedSummary(segments[0].path).pipe(
      map(
        ({
          itinerary,
          selectedExperienceIds,
          selectedPackageIds,
          unavailablePackages,
          modifiedPackages,
          unavailableExperiences,
          expiresAt,
        }): SummaryView => {
          const plan = new VisitPlan();
          plan.restore(
            itinerary,
            selectedExperienceIds,
            selectedPackageIds,
            unavailablePackages,
            modifiedPackages,
          );
          return {
            state: 'ready',
            plan,
            unavailable: unavailableExperiences,
            expiry: this.formatExpiry(expiresAt),
          };
        },
      ),
      catchError((error: HttpErrorResponse) => of(loadError(error))),
    );
  }
}
