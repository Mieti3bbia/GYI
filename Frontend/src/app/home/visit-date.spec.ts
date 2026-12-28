import { HttpTestingController } from '@angular/common/http/testing';
import { computed } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { configureAppTests, dialogIn } from '../testing/app-test';
import { collaboration, experience } from '../testing/itinerary-fixtures';
import type { PlannedVisit } from '../api/itinerary';
import { VisitSchedule } from './visit-schedule';

const catalog = '/api/itineraries/public';
const path = catalog + '/trip';
const tour = { ...experience, cancellationDeadlineHours: 24 };
const walk = { ...experience, id: 'walk', name: 'Passeggiata' };
const offer = {
  id: 'offer',
  revision: 1,
  name: 'Sapori e borghi',
  status: 'approved',
  price: 18,
  departureStopId: 'a',
  arrivalStopId: 'b',
  experienceIds: [tour.id, walk.id],
  experiences: [tour, walk],
  individualTotal: 25,
};
const detail = { ...collaboration, variants: [tour, walk], packages: [offer] };
const evaluatedAt = '2030-07-07T12:00:00+02:00';
const planned: PlannedVisit = {
  experienceId: tour.id,
  plannedAt: '2030-07-08T14:00:00+02:00',
  cancellationExpiry: '2030-07-07T14:00:00+02:00',
  cancellationStatus: 'Cancellation still possible',
};
const expired: PlannedVisit = {
  experienceId: tour.id,
  plannedAt: '2030-07-08T10:00:00+02:00',
  cancellationExpiry: '2030-07-07T10:00:00+02:00',
  cancellationStatus: 'Cancellation deadline expired',
};

