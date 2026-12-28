import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  signal,
  type OnChanges,
  type OnDestroy,
  type SimpleChanges,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { Subscription } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { EconomicStop } from '../api/itinerary';
import { UiIcon } from '../ui/ui-icon';
import type { VisitPlan } from './visit-plan';
import type { VisitSchedule } from './visit-schedule';
import { VisitStatus } from './visit-status';

@Component({
  selector: 'app-visit-date',
  imports: [UiIcon, VisitStatus],
  templateUrl: './visit-date.html',
  styleUrl: './visit-date.css',
})
export class VisitDate implements OnChanges, OnDestroy {
  readonly experience = input.required<EconomicStop>();
  readonly plan = input.required<VisitPlan>();
  readonly schedule = input.required<VisitSchedule>();
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private request?: Subscription;
  protected readonly visit = computed(() => this.schedule().get(this.experience().id));
  protected readonly editing = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  ngOnChanges(changes: SimpleChanges<VisitDate>): void {
    const changed = changes.experience;
    if (!changed?.previousValue) return;
    const visit = this.visit();
    if (
      visit?.plannedAt &&
      changed.previousValue.cancellationDeadlineHours !==
        this.experience().cancellationDeadlineHours
    ) {
      this.schedule().recheck(visit);
      this.apply(visit.plannedAt, true);
    }
  }

  ngOnDestroy(): void {
    this.schedule().forget(this.experience().id);
  }

  protected apply(value: string, refreshing = false): void {
    const itinerary = this.plan().itinerary();
    if (!itinerary) return;
    const experienceId = this.experience().id;
    this.request?.unsubscribe();
    this.busy.set(true);
    this.error.set('');
    // Each card validates its own date against the entire selection. Concurrent edits stay independent.
    this.request = this.api
      .preview(itinerary.id, this.plan().shareSelection(), [{ experienceId, plannedAt: value }])
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (summary) => {
          this.busy.set(false);
          const confirmed = summary.plannedVisits?.find(
            (item) => item.experienceId === experienceId,
          );
          if (!confirmed?.plannedAt) {
            this.error.set('Data della visita non confermata. Riprova.');
            return;
          }
          this.schedule().accept(confirmed, summary.evaluatedAt);
          if (!refreshing) this.editing.set(false);
        },
        error: (response: HttpErrorResponse) => {
          this.busy.set(false);
          this.error.set(
            response.error?.errors?.['plannedVisits[0].plannedAt']?.[0] ??
              response.error?.detail ??
              'Impossibile verificare la visita. Riprova.',
          );
        },
      });
  }

  protected cancelEdit(): void {
    this.editing.set(false);
    this.error.set('');
  }

  protected remove(): void {
    this.request?.unsubscribe();
    this.busy.set(false);
    this.schedule().forget(this.experience().id);
    this.cancelEdit();
  }
}
