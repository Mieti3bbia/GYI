import { HttpTestingController } from '@angular/common/http/testing';
import { vi } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { RouteMap } from '../map/route-map';
import {
  configureAppTests,
  dialogIn,
  openOperator,
  operatorIdentity,
  expectSessionCheck,
} from '../testing/app-test';
import {
  experience,
  routeStops,
  collaboration,
  pendingExperience,
} from '../testing/itinerary-fixtures';

describe('Operator workspace', () => {
  configureAppTests();

  it('routes an economic operator to the proposal form and submits the chosen segment', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([]);
    harness.detectChanges();
    const fill = (id: string, value: string, event = 'input') => {
      const field = harness.routeNativeElement!.querySelector<HTMLInputElement>('#' + id)!;
      field.value = value;
      field.dispatchEvent(new Event(event, { bubbles: true }));
      harness.detectChanges();
    };
    fill('username', 'economicoperator');
    fill('password', 'economicoperator');
    harness.routeNativeElement!.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    http.expectOne({ method: 'POST', url: '/api/session' }).flush(operatorIdentity);
    (await expectSessionCheck(http)).flush(operatorIdentity);
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/operatore');

    const open = http.expectOne('/api/economic-stops/open');
    open.flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([]);
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    harness.detectChanges();
    const workspace = harness.routeNativeElement!;
    expect(workspace.querySelector<HTMLElement>('#operator-proposals')!.hidden).toBe(false);
    expect(workspace.querySelector<HTMLElement>('#operator-compose')!.hidden).toBe(true);
    workspace.querySelector<HTMLButtonElement>('.new-experience')!.click();
    harness.detectChanges();
    expect(workspace.querySelector<HTMLElement>('#operator-compose')!.hidden).toBe(false);
    fill('economic-itinerary', collaboration.id, 'change');
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.stops()).toEqual(routeStops);
    expect(map.focusedSegment()).toBeNull();
    fill('economic-segment', '1', 'change');
    expect(map.focusedSegment()).toMatchObject({ departureStopId: 'a', arrivalStopId: 'b' });
    expect(map.proposedStop()).toBeNull();
    fill('economic-name', experience.name);
    fill('economic-description', experience.description);

    map.positionSelected.emit({ latitude: 43.51, longitude: 13.51 });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector<HTMLInputElement>('#economic-longitude')?.value).toBe('13.51');
    expect(map.proposedStop()).toEqual({
      name: experience.name,
      latitude: 43.51,
      longitude: 13.51,
    });
    expect(page.querySelector('.segment-preview .intermediate')?.textContent).toContain(
      experience.name,
    );

    fill('economic-latitude', String(experience.latitude));
    const submit = page.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(page.querySelector('#economic-price')).toBeNull();
    expect(submit.disabled).toBe(true);
    page.querySelector<HTMLInputElement>('.pricing-options [value="Paid"]')!.click();
    harness.detectChanges();
    expect(submit.disabled).toBe(true);
    for (const invalid of ['0', '-1', '0.001', '10000000']) {
      fill('economic-price', invalid);
      expect(submit.disabled).toBe(true);
      expect(page.querySelector('#economic-price-error')?.textContent).toContain('0,01');
    }
    fill('economic-price', String(experience.price));
    fill('economic-longitude', '181');
    expect(submit.disabled).toBe(true);
    expect(map.proposedStop()).toBeNull();
    fill('economic-longitude', String(experience.longitude));
    expect(submit.disabled).toBe(false);
    expect(map.proposedStop()?.longitude).toBe(experience.longitude);
    submit.click();
    const request = http.expectOne({ method: 'POST', url: '/api/economic-stops' });
    const { id, ...fields } = experience;
    expect(request.request.body).toEqual({ itineraryId: collaboration.id, ...fields });
    request.flush({ id, status: 'pending' }, { status: 201, statusText: 'Created' });
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([pendingExperience]);
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain('In attesa di approvazione');
    expect(submit.textContent).toContain('Invia modifica');
    expect(submit.disabled).toBe(true);
    for (const revision of [1, 2]) {
      const name = 'Visita aggiornata ' + revision;
      fill('economic-name', name);
      expect(submit.disabled).toBe(false);
      submit.click();
      const update = http.expectOne({ method: 'PUT', url: '/api/economic-stops/mine/' + id });
      expect(update.request.body).toEqual({
        itineraryId: collaboration.id,
        ...fields,
        name,
        revision,
      });
      update.flush(null, { status: 204, statusText: 'No Content' });
      http.expectOne('/api/economic-stops/open').flush([collaboration]);
      http
        .expectOne('/api/economic-stops/mine')
        .flush([{ ...pendingExperience, revision: revision + 1, stop: { ...experience, name } }]);
      harness.detectChanges();
      expect(submit.disabled).toBe(true);
      expect(page.querySelectorAll('.proposal-table tbody tr')).toHaveLength(1);
      expect(page.querySelector('.proposal-table tbody')?.textContent).toContain(name);
    }
    page
      .querySelector<HTMLButtonElement>('.workspace-nav [aria-controls="operator-proposals"]')!
      .click();
    harness.detectChanges();
    expect(page.querySelector<HTMLButtonElement>('.action-edit')!.disabled).toBe(false);
    page.querySelector<HTMLButtonElement>('.new-experience')!.click();
    harness.detectChanges();
    expect(page.querySelector<HTMLInputElement>('#economic-name')!.value).toBe('');
    expect(submit.textContent).toContain('Invia proposta');
  });

  it('sends zero for Free and requires a positive amount when revising the same offer to Paid', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const mine = '/api/economic-stops/mine';
    const load = (proposals: unknown[]) => {
      http.expectOne('/api/economic-stops/open').flush([collaboration]);
      http.expectOne(mine).flush(proposals);
      harness.detectChanges();
    };
    http.expectOne('/api/economic-stops/notifications').flush({
      caps: [],
      notifications: [],
      notificationsEnabled: true,
    });
    load([]);
    const page = harness.routeNativeElement!;
    const fill = (field: string, value: string) => {
      const element = page.querySelector<HTMLInputElement | HTMLSelectElement>(
        '#economic-' + field,
      )!;
      element.value = value;
      element.dispatchEvent(
        new Event(element.tagName === 'SELECT' ? 'change' : 'input', { bubbles: true }),
      );
      harness.detectChanges();
    };
    const choose = (type: 'Free' | 'Paid') => {
      page.querySelector<HTMLInputElement>(`.pricing-options [value="${type}"]`)!.click();
      harness.detectChanges();
    };
    page.querySelector<HTMLButtonElement>('.new-experience')!.click();
    harness.detectChanges();
    fill('itinerary', collaboration.id);
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    fill('segment', '1');
    fill('name', experience.name);
    fill('description', experience.description);
    fill('latitude', String(experience.latitude));
    fill('longitude', String(experience.longitude));
    const submit = page.querySelector<HTMLButtonElement>('#operator-compose button[type=submit]')!;
    expect(submit.disabled).toBe(true);
    choose('Paid');
    fill('price', '25');
    choose('Free');
    expect(page.querySelector('#economic-price')).toBeNull();
    expect(submit.disabled).toBe(false);
    submit.click();
    const request = http.expectOne({ method: 'POST', url: '/api/economic-stops' });
    expect(request.request.body).toMatchObject({ pricingType: 'Free', price: 0 });
    request.flush({ id: experience.id, status: 'pending' }, { status: 201, statusText: 'Created' });
    const free = { ...pendingExperience, stop: { ...experience, pricingType: 'Free', price: 0 } };
    load([free]);
    expect(submit.disabled).toBe(true);
    expect(page.querySelector('.proposal-table .numeric')?.textContent).toContain('Gratuita');

    page
      .querySelector<HTMLButtonElement>('.workspace-nav [aria-controls="operator-proposals"]')!
      .click();
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('button[aria-label="Modifica Degustazione"]')!.click();
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(page.querySelector<HTMLInputElement>('.pricing-options :checked')?.value).toBe('Free');
    choose('Paid');
    expect(submit.disabled).toBe(true);
    fill('price', '0');
    expect(submit.disabled).toBe(true);
    fill('price', '12.50');
    expect(submit.disabled).toBe(false);
    submit.click();
    const update = http.expectOne({ method: 'PUT', url: mine + '/' + experience.id });
    expect(update.request.body).toMatchObject({ pricingType: 'Paid', price: 12.5, revision: 1 });
    update.flush(null, { status: 204, statusText: 'No Content' });
    load([pendingExperience]);
    expect(page.querySelector('.proposal-table .numeric')?.textContent).toContain('A pagamento');
  });

  it('hides withdrawal on experiences removed from the itinerary', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    http.expectOne('/api/economic-stops/open').flush([]);
    http.expectOne('/api/economic-stops/mine').flush([{ ...pendingExperience, status: 'removed' }]);
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    harness.detectChanges();
    const list = harness.routeNativeElement!.querySelector('main .proposal-table')!;
    expect(list.textContent).toContain('Rimossa dall’itinerario');
    expect(list.querySelector('button[aria-label^="Ritira "]')).toBeNull();
  });

  it('copies any owned proposal to a different itinerary and reports conflicts', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const destination = { ...collaboration, id: 'other-trip', title: 'Altro itinerario' };
    const proposals = ['pending', 'approved', 'rejected', 'withdrawn', 'removed', 'obsolete'].map(
      (status, index) => ({
        ...pendingExperience,
        stop: {
          ...experience,
          id: index ? 'experience-' + index : experience.id,
          name: 'Visita ' + index,
          durationMinutes: 90,
          availability: [{ day: 1, start: '09:00', end: '12:00' }],
        },
        status,
      }),
    );
    http.expectOne('/api/economic-stops/open').flush([collaboration, destination]);
    http.expectOne('/api/economic-stops/mine').flush(proposals);
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelectorAll('button[aria-label^="Copia "]')).toHaveLength(6);
    const startCopy = (index: number) => {
      page.querySelector<HTMLButtonElement>(`button[aria-label="Copia Visita ${index}"]`)!.click();
      harness.detectChanges();
    };
    startCopy(0);
    const form = page.querySelector<HTMLElement>('#operator-compose')!;
    const itinerary = form.querySelector<HTMLSelectElement>('#economic-itinerary')!;
    const control = (name: string) =>
      form.querySelector<HTMLInputElement>(`[formControlName="${name}"]`)!;
    const change = (name: string, value: string) => {
      control(name).value = value;
      control(name).dispatchEvent(new Event('input', { bubbles: true }));
      harness.detectChanges();
    };
    const submit = form.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(submit.textContent).toContain('Invia copia');
    expect(control('name').value).toBe('Visita 0');
    expect(control('description').value).toBe(experience.description);
    expect(control('latitude').value).toBe(String(experience.latitude));
    expect(control('longitude').value).toBe(String(experience.longitude));
    expect(control('price').value).toBe('12.5');
    expect(control('durationMinutes').value).toBe('90');
    expect(control('start').value).toBe('09:00');
    expect(control('end').value).toBe('12:00');
    http.expectNone((req) => req.method === 'POST');
    const chooseItinerary = (id: string) => {
      itinerary.value = id;
      itinerary.dispatchEvent(new Event('change', { bubbles: true }));
      http
        .expectOne('/api/itineraries/public/' + id)
        .flush(id === destination.id ? destination : collaboration);
      harness.detectChanges();
    };
    const chooseSegment = () => {
      const segment = form.querySelector<HTMLSelectElement>('#economic-segment')!;
      segment.value = '1';
      segment.dispatchEvent(new Event('change', { bubbles: true }));
      harness.detectChanges();
    };
    chooseItinerary(collaboration.id);
    chooseSegment();
    expect(form.textContent).toContain('segmento diverso');
    expect(submit.disabled).toBe(true);
    chooseItinerary(destination.id);
    chooseSegment();
    expect(submit.disabled).toBe(false);
    change('name', 'Titolo modificato');
    change('price', '-5');
    expect(submit.disabled).toBe(true);
    change('price', '40');
    change('durationMinutes', '0');
    expect(submit.disabled).toBe(true);
    change('durationMinutes', '');
    change('end', '08:00');
    expect(submit.disabled).toBe(true);
    control('availabilitySpecified').click();
    harness.detectChanges();
    expect(submit.disabled).toBe(false);
    submit.click();
    const url = '/api/economic-stops/mine/' + experience.id + '/copy';
    const request = http.expectOne({ method: 'POST', url });
    expect(request.request.body).toEqual({
      itineraryId: destination.id,
      departureStopId: 'a',
      arrivalStopId: 'b',
      name: 'Titolo modificato',
      description: experience.description,
      latitude: experience.latitude,
      longitude: experience.longitude,
      pricingType: 'Paid',
      price: 40,
      durationMinutes: null,
      availability: null,
    });
    request.flush(
      { detail: 'La partecipazione è chiusa.' },
      { status: 409, statusText: 'Conflict' },
    );
    harness.detectChanges();
    expect(form.textContent).toContain('La partecipazione è chiusa.');
    expect(control('name').value).toBe('Titolo modificato');
    submit.click();
    http
      .expectOne({ method: 'POST', url })
      .flush({ id: 'copy', status: 'pending' }, { status: 201, statusText: 'Created' });
    http.expectOne('/api/economic-stops/open').flush([collaboration, destination]);
    http.expectOne('/api/economic-stops/mine').flush(proposals);
    harness.detectChanges();
    expect(form.textContent).toContain('Copia inviata e in attesa di approvazione');
    expect(form.textContent).toContain(destination.title);
    expect(submit.disabled).toBe(true);
    expect(proposals[0].stop.name).toBe('Visita 0');
    change('name', 'Aggiorna solo la copia');
    submit.click();
    const update = http.expectOne({ method: 'PUT', url: '/api/economic-stops/mine/copy' });
    expect(update.request.body).toMatchObject({ name: 'Aggiorna solo la copia', revision: 1 });
    update.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne('/api/economic-stops/open').flush([collaboration, destination]);
    http.expectOne('/api/economic-stops/mine').flush(proposals);
    harness.detectChanges();
  });

  it('copies a rejected free experience without resubmitting it or changing its details', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const free = { ...experience, pricingType: 'Free', price: 0, availability: [] };
    const source = { ...pendingExperience, status: 'rejected', stop: free };
    const destination = { ...collaboration, id: 'other-trip' };
    const refresh = () => {
      http.expectOne('/api/economic-stops/open').flush([destination]);
      http.expectOne('/api/economic-stops/mine').flush([source]);
      harness.detectChanges();
    };
    http.expectOne('/api/economic-stops/notifications').flush({
      caps: [],
      notifications: [],
      notificationsEnabled: true,
    });
    refresh();
    const page = harness.routeNativeElement!;
    const copy = page.querySelector<HTMLButtonElement>('button[aria-label="Copia Degustazione"]')!;
    copy.click();
    harness.detectChanges();
    const form = page.querySelector<HTMLElement>('#operator-compose')!;
    expect(form.querySelector<HTMLInputElement>('.pricing-options :checked')?.value).toBe('Free');
    expect(form.querySelector('#economic-price')).toBeNull();
    form.querySelector<HTMLButtonElement>('.operator-heading button')!.click();
    harness.detectChanges();
    expect(form.hidden).toBe(true);
    http.expectNone((req) => req.method === 'POST');
    copy.click();
    harness.detectChanges();
    const choose = (field: string, value: string) => {
      const select = form.querySelector<HTMLSelectElement>('#economic-' + field)!;
      select.value = value;
      select.dispatchEvent(new Event('change', { bubbles: true }));
      harness.detectChanges();
    };
    choose('itinerary', destination.id);
    http.expectOne('/api/itineraries/public/other-trip').flush(destination);
    harness.detectChanges();
    choose('segment', '1');
    form.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    const request = http.expectOne({
      method: 'POST',
      url: '/api/economic-stops/mine/experience/copy',
    });
    expect(request.request.body).toMatchObject({
      itineraryId: destination.id,
      pricingType: 'Free',
      price: 0,
      availability: [],
      durationMinutes: null,
    });
    request.flush({ id: 'copy', status: 'pending' }, { status: 201, statusText: 'Created' });
    refresh();
  });

  it('edits weekly availability and duration, rejecting overlapping ranges', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const availability = [{ day: 1, start: '09:00', end: '10:00' }];
    const proposal = {
      ...pendingExperience,
      stop: { ...experience, availability, durationMinutes: 60 },
    };
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([proposal]);
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.proposal-table')?.textContent).toContain('Lunedì: 09:00–10:00');
    page.querySelector<HTMLButtonElement>('button[aria-label="Modifica Degustazione"]')!.click();
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    const submit = page.querySelector<HTMLButtonElement>('#operator-compose button[type=submit]')!;
    expect(submit.disabled).toBe(true);
    expect(page.querySelector<HTMLInputElement>('#economic-duration')!.value).toBe('60');
    const add = Array.from(
      page.querySelectorAll<HTMLButtonElement>('#operator-compose button'),
    ).find((button) => button.textContent?.includes('Aggiungi fascia'))!;
    add.click();
    harness.detectChanges();
    const times = page.querySelectorAll<HTMLInputElement>('.availability-range input[type=time]');
    const setTime = (input: HTMLInputElement, value: string) => {
      input.value = value;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      harness.detectChanges();
    };
    setTime(times[2], '09:30');
    setTime(times[3], '11:00');
    expect(submit.disabled).toBe(true);
    expect(page.textContent).toContain('non possono sovrapporsi');
    setTime(times[2], '10:00');
    expect(submit.disabled).toBe(false);
    submit.click();
    const request = http.expectOne({
      method: 'PUT',
      url: '/api/economic-stops/mine/' + experience.id,
    });
    expect(request.request.body).toMatchObject({
      availability: [...availability, { day: 1, start: '10:00', end: '11:00' }],
      durationMinutes: 60,
      revision: 1,
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([proposal]);
  });

  it('previews the radius separately from saving it and selects the matching directed segment', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const api = '/api/economic-stops';
    const area = { latitude: 43.5, longitude: 13.5, radiusKm: 6 };
    http.expectOne(api + '/open').flush([collaboration]);
    http.expectOne(api + '/mine').flush([]);
    http
      .expectOne(api + '/notifications')
      .flush({ caps: ['00144'], notifications: [], notificationsEnabled: true, area });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '#operator-settings');
    expect(page.querySelector('.workspace-nav')?.textContent).not.toContain('Cerca itinerari');
    expect(page.querySelectorAll('[aria-controls="operator-settings"]')).toHaveLength(1);
    expect(dialog.querySelector('button[aria-label="Chiudi"] app-ui-icon')).not.toBeNull();
    page.querySelector<HTMLButtonElement>('.settings-trigger')!.click();
    harness.detectChanges();
    const radius = dialog.querySelector<HTMLInputElement>('#area-km')!;
    expect(radius.value).toBe('6');
    const search = () =>
      vi.waitFor(() => http.expectOne((req) => req.url === api + '/opportunities'));
    (await search()).flush([]);
    harness.detectChanges();
    expect(dialog.textContent).toContain('Nessun itinerario pertinente trovato');
    radius.value = '12.5';
    radius.dispatchEvent(new Event('input', { bubbles: true }));
    harness.detectChanges();
    const request = await search();
    expect(request.request.params.get('radiusKm')).toBe('12.5');
    expect(request.request.params.get('latitude')).toBe('43.5');
    const leg = {
      ...collaboration.segments[0],
      departureName: 'Rocca',
      arrivalName: 'Museo',
      departureLat: 43.49,
      departureLon: 13.45,
      arrivalLat: 43.53,
      arrivalLon: 13.56,
      distanceKm: 1,
    };
    request.flush([{ ...collaboration, segments: [leg] }]);
    harness.detectChanges();
    expect(dialog.querySelector('.matches')?.textContent).toContain(collaboration.title);
    const result = dialog.querySelector<HTMLButtonElement>('.segment')!;
    expect(result.textContent).toMatch(/Rocca\s*→\s*Museo/);
    http.expectNone(api + '/activity-area');
    dialog.querySelector<HTMLButtonElement>('.save-area')!.click();
    const save = http.expectOne({ method: 'PUT', url: api + '/activity-area' });
    expect(save.request.body).toEqual({ ...area, radiusKm: 12.5 });
    save.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(dialog.querySelector('.save-area')?.textContent).toContain('Zona salvata');
    dialog.querySelector<HTMLButtonElement>('.clear-area')!.click();
    http
      .expectOne({ method: 'DELETE', url: api + '/activity-area' })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(dialog.querySelector('.activity-caps')?.textContent).toContain('00144');
    result.click();
    http.expectOne(api + '/open').flush([collaboration]);
    http.expectOne(api + '/mine').flush([]);
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(dialog.open).toBe(false);
    expect(page.querySelector<HTMLSelectElement>('#economic-segment')!.value).toBe('1');
  });

  it('lets an operator revise an approved proposal, withdraw it and inspect its history', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const approved = { ...pendingExperience, status: 'approved', revision: 2 };
    const other = {
      ...pendingExperience,
      stop: { ...experience, id: 'other', name: 'Mostra' },
      updatedAt: '2026-01-02T10:00:00Z',
    };
    const mine = '/api/economic-stops/mine';
    const refresh = (data: (typeof pendingExperience)[]) => {
      http.expectOne('/api/economic-stops/open').flush([]);
      http.expectOne(mine).flush(data);
      harness.detectChanges();
    };
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    refresh([other, approved]);

    const page = harness.routeNativeElement!;
    const list = page.querySelector('main .proposal-table')!;
    const proposalTitles = () =>
      Array.from(list.querySelectorAll('tbody th > strong'), (title) => title.textContent?.trim());
    expect(proposalTitles()).toEqual(['Mostra', 'Degustazione']);
    const sortExperience = list.querySelector<HTMLButtonElement>('thead th button')!;
    sortExperience.click();
    harness.detectChanges();
    expect(proposalTitles()).toEqual(['Degustazione', 'Mostra']);
    expect(sortExperience.parentElement?.getAttribute('aria-sort')).toBe('ascending');
    sortExperience.click();
    harness.detectChanges();
    expect(proposalTitles()).toEqual(['Mostra', 'Degustazione']);
    expect(list.querySelector('button[aria-label="Modifica Mostra"]')).not.toBeNull();
    list.querySelector<HTMLButtonElement>('button[aria-label="Modifica Degustazione"]')!.click();
    http.expectOne('/api/itineraries/public/trip').flush({
      ...collaboration,
      acceptsEconomicStops: false,
      stops: [
        { id: 'before', name: 'Belvedere', latitude: 43.46, longitude: 13.41 },
        ...routeStops,
      ],
      segments: [
        { order: 1, departureStopId: 'before', arrivalStopId: 'a' },
        { ...collaboration.segments[0], order: 2 },
      ],
    });
    harness.detectChanges();

    expect(page.querySelector('#proposal-title')?.textContent).toContain('Modifica esperienza');
    expect(page.querySelector<HTMLInputElement>('#economic-name')?.value).toBe(experience.name);
    const segmentSelect = page.querySelector<HTMLSelectElement>('#economic-segment')!;
    expect(segmentSelect.value).toBe('2');
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.focusedSegment()).toMatchObject({ departureStopId: 'a', arrivalStopId: 'b' });
    const submit = page.querySelector<HTMLButtonElement>('main button[type=submit]')!;
    const longitude = page.querySelector<HTMLInputElement>('#economic-longitude')!;
    longitude.value = '181';
    longitude.dispatchEvent(new Event('input', { bubbles: true }));
    harness.detectChanges();
    expect(submit.disabled).toBe(true);
    longitude.value = '13.52';
    longitude.dispatchEvent(new Event('input', { bubbles: true }));
    segmentSelect.value = '1';
    segmentSelect.dispatchEvent(new Event('change', { bubbles: true }));
    harness.detectChanges();
    expect(submit.disabled).toBe(false);
    submit.click();

    const { id, ...fields } = experience;
    const updatedStop = {
      ...experience,
      longitude: 13.52,
      departureStopId: 'before',
      arrivalStopId: 'a',
    };
    const update = http.expectOne({ method: 'PUT', url: mine + '/' + id });
    expect(update.request.body).toEqual({
      ...fields,
      itineraryId: collaboration.id,
      longitude: updatedStop.longitude,
      departureStopId: updatedStop.departureStopId,
      arrivalStopId: updatedStop.arrivalStopId,
      revision: 2,
    });
    update.flush(null, { status: 204, statusText: 'No Content' });
    const updated = {
      ...pendingExperience,
      stop: updatedStop,
      departureName: 'Belvedere',
      arrivalName: 'Rocca',
      revision: 3,
      updatedAt: '2026-01-03T10:00:00Z',
    };
    refresh([updated, other]);
    expect(page.textContent).toContain('Modifica inviata e in attesa di approvazione.');
    page
      .querySelector<HTMLButtonElement>('.workspace-nav [aria-controls="operator-proposals"]')!
      .click();
    harness.detectChanges();

    const withdraw = list.querySelector<HTMLButtonElement>(
      'button[aria-label="Ritira Degustazione"]',
    )!;
    const dialog = dialogIn(page, '.withdrawal-dialog');
    const [cancel, confirm] = dialog.querySelectorAll('button');
    const deletion = { method: 'DELETE', url: mine + '/' + id };
    withdraw.click();
    expect(dialog.open).toBe(true);
    cancel.click();
    expect(dialog.open).toBe(false);
    http.expectNone(deletion);
    withdraw.click();
    confirm.click();
    http.expectOne(deletion).flush(null, { status: 204, statusText: 'No Content' });
    const withdrawn = { ...updated, status: 'withdrawn', updatedAt: '2026-01-04T10:00:00Z' };
    refresh([withdrawn, other]);
    expect(dialog.open).toBe(false);
    expect(list.querySelector('tr [data-status="withdrawn"]')?.textContent).toContain('Ritirata');
    expect(list.querySelector('button[aria-label="Ritira Degustazione"]')).toBeNull();

    const history = dialogIn(page, '.history-dialog');
    list.querySelector<HTMLButtonElement>('button[aria-label="Storico Degustazione"]')!.click();
    http.expectOne(mine + '/' + id + '/history').flush([withdrawn, updated, approved]);
    harness.detectChanges();
    expect(history.open).toBe(true);
    expect(
      Array.from(history.querySelectorAll('[data-status]'), (entry) =>
        entry.getAttribute('data-status'),
      ),
    ).toEqual(['withdrawn', 'pending', 'approved']);
    expect(history.textContent).toContain('Versione 2');
    expect(history.textContent).toContain('Rocca → Museo');
  });

  it('prefills and resubmits a rejected proposal while keeping the original available', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const original = {
      ...pendingExperience,
      status: 'rejected',
      rejectionReason: 'Aggiorna gli orari della visita',
    };
    const mine = '/api/economic-stops/mine';
    const refresh = (items: unknown[], open = true) => {
      http.expectOne('/api/economic-stops/open').flush(open ? [collaboration] : []);
      http.expectOne(mine).flush(items);
      harness.detectChanges();
    };
    http
      .expectOne('/api/economic-stops/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    refresh([original]);

    const page = harness.routeNativeElement!;
    const resubmit = () =>
      page.querySelector<HTMLButtonElement>('[aria-label="Riproponi Degustazione"]')!;
    expect(resubmit().disabled).toBe(false);
    resubmit().click();
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(page.querySelector('#proposal-title')?.textContent).toContain('Riproponi esperienza');
    expect(page.querySelector('form .review-message')?.textContent).toContain(
      original.rejectionReason,
    );
    expect(page.querySelector<HTMLInputElement>('#economic-name')?.value).toBe(experience.name);
    expect(page.querySelector<HTMLSelectElement>('#economic-segment')?.value).toBe('1');
    expect(page.querySelector<HTMLInputElement>('#economic-latitude')?.value).toBe(
      String(experience.latitude),
    );
    const description = page.querySelector<HTMLTextAreaElement>('#economic-description')!;
    expect(description.value).toBe(experience.description);
    description.value = 'Degustazione ogni sabato';
    description.dispatchEvent(new Event('input', { bubbles: true }));
    harness.detectChanges();

    const send = page.querySelector<HTMLButtonElement>('main button[type=submit]')!;
    expect(send.textContent).toContain('Reinvia proposta');
    send.click();
    const { id, ...fields } = experience;
    const request = http.expectOne({ method: 'POST', url: mine + '/' + id + '/resubmit' });
    expect(request.request.body).toEqual({
      ...fields,
      itineraryId: 'trip',
      description: description.value,
    });
    request.flush(
      { id: 'new-experience', status: 'pending' },
      { status: 201, statusText: 'Created' },
    );
    const child = {
      ...pendingExperience,
      resubmittedFromId: id,
      stop: { ...experience, id: 'new-experience', description: 'Degustazione ogni sabato' },
    };
    refresh([child, original]);
    expect(send.textContent).toContain('Invia modifica');
    page
      .querySelector<HTMLButtonElement>('.workspace-nav [aria-controls="operator-proposals"]')!
      .click();
    harness.detectChanges();
    expect(page.querySelector('main [data-status="pending"]')).not.toBeNull();
    expect(page.querySelector('main [data-status="rejected"]')).not.toBeNull();
    expect(resubmit().disabled).toBe(true);
    expect(page.textContent).toContain('Puoi riproporla quando il nuovo invio viene rifiutato.');

    const history = dialogIn(page, '.history-dialog');
    Array.from(page.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Storico della proposta originale')!
      .click();
    http.expectOne(mine + '/' + id + '/history').flush([original]);
    harness.detectChanges();
    expect(history.open).toBe(true);
    expect(history.textContent).toContain(original.rejectionReason);
    history.close();

    const refreshButton = Array.from(page.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Aggiorna',
    )!;
    refreshButton.click();
    refresh([{ ...child, status: 'rejected' }, original]);
    expect(resubmit().disabled).toBe(false);
    refreshButton.click();
    refresh([{ ...child, status: 'rejected' }, original], false);
    expect(resubmit().disabled).toBe(true);
    expect(page.textContent).toContain('L’itinerario non accetta più nuove proposte.');
  });

  it('shows opportunities and review outcomes in the operator inbox and opens the notified proposal', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const inboxApi = '/api/economic-stops/notifications';
    const inbox = {
      notificationsEnabled: true,
      caps: ['60121'],
      notifications: [
        {
          id: 'notice',
          itineraryId: collaboration.id,
          itineraryTitle: collaboration.title,
          matchingCaps: ['60121'],
          createdAt: '2026-01-01T10:00:00Z',
          read: false,
          open: true,
        },
        {
          id: 'rejection',
          itineraryId: collaboration.id,
          itineraryTitle: collaboration.title,
          matchingCaps: [],
          createdAt: '2026-01-02T10:00:00Z',
          read: false,
          open: true,
          proposalName: experience.name,
          proposalId: experience.id,
          outcome: 'rejected',
          departureName: 'Rocca',
          arrivalName: 'Museo',
          rejectionReason: 'L’esperienza è già disponibile nello stesso tratto.',
        },
        {
          id: 'approval',
          itineraryId: collaboration.id,
          itineraryTitle: collaboration.title,
          matchingCaps: [],
          createdAt: '2026-01-03T10:00:00Z',
          read: true,
          open: false,
          proposalName: 'Visita guidata',
          proposalId: 'approved-experience',
          outcome: 'approved',
          departureName: 'Museo',
          arrivalName: 'Belvedere',
        },
      ],
    };
    http.expectOne('/api/economic-stops/open').flush([]);
    http.expectOne('/api/economic-stops/mine').flush([]);
    http.expectOne(inboxApi).flush(inbox);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const bell = page.querySelector<HTMLButtonElement>(
      'header button[aria-controls="operator-inbox"]',
    )!;
    const brand = page.querySelector<HTMLAnchorElement>('header .workspace-brand');
    expect(brand?.querySelector('span')?.textContent).toBe('Area operatore economico');
    expect(brand?.getAttribute('href')).toBe('/home');
    const dialog = dialogIn(page, '#operator-inbox');
    expect(bell.getAttribute('aria-label')).toContain('2 da leggere');
    expect(dialog.open).toBe(false);
    bell.click();
    http.expectOne(inboxApi).flush(inbox);
    harness.detectChanges();
    expect(dialog.open).toBe(true);

    expect(dialog.querySelectorAll('.filters button')).toHaveLength(2);
    expect(page.querySelector('.navbar-links a')).toBeNull();
    const [all, unread] = dialog.querySelectorAll<HTMLButtonElement>('.filters button');
    unread.click();
    harness.detectChanges();
    expect(dialog.querySelectorAll('.notification-list li')).toHaveLength(2);
    dialog.close();
    const settings = dialogIn(page, '#operator-settings');
    page.querySelector<HTMLButtonElement>('.settings-trigger')!.click();
    harness.detectChanges();
    settings.querySelectorAll<HTMLButtonElement>('.modes button')[1].click();
    harness.detectChanges();
    expect(settings.open).toBe(true);
    expect(settings.querySelector<HTMLElement>('.panel')!.hidden).toBe(false);
    const cap = settings.querySelector<HTMLInputElement>('#activity-cap')!;
    const add = settings.querySelector<HTMLButtonElement>('button[type=submit]')!;
    const fillCap = (value: string) => {
      cap.value = value;
      cap.dispatchEvent(new Event('input', { bubbles: true }));
      harness.detectChanges();
    };
    fillCap('00000');
    expect(add.disabled).toBe(true);
    fillCap('60121');
    expect(add.disabled).toBe(true);
    fillCap('00144');
    expect(add.disabled).toBe(false);
    add.click();
    http
      .expectOne({ method: 'PUT', url: '/api/economic-stops/activity-caps/00144' })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(page.querySelector('.activity-caps')?.textContent).toContain('00144');
    expect(cap.value).toBe('');

    page.querySelector<HTMLButtonElement>('[aria-label="Rimuovi CAP 60121"]')!.click();
    http
      .expectOne({ method: 'DELETE', url: '/api/economic-stops/activity-caps/60121' })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(page.querySelector('.activity-caps')?.textContent).not.toContain('60121');
    const setting = settings.querySelector<HTMLButtonElement>('[role="switch"]')!;
    expect(setting.getAttribute('aria-checked')).toBe('true');
    setting.click();
    const save = http.expectOne({ method: 'PUT', url: inboxApi + '/settings' });
    expect(save.request.body).toEqual({ notificationsEnabled: false });
    save.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(setting.getAttribute('aria-checked')).toBe('false');
    settings.close();
    bell.click();
    http.expectOne(inboxApi).flush({ ...inbox, caps: ['00144'], notificationsEnabled: false });
    all.click();
    harness.detectChanges();
    const [notice, rejection, approval] = dialog.querySelectorAll('.notification-list li');
    expect(notice.textContent).toContain(collaboration.title);
    expect(notice.textContent).toContain('60121');
    notice.querySelector<HTMLButtonElement>('button.secondary')!.click();
    http
      .expectOne({ method: 'PUT', url: inboxApi + '/notice/read' })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(bell.querySelector('.notification-count')?.textContent).toBe('1');
    expect(notice.classList.contains('unread')).toBe(false);
    expect(rejection.textContent).toContain(experience.name);
    expect(rejection.textContent).toContain('Proposta rifiutata');
    expect(rejection.textContent).toMatch(/Rocca\s*→\s*Museo/);
    expect(rejection.textContent).toContain('L’esperienza è già disponibile nello stesso tratto.');
    expect(rejection.textContent).not.toContain('Proponi una tappa');
    Array.from(rejection.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Segna come letta')!
      .click();
    http
      .expectOne({ method: 'PUT', url: inboxApi + '/rejection/read' })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(bell.querySelector('.notification-count')).toBeNull();

    expect(approval.textContent).toContain('Proposta approvata');
    expect(approval.textContent).toContain(collaboration.title);
    expect(approval.textContent).toMatch(/Museo\s*→\s*Belvedere/);
    expect(approval.querySelector('.review-message')).toBeNull();
    expect(approval.textContent).not.toContain('Riproponi');
    const history = dialogIn(page, '.history-dialog');
    approval.querySelector<HTMLButtonElement>('button')!.click();
    expect(dialog.open).toBe(false);
    expect(history.open).toBe(true);
    http
      .expectOne('/api/economic-stops/mine/approved-experience/history')
      .flush([{ ...pendingExperience, status: 'approved' }]);
    harness.detectChanges();
    expect(history.textContent).toContain('Approvata');
    history.close();

    bell.click();
    http.expectOne(inboxApi).flush(inbox);
    harness.detectChanges();
    notice.querySelector<HTMLButtonElement>('button')!.click();
    expect(dialog.open).toBe(false);
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([]);
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(page.querySelector<HTMLSelectElement>('#economic-itinerary')?.value).toBe(
      collaboration.id,
    );
  });

  it('checks current participation before opening a prefilled resubmission from a rejection notice', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const inboxApi = '/api/economic-stops/notifications';
    const rejected = {
      ...pendingExperience,
      status: 'rejected',
      rejectionReason: 'Correggi gli orari',
    };
    const inbox = {
      caps: [],
      notificationsEnabled: true,
      notifications: [
        {
          id: 'notice-rejected',
          itineraryId: collaboration.id,
          itineraryTitle: collaboration.title,
          matchingCaps: [],
          createdAt: '2026-01-02T10:00:00Z',
          read: false,
          open: true,
          proposalId: experience.id,
          proposalName: experience.name,
          outcome: 'rejected',
          rejectionReason: rejected.rejectionReason,
          departureName: 'Rocca',
          arrivalName: 'Museo',
        },
      ],
    };
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([pendingExperience]);
    http.expectOne(inboxApi).flush(inbox);
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '#operator-inbox');
    page.querySelector<HTMLButtonElement>('.notification-trigger')!.click();
    http.expectOne(inboxApi).flush(inbox);
    harness.detectChanges();
    const resubmit = Array.from(dialog.querySelectorAll('button')).find(
      (button) => button.textContent?.trim() === 'Riproponi',
    )!;
    resubmit.click();
    http.expectOne('/api/economic-stops/open').flush([]);
    http.expectOne('/api/economic-stops/mine').flush([rejected]);
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    expect(dialog.querySelector('[role="alert"]')?.textContent).toContain(
      'L’itinerario non accetta più nuove proposte.',
    );
    http.expectNone('/api/itineraries/public/trip');

    resubmit.click();
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([rejected]);
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(dialog.open).toBe(false);
    expect(page.querySelector('#proposal-title')?.textContent).toContain('Riproponi esperienza');
    expect(page.querySelector<HTMLInputElement>('#economic-name')?.value).toBe(experience.name);
    expect(page.querySelector('form .review-message')?.textContent).toContain(
      rejected.rejectionReason,
    );
  });
});
