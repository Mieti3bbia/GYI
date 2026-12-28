import {
  Component,
  computed,
  input,
  inject,
  signal,
  type OnChanges,
  type OnDestroy,
  type SimpleChanges,
} from '@angular/core';
import { ItinerariesApi } from '../api/itineraries-api';
import type { EconomicStop } from '../api/itinerary';
import { LatestRequest } from '../api/request';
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
  private readonly request = new LatestRequest();
  protected readonly visit = computed(() => this.schedule().get(this.experience().id));
  protected readonly editing = signal(false);
  protected readonly busy = this.request.busy;
  protected readonly error = signal('');

  ngOnChanges(changes: SimpleChanges<VisitDate>): void {
    const previous = changes.experience?.previousValue;
    if (
      !previous ||
      previous.cancellationDeadlineHours === this.experience().cancellationDeadlineHours
    )
      return;

    const visit = this.visit();
    if (visit?.plannedAt) {
      this.schedule().recheck(visit);
      this.apply(visit.plannedAt, 'refresh');
    }
  }

  ngOnDestroy(): void {
    this.schedule().forget(this.experience().id);
  }

  /** Each card checks its date against the complete selection and accepts only its own result. */
  protected apply(plannedAt: string, mode: 'edit' | 'refresh' = 'edit'): void {
    const plan = this.plan();
    const itinerary = plan.itinerary();
    if (!itinerary) return;

    const experienceId = this.experience().id;
    const preview = this.api.preview(itinerary.id, plan.shareSelection(), [
      { experienceId, plannedAt },
    ]);
    this.error.set('');
    this.request.start(preview, {
      next: ({ plannedVisits, evaluatedAt }) => {
        const confirmed = plannedVisits?.find((item) => item.experienceId === experienceId);
        if (!confirmed?.plannedAt) {
          this.error.set('Data della visita non confermata. Riprova.');
          return;
        }
        this.schedule().accept(confirmed, evaluatedAt);
        if (mode === 'edit') this.editing.set(false);
      },
      error: ({ error }) =>
        this.error.set(
          error?.errors?.['plannedVisits[0].plannedAt']?.[0] ??
            error?.detail ??
            'Impossibile verificare la visita. Riprova.',
        ),
    });
  }

  protected cancelEdit(): void {
    this.editing.set(false);
    this.error.set('');
  }

  protected remove(): void {
    this.request.cancel();
    this.schedule().forget(this.experience().id);
    this.cancelEdit();
  }
}
