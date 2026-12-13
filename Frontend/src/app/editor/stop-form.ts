import { Component, DestroyRef, effect, inject, input, output } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { FixedStop, StopDetails } from '../api/itineraries-api';
import { stopSource } from '../home/stop-reference';

export type StopPreview = Omit<StopDetails, 'cap' | 'price'>;

const requiredText = [Validators.required, Validators.pattern(/\S/)];

/** Creates the inclusive latitude or longitude validator shared by stop form instances. */
function coordinateWithin(limit: number) {
  return (control: AbstractControl<number | null>) => {
    const value = control.value;
    return value !== null && Number.isFinite(value) && Math.abs(value) <= limit
      ? null
      : { coordinate: true };
  };
}

function validPrice(control: AbstractControl<number | null>) {
  const price = control.value;
  return price === null ||
    (Number.isFinite(price) && price >= 0 && Number(price.toFixed(2)) === price)
    ? null
    : { price: true };
}

function validUrl(control: AbstractControl<string>) {
  const value = control.value.trim();
  if (!value) return null;
  return /^https?:\/\//i.test(value) && stopSource(value) ? null : { url: true };
}

/** Edits validated stop details and emits coordinate previews while the editor fills the form. */
@Component({
  selector: 'app-stop-form',
  imports: [ReactiveFormsModule],
  templateUrl: './stop-form.html',
  styleUrl: './stop-form.css',
})
export class StopForm {
  readonly initial = input<FixedStop | null>(null);
  readonly submitLabel = input('Applica tappa');
  readonly busy = input(false);
  readonly submitted = output<StopDetails>();
  readonly cancelled = output<void>();
  readonly preview = output<StopPreview | null>();

  private readonly builder = inject(FormBuilder);
  protected readonly form = this.builder.group({
    name: this.builder.nonNullable.control('', requiredText),
    description: this.builder.nonNullable.control('', requiredText),
    municipality: this.builder.nonNullable.control('', requiredText),
    province: this.builder.nonNullable.control('', requiredText),
    cap: this.builder.nonNullable.control('', [
      Validators.required,
      Validators.pattern(/^(?!00000$)[0-9]{5}$/),
    ]),
    price: this.builder.control<number | null>(null, [Validators.required, validPrice]),
    sourceUrl: this.builder.nonNullable.control('', validUrl),
    coverImageUrl: this.builder.nonNullable.control('', validUrl),
    latitude: this.builder.control<number | null>(null, coordinateWithin(90)),
    longitude: this.builder.control<number | null>(null, coordinateWithin(180)),
  });

  constructor() {
    effect(() => {
      const stop = this.initial();
      this.form.reset(
        stop
          ? {
              ...stop,
              municipality: stop.municipality ?? '',
              province: stop.province ?? '',
              cap: stop.cap ?? '',
              sourceUrl: stop.sourceUrl ?? '',
              coverImageUrl: stop.coverImageUrl ?? '',
            }
          : undefined,
        { emitEvent: false },
      );
    });
    this.form.valueChanges
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => this.preview.emit(this.readPreview()));
  }

  protected submit(): void {
    if (this.busy() || this.form.invalid) return;
    const preview = this.readPreview();
    const { cap, price } = this.form.getRawValue();
    if (preview && price !== null) {
      this.submitted.emit({ ...preview, cap, price });
    }
  }

  /** Reads coordinates for the map preview independently of the required save fields. */
  private readPreview(): StopPreview | null {
    const {
      name,
      description,
      latitude,
      longitude,
      municipality,
      province,
      sourceUrl,
      coverImageUrl,
    } = this.form.getRawValue();
    if (
      latitude === null ||
      longitude === null ||
      this.form.controls.latitude.invalid ||
      this.form.controls.longitude.invalid
    )
      return null;
    return {
      name: name.trim(),
      description: description.trim(),
      latitude,
      longitude,
      municipality: municipality.trim(),
      province: province.trim(),
      sourceUrl: sourceUrl.trim() || null,
      coverImageUrl: coverImageUrl.trim() || null,
    };
  }
}
