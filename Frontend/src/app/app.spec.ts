import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Browser, LatLngBounds, Map as LeafletMap, Point } from 'leaflet';
import { firstValueFrom } from 'rxjs';
import { App } from './app';
import { routes } from './app.routes';
import { DemoSession } from './auth/demo-session';
import { RouteMap } from './map/route-map';

async function loginEditor(): Promise<string> {
  const response = firstValueFrom(TestBed.inject(DemoSession).login('editor', 'editor'));
  TestBed.inject(HttpTestingController)
    .expectOne({ method: 'POST', url: '/api/session' })
    .flush({ id: 'f0820e61-db30-478b-a0b1-8870abc7e00e', role: 'Editor' });
  return (await response).id;
}

const operatorIdentity = { id: 'operator', role: 'EconomicOperator' };

function expectSessionCheck(http: HttpTestingController) {
  return vi.waitFor(() => http.expectOne({ method: 'GET', url: '/api/session' }));
}

async function openOperator(http: HttpTestingController): Promise<RouterTestingHarness> {
  const harness = await RouterTestingHarness.create();
  const navigation = harness.navigateByUrl('/operatore');
  (await expectSessionCheck(http)).flush(operatorIdentity);
  await navigation;
  return harness;
}

const stopMetadata = {
  cap: '00144',
  price: 8.5,
  municipality: 'Roma',
  province: 'RM',
  sourceUrl: 'https://example.com/tappa',
  coverImageUrl: 'https://example.com/cover.jpg',
};

function fillStopMetadata(fill: (id: string, value: string) => void): void {
  fill('stop-cap', stopMetadata.cap);
  fill('stop-price', String(stopMetadata.price));
  fill('stop-municipality', stopMetadata.municipality);
  fill('stop-province', stopMetadata.province);
  fill('stop-source-url', stopMetadata.sourceUrl);
  fill('stop-cover-image-url', stopMetadata.coverImageUrl);
}

function dialogIn(page: ParentNode, selector = '.delete-dialog'): HTMLDialogElement {
  const dialog = page.querySelector<HTMLDialogElement>(selector)!;
  // jsdom does not implement native modal dialogs.
  dialog.showModal = () => {
    dialog.open = true;
  };
  dialog.close = () => {
    dialog.open = false;
    dialog.dispatchEvent(new Event('close'));
  };
  return dialog;
}

const experience = {
  id: 'experience',
  name: 'Degustazione',
  description: 'Visita con assaggi',
  departureStopId: 'a',
  arrivalStopId: 'b',
  latitude: 43.5,
  longitude: 13.5,
  price: 12.5,
};
const routeStops = [
  { id: 'a', name: 'Rocca', latitude: 43.49, longitude: 13.45 },
  { id: 'b', name: 'Museo', latitude: 43.53, longitude: 13.56 },
];
const collaboration = {
  id: 'trip',
  title: 'Tra i borghi',
  status: 'confirmed',
  acceptsEconomicStops: true,
  stops: routeStops,
  segments: [{ order: 1, departureStopId: 'a', arrivalStopId: 'b' }],
};
const pendingExperience = {
  stop: experience,
  itineraryId: collaboration.id,
  itineraryTitle: collaboration.title,
  operatorName: 'Operatore Demo',
  departureName: 'Rocca',
  arrivalName: 'Museo',
  status: 'pending',
  revision: 1,
  updatedAt: '2026-01-01T10:00:00Z',
};

