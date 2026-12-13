import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { catchError, of, Subject, switchMap } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type {
  EconomicStopInput,
  EconomicStopProposal,
  ItineraryDetail,
  ItinerarySummary,
} from '../api/itinerary';
import { bindRequest } from '../api/request';
import { findSegment } from '../itineraries';
import type { MapCoordinates } from '../map/map-stop';
import { RouteMap } from '../map/route-map';
import { requiredText, hasCentPrecision } from '../stops/validators';
import { UiIcon } from '../ui/ui-icon';

function amount(control: AbstractControl<number | null>) {
  const price = control.value;
  return price !== null && hasCentPrecision(price) ? null : { amount: true };
}

/** Edits a new or existing proposal, including its selected segment and map preview. */
@Component({
  selector: 'section[appProposalComposer]',
  imports: [ReactiveFormsModule, RouteMap, UiIcon],
  templateUrl: './proposal-composer.html',
  styleUrl: './proposal-composer.css',
})
export class ProposalComposer {
  readonly itineraries = input.required<readonly Pick<ItinerarySummary, 'id' | 'title'>[]>();
  readonly loading = input.required<boolean>();
  readonly loadError = input.required<boolean>();
  readonly editing = model<EconomicStopProposal | null>(null);
  readonly saving = model(false);
  readonly submitted = output<void>();
  readonly itineraryId = signal('');
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('proposalHeading');
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly detailRequests = new Subject<string>();
  private readonly builder = inject(FormBuilder);

  protected readonly form = this.builder.group({
    name: this.builder.nonNullable.control('', requiredText),
    description: this.builder.nonNullable.control('', requiredText),
    latitude: this.builder.control<number | null>(null, [
      Validators.required,
      Validators.min(-90),
      Validators.max(90),
    ]),
    longitude: this.builder.control<number | null>(null, [
      Validators.required,
      Validators.min(-180),
      Validators.max(180),
    ]),
    price: this.builder.control<number | null>(null, [
      amount,
      Validators.min(0),
      Validators.max(9999999.99),
    ]),
  });
  // Only name and coordinate changes affect the experience marker.
  private readonly formPosition = toSignal(this.form.valueChanges, {
    initialValue: this.form.value,
    equal: (previous, current) =>
      previous.name === current.name &&
      previous.latitude === current.latitude &&
      previous.longitude === current.longitude,
  });
  protected readonly detail = signal<ItineraryDetail | null>(null);
  protected readonly segmentOrder = signal('');
  protected readonly resubmitting = computed(() => this.editing()?.status === 'rejected');
  protected readonly segments = computed(() => {
    const detail = this.detail();
    const editing = this.editing();
    if (detail && (detail.acceptsEconomicStops || (editing && !this.resubmitting()))) {
      const names = new Map(detail.stops.map(({ id, name }) => [id, name]));
      return detail.segments.map((segment) => {
        const departureName = names.get(segment.departureStopId) ?? 'Partenza';
        const arrivalName = names.get(segment.arrivalStopId) ?? 'Arrivo';
        return { ...segment, departureName, arrivalName };
      });
    }

    if (!editing || this.resubmitting()) return [];
    // Use the recorded segment when an existing proposal's public route is unavailable.
    const { stop, departureName, arrivalName } = editing;
    return [
      {
        order: 1,
        departureStopId: stop.departureStopId,
        arrivalStopId: stop.arrivalStopId,
        departureName,
        arrivalName,
      },
    ];
  });
  protected readonly selectedSegment = computed(() =>
    this.segments().find(({ order }) => String(order) === this.segmentOrder()),
  );
  protected readonly proposedStop = computed(() => {
    const { name, latitude, longitude } = this.formPosition();
    const controls = this.form.controls;
    if (
      !this.selectedSegment() ||
      latitude == null ||
      longitude == null ||
      controls.latitude.invalid ||
      controls.longitude.invalid
    )
      return null;
    return { name: name?.trim() || 'Nuova tappa', latitude, longitude };
  });
  protected readonly loadingDetail = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly saveError = signal<string | null>(null);
  protected readonly saved = signal<string | null>(null);
  private readonly performWrite = bindRequest(this.saving);

  constructor() {
    this.detailRequests
      .pipe(
        switchMap((id) =>
          id ? this.api.publicDetail(id).pipe(catchError(() => of(null))) : of(null),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => {
        this.loadingDetail.set(false);
        this.detail.set(detail);
        const editing = this.editing();
        if (this.resubmitting() && (!detail?.acceptsEconomicStops || !detail.segments.length)) {
          this.detailError.set('L’itinerario non è più disponibile per nuove proposte.');
        } else if (editing) {
          const current = findSegment(this.segments(), editing.stop);
          this.segmentOrder.set(current ? String(current.order) : '');
        } else if (this.itineraryId() && !detail?.acceptsEconomicStops) {
          this.detailError.set('Itinerario non più disponibile per nuove proposte.');
        }
      });
  }

  focus(): void {
    this.heading().nativeElement.focus();
  }

  selectItinerary(id: string): void {
    this.itineraryId.set(id);
    this.detail.set(null);
    this.segmentOrder.set('');
    this.detailError.set(null);
    this.loadingDetail.set(!!id);
    this.detailRequests.next(id);
  }

  startEditing(proposal: EconomicStopProposal): void {
    this.editing.set(proposal);
    this.saved.set(null);
    this.saveError.set(null);
    const { name, description, latitude, longitude, price } = proposal.stop;
    this.form.reset({ name, description, latitude, longitude, price });
    this.selectItinerary(proposal.itineraryId);
  }

  cancelEdit(): void {
    this.editing.set(null);
    this.form.reset();
    this.saveError.set(null);
    this.selectItinerary('');
  }

  protected setPosition(position: MapCoordinates): void {
    if (this.saving() || !this.selectedSegment()) return;
    this.form.patchValue(position);
  }

  /** Submits the chosen leg and map position, including the loaded revision when editing. */
  protected submit(): void {
    const segment = this.selectedSegment();
    const editing = this.editing();
    const { name, description, latitude, longitude, price } = this.form.getRawValue();
    if (
      this.saving() ||
      this.loading() ||
      this.loadingDetail() ||
      !segment ||
      this.form.invalid ||
      latitude === null ||
      longitude === null ||
      price === null
    )
      return;

    this.saved.set(null);
    this.saveError.set(null);
    const input: EconomicStopInput = {
      itineraryId: this.itineraryId(),
      departureStopId: segment.departureStopId,
      arrivalStopId: segment.arrivalStopId,
      name: name.trim(),
      description: description.trim(),
      latitude,
      longitude,
      price,
    };
    const resubmitting = this.resubmitting();
    const request = !editing
      ? this.api.submitProposal(input)
      : resubmitting
        ? this.api.resubmitProposal(editing.stop.id, input)
        : this.api.reviseProposal(editing.stop.id, input, editing.revision);
    this.performWrite<unknown>(request, {
      next: () => {
        if (editing) this.cancelEdit();
        else this.form.reset();
        this.saved.set(
          editing && !resubmitting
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
            (editing && !resubmitting
              ? 'Impossibile salvare la modifica.'
              : 'Impossibile inviare la proposta.'),
        );
      },
    });
  }
}
