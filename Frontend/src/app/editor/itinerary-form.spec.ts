import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { itineraryThemes } from '../api/itinerary-theme';
import { RouteMap } from '../map/route-map';
import { configureAppTests, loginEditor } from '../testing/app-test';
import { experience, pendingExperience } from '../testing/itinerary-fixtures';

const stopMetadata = {
  cap: '00144',
  price: 8.5,
  municipality: 'Roma',
  province: 'RM',
  sourceUrl: 'https://example.com/tappa',
  coverImageUrl: 'https://example.com/cover.jpg',
};

function selectTheme(page: HTMLElement, value: string): void {
  const select = page.querySelector<HTMLSelectElement>('select#theme')!;
  select.value = value;
  select.dispatchEvent(new Event('change', { bubbles: true }));
}

function fillStopMetadata(fill: (id: string, value: string) => void): void {
  fill('stop-cap', stopMetadata.cap);
  fill('stop-price', String(stopMetadata.price));
  fill('stop-municipality', stopMetadata.municipality);
  fill('stop-province', stopMetadata.province);
  fill('stop-source-url', stopMetadata.sourceUrl);
  fill('stop-cover-image-url', stopMetadata.coverImageUrl);
}

describe('Itinerary and stop forms', () => {
  configureAppTests();

  it('updates itinerary details and previews a manually geolocated stop before saving', async () => {
    await loginEditor();
    const id = '001dd95b-afde-41ec-b1db-701112bf34fa';
    const endpoint = '/api/itineraries/' + id;
    const harness = await RouterTestingHarness.create('/editor/' + id);
    const http = TestBed.inject(HttpTestingController);
    const draft = {
      id,
      title: 'Titolo iniziale',
      theme: 'Storico',
      description: 'Descrizione iniziale',
      geographicArea: 'Marche',
      status: 'pending',
      stops: [],
    };
    http.expectOne(endpoint).flush(draft);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const click = (label: string) => {
      const button = Array.from(page.querySelectorAll('button')).find(
        (element) => (element.getAttribute('aria-label') ?? element.textContent?.trim()) === label,
      );
      expect(button).toBeDefined();
      button!.click();
      harness.detectChanges();
    };
    const setField = (id: string, value: string) => {
      const field = page.querySelector<HTMLInputElement>('#' + id)!;
      field.value = value;
      field.dispatchEvent(new Event('input', { bubbles: true }));
      field.dispatchEvent(new Event('blur'));
      harness.detectChanges();
    };
    click('Modifica itinerario');
    const catalogStop = {
      id: '1',
      name: 'Rocca',
      municipality: 'Gradara',
      canAddToItinerary: true,
    };
    http.expectOne('/api/stops').flush([catalogStop]);
    harness.detectChanges();
    expect(page.querySelector<HTMLInputElement>('#title')?.value).toBe(draft.title);
    const themes = page.querySelector<HTMLSelectElement>('select#theme')!;
    expect(themes.value).toBe('Storico');
    expect(Array.from(themes.options, (option) => option.value)).toEqual(['', ...itineraryThemes]);
    selectTheme(page, 'Termale e benessere');
    setField('title', 'Titolo aggiornato');
    setField('description', 'Descrizione aggiornata');
    click('Nuova tappa');
    setField('stop-name', 'Belvedere');
    setField('stop-description', 'Vista panoramica');
    setField('stop-latitude', '91');
    setField('stop-longitude', '13.5');
    fillStopMetadata(setField);
    click('Applica tappa');
    expect(page.textContent).toContain('Inserisci un valore da −90 a 90.');
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.stops().length).toBe(0);
    setField('stop-latitude', '-90');
    setField('stop-longitude', '181');
    click('Applica tappa');
    expect(page.textContent).toContain('Inserisci un valore da −180 a 180.');
    setField('stop-longitude', '180');
    click('Applica tappa');
    const details = {
      name: 'Belvedere',
      description: 'Vista panoramica',
      latitude: -90,
      longitude: 180,
      ...stopMetadata,
    };
    expect(map.stops()[0]).toMatchObject(details);
    const pin = page.querySelector<HTMLElement>('.route-map__marker')!;
    pin.focus();
    harness.detectChanges();
    const preview = page.querySelector('.map-stop-preview')!;
    expect(preview.textContent).toContain(details.name);
    expect(preview.querySelector('img')?.src).toBe(details.coverImageUrl);
    pin.blur();
    harness.detectChanges();
    expect(page.querySelector('.map-stop-preview')).toBeNull();
    click('Salva modifiche');
    http.expectNone({ method: 'PUT', url: endpoint });
    click('Aggiungi tappa: Rocca');
    page.querySelector<HTMLInputElement>('.participation input[type=checkbox]')!.click();
    harness.detectChanges();
    expect(page.querySelector('#average-price')).toBeNull();
    click('Salva modifiche');
    const update = http.expectOne({ method: 'PUT', url: endpoint });
    expect(update.request.body).toEqual({
      title: 'Titolo aggiornato',
      theme: 'Termale e benessere',
      description: 'Descrizione aggiornata',
      geographicArea: 'Marche',
      stops: [{ stopId: undefined, details }, { stopId: catalogStop.id }],
      participation: { acceptsEconomicStops: true },
    });
    update.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(endpoint).flush({
      ...draft,
      theme: 'Termale e benessere',
      title: 'Titolo aggiornato',
      description: 'Descrizione aggiornata',
      stops: [{ id: '2', ...details }, catalogStop],
      acceptsEconomicStops: true,
    });
    harness.detectChanges();
    expect(page.querySelector('h1')?.textContent).toContain('Titolo aggiornato');
    expect(page.textContent).toContain('Belvedere');

    click('Modifica itinerario');
    http.expectOne('/api/stops').flush([]);
    harness.detectChanges();
    const participation = page.querySelector<HTMLInputElement>(
      '.participation input[type=checkbox]',
    )!;
    expect(participation.checked).toBe(true);
    participation.click();
    harness.detectChanges();
    click('Modifica tappa: Belvedere');
    expect(page.querySelector<HTMLInputElement>('#stop-cap')?.value).toBe('00144');
    expect(page.querySelector<HTMLInputElement>('#stop-source-url')?.value).toBe(
      stopMetadata.sourceUrl,
    );
    expect(page.querySelector<HTMLInputElement>('#stop-cover-image-url')?.value).toBe(
      stopMetadata.coverImageUrl,
    );
    setField('stop-price', '0');
    click('Applica tappa');
    click('Salva modifiche');
    const priceUpdate = http.expectOne({ method: 'PUT', url: endpoint });
    expect(priceUpdate.request.body.participation).toEqual({
      acceptsEconomicStops: false,
    });
    expect(priceUpdate.request.body.stops).toEqual([
      { stopId: '2', details: { ...details, price: 0 } },
      { stopId: catalogStop.id },
    ]);
    priceUpdate.flush(null, { status: 204, statusText: 'No Content' });
    http
      .expectOne(endpoint)
      .flush({ ...draft, stops: [{ id: '3', ...details, price: 0 }, catalogStop] });
  });

  it('creates a catalog stop from its own tab and accepts a manual stop in a new itinerary', async () => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editor);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/mine').flush([]);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const button = (label: string) =>
      Array.from(page.querySelectorAll('button')).find(
        (element) => element.textContent?.trim() === label,
      );
    const click = (label: string) => {
      button(label)!.click();
      harness.detectChanges();
    };
    const fill = (id: string, value: string) => {
      const field = page.querySelector<HTMLInputElement>('#' + id)!;
      field.value = value;
      field.dispatchEvent(new Event('input', { bubbles: true }));
      field.dispatchEvent(new Event('blur'));
      harness.detectChanges();
    };
    const fillStop = (name: string) => {
      fill('stop-name', name);
      fill('stop-description', 'Panorama');
      fill('stop-latitude', '43.5');
      fill('stop-longitude', '13.5');
      fillStopMetadata(fill);
    };
    click('Inserisci tappa');
    expect(button('Salva tappa')?.disabled).toBe(true);
    fill('stop-name', '');
    http.expectNone('/api/stops');
    expect(page.textContent).toContain('Inserisci il nome della tappa');
    fillStop('Tappa di catalogo');
    fill('stop-cover-image-url', '');
    expect(button('Salva tappa')?.disabled).toBe(false);
    fill('stop-cap', '00000');
    fill('stop-price', '-1');
    fill('stop-source-url', 'ftp://example.com/tappa');
    expect(button('Salva tappa')?.disabled).toBe(true);
    http.expectNone('/api/stops');
    expect(page.textContent).toContain('Inserisci un CAP di cinque cifre.');
    expect(page.textContent).toContain('Inserisci un prezzo non negativo');
    expect(page.textContent).toContain('Inserisci un URL completo');
    fillStopMetadata(fill);
    for (const [field, invalid, valid] of [
      ['stop-description', '', 'Panorama'],
      ['stop-cover-image-url', 'javascript:alert(1)', stopMetadata.coverImageUrl],
      ['stop-latitude', '-91', '43.5'],
      ['stop-longitude', '181', '13.5'],
    ]) {
      fill(field, invalid);
      expect(button('Salva tappa')?.disabled).toBe(true);
      click('Salva tappa');
      http.expectNone('/api/stops');
      fill(field, valid);
      expect(button('Salva tappa')?.disabled).toBe(false);
    }
    const details = {
      name: 'Tappa di catalogo',
      description: 'Panorama',
      latitude: 43.5,
      longitude: 13.5,
      ...stopMetadata,
    };
    const catalogStop = { ...details, id: 'catalog', canAddToItinerary: true };
    click('Salva tappa');
    const save = http.expectOne({ method: 'POST', url: '/api/stops' });
    expect(save.request.body).toEqual(details);
    save.flush(catalogStop, { status: 201, statusText: 'Created' });
    harness.detectChanges();
    expect(page.textContent).toContain('disponibile nel catalogo');

    click('Inserisci itinerario');
    http.expectOne('/api/stops').flush([catalogStop]);
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('.catalog-preview')!.click();
    harness.detectChanges();
    page.querySelector<HTMLElement>('.route-map__marker--catalog')!.focus();
    harness.detectChanges();
    expect(page.querySelector('.map-stop-preview img')?.getAttribute('src')).toBe(
      details.coverImageUrl,
    );
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    harness.detectChanges();
    expect(page.querySelector('.map-stop-preview')).toBeNull();
    for (const key of ['title', 'description', 'geographicArea']) fill(key, 'Test');
    expect(page.querySelector('input#theme')).toBeNull();
    expect(page.querySelector<HTMLSelectElement>('select#theme')?.value).toBe('');
    click('Nuova tappa');
    fillStop('Tappa del percorso');
    click('Applica tappa');
    click('Proponi itinerario');
    http.expectNone({ method: 'POST', url: '/api/itineraries' });
    click('Aggiungi');
    page.querySelector<HTMLInputElement>('.participation input[type=checkbox]')!.click();
    harness.detectChanges();
    expect(page.querySelector('#average-price')).toBeNull();
    click('Proponi itinerario');
    http.expectNone({ method: 'POST', url: '/api/itineraries' });
    expect(page.querySelector('#theme-error')?.textContent).toContain('Campo obbligatorio');
    selectTheme(page, 'Scientifico');
    click('Proponi itinerario');
    const create = http.expectOne({ method: 'POST', url: '/api/itineraries' });
    expect(create.request.body.theme).toBe('Scientifico');
    expect(create.request.body.participation).toEqual({
      acceptsEconomicStops: true,
    });
    expect(create.request.body.stops).toEqual([
      { stopId: undefined, details: { ...details, name: 'Tappa del percorso' } },
      { stopId: catalogStop.id },
    ]);
    create.flush({ id: 'new', status: 'pending' }, { status: 201, statusText: 'Created' });
    await harness.fixture.whenStable();
    http.expectOne('/api/itineraries/new').flush({
      id: 'new',
      title: 'Test',
      theme: 'Scientifico',
      status: 'pending',
      stops: [{ id: 'private', ...details }, catalogStop],
    });
    harness.detectChanges();
    expect(
      Array.from(page.querySelectorAll('button')).find(
        (button) => button.textContent?.trim() === 'Conferma itinerario',
      )?.disabled,
    ).toBe(false);
  });

  // US21 uses the same editable form for copies of draft and published routes.
  it.each(['pending', 'confirmed'])(
    'prefills and saves an independent copy of a %s route',
    async (status) => {
      const editor = await loginEditor();
      const harness = await RouterTestingHarness.create('/editor/' + editor);
      const http = TestBed.inject(HttpTestingController);
      const summary = { id: 'source', title: 'Tra i borghi', status };
      const fields = {
        theme: 'Storico',
        description: 'Visita ai borghi',
        geographicArea: 'Marche',
      };
      const stops = [
        { id: 'b', name: 'Rocca', description: 'Tappa alta', latitude: 43.5, longitude: 13.5 },
        { id: 'a', name: 'Museo', description: 'Tappa culturale', latitude: 43.6, longitude: 13.6 },
      ];
      http
        .expectOne('/api/itineraries/mine')
        .flush([
          summary,
          { id: 'previous-copy', title: summary.title + ' (copia)', status: 'pending' },
        ]);
      harness.detectChanges();

      const page = harness.routeNativeElement!;
      const button = (label: string) =>
        [...page.querySelectorAll('button')].find(
          (node) => (node.getAttribute('aria-label') ?? node.textContent?.trim()) === label,
        )!;
      button('Inserisci itinerario').click();
      harness.detectChanges();
      http.expectOne('/api/stops').flush([]);
      const select = page.querySelector<HTMLSelectElement>('#draft-source')!;
      const group = select.querySelector<HTMLOptGroupElement>(
        `optgroup:has(option[value="${summary.id}"])`,
      );
      expect(group?.label).toBe(status === 'pending' ? 'Bozze' : 'Pubblicati');
      select.value = summary.id;
      select.dispatchEvent(new Event('change'));
      harness.detectChanges();
      expect(button('Proponi itinerario').disabled).toBe(true);

      http.expectOne('/api/itineraries/source').flush({
        ...summary,
        ...fields,
        stops,
        segments: [],
        acceptsEconomicStops: true,
        proposals: [experience],
        variants: [experience],
      });
      harness.detectChanges();
      const field = (id: string) =>
        page.querySelector<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>('#' + id)!;
      expect(field('title').value).toBe(summary.title);
      for (const [id, value] of Object.entries(fields)) expect(field(id).value).toBe(value);
      const map = harness.routeDebugElement!.query(By.directive(RouteMap))
        .componentInstance as RouteMap;
      expect(map.stops().map(({ id }) => id)).toEqual(['b', 'a']);
      expect(page.querySelector('.participation input')).toBeNull();
      expect(page.querySelector('.participation')?.textContent).toContain('chiusa');
      http.expectNone({ method: 'POST', url: '/api/itineraries' });

      button('Proponi itinerario').click();
      const unchangedCopy = http.expectOne({ method: 'POST', url: '/api/itineraries' });
      expect(unchangedCopy.request.body.title).toBe(summary.title);
      expect(unchangedCopy.request.body.stops).toEqual([{ stopId: 'b' }, { stopId: 'a' }]);
      const duplicate =
        'Esiste già un itinerario con lo stesso titolo e le stesse tappe nello stesso ordine.';
      unchangedCopy.flush({ detail: duplicate }, { status: 409, statusText: 'Conflict' });
      harness.detectChanges();
      expect(page.querySelector('[role=alert]')?.textContent).toContain(duplicate);

      field('title').value = 'Borghi in primavera';
      field('title').dispatchEvent(new Event('input'));
      button('Sposta prima: Museo').click();
      harness.detectChanges();
      button('Proponi itinerario').click();

      const create = http.expectOne({ method: 'POST', url: '/api/itineraries' });
      expect(create.request.body).toEqual({
        ...fields,
        title: 'Borghi in primavera',
        sourceItineraryId: summary.id,
        stops: [{ stopId: 'a' }, { stopId: 'b' }],
        participation: { acceptsEconomicStops: false },
      });
      const copied = { id: 'new-draft', title: 'Borghi in primavera', status: 'pending' };
      create.flush(copied, { status: 201, statusText: 'Created' });
      await harness.fixture.whenStable();
      http.expectOne('/api/itineraries/new-draft').flush({
        ...copied,
        ...fields,
        stops: [...stops].reverse(),
        segments: [],
        acceptsEconomicStops: false,
      });
      harness.detectChanges();
      expect(TestBed.inject(Router).url).toBe('/editor/new-draft');
    },
  );

  it('keeps the form from falling back to ordinary creation when a copy source is unavailable', async () => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editor);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/mine').flush([
      { id: 'stale', title: 'Vecchia selezione', status: 'pending' },
      { id: 'source', title: 'Itinerario rimosso', status: 'confirmed' },
    ]);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    [...page.querySelectorAll('button')]
      .find((node) => node.textContent?.trim() === 'Inserisci itinerario')!
      .click();
    harness.detectChanges();
    http.expectOne('/api/stops').flush([]);
    const select = page.querySelector<HTMLSelectElement>('#draft-source')!;
    const choose = (id: string) => {
      select.value = id;
      select.dispatchEvent(new Event('change'));
      harness.detectChanges();
      return http.expectOne('/api/itineraries/' + id);
    };
    const stale = choose('stale');
    choose('source').flush(null, { status: 404, statusText: 'Not Found' });
    stale.flush({ title: 'Vecchia selezione', stops: [{ id: 'a' }, { id: 'b' }] });
    harness.detectChanges();

    expect(page.textContent).toContain(
      'L’itinerario originale non esiste più o non è accessibile.',
    );
    expect(page.querySelector<HTMLInputElement>('#title')?.value).toBe('');
    const submit = page.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(submit.disabled).toBe(true);
    submit.click();
    http.expectNone({ method: 'POST', url: '/api/itineraries' });
    select.value = '';
    select.dispatchEvent(new Event('change'));
    harness.detectChanges();
    expect(page.querySelector('.participation input[type=checkbox]')).not.toBeNull();
  });

  it.each([
    { change: 'reorder', expectedIds: ['b', 'a'] },
    { change: 'extend', expectedIds: ['a', 'c', 'b'] },
    { change: 'remove', expectedIds: ['a', 'b'] },
    { change: 'participation', expectedIds: ['a', 'b'] },
    { change: 'opening participation', expectedIds: ['a', 'b'] },
    { change: 'details', expectedIds: ['a', 'b'] },
  ])('saves a published itinerary after changing $change', async ({ change, expectedIds }) => {
    const editorId = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editorId);
    const http = TestBed.inject(HttpTestingController);
    const summary = { id: 'published', title: 'Tra i borghi', status: 'confirmed' };
    const drafts = [summary, { id: 'draft', title: 'Bozza precedente', status: 'pending' }];
    http.expectOne('/api/itineraries/mine').flush(drafts);
    harness.detectChanges();

    const button = (label: string) =>
      [...harness.routeNativeElement!.querySelectorAll('button')].find(
        (element) => (element.getAttribute('aria-label') ?? element.textContent?.trim()) === label,
      );
    const click = (label: string) => {
      button(label)!.click();
      harness.detectChanges();
    };
    expect(
      harness
        .routeNativeElement!.querySelector('.itinerary-title[href="/editor/published"]')
        ?.textContent?.trim(),
    ).toBe(summary.title);
    expect(button('Modifica itinerario')).toBeUndefined();
    expect(button('Modifica itinerario: Bozza precedente')).toBeDefined();
    click('Modifica itinerario: Tra i borghi');
    await harness.fixture.whenStable();
    expect(TestBed.inject(Router).url).toBe('/editor/published/modifica');

    const originalStops = [
      { id: 'a', name: 'Rocca', municipality: 'Gradara', canAddToItinerary: true },
      { id: 'b', name: 'Museo', municipality: 'Urbino', canAddToItinerary: true },
    ];
    const extraStop = { id: 'c', name: 'Belvedere', canAddToItinerary: true };
    const endpoint = '/api/itineraries/' + summary.id;
    const itinerary = {
      ...summary,
      theme: 'Storico',
      description: 'Un percorso storico',
      geographicArea: 'Marche',
      stops: change === 'remove' ? [...originalStops, extraStop] : originalStops,
      acceptsEconomicStops: change !== 'opening participation',
      proposals: [{ ...pendingExperience, itineraryId: summary.id, status: 'approved' }],
    };
    http.expectOne(endpoint).flush(itinerary);
    harness.detectChanges();
    http.expectOne('/api/stops').flush([...originalStops, extraStop]);
    harness.detectChanges();
    expect(button('Salva modifiche')?.disabled).toBe(true);
    expect(button('Modifica tappa: Rocca')).toBeUndefined();

    if (change === 'reorder') {
      click('Sposta prima: Museo');
    } else if (change === 'extend') {
      expect(button('Aggiungi tappa: Rocca')).toBeUndefined();
      click('Aggiungi tappa: Belvedere');
      click('Sposta prima: Belvedere');
    } else if (change === 'remove') {
      click('Rimuovi: Belvedere');
      expect(button('Proponi modifica')?.disabled).toBe(false);
      click('Rimuovi: Museo');
      expect(button('Proponi modifica')?.disabled).toBe(true);
      expect(harness.routeNativeElement!.textContent).toContain(
        'Servono almeno due tappe fisse distinte per salvare.',
      );
      click('Proponi modifica');
      http.expectNone({ method: 'PUT', url: endpoint + '/revision' });
      click('Aggiungi tappa: Museo');
    } else if (change === 'participation' || change === 'opening participation') {
      harness
        .routeNativeElement!.querySelector<HTMLInputElement>('.participation input[type=checkbox]')!
        .click();
      harness.detectChanges();
    }
    const fields = {
      title: 'Tra borghi e musei',
      theme: 'Artistico',
      description: 'Un nuovo percorso',
      geographicArea: 'Umbria',
    };
    if (change === 'details') {
      const fill = (id: string, value: string) => {
        const field = harness.routeNativeElement!.querySelector<HTMLInputElement>('#' + id)!;
        field.value = value;
        field.dispatchEvent(new Event('input', { bubbles: true }));
        harness.detectChanges();
      };
      expect(harness.routeNativeElement!.querySelector<HTMLInputElement>('#title')?.value).toBe(
        summary.title,
      );
      fill('title', ' ');
      click('Proponi modifica');
      http.expectNone({ method: 'PUT', url: endpoint + '/revision' });
      Object.entries(fields).forEach(([key, value]) => {
        if (key === 'theme') selectTheme(harness.routeNativeElement!, value);
        else fill(key, value);
      });
    }
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.stops().map(({ id }) => id)).toEqual(expectedIds);
    const participationOnly = change === 'participation' || change === 'opening participation';
    const acceptsEconomicStops = change !== 'participation';
    click(participationOnly ? 'Salva modifiche' : 'Proponi modifica');
    const revision = http.expectOne({ method: 'PUT', url: endpoint + '/revision' });
    expect(revision.request.body).toEqual({
      stops: expectedIds.map((stopId) => ({ stopId })),
      participation: {
        acceptsEconomicStops,
      },
      ...(change === 'details' ? { fields } : {}),
    });
    revision.flush(null, { status: 204, statusText: 'No Content' });
    await harness.fixture.whenStable();
    http.expectOne(endpoint).flush({
      ...itinerary,
      ...(change === 'details' ? fields : {}),
      status: participationOnly ? 'confirmed' : 'pending',
      acceptsEconomicStops,
      stops: expectedIds.map((id) => [...originalStops, extraStop].find((stop) => stop.id === id)),
    });
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/editor/published');
    const review = harness.routeNativeElement!.querySelector('app-proposal-review');
    if (participationOnly) {
      expect(review?.textContent).toContain('Approvata');
      expect(
        harness.routeNativeElement!.querySelector('.participation-status strong')?.textContent,
      ).toBe(acceptsEconomicStops ? 'Aperta' : 'Chiusa');
      expect(button('Conferma itinerario')).toBeUndefined();
    } else {
      expect(review).toBeNull();
      expect(harness.routeNativeElement!.textContent).toContain('In attesa di conferma');
      expect(button('Conferma itinerario')?.disabled).toBe(false);
      if (change === 'details')
        expect(harness.routeNativeElement!.querySelector('h1')?.textContent?.trim()).toBe(
          fields.title,
        );
    }
  });

  it.each([
    { scenario: 'without stops', expectedIds: [] },
    { scenario: 'with one stop', expectedIds: ['1'] },
    { scenario: 'with reordered stops', expectedIds: ['3', '1'] },
  ])('requires at least two stops before saving a draft $scenario', async ({ expectedIds }) => {
    const editorId = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editorId);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/mine').flush([]);
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    const click = (label: string) => {
      const button = Array.from(page.querySelectorAll('button')).find(
        (element) => (element.getAttribute('aria-label') ?? element.textContent?.trim()) === label,
      );
      expect(button).toBeDefined();
      button!.click();
      harness.detectChanges();
    };

    click('Inserisci itinerario');
    const catalog = [
      { id: '1', name: 'Museo', municipality: 'Ancona', cap: '60121', canAddToItinerary: true },
      { id: '2', name: 'Abbazia', municipality: 'Fiastra', canAddToItinerary: true },
      { id: '3', name: 'Rocca', municipality: 'Urbino', canAddToItinerary: true },
    ];
    http.expectOne({ method: 'GET', url: '/api/stops' }).flush([
      ...catalog,
      {
        id: '4',
        name: 'Parco',
        municipality: null,
        description: 'Proposta in attesa',
        latitude: 43.5,
        longitude: 13.5,
        canAddToItinerary: false,
      },
    ]);
    harness.detectChanges();

    selectTheme(page, 'Archeologico');
    for (const id of ['title', 'description', 'geographicArea']) {
      const field = page.querySelector<HTMLInputElement>('#' + id)!;
      field.value = 'Prova';
      field.dispatchEvent(new Event('input', { bubbles: true }));
    }
    const searchField = page.querySelector<HTMLInputElement>('#stop-search')!;
    const search = (value: string) => {
      searchField.value = value;
      searchField.dispatchEvent(new Event('input', { bubbles: true }));
      harness.detectChanges();
    };
    search('Parco');
    expect(page.textContent).toContain('Nessuna tappa corrisponde alla ricerca.');
    search('60121, Muséo   Ancona');
    expect(
      Array.from(page.querySelectorAll('.search-results strong'), (stop) => stop.textContent),
    ).toEqual(['Museo']);
    if (expectedIds.length === 1) {
      click('Aggiungi tappa: Museo');
    }
    if (expectedIds.length === 2) {
      search('');
      catalog.forEach((stop) => click('Aggiungi tappa: ' + stop.name));
      click('Rimuovi: Abbazia');
      click('Sposta prima: Rocca');
    }
    click('Proponi itinerario');
    if (expectedIds.length < 2) {
      http.expectNone({ method: 'POST', url: '/api/itineraries' });
      expect(page.querySelector<HTMLButtonElement>('button[type=submit]')?.disabled).toBe(true);
      return;
    }

    const create = http.expectOne({ method: 'POST', url: '/api/itineraries' });
    expect(create.request.body.stops).toEqual(expectedIds.map((stopId) => ({ stopId })));
    const itinerary = {
      id: '001dd95b-afde-41ec-b1db-701112bf34fa',
      title: 'Prova',
      status: 'pending',
    };
    create.flush(itinerary, { status: 201, statusText: 'Created' });
    await harness.fixture.whenStable();

    const savedStops = expectedIds.map((id) => catalog.find((stop) => stop.id === id)!);
    http.expectOne('/api/itineraries/' + itinerary.id).flush({
      ...itinerary,
      stops: savedStops,
      segments: [],
    });
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/editor/' + itinerary.id);
    expect(Array.from(page.querySelectorAll('ol li'), (stop) => stop.textContent?.trim())).toEqual(
      savedStops.map((stop) => stop.name + ' — ' + stop.municipality),
    );
  });
});
