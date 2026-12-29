import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { RouteMap } from '../map/route-map';
import { configureAppTests, dialogIn, loginEditor } from '../testing/app-test';
import { experience, collaboration, pendingExperience } from '../testing/itinerary-fixtures';

describe('Editor workspace', () => {
  configureAppTests();

  it('cancels the detail request when switching routes or returning to the editor list', async () => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/first');
    const http = TestBed.inject(HttpTestingController);
    const first = http.expectOne('/api/itineraries/first');
    await harness.navigateByUrl('/editor/second');
    expect(first.cancelled).toBe(true);

    const second = http.expectOne('/api/itineraries/second');
    await harness.navigateByUrl('/editor/' + editor);
    expect(second.cancelled).toBe(true);
    http.expectOne('/api/itineraries/mine').flush([collaboration]);
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain(collaboration.title);
  });

  it('saves ranking on the chosen leg only and keeps the previous state on failure', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    const http = TestBed.inject(HttpTestingController);
    const page = harness.routeNativeElement!;
    http.expectOne('/api/itineraries/trip').flush({
      ...collaboration,
      stops: [...collaboration.stops, { ...collaboration.stops[0], id: 'c', name: 'Piazza' }],
      segments: [...collaboration.segments, { order: 2, departureStopId: 'b', arrivalStopId: 'c' }],
    });
    harness.detectChanges();
    const controls = page.querySelectorAll<HTMLButtonElement>('app-segment-rankings [role=switch]');
    expect(controls.length).toBe(2);
    const [first, second] = controls;
    expect(first.getAttribute('aria-checked')).toBe('false');
    expect(second.textContent).toContain('Museo');
    expect(second.textContent).toContain('Piazza');
    const endpoint = { method: 'PUT', url: '/api/itineraries/trip/segments/b/c/ranking' };
    second.click();
    harness.detectChanges();
    expect(first.disabled).toBe(true);
    expect(second.getAttribute('aria-checked')).toBe('false');
    const enable = http.expectOne(endpoint);
    expect(enable.request.body).toEqual({ enabled: true });
    enable.flush(null);
    harness.detectChanges();
    expect(first.getAttribute('aria-checked')).toBe('false');
    expect(second.getAttribute('aria-checked')).toBe('true');
    second.click();
    http.expectOne(endpoint).flush(null, { status: 404, statusText: 'Not Found' });
    harness.detectChanges();
    expect(page.querySelector('app-segment-rankings [role=alert]')?.textContent).toContain(
      'non disponibile',
    );
    expect(second.getAttribute('aria-checked')).toBe('true');
    second.click();
    const disable = http.expectOne(endpoint);
    expect(disable.request.body).toEqual({ enabled: false });
    disable.flush(null);
    harness.detectChanges();
    expect(second.getAttribute('aria-checked')).toBe('false');
    expect(page.querySelector('app-segment-rankings [role=alert]')).toBeNull();
  });

  it('moves a route between published and withdrawn groups only after confirmation', async () => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editor);
    const http = TestBed.inject(HttpTestingController);
    http
      .expectOne('/api/itineraries/mine')
      .flush([collaboration, { id: 'draft', title: 'Da completare', status: 'pending' }]);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '.publication-dialog');
    const [cancel, submit] = dialog.querySelectorAll('button');
    const action = (verb: string) =>
      page.querySelector<HTMLButtonElement>(`[aria-label="${verb} itinerario: Tra i borghi"]`)!;
    const withdraw = { method: 'PUT', url: '/api/itineraries/trip/withdraw' };
    const republish = { method: 'PUT', url: '/api/itineraries/trip/republish' };
    expect(page.querySelector('[aria-labelledby="drafts"]')!.textContent).not.toContain('Ritira');

    action('Ritira').click();
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    expect(dialog.textContent).toContain('Tra i borghi');
    expect(dialog.textContent).toContain('resteranno salvate');
    cancel.click();
    http.expectNone(withdraw);
    action('Ritira').click();
    submit.click();
    harness.detectChanges();
    expect(submit.disabled).toBe(true);
    expect(page.querySelector('[aria-labelledby="withdrawn"]')).toBeNull();
    http.expectOne(withdraw).flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(dialog.open).toBe(false);
    expect(page.querySelector('[aria-labelledby="published"]')).toBeNull();
    expect(page.querySelector('[aria-labelledby="withdrawn"]')?.textContent).toContain(
      'Tra i borghi',
    );

    action('Ripubblica').click();
    harness.detectChanges();
    expect(dialog.textContent).toContain('resterà chiusa');
    submit.click();
    const message = 'Per pubblicare servono almeno due tappe valide.';
    http.expectOne(republish).flush({ detail: message }, { status: 409, statusText: 'Conflict' });
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    expect(dialog.querySelector('[role=alert]')?.textContent).toContain(message);
    expect(page.querySelector('[aria-labelledby="published"]')).toBeNull();
    submit.click();
    http.expectOne(republish).flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(dialog.open).toBe(false);
    expect(page.querySelector('[aria-labelledby="withdrawn"]')).toBeNull();
    expect(page.querySelector('[aria-labelledby="published"]')?.textContent).toContain(
      'Tra i borghi',
    );
    expect(page.querySelector('.workspace-notice')?.textContent).toContain('resta chiusa');
    http.expectNone({ method: 'DELETE', url: '/api/itineraries/trip' });
  });

  it('preserves the editor preview, proposals and dated publication history across a withdrawal', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    const http = TestBed.inject(HttpTestingController);
    const endpoint = '/api/itineraries/trip';
    const proposal = { ...pendingExperience, status: 'approved' };
    const route = { ...collaboration, theme: 'Storico', proposals: [proposal] };
    http.expectOne(endpoint).flush(route);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '.publication-dialog');
    const decide = (action: string, label: string) => {
      Array.from(page.querySelectorAll('main button'))
        .find((b) => b.textContent?.trim() === label)!
        .dispatchEvent(new MouseEvent('click'));
      harness.detectChanges();
      dialog.querySelector<HTMLButtonElement>('.icon-button')!.click();
      http.expectOne({ method: 'PUT', url: endpoint + '/' + action }).flush(null, {
        status: 204,
        statusText: 'No Content',
      });
    };
    decide('withdraw', 'Ritira dalla pubblicazione');
    const decision = {
      previousStatus: 'confirmed',
      status: 'withdrawn',
      editorName: 'Paola Bianchi',
      decidedAt: '2026-02-14T10:35:12Z',
    };
    const closed = { ...route, acceptsEconomicStops: false };
    http.expectOne(endpoint).flush({
      ...closed,
      status: 'withdrawn',
      publicationHistory: [decision],
    });
    harness.detectChanges();
    expect(page.querySelector('.status-tag')?.textContent).toContain('Ritirato');
    expect(page.querySelector('.participation-status strong')?.textContent).toBe('Chiusa');
    expect(page.querySelector('.publication-history')?.textContent).toContain('Paola Bianchi');
    expect(page.querySelector('.publication-history time')?.getAttribute('datetime')).toBe(
      decision.decidedAt,
    );
    expect(page.querySelector('app-route-map')).toBeTruthy();
    expect(page.querySelector('app-proposal-review')?.textContent).toContain(experience.name);
    expect(page.querySelector('[aria-label^="Rimuovi tappa economica"]')).toBeNull();

    decide('republish', 'Ripubblica itinerario');
    http.expectOne(endpoint).flush({
      ...closed,
      publicationHistory: [
        { ...decision, previousStatus: 'withdrawn', status: 'confirmed' },
        decision,
      ],
    });
    harness.detectChanges();
    expect(page.querySelector('.publication-history')?.textContent).toContain('Ripubblicato');
    expect(page.querySelector('.publication-history li:nth-child(2)')?.textContent).toContain(
      'Ritirato',
    );
    expect(page.querySelector('.participation-status strong')?.textContent).toBe('Chiusa');
    expect(page.querySelector('[aria-label^="Rimuovi tappa economica"]')).toBeTruthy();
  });

  it('edits a withdrawn route without offering publication or participation', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip/modifica');
    const http = TestBed.inject(HttpTestingController);
    const endpoint = '/api/itineraries/trip';
    const route = {
      ...collaboration,
      description: 'Un viaggio',
      geographicArea: 'Marche',
      theme: 'Storico',
      status: 'withdrawn',
      acceptsEconomicStops: false,
    };
    http.expectOne(endpoint).flush(route);
    harness.detectChanges();
    http.expectOne('/api/stops').flush([]);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.participation input')).toBeNull();
    const title = page.querySelector<HTMLInputElement>('#title')!;
    title.value = 'Titolo corretto';
    title.dispatchEvent(new Event('input'));
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    const update = http.expectOne({ method: 'PUT', url: endpoint });
    expect(update.request.body).toMatchObject({
      title: 'Titolo corretto',
      expectedStatus: 'withdrawn',
      participation: { acceptsEconomicStops: false },
    });
    update.flush(null, { status: 204, statusText: 'No Content' });
    await harness.fixture.whenStable();
    http.expectOne(endpoint).flush({ ...route, title: 'Titolo corretto' });
    harness.detectChanges();
    expect(harness.routeNativeElement!.querySelector('.status-tag')?.textContent).toContain(
      'Ritirato',
    );
  });

  it('keeps notification settings out of the editor workspace', async () => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editor);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/mine').flush([]);
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('.editor-tabs')?.textContent).not.toContain(
      'Notifiche',
    );
  });

  it('previews the selected proposal and its current segment while keeping review actions available', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    const http = TestBed.inject(HttpTestingController);
    const obsolete = {
      ...pendingExperience,
      status: 'obsolete',
      stop: { ...experience, id: 'old', name: 'Mostra', arrivalStopId: 'removed' },
    };
    http
      .expectOne('/api/itineraries/trip')
      .flush({ ...collaboration, proposals: [pendingExperience, obsolete] });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.proposedStop()).toBeNull();
    const preview = (name: string) => {
      page.querySelector<HTMLButtonElement>(`[aria-label="Mostra sulla mappa: ${name}"]`)!.click();
      harness.detectChanges();
    };
    preview('Degustazione');
    expect(map.proposedStop()).toEqual(experience);
    expect(map.focusedSegment()).toEqual(collaboration.segments[0]);
    expect(map.allowPlacement()).toBe(false);
    preview('Mostra');
    expect(map.proposedStop()).toEqual(obsolete.stop);
    expect(map.focusedSegment()).toBeNull();
    preview('Mostra');
    expect(map.proposedStop()).toBeNull();
    const list = '/api/economic-stops/itinerary/trip';
    page.querySelector<HTMLButtonElement>('[aria-label="Approva Degustazione"]')!.click();
    const review = http.expectOne({ method: 'PUT', url: list + '/experience' });
    expect(review.request.body).toEqual({ approve: true, revision: pendingExperience.revision });
    review.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(page.querySelector('app-proposal-review')?.textContent).toContain('Approvata');
    expect(page.querySelector('.participation-status strong')?.textContent).toBe('Aperta');
    expect(page.querySelector('form.participation')).toBeNull();
  });

  it('requires a message to reject a proposal and keeps the reason in the review history', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/trip').flush({
      ...collaboration,
      proposals: [pendingExperience],
    });
    harness.detectChanges();

    const review = harness.routeNativeElement!.querySelector('app-proposal-review')!;
    const pending = review.querySelector('tr:has([data-status="pending"])')!;
    for (const detail of [
      pendingExperience.operatorName,
      experience.description,
      String(experience.latitude),
      String(experience.longitude),
      'Rocca',
      'Museo',
      '12,50',
    ]) {
      expect(pending.textContent).toContain(detail);
    }

    const dialog = dialogIn(review, '.rejection-dialog');
    review.querySelector<HTMLButtonElement>('[aria-label="Rifiuta Degustazione"]')!.click();
    harness.detectChanges();
    expect(dialog.open).toBe(true);

    const textarea = dialog.querySelector('textarea')!;
    const send = dialog.querySelector<HTMLButtonElement>('button[type=submit]')!;
    const request = { method: 'PUT', url: '/api/economic-stops/itinerary/trip/experience' };
    expect(send.disabled).toBe(true);
    textarea.value = '   ';
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
    harness.detectChanges();
    expect(send.disabled).toBe(true);
    http.expectNone(request);

    const reason = 'Nel tratto è già presente un’attività simile.';
    textarea.value = '  ' + reason + '  ';
    textarea.dispatchEvent(new Event('input', { bubbles: true }));
    harness.detectChanges();
    expect(send.disabled).toBe(false);
    send.click();
    const rejection = http.expectOne(request);
    expect(rejection.request.body).toEqual({
      approve: false,
      reason,
      revision: pendingExperience.revision,
    });
    rejection.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();

    expect(dialog.open).toBe(false);
    expect(review.querySelector('[data-status="pending"]')).toBeNull();
    expect(review.querySelector('tr:has([data-status="rejected"])')?.textContent).toContain(reason);
  });

  it('lets the editor remove one approved variant from a closed itinerary', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    const http = TestBed.inject(HttpTestingController);
    const approved = { ...pendingExperience, status: 'approved' };
    const other = { ...approved, stop: { ...experience, id: 'other', name: 'Visita guidata' } };
    http.expectOne('/api/itineraries/trip').flush({
      ...collaboration,
      acceptsEconomicStops: false,
      proposals: [approved, other],
    });
    harness.detectChanges();

    const review = harness.routeNativeElement!.querySelector('app-proposal-review')!;
    expect(review.querySelector('[aria-label^="Sposta"]')).toBeNull();
    const orderByExperience = review.querySelector<HTMLButtonElement>('thead th button')!;
    orderByExperience.click();
    orderByExperience.click();
    harness.detectChanges();
    expect(review.querySelector('tbody th button')?.textContent).toContain('Visita guidata');
    const button = review.querySelector<HTMLButtonElement>(
      '[aria-label="Rimuovi tappa economica Degustazione"]',
    )!;
    const dialog = dialogIn(review, '.removal-dialog');
    const [cancel, confirm] = dialog.querySelectorAll('button');
    const request = { method: 'DELETE', url: '/api/economic-stops/itinerary/trip/experience' };

    button.click();
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    expect(dialog.textContent).toContain('Degustazione');
    cancel.click();
    expect(dialog.open).toBe(false);
    http.expectNone(request);

    button.click();
    confirm.click();
    harness.detectChanges();
    expect(confirm.disabled).toBe(true);
    http.expectOne(request).flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();

    expect(dialog.open).toBe(false);
    expect(review.querySelector('tr:has([data-status="removed"])')?.textContent).toContain(
      'Rimossa dall’itinerario',
    );
    expect(button.isConnected).toBe(false);
    expect(review.querySelector('tr:has([data-status="approved"])')?.textContent).toContain(
      'Visita guidata',
    );
    http.expectNone('/api/itineraries/trip');
  });

  it('requires a valid selection for a draft with an unrecognized legacy theme', async () => {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/legacy');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/legacy').flush({
      id: 'legacy',
      title: 'Percorso nelle Marche',
      theme: 'Testo arbitrario',
      description: 'Visita ai musei',
      geographicArea: 'Marche',
      status: 'pending',
      stops: [
        { id: '1', name: 'Rocca' },
        { id: '2', name: 'Museo' },
      ],
      segments: [],
    });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.textContent).not.toContain('Testo arbitrario');
    expect(page.textContent).toContain('scegli un tema');
    const buttons = Array.from(page.querySelectorAll('button'));
    expect(buttons.find((b) => b.textContent?.trim() === 'Conferma itinerario')?.disabled).toBe(
      true,
    );
    buttons.find((b) => b.textContent?.trim() === 'Modifica itinerario')!.click();
    harness.detectChanges();
    http.expectOne('/api/stops').flush([]);
    harness.detectChanges();
    expect(page.querySelector<HTMLSelectElement>('#theme')?.value).toBe('');
    expect(page.textContent).not.toContain('Testo arbitrario');
  });

  it('shows the saved visit order and lets the editor confirm the proposal', async () => {
    await loginEditor();
    const itineraryId = '001dd95b-afde-41ec-b1db-701112bf34fa';
    const url = '/editor/' + itineraryId;
    const harness = await RouterTestingHarness.create(url);
    const http = TestBed.inject(HttpTestingController);
    const itinerary = {
      id: itineraryId,
      title: 'Percorso nelle Marche',
      theme: 'Artistico',
      description: 'Un itinerario tra musei.',
      geographicArea: 'Marche',
      stops: [
        { id: '2', name: 'Seconda nel catalogo', municipality: null },
        { id: '1', name: 'Prima nel catalogo', municipality: null },
      ],
      segments: [],
    };
    const endpoint = '/api/itineraries/' + itineraryId;
    http
      .expectOne(endpoint)
      .flush({ ...itinerary, status: 'pending', proposals: [pendingExperience] });
    harness.detectChanges();

    expect(TestBed.inject(Router).url).toBe(url);
    const stops = harness.routeNativeElement?.querySelectorAll('ol li');
    expect(Array.from(stops ?? [], (stop) => stop.textContent?.trim())).toEqual([
      'Seconda nel catalogo',
      'Prima nel catalogo',
    ]);
    const page = harness.routeNativeElement!;
    expect(page.textContent).toContain('Artistico');
    expect(page.textContent).toContain('In attesa di conferma');
    expect(page.querySelector('app-proposal-review')).toBeNull();
    const findButton = (label: string) =>
      Array.from(page.querySelectorAll('button')).find(
        (button) => button.textContent?.trim() === label,
      );
    findButton('Conferma itinerario')!.click();
    const duplicate =
      'Esiste già un itinerario pubblicato con le stesse tappe nello stesso ordine.';
    http
      .expectOne({ method: 'PUT', url: endpoint + '/confirm' })
      .flush({ detail: duplicate }, { status: 409, statusText: 'Conflict' });
    harness.detectChanges();
    expect(page.querySelector('[role=alert]')?.textContent).toContain(duplicate);
    expect(page.textContent).toContain('In attesa di conferma');
    http.expectNone(endpoint);

    findButton('Modifica itinerario')!.click();
    harness.detectChanges();
    http.expectOne('/api/stops').flush([]);
    const updatedTitle = 'Percorso nelle Marche in primavera';
    const title = page.querySelector<HTMLInputElement>('#title')!;
    title.value = updatedTitle;
    title.dispatchEvent(new Event('input', { bubbles: true }));
    harness.detectChanges();
    findButton('Salva modifiche')!.click();
    const update = http.expectOne({ method: 'PUT', url: endpoint });
    expect(update.request.body.title).toBe(updatedTitle);
    update.flush(null, { status: 204, statusText: 'No Content' });
    const revised = { ...itinerary, title: updatedTitle };
    http.expectOne(endpoint).flush({ ...revised, status: 'pending' });
    harness.detectChanges();
    expect(page.textContent).not.toContain(duplicate);

    findButton('Conferma itinerario')!.click();
    http.expectOne({ method: 'PUT', url: endpoint + '/confirm' }).flush(null, {
      status: 204,
      statusText: 'No Content',
    });
    http.expectOne(endpoint).flush({ ...revised, status: 'confirmed' });
    harness.detectChanges();

    expect(page.textContent).toContain('Confermato');
    expect(findButton('Conferma itinerario')).toBeUndefined();
    expect(findButton('Modifica itinerario')).toBeUndefined();
    expect(page.querySelector('.participation-status strong')?.textContent).toBe('Chiusa');
    expect(page.querySelector('input[type=checkbox]')).toBeNull();
    expect(page.querySelector('app-proposal-review')).toBeNull();
  });

  it('confirms deletion from the itinerary list and allows retrying after an error', async () => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editor);
    const http = TestBed.inject(HttpTestingController);
    const draft = { id: 'draft', title: 'Tra i borghi', status: 'pending' };
    const published = { id: 'published', title: 'Lungo la costa', status: 'confirmed' };
    http.expectOne('/api/itineraries/mine').flush([draft, published]);
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page);
    const remove = page.querySelector<HTMLButtonElement>(
      '[aria-label="Elimina itinerario: Lungo la costa"]',
    )!;
    const cancel = dialog.querySelectorAll('button')[0];
    const confirm = dialog.querySelectorAll('button')[1];
    const request = { method: 'DELETE', url: '/api/itineraries/published' };
    expect(page.querySelector('[aria-labelledby="drafts"]')?.textContent).toContain(draft.title);
    expect(page.querySelector('[aria-labelledby="published"]')?.textContent).toContain(
      published.title,
    );

    remove.click();
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    expect(dialog.textContent).toContain('Sarà rimosso anche dal catalogo pubblico.');
    http.expectNone(request);
    cancel.click();
    harness.detectChanges();
    expect(dialog.open).toBe(false);
    http.expectNone(request);

    remove.click();
    harness.detectChanges();
    confirm.click();
    harness.detectChanges();
    expect(confirm.disabled).toBe(true);
    http
      .expectOne(request)
      .flush({ detail: 'Itinerario in uso.' }, { status: 409, statusText: 'Conflict' });
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    expect(dialog.querySelector('[role="alert"]')?.textContent).toContain('Itinerario in uso.');

    confirm.click();
    http.expectOne(request).flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(dialog.open).toBe(false);
    expect(page.querySelector('[aria-labelledby="published"]')).toBeNull();
    expect(page.querySelector('[aria-labelledby="drafts"]')?.textContent).toContain(draft.title);
    expect(page.querySelector('.deletion-notice')?.textContent).toContain(
      '«Lungo la costa» eliminato.',
    );
  });

  it('returns to the editor list after deleting a draft from its detail', async () => {
    const editor = await loginEditor();
    const draft = { id: 'draft', title: 'Tra i borghi', status: 'pending', stops: [] };
    const harness = await RouterTestingHarness.create('/editor/' + draft.id);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/' + draft.id).flush(draft);
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page);
    page.querySelector<HTMLButtonElement>('.detail-footer button')!.click();
    harness.detectChanges();
    expect(dialog.open).toBe(true);
    dialog.querySelector<HTMLButtonElement>('button.danger')!.click();
    http
      .expectOne({ method: 'DELETE', url: '/api/itineraries/' + draft.id })
      .flush(null, { status: 204, statusText: 'No Content' });
    await harness.fixture.whenStable();
    http.expectOne('/api/itineraries/mine').flush([]);
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/editor/' + editor);
    expect(page.querySelector('.deletion-notice')?.textContent).toContain(
      '«Tra i borghi» eliminato.',
    );
    expect(page.textContent).toContain('Non hai ancora itinerari.');
  });
});
