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
import { EconomicStopsApi } from '../api/economic-stops-api';
import type { EconomicStopSegment, EconomicStopProposal, ItinerarySummary } from '../api/itinerary';
import { bindRequest } from '../api/request';
import type { MapCoordinates } from '../map/map-stop';
import { RouteMap } from '../map/route-map';
import { weekdays } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';
import { DeadlineField } from './deadline-field';
import { ProposalDestination, type ProposalEdit } from './proposal-destination';
import { ProposalForm } from './proposal-form';
import { saveProposal, type ProposalChange } from './proposal-submission';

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

  protected changeType(): ProposalChange {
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
    this.performWrite(saveProposal(this.api, editing, input, change), {
      next: ({ id, revision, notice }) => {
        this.editing.set({
          stop: { id, ...input },
          mode: 'edit',
          revision,
          itineraryId: input.itineraryId,
          itineraryTitle:
            editing && editing.mode !== 'copy'
              ? editing.itineraryTitle
              : this.destination.detail()!.title,
          departureName: segment.departureName,
          arrivalName: segment.arrivalName,
        });
        this.form.markAsPristine();
        this.saved.set(notice);
        this.submitted.emit();
      },
      error: (error) => {
        const fields = error.error?.errors as Record<string, string[]> | undefined;
        this.saveError.set(
          Object.values(fields ?? {})[0]?.[0] ??
            error.error?.detail ??
            (editing?.mode === 'edit'
              ? 'Impossibile salvare la modifica.'
              : 'Impossibile inviare la proposta.'),
        );
      },
    });
  }
}
