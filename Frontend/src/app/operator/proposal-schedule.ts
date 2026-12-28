import { computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder } from '@angular/forms';
import { map, merge } from 'rxjs';
import type { EconomicStopTimeRange } from '../api/itinerary';

const time = /^([01]\d|2[0-3]):[0-5]\d$/;

/** Null means unspecified. An explicit empty schedule means closed every day. */
export class ProposalSchedule {
  private readonly builder = inject(FormBuilder);
  readonly specified = this.builder.nonNullable.control(false);
  readonly ranges = this.builder.array<ReturnType<ProposalSchedule['createRange']>>([]);

  // Sort a snapshot only when the schedule changes. The rows stay in the operator's editing order.
  readonly value = toSignal(
    merge(this.specified.valueChanges, this.ranges.valueChanges).pipe(
      map(() =>
        this.specified.value
          ? this.ranges
              .getRawValue()
              .sort((a, b) => a.day - b.day || a.start.localeCompare(b.start))
          : null,
      ),
    ),
    { initialValue: null },
  );
  readonly error = computed(() => validateRanges(this.value()));

  private createRange(range?: EconomicStopTimeRange) {
    return this.builder.nonNullable.group({
      day: range?.day ?? 1,
      start: range?.start ?? '',
      end: range?.end ?? '',
    });
  }

  add(range?: EconomicStopTimeRange): void {
    this.ranges.push(this.createRange(range));
  }

  load(ranges: EconomicStopTimeRange[] | null | undefined): void {
    this.ranges.clear();
    for (const range of ranges ?? []) this.add(range);
  }

  matches(original: EconomicStopTimeRange[] | null | undefined): boolean {
    const current = this.value();
    if (!current || !original) return current === (original ?? null);
    return (
      current.length === original.length &&
      current.every(
        ({ day, start, end }, index) =>
          day === original[index].day &&
          start === original[index].start &&
          end === original[index].end,
      )
    );
  }
}

function validateRanges(ranges: EconomicStopTimeRange[] | null): string | null {
  if (!ranges) return null;
  for (const [index, { day, start, end }] of ranges.entries()) {
    if (
      !Number.isInteger(day) ||
      day < 1 ||
      day > 7 ||
      !time.test(start) ||
      !time.test(end) ||
      start >= end
    )
      return 'Inserisci fasce valide nello stesso giorno, con inizio precedente alla fine.';
    const previous = ranges[index - 1];
    if (previous?.day === day && previous.end > start)
      return 'Le fasce dello stesso giorno non possono sovrapporsi.';
  }
  return null;
}
