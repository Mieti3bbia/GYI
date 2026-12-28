import { effect, signal } from '@angular/core';
import { cancellationStatus, type PlannedVisit } from '../api/visits';

const maxTimerDelay = 2_147_483_647;

interface ScheduledVisit {
  visit: PlannedVisit;
  deadline?: { at: number; expired: PlannedVisit };
}

/** The card and summary reuse the same result on either side of the inclusive deadline. */
function scheduledVisit(visit: PlannedVisit): ScheduledVisit {
  if (visit.cancellationStatus !== cancellationStatus.possible || !visit.cancellationExpiry)
    return { visit };
  return {
    visit,
    deadline: {
      at: Date.parse(visit.cancellationExpiry),
      expired: { ...visit, cancellationStatus: cancellationStatus.expired },
    },
  };
}

/** Private to one Home view. Only the API can accept a new date or calculate its expiry. */
export class VisitSchedule {
  private readonly confirmed = signal(new Map<string, ScheduledVisit>());
  private readonly tick = signal(0);
  private serverOffset = 0;
  readonly notice = signal('');

  constructor() {
    // One timer for the next transition across all cards, including while the summary is open.
    effect((cleanup) => {
      this.tick();
      const now = this.now();
      let next = Infinity;
      for (const { deadline } of this.confirmed().values()) {
        if (deadline && deadline.at >= now) next = Math.min(next, deadline.at);
      }
      if (!Number.isFinite(next)) return;
      const timer = setTimeout(
        () => this.tick.update((n) => n + 1),
        Math.min(next - now + 1, maxTimerDelay),
      );
      cleanup(() => clearTimeout(timer));
    });
  }

  private now(): number {
    return Date.now() + this.serverOffset;
  }

  get(id: string): PlannedVisit | undefined {
    this.tick();
    const entry = this.confirmed().get(id);
    return entry?.deadline && this.now() > entry.deadline.at
      ? entry.deadline.expired
      : entry?.visit;
  }

  private store(visit: PlannedVisit): void {
    this.confirmed.update((items) => new Map(items).set(visit.experienceId, scheduledVisit(visit)));
  }

  /** While checking a changed term, keep the date but hide the superseded expiry. */
  recheck({ experienceId, plannedAt }: PlannedVisit): void {
    this.store({ experienceId, plannedAt, cancellationExpiry: null, cancellationStatus: null });
  }

  accept(visit: PlannedVisit, evaluatedAt: string): void {
    this.serverOffset = Date.parse(evaluatedAt) - Date.now();
    this.store(visit);
    this.notice.set('');
  }

  forget(...ids: string[]): void {
    const current = this.confirmed();
    if (!ids.some((id) => current.has(id))) return;
    const remaining = new Map(current);
    for (const id of ids) remaining.delete(id);
    this.confirmed.set(remaining);
  }

  /** An expired term is only a notice. A package still leaves the visit in a single action. */
  selectionChanged(removed: readonly { id: string; name: string }[]): void {
    const expired = removed
      .filter(({ id }) => this.get(id)?.cancellationStatus === cancellationStatus.expired)
      .map(({ name }) => name);
    this.forget(...removed.map(({ id }) => id));
    this.notice.set(
      expired.length
        ? 'Selezione rimossa. Termine di cancellazione scaduto per ' + expired.join(', ') + '.'
        : '',
    );
  }

  reset(): void {
    this.confirmed.set(new Map());
    this.notice.set('');
  }
}
