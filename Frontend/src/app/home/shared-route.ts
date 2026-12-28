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
  templateUrl: './shared-route.html',
  styleUrl: './shared-route.css',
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
