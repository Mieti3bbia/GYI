import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { RouterTestingHarness } from '@angular/router/testing';
import { RouteMap } from '../map/route-map';
import { OperatorPackages } from '../operator/operator-packages';
import { configureAppTests, dialogIn, loginEditor, openOperator } from './app-test';
import { collaboration, experience, pendingExperience } from './itinerary-fixtures';

const second = { ...experience, id: 'walk', name: 'Passeggiata', price: 10 };
const extra = { ...experience, id: 'lunch', name: 'Pranzo', price: 16.25 };
const offer = {
  id: 'offer',
  name: 'Passeggiata con assaggi',
  price: 19.9,
  individualTotal: 22.5,
  experiences: [second, experience],
  experienceIds: [second.id, experience.id],
  itineraryId: collaboration.id,
  itineraryTitle: collaboration.title,
  status: 'approved',
  revision: 3,
  departureStopId: 'a',
  arrivalStopId: 'b',
  departureName: 'Rocca',
  arrivalName: 'Museo',
};
const itinerary = { ...collaboration, variants: [experience, second, extra], packages: [offer] };
const detail = '/api/itineraries/public/trip';
const reference = 'f7bc7937-7ad6-4bc4-9a9d-f9f7fe5039cc';
const expiresAt = new Date(Date.now() + 86400000).toISOString();