describe('US12 · planned visits', () => {
  configureAppTests();

  async function openHome() {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(catalog).flush([collaboration, { ...collaboration, id: 'other' }]);
    http.expectOne(path).flush(detail);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '#route-summary');
    const cards = page.querySelectorAll<HTMLElement>('.variant-card');
    const click = (node: Element, selector: string) => {
      node.querySelector<HTMLElement>(selector)!.click();
      harness.detectChanges();
    };
    const toggle = () => click(cards[0], 'input[type=checkbox]');
    const bundle = () => click(page, '.package-option input');
    const submit = (value: string, index = 0) => {
      const field = cards[index].querySelector<HTMLInputElement>('input[type=datetime-local]')!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
      click(cards[index], 'button.apply');
      return http.expectOne({ method: 'POST', url: path + '/summary' });
    };
    return { harness, http, page, dialog, cards, click, toggle, bundle, submit };
  }

  it('updates and clears only a validated date, keeps it out of the link and permits expired deselection', async () => {
    const { harness, http, page, dialog, cards, click, toggle, submit } = await openHome();
    const card = cards[0];
    expect(page.querySelector('app-visit-date')).toBeNull();
    toggle();
    const request = submit('2030-07-08T14:00');
    expect(request.request.body).toEqual({
      experienceIds: [tour.id],
      plannedVisits: [{ experienceId: tour.id, plannedAt: '2030-07-08T14:00' }],
    });
    request.flush({ evaluatedAt, plannedVisits: [planned] });
    harness.detectChanges();
    expect(card.textContent).toContain('Cancellazione ancora possibile');
    expect(card.querySelectorAll('time')[1].dateTime).toBe(planned.cancellationExpiry);
    click(page, '.summary-trigger');
    http.expectOne(path).flush(detail);
    const link = http.expectOne(path + '/shares');
    expect(link.request.body).toEqual({ experienceIds: [tour.id] });
    link.flush({ reference: 'example', expiresAt: new Date(Date.now() + 86400000).toISOString() });
    harness.detectChanges();
    expect(dialog.querySelector('app-visit-status')?.textContent).toContain('14:00');
    expect(dialog.textContent).toContain('escluse dal link');
    dialog.close();

    click(card, '.controls button.secondary');
    expect(card.querySelector<HTMLInputElement>('input[type=datetime-local]')!.value).toBe(
      '2030-07-08T14:00',
    );
    submit('2030-07-08T10:00').flush({ evaluatedAt, plannedVisits: [expired] });
    harness.detectChanges();
    expect(card.querySelector('.expired')).toBeTruthy();
    click(page, '.summary-trigger');
    http.expectOne(path).flush(detail);
    http.expectNone(path + '/shares');
    expect(dialog.querySelector('app-visit-status')?.textContent).toContain(
      'Termine di cancellazione scaduto',
    );
    dialog.close();
    click(card, '.controls button:last-child');
    expect(card.querySelector('time')).toBeNull();
    expect(card.querySelector<HTMLInputElement>('input[type=datetime-local]')!.value).toBe('');
    submit('2030-07-08T10:00').flush({ evaluatedAt, plannedVisits: [expired] });
    harness.detectChanges();
    toggle();
    expect(page.querySelector('.expiry-notice')?.textContent).toContain('scaduto per Degustazione');
    expect(page.querySelector('.timeline-summary .route-total')?.textContent).toContain('Gratuita');
    toggle();
    expect(card.querySelector('time')).toBeNull();
    expect(page.querySelector('.expiry-notice')).toBeNull();
  });

  it('preserves the accepted date when an edit fails and cancels in-flight edits on deselection', async () => {
    const { harness, toggle, cards, click, submit } = await openHome();
    toggle();
    submit('2030-07-08T14:00').flush({ evaluatedAt, plannedVisits: [planned] });
    harness.detectChanges();
    click(cards[0], '.controls button.secondary');
    submit('2030-07-08T21:00').flush(
      { errors: { 'plannedVisits[0].plannedAt': ['Orario fuori fascia.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    harness.detectChanges();
    expect(cards[0].querySelector('[role=alert]')?.textContent).toContain('Orario fuori fascia');
    expect(cards[0].querySelector('time')?.dateTime).toBe(planned.plannedAt);
    const pending = submit('2030-07-08T11:00');
    toggle();
    expect(pending.cancelled).toBe(true);
    toggle();
    expect(cards[0].querySelector('time')).toBeNull();
  });

  it('keeps dates per package member, with a single price and no individual charge', async () => {
    const { harness, page, dialog, cards, bundle, submit } = await openHome();
    bundle();
    const first = submit('2030-07-08T10:00');
    const second = submit('2030-07-08T12:00', 1);
    expect(first.request.body).toMatchObject({ experienceIds: [], packageIds: [offer.id] });
    expect(second.request.body.plannedVisits[0].experienceId).toBe(walk.id);
    second.flush({
      evaluatedAt,
      plannedVisits: [
        {
          ...planned,
          experienceId: walk.id,
          plannedAt: '2030-07-08T12:00:00+02:00',
          cancellationExpiry: null,
        },
      ],
    });
    first.flush({ evaluatedAt, plannedVisits: [expired] });
    harness.detectChanges();
    expect(cards[1].textContent).toContain('Sempre cancellabile');
    expect(dialog.querySelectorAll('.summary-package app-visit-status')).toHaveLength(2);
    expect(dialog.querySelectorAll('.summary-package time')).toHaveLength(3);
    expect(dialog.querySelector('.route-total')?.textContent).toContain('18,00');
    bundle();
    expect(page.querySelector('.expiry-notice')?.textContent).toContain(tour.name);
    expect(page.querySelector('.expiry-notice')?.textContent).not.toContain(walk.name);
    bundle();
    expect(page.querySelectorAll('app-visit-date time')).toHaveLength(0);
  });

  it('clears dates when changing itinerary, even if a later response contains the same ID', async () => {
    const { harness, http, page, submit, toggle, click } = await openHome();
    toggle();
    submit('2030-07-08T14:00').flush({ evaluatedAt, plannedVisits: [planned] });
    harness.detectChanges();
    const choices = page.querySelectorAll<HTMLButtonElement>('.catalog-choice');
    choices[1].click();
    http.expectOne(catalog + '/other').flush({ ...detail, id: 'other' });
    harness.detectChanges();
    click(page, '.variant-card input[type=checkbox]');
    expect(page.querySelector('app-visit-status time')).toBeNull();
  });

  it('rechecks updated terms and retains the visit without displaying a stale expiry during an outage', async () => {
    const { harness, http, page, dialog, cards, toggle, submit, click } = await openHome();
    toggle();
    submit('2030-07-08T14:00').flush({ evaluatedAt, plannedVisits: [planned] });
    harness.detectChanges();
    click(page, '.summary-trigger');
    http
      .expectOne(path)
      .flush({ ...detail, variants: [{ ...tour, cancellationDeadlineHours: 0 }, walk] });
    harness.detectChanges();
    http
      .expectOne(path + '/shares')
      .flush({ reference: 'test', expiresAt: new Date(Date.now() + 86400000).toISOString() });
    const recheck = http.expectOne(path + '/summary');
    expect(recheck.request.body.plannedVisits).toEqual([
      { experienceId: tour.id, plannedAt: planned.plannedAt },
    ]);
    recheck.flush({}, { status: 503, statusText: 'Unavailable' });
    harness.detectChanges();
    expect(dialog.querySelector('app-visit-status')?.textContent).toContain(
      'Termine da verificare',
    );
    expect(dialog.querySelectorAll('time')).toHaveLength(1);
    dialog.close();
    click(cards[0], 'button.retry');
    http.expectOne(path + '/summary').flush({
      evaluatedAt,
      plannedVisits: [{ ...planned, cancellationExpiry: planned.plannedAt }],
    });
    harness.detectChanges();
    expect(cards[0].querySelectorAll('time')[1].dateTime).toBe(planned.plannedAt);
    expect(cards[0].querySelector('[role=alert]')).toBeNull();
  });

  it('uses the server clock, keeps equality inclusive and signals expiry without another API request', () => {
    vi.useFakeTimers();
    try {
      const schedule = TestBed.runInInjectionContext(() => new VisitSchedule());
      const status = computed(() => schedule.get(tour.id)?.cancellationStatus);
      schedule.accept(planned, evaluatedAt);
      TestBed.tick();
      expect(status()).toBe('Cancellation still possible');
      vi.advanceTimersByTime(7200000);
      expect(status()).toBe('Cancellation still possible');
      vi.advanceTimersByTime(1);
      expect(status()).toBe('Cancellation deadline expired');
    } finally {
      vi.useRealTimers();
    }
  });
});