describe('App', () => {
  const svgSupport = Browser.svg;
  beforeAll(() => {
    // Let Leaflet render pins and paths in jsdom, which lacks layout and SVG feature detection.
    Object.assign(Browser, { svg: true });
    vi.spyOn(LeafletMap.prototype, 'getSize').mockImplementation(() => new Point(960, 640));
    vi.stubGlobal('ResizeObserver', class {
      observe() {}
      disconnect() {}
    });
  });

  afterAll(() => {
    Object.assign(Browser, { svg: svgSupport });
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
  });

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
  });

  it('should create the app', () => {
    const fixture = TestBed.createComponent(App);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it('redirects the root to the itinerary map and shows an empty catalog', async () => {
    const harness = await RouterTestingHarness.create('/');
    TestBed.inject(HttpTestingController).expectOne('/api/itineraries/public').flush([]);
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/home');
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe(
      'Esplora gli itinerari',
    );
    expect(harness.routeNativeElement?.textContent).toContain('Nessun itinerario disponibile');
  });

  it('keeps the theme switch next to the session action across route changes', async () => {
    const root = document.documentElement;
    const savedTheme = root.getAttribute('data-theme');
    const savedPreference = localStorage.getItem('gyi-theme');
    root.removeAttribute('data-theme');
    try {
      const harness = await RouterTestingHarness.create('/home');
      const http = TestBed.inject(HttpTestingController);
      http.expectOne('/api/itineraries/public').flush([]);
      harness.detectChanges();
      const toggle = () =>
        harness.routeNativeElement!.querySelector<HTMLButtonElement>('.navbar-actions [role="switch"]')!;
      expect(toggle().nextElementSibling?.textContent?.trim()).toBe('Accedi');
      expect(toggle().getAttribute('aria-checked')).toBe('false');
      toggle().click();
      harness.detectChanges();
      expect(root.dataset['theme']).toBe('dark');
      expect(localStorage.getItem('gyi-theme')).toBe('dark');

      const editorId = await loginEditor();
      await harness.navigateByUrl('/editor/' + editorId);
      http.expectOne('/api/itineraries/mine').flush([]);
      harness.detectChanges();
      expect(toggle().nextElementSibling?.textContent?.trim()).toBe('Esci');
      expect(toggle().getAttribute('aria-checked')).toBe('true');
      toggle().click();
      harness.detectChanges();
      expect(root.dataset['theme']).toBe('light');
      expect(toggle().getAttribute('aria-checked')).toBe('false');
      expect(localStorage.getItem('gyi-theme')).toBe('light');
    } finally {
      if (savedTheme === null) root.removeAttribute('data-theme');
      else root.setAttribute('data-theme', savedTheme);
      if (savedPreference === null) localStorage.removeItem('gyi-theme');
      else localStorage.setItem('gyi-theme', savedPreference);
    }
  });

  it('shows confirmed itineraries only and sends the selected visit order to the map', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    const first = { id: 'first', title: 'Tra i borghi', status: 'confirmed' };
    const second = { id: 'second', title: 'Lungo la costa', status: 'confirmed' };
    http
      .expectOne('/api/itineraries/public')
      .flush([first, { id: 'draft', title: 'Proposta in attesa', status: 'pending' }, second]);
    const firstRequest = http.expectOne('/api/itineraries/public/first');
    harness.detectChanges();
    const catalogChoices = () =>
      Array.from(harness.routeNativeElement!.querySelectorAll<HTMLButtonElement>('.catalog-choice'));
    expect(catalogChoices().map((button) => button.textContent?.trim())).toEqual([
      'Tra i borghi',
      'Lungo la costa',
    ]);
    const search =
      harness.routeNativeElement!.querySelector<HTMLInputElement>('.catalog-search input')!;
    search.value = 'costa';
    search.dispatchEvent(new Event('input'));
    harness.detectChanges();
    expect(catalogChoices().map((button) => button.textContent?.trim())).toEqual(['Lungo la costa']);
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
    expect(Array.from(pins, pin => pin.textContent)).toEqual(['1', '2', '3']);
    pins[0].focus();
    harness.detectChanges();
    const preview = page.querySelector('.map-stop-preview');
    expect(preview?.textContent).toContain(stops[0].description);
    expect(preview?.querySelector('img')).toBeNull();
    expect(preview?.querySelector('a')).toBeNull();
    const photo = 'https://upload.wikimedia.org/wikipedia/commons/thumb/Example.jpg';
    http.expectOne((request) => request.params.get('titles') === 'Porto_Recanati').flush({
      query: { pages: [{ pageimage: 'Example.jpg', thumbnail: { source: photo } }] },
    });
    http.expectOne((request) => request.params.get('prop') === 'imageinfo').flush({
      query: { pages: [{ imageinfo: [{
        extmetadata: { Artist: { value: '<b>Autore</b>' }, LicenseShortName: { value: 'CC BY 4.0' } },
      }] }] },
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
    http.expectOne((request) => request.params.get('titles') === 'Numana')
      .flush({ query: { pages: [] } });
    http.expectOne((request) => request.params.get('generator') === 'search').flush({
      query: { pages: [
        { title: 'Sirolo', pageimage: 'Other.jpg', thumbnail: { source: photo },
          coordinates: [{ lat: 43.51, lon: 13.62 }] },
        { title: 'Comune di Numana', pageimage: 'Example.jpg', thumbnail: { source: photo },
          coordinates: [{ lat: 43.51, lon: 13.62 }] },
      ] },
    });
    http.expectOne((request) => request.params.get('titles') === 'File:Example.jpg').flush({
      query: { pages: [{ imageinfo: [{
        extmetadata: { Artist: { value: 'Autore' }, LicenseShortName: { value: 'CC BY 4.0' } },
      }] }] },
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
    expect(directions().href).toBe('https://www.google.com/maps/dir/?api=1&destination=43.43%2C13.66');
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
      expect(page.querySelector('.timeline-stop-card a')?.getAttribute('href')).toBe(stops[1].sourceUrl);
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
    expect(
      page.querySelectorAll('.stop')[2].getAttribute('aria-pressed'),
    ).toBe('true');
    expect(page.querySelector('.timeline-stop-card')).toBeNull();

    const summary = dialogIn(page, '#route-summary');
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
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

  it('follows the initial catalog order and averages only the selected paid stops', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    const free = { ...experience, id: 'free', name: 'Ingresso libero', price: 0 };
    const museum = { ...experience, id: 'museum', name: 'Visita al museo', price: 7.5 };
    http.expectOne('/api/itineraries/public/trip').flush({
      ...collaboration,
      acceptsEconomicStops: false,
      variants: [museum, free, experience],
    });
    harness.detectChanges();
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    const page = harness.routeNativeElement!;
    const [museumChoice, freeChoice, paidChoice] =
      page.querySelectorAll<HTMLInputElement>('.route-variants input');
    const directions = page.querySelector<HTMLAnchorElement>('.variant-card a[href*="google.com/maps"]')!;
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

  it('keeps nearby pins separate until their coordinates are almost coincident', () => {
    const fixture = TestBed.createComponent(RouteMap);
    const page = fixture.nativeElement as HTMLElement;
    const degreesPerPixel = 360 / (256 * 2 ** 18);
    const render = (pixels: number) => {
      fixture.componentRef.setInput('stops', [
        { ...routeStops[0], latitude: 0, longitude: 0 },
        { ...routeStops[1], latitude: 0, longitude: pixels * degreesPerPixel },
      ]);
      fixture.detectChanges();
      TestBed.tick();
    };
    render(30);
    expect(page.querySelectorAll('.route-map__marker.route-map__compact')).toHaveLength(2);
    expect(page.querySelector('.route-map__cluster')).toBeNull();
    render(6);
    expect(page.querySelectorAll('.route-map__marker.route-map__compact')).toHaveLength(2);
    render(3);
    expect(page.querySelector('.route-map__cluster')?.textContent).toBe('2');
  });

  it('shows all nine stops of aperto in the Marche view and one group over central Italy', () => {
    const coordinates = [
      [43.41119, 13.081544], [43.311127, 13.3125], [43.597897, 13.503655],
      [42.9839, 13.688529], [43.032005, 13.683705], [43.158867, 13.197106],
      [43.616543, 12.672243], [43.51331, 13.62102], [42.958023, 13.881977],
    ];
    const fixture = TestBed.createComponent(RouteMap);
    const page = fixture.nativeElement as HTMLElement;
    const fit = vi.spyOn(LeafletMap.prototype, 'fitBounds');
    try {
      fixture.componentRef.setInput('stops', coordinates.map(([latitude, longitude], index) => ({
        id: String(index), name: 'Tappa ' + (index + 1), latitude, longitude,
      })));
      fixture.detectChanges();
      TestBed.tick();
      const map = fit.mock.contexts[0] as LeafletMap;
      const numbers = () => Array.from(page.querySelectorAll('.route-map__marker'), pin => pin.textContent);
      const all = ['1', '2', '3', '4', '5', '6', '7', '8', '9'];
      expect(numbers()).toEqual(all);
      map.setZoom(9, { animate: false });
      fixture.detectChanges();
      expect(numbers()).toEqual(all);
      map.setZoom(8, { animate: false });
      fixture.detectChanges();
      expect(numbers()).toEqual([]);
      const group = page.querySelector<HTMLElement>('.route-map__cluster')!;
      expect(group.textContent).toBe('9');
      expect(page.querySelector('.leaflet-overlay-pane path')).toBeNull();
      group.click();
      fixture.detectChanges();
      expect(numbers()).toEqual(all);
    } finally {
      fit.mockRestore();
    }
  });

  it('supports fullscreen without the browser API and closes it with Escape', () => {
    const fixture = TestBed.createComponent(RouteMap);
    fixture.componentRef.setInput('stops', routeStops);
    fixture.detectChanges();
    TestBed.tick();
    const page = fixture.nativeElement as HTMLElement;
    const toggle = page.querySelector<HTMLButtonElement>('.route-map__fullscreen')!;
    toggle.click();
    fixture.detectChanges();
    expect(page.querySelector('.route-map--fullscreen')).toBeTruthy();
    expect(toggle.getAttribute('aria-label')).toBe('Esci da schermo intero');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(page.querySelector('.route-map--fullscreen')).toBeNull();
    expect(toggle.getAttribute('aria-label')).toBe('Schermo intero');
  });

  it('groups close stops at low zoom and restores the original numbers on expansion', () => {
    const fixture = TestBed.createComponent(RouteMap);
    fixture.componentRef.setInput('stops', [
      ...routeStops,
      { id: 'distant', name: 'Lontana', latitude: 12, longitude: 12 },
    ]);
    fixture.detectChanges();
    TestBed.tick();
    const page = fixture.nativeElement as HTMLElement;
    const numbers = () => Array.from(page.querySelectorAll('.route-map__marker'), pin => pin.textContent);
    expect(numbers()).toEqual(['3']);
    const cluster = page.querySelector<HTMLElement>('.route-map__cluster')!;
    expect(cluster.textContent).toBe('2');
    cluster.click();
    fixture.detectChanges();
    expect(numbers()).toEqual(['1', '2', '3']);
    expect(page.querySelector('.route-map__marker[style*="translate:"]')).toBeNull();
    page.querySelector<HTMLButtonElement>('.route-map__center')!.click();
    fixture.detectChanges();
    expect(numbers()).toEqual(['3']);
    expect(page.querySelector('.route-map__cluster')?.textContent).toBe('2');
  });

  it('lists every stop at identical coordinates in visit order', () => {
    const fixture = TestBed.createComponent(RouteMap);
    fixture.componentRef.setInput('stops', [
      routeStops[0],
      { ...routeStops[0], id: 'second', name: 'Museo' },
    ]);
    fixture.detectChanges();
    TestBed.tick();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLElement>('.route-map__cluster')!.click();
    expect(Array.from(page.querySelectorAll('.route-map__choices button'), b => b.textContent))
      .toEqual(['1 · Rocca', '2 · Museo']);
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
      price: 0,
    };
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    http.expectOne('/api/itineraries/public/trip').flush({
      ...collaboration,
      stops: [...routeStops, { id: 'c', name: 'Belvedere' }],
      variants: [experience, unselected, museum, walk],
    });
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
    expect(summary.querySelector('.route-total strong')?.textContent).toContain('20,00');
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

  it.each([
    { visitor: 'a guest', cachedOperator: false, editorSession: false },
    { visitor: 'an editor', cachedOperator: false, editorSession: true },
    { visitor: 'an operator with an expired session', cachedOperator: true, editorSession: false },
  ])(
    'redirects $visitor away from the operator route',
    async ({ cachedOperator, editorSession }) => {
      const http = TestBed.inject(HttpTestingController);
      const session = TestBed.inject(DemoSession);
      if (cachedOperator) {
        const login = firstValueFrom(session.login('economicoperator', 'economicoperator'));
        http.expectOne({ method: 'POST', url: '/api/session' }).flush(operatorIdentity);
        await login;
      }

      const harness = await RouterTestingHarness.create();
      const navigation = harness.navigateByUrl('/operatore');
      const check = await expectSessionCheck(http);
      if (editorSession) check.flush({ id: 'editor', role: 'Editor' });
      else check.flush(null, { status: 401, statusText: 'Unauthorized' });
      await navigation;

      http.expectOne('/api/itineraries/public').flush([]);
      http.expectNone((request) => request.url.startsWith('/api/economic-stops'));
      expect(TestBed.inject(Router).url).toBe('/home');
      expect(session.id).toBe(editorSession ? 'editor' : null);
    },
  );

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
    fill('economic-price', String(experience.price));
    const submit = page.querySelector<HTMLButtonElement>('button[type=submit]')!;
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
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain('In attesa di approvazione');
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
    const proposalTitles = () => Array.from(
      list.querySelectorAll('tbody th > strong'), (title) => title.textContent?.trim(),
    );
    expect(proposalTitles()).toEqual(['Mostra', 'Degustazione']);
    const sortExperience = list.querySelector<HTMLButtonElement>('thead th button')!;
    sortExperience.click();
    harness.detectChanges();
    expect(proposalTitles()).toEqual(['Degustazione', 'Mostra']);
    expect(sortExperience.parentElement?.getAttribute('aria-sort')).toBe('ascending');
    sortExperience.click();
    harness.detectChanges();
    expect(
      proposalTitles(),
    ).toEqual(['Mostra', 'Degustazione']);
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
    const resubmit = () => page.querySelector<HTMLButtonElement>('[aria-label="Riproponi Degustazione"]')!;
    expect(resubmit().disabled).toBe(false);
    resubmit().click();
    http.expectOne('/api/itineraries/public/trip').flush(collaboration);
    harness.detectChanges();
    expect(page.querySelector('#proposal-title')?.textContent).toContain('Riproponi esperienza');
    expect(page.querySelector('form .review-message')?.textContent).toContain(original.rejectionReason);
    expect(page.querySelector<HTMLInputElement>('#economic-name')?.value).toBe(experience.name);
    expect(page.querySelector<HTMLSelectElement>('#economic-segment')?.value).toBe('1');
    expect(page.querySelector<HTMLInputElement>('#economic-latitude')?.value).toBe(String(experience.latitude));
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
    expect(request.request.body).toEqual({ ...fields, itineraryId: 'trip', description: description.value });
    request.flush({ id: 'new-experience', status: 'pending' }, { status: 201, statusText: 'Created' });
    const child = {
      ...pendingExperience,
      resubmittedFromId: id,
      stop: { ...experience, id: 'new-experience', description: 'Degustazione ogni sabato' },
    };
    refresh([child, original]);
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

    const refreshButton = Array.from(page.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Aggiorna')!;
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

    const cap = dialog.querySelector<HTMLInputElement>('#activity-cap')!;
    const add = dialog.querySelector<HTMLButtonElement>('button[type=submit]')!;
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
      .find((button) => button.textContent?.trim() === 'Segna come letta')!.click();
    http
      .expectOne({ method: 'PUT', url: inboxApi + '/rejection/read' })
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(bell.querySelector('.notification-count')).toBeNull();

    const setting = dialog.querySelector<HTMLButtonElement>('[role="switch"]')!;
    expect(setting.getAttribute('aria-checked')).toBe('true');
    setting.click();
    const save = http.expectOne({ method: 'PUT', url: inboxApi + '/settings' });
    expect(save.request.body).toEqual({ notificationsEnabled: false });
    save.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(setting.getAttribute('aria-checked')).toBe('false');

    expect(approval.textContent).toContain('Proposta approvata');
    expect(approval.textContent).toContain(collaboration.title);
    expect(approval.textContent).toMatch(/Museo\s*→\s*Belvedere/);
    expect(approval.querySelector('.review-message')).toBeNull();
    expect(approval.textContent).not.toContain('Riproponi');
    const history = dialogIn(page, '.history-dialog');
    approval.querySelector<HTMLButtonElement>('button')!.click();
    expect(dialog.open).toBe(false);
    expect(history.open).toBe(true);
    http.expectOne('/api/economic-stops/mine/approved-experience/history').flush([
      { ...pendingExperience, status: 'approved' },
    ]);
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
      notifications: [{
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
      }],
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
    const resubmit = Array.from(dialog.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Riproponi')!;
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
    expect(page.querySelector('form .review-message')?.textContent).toContain(rejected.rejectionReason);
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
    const map = harness.routeDebugElement!.query(By.directive(RouteMap)).componentInstance as RouteMap;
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

  it('shows the saved visit order and lets the editor confirm the proposal', async () => {
    await loginEditor();
    const itineraryId = '001dd95b-afde-41ec-b1db-701112bf34fa';
    const url = '/editor/' + itineraryId;
    const harness = await RouterTestingHarness.create(url);
    const http = TestBed.inject(HttpTestingController);
    const itinerary = {
      id: itineraryId,
      title: 'Percorso nelle Marche',
      theme: 'Arte',
      description: 'Un itinerario tra musei.',
      geographicArea: 'Marche',
      stops: [
        { id: '2', name: 'Seconda nel catalogo', municipality: null },
        { id: '1', name: 'Prima nel catalogo', municipality: null },
      ],
      segments: [],
    };
    const endpoint = '/api/itineraries/' + itineraryId;
    http.expectOne(endpoint).flush({ ...itinerary, status: 'pending', proposals: [pendingExperience] });
    harness.detectChanges();

    expect(TestBed.inject(Router).url).toBe(url);
    const stops = harness.routeNativeElement?.querySelectorAll('ol li');
    expect(Array.from(stops ?? [], (stop) => stop.textContent?.trim())).toEqual([
      'Seconda nel catalogo',
      'Prima nel catalogo',
    ]);
    const page = harness.routeNativeElement!;
    expect(page.textContent).toContain('In attesa di conferma');
    expect(page.querySelector('app-proposal-review')).toBeNull();
    const findButton = (label: string) =>
      Array.from(page.querySelectorAll('button')).find(
        (button) => button.textContent?.trim() === label,
      );
    findButton('Conferma itinerario')!.click();
    const duplicate = 'Esiste già un itinerario pubblicato con le stesse tappe nello stesso ordine.';
    http.expectOne({ method: 'PUT', url: endpoint + '/confirm' }).flush(
      { detail: duplicate },
      { status: 409, statusText: 'Conflict' },
    );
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

  it('updates itinerary details and previews a manually geolocated stop before saving', async () => {
    await loginEditor();
    const id = '001dd95b-afde-41ec-b1db-701112bf34fa';
    const endpoint = '/api/itineraries/' + id;
    const harness = await RouterTestingHarness.create('/editor/' + id);
    const http = TestBed.inject(HttpTestingController);
    const draft = {
      id,
      title: 'Titolo iniziale',
      theme: 'Storia',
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
      theme: 'Storia',
      description: 'Descrizione aggiornata',
      geographicArea: 'Marche',
      stops: [{ stopId: undefined, details }, { stopId: catalogStop.id }],
      participation: { acceptsEconomicStops: true },
    });
    update.flush(null, { status: 204, statusText: 'No Content' });
    http.expectOne(endpoint).flush({
      ...draft,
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
    expect(page.querySelector('.map-stop-preview img')?.getAttribute('src')).toBe(details.coverImageUrl);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    harness.detectChanges();
    expect(page.querySelector('.map-stop-preview')).toBeNull();
    for (const key of ['title', 'description', 'theme', 'geographicArea']) fill(key, 'Test');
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
    const create = http.expectOne({ method: 'POST', url: '/api/itineraries' });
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
  it.each(['pending', 'confirmed'])('prefills and saves an independent copy of a %s route', async (status) => {
    const editor = await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/' + editor);
    const http = TestBed.inject(HttpTestingController);
    const summary = { id: 'source', title: 'Tra i borghi', status };
    const fields = { theme: 'Storia', description: 'Visita ai borghi', geographicArea: 'Marche' };
    const stops = [
      { id: 'b', name: 'Rocca', description: 'Tappa alta', latitude: 43.5, longitude: 13.5 },
      { id: 'a', name: 'Museo', description: 'Tappa culturale', latitude: 43.6, longitude: 13.6 },
    ];
    http.expectOne('/api/itineraries/mine').flush([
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
    const group = select.querySelector<HTMLOptGroupElement>(`optgroup:has(option[value="${summary.id}"])`);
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
      page.querySelector<HTMLInputElement | HTMLTextAreaElement>('#' + id)!;
    expect(field('title').value).toBe(summary.title);
    for (const [id, value] of Object.entries(fields)) expect(field(id).value).toBe(value);
    const map = harness.routeDebugElement!.query(By.directive(RouteMap)).componentInstance as RouteMap;
    expect(map.stops().map(({ id }) => id)).toEqual(['b', 'a']);
    expect(page.querySelector('.participation input')).toBeNull();
    expect(page.querySelector('.participation')?.textContent).toContain('chiusa');
    http.expectNone({ method: 'POST', url: '/api/itineraries' });

    button('Proponi itinerario').click();
    const unchangedCopy = http.expectOne({ method: 'POST', url: '/api/itineraries' });
    expect(unchangedCopy.request.body.title).toBe(summary.title);
    expect(unchangedCopy.request.body.stops).toEqual([{ stopId: 'b' }, { stopId: 'a' }]);
    const duplicate = 'Esiste già un itinerario con lo stesso titolo e le stesse tappe nello stesso ordine.';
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
      ...copied, ...fields, stops: [...stops].reverse(), segments: [], acceptsEconomicStops: false,
    });
    harness.detectChanges();
    expect(TestBed.inject(Router).url).toBe('/editor/new-draft');
  });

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
    [...page.querySelectorAll('button')].find((node) => node.textContent?.trim() === 'Inserisci itinerario')!.click();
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

    expect(page.textContent).toContain('L’itinerario originale non esiste più o non è accessibile.');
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
      theme: 'Storia',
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
      theme: 'Arte',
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
      Object.entries(fields).forEach(([key, value]) => fill(key, value));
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
      expect(harness.routeNativeElement!.querySelector('.participation-status strong')?.textContent)
        .toBe(acceptsEconomicStops ? 'Aperta' : 'Chiusa');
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

    for (const id of ['title', 'theme', 'description', 'geographicArea']) {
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
