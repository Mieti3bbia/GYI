import { inject } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, Validators } from '@angular/forms';
import type {
  EconomicStop,
  EconomicStopInput,
  EconomicStopSegment,
  EconomicStopTimeRange,
  ExperiencePricing,
} from '../api/itinerary';
import { sameSegment } from '../itineraries';
import { requiredText, hasCentPrecision } from '../stops/validators';
import { deadlineControl, deadlineHours } from './deadline-field';

function amount(control: AbstractControl<number | null>) {
  const price = control.value;
  return price !== null && hasCentPrecision(price) ? null : { amount: true };
}

/** The form owns price activation, weekly ranges and the conversion to and from API values. */
export class ProposalForm {
  private readonly builder = inject(FormBuilder);

  readonly form = this.builder.group({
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
    cancellationDeadlineHours: deadlineControl(),
    availabilitySpecified: this.builder.nonNullable.control(false),
    availability: this.builder.array<ReturnType<ProposalForm['createRange']>>([]),
  });

  // Only name and coordinate changes affect the experience marker.
  readonly position = toSignal(this.form.valueChanges, {
    initialValue: this.form.value,
    equal: (previous, current) =>
      previous.name === current.name &&
      previous.latitude === current.latitude &&
      previous.longitude === current.longitude,
  });

  constructor() {
    const { pricingType, price } = this.form.controls;
    pricingType.valueChanges.pipe(takeUntilDestroyed()).subscribe((type) => {
      if (type === 'Paid') price.enable({ emitEvent: false });
      else price.disable({ emitEvent: false });
    });
  }

  private createRange(range?: EconomicStopTimeRange) {
    return this.builder.group({
      day: this.builder.nonNullable.control(range?.day ?? 1),
      start: this.builder.nonNullable.control(range?.start ?? ''),
      end: this.builder.nonNullable.control(range?.end ?? ''),
    });
  }

  addRange(): void {
    this.form.controls.availability.push(this.createRange());
  }

  removeRange(index: number): void {
    this.form.controls.availability.removeAt(index);
  }

  private availability(): EconomicStopTimeRange[] | null {
    if (!this.form.controls.availabilitySpecified.value) return null;
    return this.form.controls.availability
      .getRawValue()
      .sort((a, b) => a.day - b.day || a.start.localeCompare(b.start));
  }

  availabilityError(ranges = this.availability()): string | null {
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

  load(stop: EconomicStop): void {
    const {
      name,
      description,
      latitude,
      longitude,
      pricingType,
      price,
      durationMinutes,
      availability,
    } = stop;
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
      cancellationDeadlineHours: stop.cancellationDeadlineHours?.toString() ?? '',
      availabilitySpecified: availability != null,
      availability: availability ?? [],
    });
  }

  reset(): void {
    this.form.reset();
    this.form.controls.availability.clear();
  }

  get deadline(): number | null {
    return deadlineHours(this.form.controls.cancellationDeadlineHours);
  }

  matchesReviewedContent(current: EconomicStop, segment: EconomicStopSegment): boolean {
    const { name, description, latitude, longitude, pricingType, price, durationMinutes } =
      this.form.getRawValue();
    return (
      sameSegment(segment, current) &&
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

  read(itineraryId: string, segment: EconomicStopSegment): EconomicStopInput | null {
    const { name, description, latitude, longitude, pricingType, price, durationMinutes } =
      this.form.getRawValue();
    if (this.form.invalid) return null;
    const amountPerPerson = pricingType === 'Free' ? 0 : price;
    const availability = this.availability();
    if (
      this.availabilityError(availability) ||
      latitude === null ||
      longitude === null ||
      pricingType === null ||
      amountPerPerson === null
    )
      return null;

    return {
      itineraryId,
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
      ...(this.deadline !== null || this.form.controls.cancellationDeadlineHours.dirty
        ? { cancellationDeadlineHours: this.deadline }
        : {}),
    };
  }
}
