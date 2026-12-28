import {
  Component,
  computed,
  ElementRef,
  inject,
  input,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { map } from 'rxjs';
import { EconomicStopsApi } from '../api/economic-stops-api';
import type {
  EconomicStopSegment,
  EconomicStopInput,
  EconomicStopProposal,
  ItinerarySummary,
} from '../api/itinerary';
import { bindRequest } from '../api/request';
import type { MapCoordinates } from '../map/map-stop';
import { RouteMap } from '../map/route-map';
import { weekdays } from '../stops/experience-timing';
import { UiIcon } from '../ui/ui-icon';
import { DeadlineField } from './deadline-field';
import { ProposalDestination, type ProposalEdit } from './proposal-destination';
import { ProposalForm } from './proposal-form';

export type { ProposalEdit } from './proposal-destination';

/** Edits a new or existing proposal, including its selected segment and map preview. */
@Component({
  selector: 'section[appProposalComposer]',
  imports: [DeadlineField, ReactiveFormsModule, RouteMap, UiIcon],
  templateUrl: './proposal-composer.html',
  styleUrl: './proposal-composer.css',
})
export class ProposalComposer {
  readonly itineraries = input.required<readonly Pick<ItinerarySummary, 'id' | 'title'>[]>();
  readonly loading = input.required<boolean>();
  readonly loadError = input.required<boolean>();
  readonly editing = model<ProposalEdit | null>(null);
  readonly saving = model(false);
  readonly submitted = output<void>();
  readonly finished = output<void>();
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('proposalHeading');
  private readonly api = inject(EconomicStopsApi);
  protected readonly weekdays = weekdays;
  protected readonly draft = new ProposalForm();
  protected readonly form = this.draft.form;
  protected readonly destination = new ProposalDestination(this.editing);
  readonly itineraryId = this.destination.itineraryId;
  protected readonly saveError = signal<string | null>(null);
  protected readonly saved = signal<string | null>(null);
  private readonly performWrite = bindRequest(this.saving);

  protected readonly proposedStop = computed(() => {
    const { name, latitude, longitude } = this.draft.position();
    const controls = this.form.controls;
    if (
      !this.destination.selectedSegment() ||
      latitude == null ||
      longitude == null ||
      controls.latitude.invalid ||
      controls.longitude.invalid
    )
      return null;
    return { name: name?.trim() || 'Nuova tappa', latitude, longitude };
  });

  protected changeType(): 'content' | 'deadline' | 'unchanged' {
    const editing = this.editing();
    const segment = this.destination.selectedSegment();
    if (
      editing?.mode !== 'edit' ||
      !segment ||
      !this.draft.matchesReviewedContent(editing.stop, segment)
    )
      return 'content';
    return this.draft.deadline === (editing.stop.cancellationDeadlineHours ?? null)
      ? 'unchanged'
      : 'deadline';
  }

  focus(): void {
    this.heading().nativeElement.focus();
  }

  selectItinerary(id: string, segment?: EconomicStopSegment): void {
    this.saveError.set(null);
    this.destination.selectItinerary(id, segment);
  }

  startEditing(proposal: EconomicStopProposal, mode: ProposalEdit['mode'] = 'edit'): void {
    this.editing.set({ ...proposal, mode });
    this.saved.set(null);
    this.saveError.set(null);
    this.draft.load(proposal.stop);
    this.selectItinerary(mode === 'copy' ? '' : proposal.itineraryId);
  }

  cancelEdit(): void {
    this.saved.set(null);
    this.editing.set(null);
    this.draft.reset();
    this.saveError.set(null);
    this.selectItinerary('');
  }

  protected setPosition(position: MapCoordinates): void {
    if (this.saving() || !this.destination.selectedSegment()) return;
    this.form.patchValue(position);
  }

  private saveProposal(
    editing: ProposalEdit | null,
    input: EconomicStopInput,
    deadlineOnly: boolean,
  ) {
    if (editing?.mode === 'edit') {
      if (deadlineOnly) {
        return this.api
          .setCancellationDeadline(editing.stop.id, this.draft.deadline)
          .pipe(map(() => ({ id: editing.stop.id, revision: editing.revision })));
      }
      // Another session can update the deadline without bumping the content revision.
      const { cancellationDeadlineHours, ...content } = input;
      const sameDeadline =
        (cancellationDeadlineHours ?? null) === (editing.stop.cancellationDeadlineHours ?? null);
      return this.api
        .reviseProposal(editing.stop.id, sameDeadline ? content : input, editing.revision)
        .pipe(map(() => ({ id: editing.stop.id, revision: editing.revision + 1 })));
    }

    const creation = !editing
      ? this.api.submitProposal(input)
      : editing.mode === 'copy'
        ? this.api.copyProposal(editing.stop.id, input)
        : this.api.resubmitProposal(editing.stop.id, input);
    return creation.pipe(map(({ id }) => ({ id, revision: 1 })));
  }

  /** Submits the chosen leg and map position, including the loaded revision when editing. */
  protected submit(): void {
    const segment = this.destination.selectedSegment();
    const editing = this.editing();
    const change = this.changeType();
    if (
      this.saving() ||
      this.loading() ||
      this.destination.loadingDetail() ||
      !segment ||
      this.destination.sameCopySegment() ||
      change === 'unchanged'
    )
      return;
    const input = this.draft.read(this.itineraryId(), segment);
    if (!input) return;

    this.saved.set(null);
    this.saveError.set(null);
    const copying = editing?.mode === 'copy';
    const revising = editing?.mode === 'edit';
    const deadlineOnly = change === 'deadline';
    this.performWrite(this.saveProposal(editing, input, deadlineOnly), {
      next: ({ id, revision }) => {
        // Keep the form bound to the saved row. Further changes use PUT even when the
        // proposal list has not refreshed yet or the operator changes the segment.
        this.editing.set({
          stop: { id, ...input },
          mode: 'edit',
          revision,
          itineraryId: input.itineraryId,
          itineraryTitle:
            editing && !copying ? editing.itineraryTitle : this.destination.detail()!.title,
          departureName: segment.departureName,
          arrivalName: segment.arrivalName,
        });
        this.form.markAsPristine();
        this.saved.set(
          deadlineOnly
            ? 'Termine di cancellazione aggiornato. Lo stato della proposta è invariato.'
            : copying
              ? 'Copia inviata e in attesa di approvazione.'
              : revising
                ? 'Modifica inviata e in attesa di approvazione.'
                : 'Proposta inviata e in attesa di approvazione.',
        );
        this.submitted.emit();
      },
      error: (error) => {
        const fields = error.error?.errors as Record<string, string[]> | undefined;
        this.saveError.set(
          Object.values(fields ?? {})[0]?.[0] ??
            error.error?.detail ??
            (revising ? 'Impossibile salvare la modifica.' : 'Impossibile inviare la proposta.'),
        );
      },
    });
  }
}
