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
import { catchError, map, of, Subject, switchMap } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type {
  EconomicStopSegment,
  EconomicStopInput,
  EconomicStopProposal,
  EconomicStopTimeRange,
  ExperiencePricing,
  ItineraryDetail,
  ItinerarySummary,
} from '../api/itinerary';
import { bindRequest } from '../api/request';
import { findSegment } from '../itineraries';
import type { MapCoordinates } from '../map/map-stop';
import { RouteMap } from '../map/route-map';
import { requiredText, hasCentPrecision } from '../stops/validators';
import { weekdays } from '../stops/experience-timing';
import { UiIcon } from '../ui/ui-icon';

function amount(control: AbstractControl<number | null>) {
  const price = control.value;
  return price !== null && hasCentPrecision(price) ? null : { amount: true };
}

export type ProposalEdit = Pick<
  EconomicStopProposal,
  | 'stop'
  | 'revision'
  | 'itineraryId'
  | 'itineraryTitle'
  | 'departureName'
  | 'arrivalName'
  | 'rejectionReason'
> & { mode: 'edit' | 'copy' | 'resubmit' };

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
  readonly editing = model<ProposalEdit | null>(null);
  readonly saving = model(false);
  readonly submitted = output<void>();
  readonly finished = output<void>();
  readonly itineraryId = signal('');
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('proposalHeading');
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly detailRequests = new Subject<{ id: string; segment?: EconomicStopSegment }>();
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
    pricingType: this.builder.control<ExperiencePricing['pricingType'] | null>(
      null,
      Validators.required,
    ),
    price: this.builder.control<number | null>({ value: null, disabled: true }, [
      amount,
      Validators.min(0.01),
      Validators.max(9999999.99),
    ]),
    durationMinutes: this.builder.control<number | null>(null, [
      Validators.min(1),
      Validators.pattern(/^\d+$/),
      Validators.max(2147483647),
    ]),
    availabilitySpecified: this.builder.nonNullable.control(false),
    availability: this.builder.array<ReturnType<ProposalComposer['createRange']>>([]),
  });
  protected readonly weekdays = weekdays;

  private createRange(range?: EconomicStopTimeRange) {
    return this.builder.group({
      day: this.builder.nonNullable.control(range?.day ?? 1),
      start: this.builder.nonNullable.control(range?.start ?? ''),
      end: this.builder.nonNullable.control(range?.end ?? ''),
    });
  }

  protected addRange(): void {
    this.form.controls.availability.push(this.createRange());
  }

  protected removeRange(index: number): void {
    this.form.controls.availability.removeAt(index);
  }

  private availability(): EconomicStopTimeRange[] | null {
    if (!this.form.controls.availabilitySpecified.value) return null;
    return this.form.controls.availability
      .getRawValue()
      .sort((a, b) => a.day - b.day || a.start.localeCompare(b.start));
  }

  protected availabilityError(): string | null {
    const ranges = this.availability();
    if (!ranges) return null;
    for (let i = 0; i < ranges.length; i++) {
      const { day, start, end } = ranges[i];
      if (
        !Number.isInteger(day) ||
        day < 1 ||
        day > 7 ||
        !/^([01]\d|2[0-3]):[0-5]\d$/.test(start) ||
        !/^([01]\d|2[0-3]):[0-5]\d$/.test(end) ||
        start >= end
      )
        return 'Inserisci fasce valide nello stesso giorno, con inizio precedente alla fine.';
      if (i > 0 && ranges[i - 1].day === day && ranges[i - 1].end > start)
        return 'Le fasce dello stesso giorno non possono sovrapporsi.';
    }
    return null;
  }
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
  protected readonly copying = computed(() => this.editing()?.mode === 'copy');
  protected readonly resubmitting = computed(() => this.editing()?.mode === 'resubmit');
  protected readonly segments = computed(() => {
    const detail = this.detail();
    const editing = this.editing();
    if (detail && (detail.acceptsEconomicStops || editing?.mode === 'edit')) {
      const names = new Map(detail.stops.map(({ id, name }) => [id, name]));
      return detail.segments.map((segment) => {
        const departureName = names.get(segment.departureStopId) ?? 'Partenza';
        const arrivalName = names.get(segment.arrivalStopId) ?? 'Arrivo';
        return { ...segment, departureName, arrivalName };
      });
    }

    if (editing?.mode !== 'edit') return [];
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
  protected readonly sameCopySegment = computed(() => {
    const source = this.editing();
    const segment = this.selectedSegment();
    return (
      source?.mode === 'copy' &&
      source.itineraryId === this.itineraryId() &&
      source.stop.departureStopId === segment?.departureStopId &&
      source.stop.arrivalStopId === segment?.arrivalStopId
    );
  });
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
  protected unchanged(): boolean {
    const editing = this.editing();
    const segment = this.selectedSegment();
    if (editing?.mode !== 'edit' || !segment) return false;
    const current = editing.stop;
    const { name, description, latitude, longitude, pricingType, price, durationMinutes } =
      this.form.getRawValue();
    return (
      segment.departureStopId === current.departureStopId &&
      segment.arrivalStopId === current.arrivalStopId &&
      name.trim() === current.name &&
      description.trim() === current.description &&
      latitude === current.latitude &&
      longitude === current.longitude &&
      pricingType === current.pricingType &&
      (pricingType === 'Free' || price === current.price) &&
      durationMinutes === (current.durationMinutes ?? null) &&
      JSON.stringify(this.availability()) === JSON.stringify(current.availability ?? null)
    );
  }

  protected readonly loadingDetail = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly saveError = signal<string | null>(null);
  protected readonly saved = signal<string | null>(null);
  private readonly performWrite = bindRequest(this.saving);

  constructor() {
    const { pricingType, price } = this.form.controls;
    pricingType.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((type) => {
      if (type === 'Paid') price.enable({ emitEvent: false });
      else price.disable({ emitEvent: false });
    });

    this.detailRequests
      .pipe(
        switchMap(({ id, segment }) =>
          (id ? this.api.publicDetail(id).pipe(catchError(() => of(null))) : of(null)).pipe(
            map((detail) => ({ detail, segment })),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ detail, segment }) => {
        this.loadingDetail.set(false);
        this.detail.set(detail);
        const editing = this.editing();
        if (this.resubmitting() && (!detail?.acceptsEconomicStops || !detail.segments.length)) {
          this.detailError.set('L’itinerario non è più disponibile per nuove proposte.');
        } else if (editing && !this.copying()) {
          const current = findSegment(this.segments(), editing.stop);
          this.segmentOrder.set(current ? String(current.order) : '');
        } else if (
          this.itineraryId() &&
          (!detail?.acceptsEconomicStops || !detail.segments.length)
        ) {
          this.detailError.set('Itinerario non più disponibile per nuove proposte.');
        } else if (segment) {
          const current = findSegment(this.segments(), segment);
          if (current) this.segmentOrder.set(String(current.order));
          else this.detailError.set('Il tratto selezionato non è più disponibile.');
        }
      });
  }

  focus(): void {
    this.heading().nativeElement.focus();
  }

  selectItinerary(id: string, segment?: EconomicStopSegment): void {
    this.saveError.set(null);
    this.itineraryId.set(id);
    this.detail.set(null);
    this.segmentOrder.set('');
    this.detailError.set(null);
    this.loadingDetail.set(!!id);
    this.detailRequests.next({ id, segment });
  }

  startEditing(proposal: EconomicStopProposal, mode: ProposalEdit['mode'] = 'edit'): void {
    this.editing.set({ ...proposal, mode });
    this.saved.set(null);
    this.saveError.set(null);
    const {
      name,
      description,
      latitude,
      longitude,
      pricingType,
      price,
      durationMinutes,
      availability,
    } = proposal.stop;
    this.form.controls.availability.clear();
    for (const range of availability ?? [])
      this.form.controls.availability.push(this.createRange(range));
    this.form.reset({
      name,
      description,
      latitude,
      longitude,
      pricingType,
      price: pricingType === 'Paid' ? price : null,
      durationMinutes: durationMinutes ?? null,
      availabilitySpecified: availability != null,
      availability: availability ?? [],
    });
    this.selectItinerary(mode === 'copy' ? '' : proposal.itineraryId);
  }

  cancelEdit(): void {
    this.saved.set(null);
    this.editing.set(null);
    this.form.reset();
    this.form.controls.availability.clear();
    this.saveError.set(null);
    this.selectItinerary('');
  }

  protected setPosition(position: MapCoordinates): void {
    if (this.saving() || !this.selectedSegment()) return;
    this.form.patchValue(position);
  }

  private saveProposal(editing: ProposalEdit | null, input: EconomicStopInput) {
    if (editing?.mode === 'edit') {
      return this.api
        .reviseProposal(editing.stop.id, input, editing.revision)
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
    const segment = this.selectedSegment();
    const editing = this.editing();
    const { name, description, latitude, longitude, pricingType, price, durationMinutes } =
      this.form.getRawValue();
    const amountPerPerson = pricingType === 'Free' ? 0 : price;
    if (
      this.saving() ||
      this.loading() ||
      this.loadingDetail() ||
      !segment ||
      this.sameCopySegment() ||
      this.unchanged() ||
      this.form.invalid ||
      this.availabilityError() ||
      latitude === null ||
      longitude === null ||
      pricingType === null ||
      amountPerPerson === null
    )
      return;

    this.saved.set(null);
    this.saveError.set(null);
    const availability = this.availability();
    const input: EconomicStopInput = {
      itineraryId: this.itineraryId(),
      departureStopId: segment.departureStopId,
      arrivalStopId: segment.arrivalStopId,
      name: name.trim(),
      description: description.trim(),
      latitude,
      longitude,
      pricingType,
      price: amountPerPerson,
      ...(availability !== null ? { availability } : {}),
      ...(durationMinutes !== null ? { durationMinutes } : {}),
    };
    const copying = editing?.mode === 'copy';
    const revising = editing?.mode === 'edit';
    this.performWrite(this.saveProposal(editing, input), {
      next: ({ id, revision }) => {
        // Keep the form bound to the saved row. Further changes use PUT even when the
        // proposal list has not refreshed yet or the operator changes the segment.
        this.editing.set({
          stop: { id, ...input },
          mode: 'edit',
          revision,
          itineraryId: input.itineraryId,
          itineraryTitle: editing && !copying ? editing.itineraryTitle : this.detail()!.title,
          departureName: segment.departureName,
          arrivalName: segment.arrivalName,
        });
        this.form.markAsPristine();
        this.saved.set(
          copying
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