describe('US09 · packages', () => {
  configureAppTests();

  it('only groups approved proposals on the same open segment and enforces the last cent before submission', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const page = harness.routeNativeElement!;
    const approve = (stop: typeof experience) => ({
      ...pendingExperience,
      status: 'approved',
      stop,
    });
    const load = () => {
      http.expectOne('/api/economic-stops/open').flush([collaboration]);
      http
        .expectOne('/api/economic-stops/mine')
        .flush([
          approve(experience),
          approve(second),
          { ...pendingExperience, stop: extra },
          approve({ ...extra, departureStopId: 'b', arrivalStopId: 'a' }),
          { ...approve(extra), itineraryId: 'another' },
        ]);
    };
    load();
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('[aria-controls="operator-packages"]')!.click();
    harness.detectChanges();
    load();
    http.expectOne('/api/packages/mine').flush([]);
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('app-operator-packages header .icon-button')!.click();
    harness.detectChanges();
    await harness.fixture.whenStable();
    const boxes = page.querySelectorAll<HTMLInputElement>('.choice input');
    expect(page.querySelector('.segment-name')?.textContent).toContain('Rocca → Museo');
    expect(boxes).toHaveLength(2);
    const fill = (name: string, value: string) => {
      const field = page.querySelector<HTMLInputElement>('[name="' + name + '"]')!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
      harness.detectChanges();
    };
    const submit = page.querySelector<HTMLButtonElement>('app-operator-packages [type=submit]')!;
    fill('packageName', '  Giornata  ');
    boxes[0].click();
    harness.detectChanges();
    expect(submit.disabled).toBe(true);
    boxes[1].click();
    harness.detectChanges();
    expect(page.querySelector('#package-limit')?.textContent).toContain('22,49');
    for (const invalid of ['0', '22.5', '22.491', '-1']) {
      fill('packagePrice', invalid);
      expect(submit.disabled).toBe(true);
    }
    fill('packagePrice', '22.49');
    expect(submit.disabled).toBe(false);
    submit.click();
    const request = http.expectOne({ method: 'POST', url: '/api/packages' });
    expect(request.request.body).toEqual({
      name: 'Giornata',
      price: 22.49,
      experienceIds: [experience.id, second.id],
    });
    request.flush({ id: offer.id, status: 'pending' });
    load();
    http.expectOne('/api/packages/mine').flush([{ ...offer, status: 'pending' }]);
    harness.detectChanges();
    expect(page.querySelector('app-package-card')?.textContent).toContain(
      'In attesa di approvazione',
    );
  });

  it('clears member choices when switching itineraries that share the same endpoints', async () => {
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(OperatorPackages);
    const page = fixture.nativeElement as HTMLElement;
    http.expectOne('/api/packages/mine').flush([]);
    http
      .expectOne('/api/economic-stops/open')
      .flush([collaboration, { id: 'other', title: 'Altro' }]);
    http.expectOne('/api/economic-stops/mine').flush(
      ['trip', 'other', 'closed'].flatMap((itineraryId) =>
        [experience, second].map((stop) => ({
          ...pendingExperience,
          status: 'approved',
          itineraryId,
          stop: { ...stop, id: itineraryId + stop.id, name: itineraryId + ' ' + stop.name },
        })),
      ),
    );
    fixture.detectChanges();
    page.querySelector<HTMLButtonElement>('header .icon-button')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    const select = page.querySelector<HTMLSelectElement>('[name=packageSegment]')!;
    expect(select.options).toHaveLength(2);
    page.querySelectorAll<HTMLInputElement>('.choice input').forEach((box) => box.click());
    fixture.detectChanges();
    expect(page.querySelectorAll('.choice :checked')).toHaveLength(2);
    select.selectedIndex = 1;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(page.querySelectorAll('.choice :checked')).toHaveLength(0);
    expect(page.querySelector('fieldset')?.textContent).toContain('other Passeggiata');
  });

  it('lets the editor inspect all members and only decide on the displayed revision', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    const http = TestBed.inject(HttpTestingController);
    const path = '/api/itineraries/trip';
    http.expectOne(path).flush({ ...collaboration, packages: [{ ...offer, status: 'pending' }] });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const review = page.querySelector('app-package-review')!;
    expect(review.textContent).toContain(second.name);
    expect(review.textContent).toContain(experience.name);
    review.querySelector<HTMLButtonElement>('.action-positive')!.click();
    const decision = http.expectOne({ method: 'PUT', url: '/api/packages/itinerary/trip/offer' });
    expect(decision.request.body).toEqual({ approve: true, revision: 3 });
    decision.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(path).flush({ ...collaboration, packages: [offer] });
    harness.detectChanges();
    expect(page.querySelector('app-package-review .status-tag')?.textContent).toContain(
      'Approvato',
    );
    expect(page.querySelector('app-package-review .action-positive')).toBeNull();
  });

  it('allows corrections on a closed route, protects the current revision and confirms deletion', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const page = harness.routeNativeElement!;
    const load = () => {
      http.expectOne('/api/economic-stops/open').flush([]);
      http
        .expectOne('/api/economic-stops/mine')
        .flush(
          [experience, second].map((stop) => ({ ...pendingExperience, status: 'approved', stop })),
        );
    };
    load();
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('[aria-controls="operator-packages"]')!.click();
    harness.detectChanges();
    load();
    http.expectOne('/api/packages/mine').flush([offer]);
    harness.detectChanges();
    expect(
      page.querySelector<HTMLButtonElement>('app-operator-packages header .icon-button')?.disabled,
    ).toBe(true);
    page.querySelector<HTMLButtonElement>('app-package-card .action-edit')!.click();
    harness.detectChanges();
    await harness.fixture.whenStable();
    expect(page.querySelector('app-operator-packages form')?.textContent).toContain(
      'partecipazione è chiusa',
    );
    page.querySelector<HTMLButtonElement>('app-operator-packages [type=submit]')!.click();
    const path = '/api/packages/mine/offer';
    const put = http.expectOne({ method: 'PUT', url: path });
    expect(put.request.body).toEqual({
      name: offer.name,
      price: offer.price,
      experienceIds: offer.experienceIds,
      revision: 3,
    });
    put.flush(null, { status: 204, statusText: 'No Content' });
    load();
    http.expectOne('/api/packages/mine').flush([{ ...offer, status: 'pending', revision: 4 }]);
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('app-package-card .secondary.danger')!.click();
    harness.detectChanges();
    http.expectNone(path);
    page.querySelector<HTMLButtonElement>('app-package-card .danger')!.click();
    http
      .expectOne({ method: 'DELETE', url: path })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(page.querySelector('app-package-card')).toBeNull();
  });

  async function openHome(packages = [offer]) {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    http.expectOne(detail).flush({ ...itinerary, packages });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    const dialog = dialogIn(page, '#route-summary');
    const toggle = (box: HTMLInputElement) => {
      box.click();
      harness.detectChanges();
    };
    const bundles = page.querySelectorAll<HTMLInputElement>('.package-option input');
    const singles = page.querySelectorAll<HTMLInputElement>('.variant-card input');
    return { harness, page, map, dialog, http, toggle, bundles, singles };
  }

  it('prevents both directions of double selection, keeps all markers and shares the package as one charge', async () => {
    const overlap = {
      ...offer,
      id: 'overlap',
      experiences: [second, extra],
      experienceIds: [second.id, extra.id],
    };
    const { harness, page, map, dialog, http, toggle, bundles, singles } = await openHome([
      offer,
      overlap,
    ]);
    toggle(singles[0]);
    expect(bundles[0].disabled).toBe(true);
    toggle(singles[0]);
    toggle(bundles[0]);
    expect(bundles[1].disabled).toBe(true);
    expect(singles[0].disabled && singles[1].disabled).toBe(true);
    toggle(bundles[0]);
    expect(singles[0].disabled || bundles[1].disabled).toBe(false);
    toggle(bundles[0]);
    toggle(singles[2]);
    expect(map.stops().map((item) => item.id)).toEqual([
      'a',
      second.id,
      experience.id,
      extra.id,
      'b',
    ]);
    expect(page.querySelector('.timeline-summary .route-total')?.textContent).toContain('36,15');
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
    http.expectOne(detail).flush({ ...itinerary, packages: [offer, overlap] });
    const share = http.expectOne(detail + '/shares');
    expect(share.request.body).toEqual({ experienceIds: [extra.id], packageIds: [offer.id] });
    share.flush({ reference, expiresAt });
    harness.detectChanges();
    expect(dialog.querySelector('.summary-package')?.textContent).toContain(offer.name);
    expect(dialog.querySelector('.summary-package')?.textContent).toContain(second.name);
    expect(dialog.querySelectorAll('.expense')).toHaveLength(2);
    expect(dialog.querySelector('details')).toBeNull();
  });

  it('flags the whole offer on revalidation without turning remaining members into paid singles', async () => {
    const { harness, page, map, dialog, http, toggle, bundles, singles } = await openHome();
    toggle(bundles[0]);
    toggle(singles[2]);
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
    http.expectOne(detail).flush({ ...itinerary, variants: [experience, extra], packages: [] });
    harness.detectChanges();
    expect(dialog.querySelector('.unavailable')?.textContent).toContain(offer.name);
    expect(dialog.querySelector('.route-total')?.textContent).toContain('16,25');
    expect(map.stops().map((item) => item.id)).toEqual(['a', extra.id, 'b']);
    const share = http.expectOne(detail + '/shares');
    expect(share.request.body).toEqual({ experienceIds: [extra.id] });
    share.flush({ reference, expiresAt });
  });

  it('restores a package in the anonymous summary alongside unavailable offers', async () => {
    const harness = await RouterTestingHarness.create('/riepilogo/' + reference);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/shared/' + reference).flush({
      itinerary,
      selectedExperienceIds: [],
      selectedPackageIds: [offer.id],
      unavailableExperiences: [],
      unavailablePackages: ['Offerta ritirata'],
      expiresAt,
    });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.unavailable')?.textContent).toContain('Offerta ritirata');
    expect(page.querySelector('.summary-package')?.textContent).toContain(experience.name);
    expect(page.querySelector('.route-total')?.textContent).toContain('19,90');
    expect(page.querySelector('.breakdown details')?.textContent).not.toContain(experience.name);
  });
});
