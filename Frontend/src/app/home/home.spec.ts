import { HttpTestingController } from '@angular/common/http/testing';
import { itineraryThemes } from '../api/itinerary-theme';
import { vi } from 'vitest';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { RouterTestingHarness } from '@angular/router/testing';
import { LatLngBounds, Map as LeafletMap } from 'leaflet';
import { RouteMap } from '../map/route-map';
import { configureAppTests, dialogIn } from '../testing/app-test';
import { experience, routeStops, collaboration } from '../testing/itinerary-fixtures';

describe('Home', () => {
  configureAppTests();

  it('shows confirmed itineraries only and sends the selected visit order to the map', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    const first = {
      id: 'first',
      title: 'Tra i borghi',
      status: 'confirmed',
      theme: 'Artistico',
      description: 'Visita al museo',
    };
    const second = {
      id: 'second',
      title: 'Lungo la costa',
      status: 'confirmed',
      theme: 'Naturalistico',
      description: 'Una passeggiata sul mare',
    };
    http
      .expectOne('/api/itineraries/public')
      .flush([first, { id: 'draft', title: 'Proposta in attesa', status: 'pending' }, second]);
    const firstRequest = http.expectOne('/api/itineraries/public/first');
    harness.detectChanges();
    const catalogChoices = () =>
      Array.from(
        harness.routeNativeElement!.querySelectorAll<HTMLButtonElement>('.catalog-choice'),
      );
    expect(
      catalogChoices().map((button) =>
        button.querySelector('.catalog-choice-title')?.textContent?.trim(),
      ),
    ).toEqual(['Tra i borghi', 'Lungo la costa']);
    const search =
      harness.routeNativeElement!.querySelector<HTMLInputElement>('.catalog-search input')!;
    search.value = 'costa';
    search.dispatchEvent(new Event('input'));
    (await vi.waitFor(() => http.expectOne('/api/itineraries/public?q=costa'))).flush([second]);
    harness.detectChanges();
    expect(
      catalogChoices().map((button) =>
        button.querySelector('.catalog-choice-title')?.textContent?.trim(),
      ),
    ).toEqual(['Lungo la costa']);
    catalogChoices()[0].click();
    expect(firstRequest.cancelled).toBe(true);
    const stops = [
      {
        id: '2',
        name: 'Porto Recanati',
        description: 'Una tappa sul litorale marchigiano.',
        sourceUrl: 'https://it.wikipedia.org/wiki/Porto_Recanati',
        latitude: 43.43,
        longitude: 13.66,
      },
      {
        id: 'middle',
        name: 'Sirolo',
        sourceUrl: 'https://it.wikipedia.org/wiki/Sirolo',
        latitude: 43.52,
        longitude: 13.62,
      },
      {
        id: '1',
        name: 'Numana',
        sourceUrl: null,
        latitude: 43.51,
        longitude: 13.62,
      },
    ];
    http
      .expectOne('/api/itineraries/public/second')
      .flush({ ...second, geographicArea: 'Marche', stops });
    harness.detectChanges();

    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.stops()).toEqual(stops);
    expect(map.area()).toBe('Marche');
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.station')).toBeNull();

    expect(page.querySelector('.route-map__cluster')).toBeNull();
    const pins = page.querySelectorAll<HTMLElement>('.route-map__marker');
    expect(Array.from(pins, (pin) => pin.textContent)).toEqual(['1', '2', '3']);
    pins[0].focus();
    harness.detectChanges();
    const preview = page.querySelector('.map-stop-preview');
    expect(preview?.textContent).toContain(stops[0].description);
    expect(preview?.querySelector('img')).toBeNull();
    expect(preview?.querySelector('a')).toBeNull();
    const photo = 'https://upload.wikimedia.org/wikipedia/commons/thumb/Example.jpg';
    http
      .expectOne((request) => request.params.get('titles') === 'Porto_Recanati')
      .flush({
        query: { pages: [{ pageimage: 'Example.jpg', thumbnail: { source: photo } }] },
      });
    http
      .expectOne((request) => request.params.get('prop') === 'imageinfo')
      .flush({
        query: {
          pages: [
            {
              imageinfo: [
                {
                  extmetadata: {
                    Artist: { value: '<b>Autore</b>' },
                    LicenseShortName: { value: 'CC BY 4.0' },
                  },
                },
              ],
            },
          ],
        },
      });
    harness.detectChanges();
    expect(preview?.querySelector('img')?.getAttribute('src')).toBe(photo);
    expect(preview?.querySelector('figcaption')).toBeNull();
    expect(preview?.querySelector('img')?.title).toContain('Autore · CC BY 4.0');
    preview?.querySelector('img')?.dispatchEvent(new Event('error'));
    harness.detectChanges();
    expect(preview?.querySelector('.placeholder')).toBeTruthy();
    pins[2].focus();
    harness.detectChanges();
    http
      .expectOne((request) => request.params.get('titles') === 'Numana')
      .flush({ query: { pages: [] } });
    http
      .expectOne((request) => request.params.get('generator') === 'search')
      .flush({
        query: {
          pages: [
            {
              title: 'Sirolo',
              pageimage: 'Other.jpg',
              thumbnail: { source: photo },
              coordinates: [{ lat: 43.51, lon: 13.62 }],
            },
            {
              title: 'Comune di Numana',
              pageimage: 'Example.jpg',
              thumbnail: { source: photo },
              coordinates: [{ lat: 43.51, lon: 13.62 }],
            },
          ],
        },
      });
    http
      .expectOne((request) => request.params.get('titles') === 'File:Example.jpg')
      .flush({
        query: {
          pages: [
            {
              imageinfo: [
                {
                  extmetadata: {
                    Artist: { value: 'Autore' },
                    LicenseShortName: { value: 'CC BY 4.0' },
                  },
                },
              ],
            },
          ],
        },
      });
    harness.detectChanges();
    expect(page.querySelector('.map-stop-preview img')?.getAttribute('src')).toBe(photo);
    pins[2].blur();

    const firstStop = page.querySelector<HTMLButtonElement>('.stop')!;
    firstStop.click();
    harness.detectChanges();
    expect(map.activeStopId()).toBe('2');
    const article = page.querySelector<HTMLAnchorElement>('.timeline-stop-card a');
    expect(article?.href).toBe(stops[0].sourceUrl);
    expect(article?.querySelector('img')?.getAttribute('src')).toBe('wikipedia.svg');
    const directions = () =>
      page.querySelector<HTMLAnchorElement>('.timeline-stop-card a[href*="google.com/maps"]')!;
    expect(directions().querySelector('img')?.getAttribute('src')).toBe('google-maps.svg');
    expect(page.querySelector('.timeline-stop-card app-stop-links')?.textContent?.trim()).toBe('');
    expect(directions().href).toBe(
      'https://www.google.com/maps/dir/?api=1&destination=43.43%2C13.66',
    );
    expect(directions().target).toBe('_blank');
    firstStop.click();
    harness.detectChanges();
    expect(firstStop.getAttribute('aria-expanded')).toBe('false');
    expect(map.activeStopId()).toBeNull();
    expect(page.querySelector('.timeline-stop-card')).toBeNull();
    firstStop.click();
    harness.detectChanges();
    expect(firstStop.getAttribute('aria-expanded')).toBe('true');
    const external = vi.spyOn(window, 'open').mockReturnValue(null);
    try {
      const middleStop = page.querySelector<HTMLButtonElement>('.stop[data-stop-id="middle"]')!;
      middleStop.click();
      harness.detectChanges();
      expect(page.querySelector('.timeline-stop-card a')?.getAttribute('href')).toBe(
        stops[1].sourceUrl,
      );
      expect(new URL(directions().href).searchParams.get('destination')).toBe('43.52,13.62');
      expect(external).not.toHaveBeenCalled();

      for (const pin of pins) pin.click();
      expect(external.mock.calls).toEqual([
        [stops[0].sourceUrl, '_blank', 'noopener,noreferrer'],
        [stops[1].sourceUrl, '_blank', 'noopener,noreferrer'],
        ['https://it.wikipedia.org/w/index.php?search=Numana', '_blank', 'noopener,noreferrer'],
      ]);
    } finally {
      external.mockRestore();
    }
    harness.detectChanges();
    expect(page.querySelectorAll('.stop')[2].getAttribute('aria-pressed')).toBe('true');
    expect(page.querySelector('.timeline-stop-card')).toBeNull();

    const summary = dialogIn(page, '#route-summary');
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
    http
      .expectOne('/api/itineraries/public/second/shares')
      .flush({ reference: 'example', expiresAt: '2030-01-01T00:00:00Z' });
    expect(summary.open).toBe(true);
    expect(summary.textContent).toContain(second.title);
    expect(summary.querySelector('.route-total strong')?.textContent).toContain('Gratuita');
    expect(
      Array.from(
        summary.querySelectorAll('.summary-stops > li > strong'),
        (stop) => stop.textContent,
      ),
    ).toEqual(['Porto Recanati', 'Sirolo', 'Numana']);
    expect(summary.querySelector('.summary-experiences')).toBeNull();
    summary.querySelector('button')!.click();
    expect(summary.open).toBe(false);
  });

  it('combines keywords with a theme, cancels stale results and clears filters without logging in', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    const url = '/api/itineraries/public';
    const art = { ...collaboration, theme: 'Artistico', description: 'Mostra nei borghi' };
    const nature = {
      id: 'coast',
      title: 'Cammino lungo la costa',
      theme: 'Naturalistico',
      description: 'Scogliere sul mare',
      status: 'confirmed',
    };
    http
      .expectOne(url)
      .flush([
        art,
        nature,
        { ...nature, id: 'other', theme: 'Tema libero' },
        { ...art, id: 'hidden', theme: 'Riservato', status: 'withdrawn' },
      ]);
    http.expectOne(url + '/trip').flush(art);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const select = page.querySelector<HTMLSelectElement>('.catalog-filters select')!;
    const search = page.querySelector<HTMLInputElement>('.catalog-search input')!;
    expect(Array.from(select.options, (option) => option.text)).toEqual([
      'Tutti i temi',
      ...itineraryThemes,
    ]);
    expect(itineraryThemes).toHaveLength(20);
    expect(page.textContent).not.toContain('Tema libero');
    expect(page.querySelector('.route-theme')?.textContent).toContain('Artistico');
    expect(page.querySelectorAll('.catalog-choice')).toHaveLength(3);
    const setQuery = (q: string) => {
      search.value = q;
      search.dispatchEvent(new Event('input'));
      harness.detectChanges();
    };
    const setTheme = (value: string) => {
      select.value = value;
      select.dispatchEvent(new Event('change'));
      harness.detectChanges();
    };
    setTheme('Artistico');
    http.expectOne(url + '?theme=Artistico').flush([art]);
    harness.detectChanges();
    expect(page.querySelector('.catalog-theme')?.textContent).toContain(art.theme);
    expect(page.querySelector('.catalog-description')?.textContent).toContain(art.description);
    setQuery('Mostra');
    const stale = await vi.waitFor(() => http.expectOne((req) => req.params.get('q') === 'Mostra'));
    setQuery('  Mostra mare  ');
    expect(stale.cancelled).toBe(true);
    const current = await vi.waitFor(() =>
      http.expectOne((req) => req.url === url && req.params.get('q') === 'Mostra mare'),
    );
    expect(current.request.params.get('theme')).toBe('Artistico');
    current.flush([]);
    harness.detectChanges();
    expect(page.querySelectorAll('.catalog-choice')).toHaveLength(0);
    expect(page.querySelector('.catalog-note')?.textContent).toContain('rimuovere i filtri');
    expect(page.querySelector('.explorer')?.classList.contains('no-matches')).toBe(true);
    page.querySelector<HTMLButtonElement>('.clear-filters')!.click();
    http.expectOne(url).flush([art, nature]);
    harness.detectChanges();
    expect(search.value).toBe('');
    expect(select.value).toBe('');
    expect(page.querySelectorAll('.catalog-choice')).toHaveLength(2);
    expect(page.querySelector('.explorer')?.classList.contains('no-matches')).toBe(false);
    http.expectNone('/api/session');
  });

  it('follows the initial catalog order and averages only the selected paid stops', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    const free = {
      ...experience,
      id: 'free',
      name: 'Ingresso libero',
      pricingType: 'Free',
      price: 0,
    };
    const museum = {
      ...experience,
      id: 'museum',
      name: 'Visita al museo',
      price: 7.5,
      availability: [{ day: 2, start: '09:00', end: '12:00' }],
      durationMinutes: 45,
    };
    http.expectOne('/api/itineraries/public/trip').flush({
      ...collaboration,
      acceptsEconomicStops: false,
      variants: [museum, free, experience],
    });
    harness.detectChanges();
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.route-variants')?.textContent).toContain('Martedì: 09:00–12:00');
    expect(page.querySelector('.route-variants')?.textContent).toContain('Durata: 45 min');
    const [museumChoice, freeChoice, paidChoice] =
      page.querySelectorAll<HTMLInputElement>('.route-variants input');
    const directions = page.querySelector<HTMLAnchorElement>(
      '.variant-card a[href*="google.com/maps"]',
    )!;
    expect(new URL(directions.href).searchParams.get('destination')).toBe('43.5,13.5');
    expect(directions.closest('label')).toBeNull();
    const total = page.querySelector('output.route-total strong');
    expect(total?.textContent).toContain('Gratuita');
    expect(page.textContent).toContain(
      'Seleziona un’esperienza opzionale per calcolare il prezzo medio.',
    );
    expect(map.stops().map(({ id }) => id)).toEqual(['a', 'b']);
    paidChoice.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual(['a', experience.id, 'b']);
    expect(page.querySelector('[role="status"] strong')?.textContent).toContain('12,50');
    expect(total?.textContent).toContain('12,50');
    freeChoice.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual(['a', free.id, experience.id, 'b']);
    expect(page.querySelector('[role="status"] strong')?.textContent).toContain('12,50');
    expect(total?.textContent).toContain('12,50');
    museumChoice.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual(['a', museum.id, free.id, experience.id, 'b']);
    expect(page.querySelector('[role="status"] strong')?.textContent).toContain('10,00');
    expect(total?.textContent).toContain('20,00');
    paidChoice.click();
    museumChoice.click();
    harness.detectChanges();
    expect(page.querySelector('[role="status"] strong')?.textContent).toContain('0,00');
    expect(total?.textContent).toContain('Gratuita');
    freeChoice.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual(['a', 'b']);
    expect(page.querySelector('[role="status"] strong')).toBeNull();
  });
  it('keeps the fixed route in view until the visitor requests distant experiences', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    http.expectOne('/api/itineraries/public/trip').flush({
      ...collaboration,
      variants: [{ ...experience, latitude: 12, longitude: 12 }],
    });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const choice = page.querySelector<HTMLInputElement>('.variant-card input')!;
    const fit = vi.spyOn(LeafletMap.prototype, 'fitBounds');
    const pan = vi.spyOn(LeafletMap.prototype, 'panTo');
    try {
      choice.click();
      harness.detectChanges();
      expect(fit).not.toHaveBeenCalled();
      expect(pan).not.toHaveBeenCalled();
      expect(page.querySelector('.variant-card.selected')).toBeTruthy();
      expect(page.querySelector('.route-map__outside')?.textContent).toContain('1 esperienza');
      choice.click();
      harness.detectChanges();
      expect(page.querySelector('.route-map__outside')).toBeNull();
      expect(fit).not.toHaveBeenCalled();
      expect(pan).not.toHaveBeenCalled();
      choice.click();
      harness.detectChanges();
      page.querySelector<HTMLButtonElement>('.route-map__outside')!.click();
      expect(fit).toHaveBeenCalledOnce();
      const bounds = fit.mock.calls[0][0];
      expect(bounds instanceof LatLngBounds && bounds.contains([12, 12])).toBe(true);
    } finally {
      fit.mockRestore();
      pan.mockRestore();
    }
  });

  it('lets a tourist reorder selected variants only within their segment', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    const unselected = { ...experience, id: 'unselected', name: 'Mostra' };
    const museum = { ...experience, id: 'museum', name: 'Visita guidata', price: 7.5 };
    const walk = {
      ...experience,
      id: 'walk',
      name: 'Passeggiata',
      departureStopId: 'b',
      arrivalStopId: 'c',
      pricingType: 'Free',
      price: 0,
    };
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    const itinerary = {
      ...collaboration,
      stops: [...routeStops, { id: 'c', name: 'Belvedere' }],
      variants: [experience, unselected, museum, walk],
    };
    http.expectOne('/api/itineraries/public/trip').flush(itinerary);
    harness.detectChanges();

    const page = harness.routeNativeElement!;
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    const [segment, otherSegment] = page.querySelectorAll('.route-variants');
    const [paidChoice, , museumChoice] = segment.querySelectorAll<HTMLInputElement>('input');
    paidChoice.click();
    otherSegment.querySelector<HTMLInputElement>('input')!.click();
    harness.detectChanges();
    expect(page.querySelector('.variant-order')).toBeNull();

    museumChoice.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual([
      'a',
      experience.id,
      museum.id,
      'b',
      walk.id,
      'c',
    ]);
    expect(
      segment.querySelector<HTMLButtonElement>('[aria-label="Sposta su Degustazione"]')?.disabled,
    ).toBe(true);
    expect(otherSegment.querySelector('.variant-order')).toBeNull();

    segment.querySelector<HTMLButtonElement>('[aria-label="Sposta su Visita guidata"]')!.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual([
      'a',
      museum.id,
      experience.id,
      'b',
      walk.id,
      'c',
    ]);
    expect(
      Array.from(segment.querySelectorAll('label strong'), (name) => name.textContent),
    ).toEqual(['Visita guidata', 'Mostra', 'Degustazione']);
    expect(page.querySelector('[role="status"] strong')?.textContent).toContain('10,00');

    const summary = dialogIn(page, '#route-summary');
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
    expect(summary.open).toBe(true);
    http.expectOne('/api/itineraries/public/trip').flush(itinerary);
    http
      .expectOne('/api/itineraries/public/trip/shares')
      .flush({ reference: 'example', expiresAt: '2030-01-01T00:00:00Z' });
    expect(summary.querySelector('.route-total strong')?.textContent).toContain('20,00');
    expect(summary.querySelector('.ring strong')?.textContent).toBe('6');
    expect(summary.querySelector('.legend')?.textContent).toContain('3 esperienze');
    expect(
      Array.from(
        summary.querySelectorAll('.summary-stops > li > strong'),
        (stop) => stop.textContent,
      ),
    ).toEqual(['Rocca', 'Museo', 'Belvedere']);
    expect(
      Array.from(summary.querySelectorAll('.summary-segment'), (segment) => segment.textContent),
    ).toEqual(['Esperienze verso Museo', 'Esperienze verso Belvedere']);
    expect(
      Array.from(
        summary.querySelectorAll('.summary-experiences li > span'),
        (stop) => stop.textContent,
      ),
    ).toEqual([museum.name, experience.name, walk.name]);
    summary.querySelector('button')!.click();

    segment.querySelector<HTMLButtonElement>('[aria-label="Sposta giù Visita guidata"]')!.click();
    harness.detectChanges();
    expect(map.stops().map(({ id }) => id)).toEqual([
      'a',
      experience.id,
      museum.id,
      'b',
      walk.id,
      'c',
    ]);
    http.expectNone(() => true);
  });
});
