import { effect, signal } from '@angular/core';
import type { PlannedVisit } from '../api/itinerary';

/** Private to one Home view. Only the API can accept a new date or calculate its expiry. */
export class VisitSchedule {
  private readonly confirmed = signal(new Map<string, PlannedVisit>());
  private readonly tick = signal(0);
  private serverOffset = 0;
  readonly notice = signal('');

  constructor() {
    // Wake once after the nearest inclusive deadline, even when the summary is already open.
    effect((cleanup) => {
      this.tick();
      const now = this.now();
      let next = Infinity;
      for (const visit of this.confirmed().values()) {
        if (visit.cancellationStatus !== 'Cancellation still possible' || !visit.cancellationExpiry)
          continue;
        const expiry = Date.parse(visit.cancellationExpiry);
        if (expiry >= now) next = Math.min(next, expiry);
      }
      if (!Number.isFinite(next)) return;
      const timer = setTimeout(
        () => this.tick.update((n) => n + 1),
        Math.min(next - now + 1, 2_147_483_647),
      );
      cleanup(() => clearTimeout(timer));
    });
  }

  private now(): number {
    return Date.now() + this.serverOffset;
  }

  get(id: string): PlannedVisit | undefined {
    this.tick();
    const visit = this.confirmed().get(id);
    return visit?.cancellationStatus === 'Cancellation still possible' &&
      visit.cancellationExpiry &&
      this.now() > Date.parse(visit.cancellationExpiry)
      ? { ...visit, cancellationStatus: 'Cancellation deadline expired' }
      : visit;
  }

  /** While checking a changed term, keep the date but hide the superseded expiry. */
  recheck(visit: PlannedVisit): void {
    this.confirmed.update((items) =>
      new Map(items).set(visit.experienceId, {
        experienceId: visit.experienceId,
        plannedAt: visit.plannedAt,
        cancellationExpiry: null,
        cancellationStatus: null,
      }),
    );
  }

  accept(visit: PlannedVisit, evaluatedAt: string): void {
    this.serverOffset = Date.parse(evaluatedAt) - Date.now();
    this.confirmed.update((items) => new Map(items).set(visit.experienceId, visit));
    this.notice.set('');
  }

  forget(id: string): void {
    if (!this.confirmed().has(id)) return;
    const items = new Map(this.confirmed());
    items.delete(id);
    this.confirmed.set(items);
  }

  /** An expired term is only a notice. A package still leaves the visit in a single action. */
  selectionChanged(removed: readonly { id: string; name: string }[]): void {
    const expired = removed.filter(
      ({ id }) => this.get(id)?.cancellationStatus === 'Cancellation deadline expired',
    );
    if (removed.length) {
      const remaining = new Map(this.confirmed());
      for (const item of removed) remaining.delete(item.id);
      this.confirmed.set(remaining);
    }
    this.notice.set(
      expired.length
        ? 'Selezione rimossa. Termine di cancellazione scaduto per ' +
            expired.map((item) => item.name).join(', ') +
            '.'
        : '',
    );
  }

  reset(): void {
    this.confirmed.set(new Map());
    this.notice.set('');
  }
}
