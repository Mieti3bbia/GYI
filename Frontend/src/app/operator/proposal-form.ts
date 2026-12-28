import { inject } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, Validators } from '@angular/forms';
import type {
  EconomicStop,
  EconomicStopInput,
  EconomicStopSegment,
  ExperiencePricing,
} from '../api/itinerary';
import { sameSegment } from '../itineraries';
import { requiredText, hasCentPrecision } from '../stops/validators';
import { deadlineControl, deadlineHours } from './deadline-field';
import { ProposalSchedule } from './proposal-schedule';

function amount(control: AbstractControl<number | null>) {
  const price = control.value;
  return price !== null && hasCentPrecision(price) ? null : { amount: true };
}

/** The form owns price activation, weekly ranges and the conversion to and from API values. */
export class ProposalForm {
  private readonly builder = inject(FormBuilder);

  readonly schedule = new ProposalSchedule();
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
    availabilitySpecified: this.schedule.specified,
    availability: this.schedule.ranges,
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
    this.schedule.load(availability);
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
    this.schedule.ranges.clear();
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
      this.schedule.matches(current.availability)
    );
  }

  read(itineraryId: string, segment: EconomicStopSegment): EconomicStopInput | null {
    const { name, description, latitude, longitude, pricingType, price, durationMinutes } =
      this.form.getRawValue();
    if (this.form.invalid) return null;
    const amountPerPerson = pricingType === 'Free' ? 0 : price;
    const availability = this.schedule.value();
    if (
      this.schedule.error() ||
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
