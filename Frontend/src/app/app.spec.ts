import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom } from 'rxjs';
import { App } from './app';
import { DemoSession } from './auth/demo-session';
import {
  configureAppTests,
  loginEditor,
  operatorIdentity,
  expectSessionCheck,
} from './testing/app-test';

describe('App', () => {
  configureAppTests();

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
        harness.routeNativeElement!.querySelector<HTMLButtonElement>(
          '.navbar-actions [role="switch"]',
        )!;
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
  it('keeps the mounted map and its daytime styles when the theme changes', async () => {
    const harness = await RouterTestingHarness.create('/home');
    TestBed.inject(HttpTestingController).expectOne('/api/itineraries/public').flush([]);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const root = document.documentElement;
    const savedTheme = root.getAttribute('data-theme');
    const map = page.querySelector<HTMLElement>('.route-map')!;
    const tiles = map.querySelector<HTMLElement>('.route-map__tiles')!;
    const palette = () => ({
      filter: getComputedStyle(tiles).filter,
      surface: getComputedStyle(map.querySelector('.route-map__surface')!).backgroundColor,
      controls: getComputedStyle(map.querySelector('.route-map__center')!).backgroundColor,
    });
    try {
      root.dataset['theme'] = 'light';
      const daytime = palette();
      expect(daytime.filter).toContain('saturate');
      root.dataset['theme'] = 'dark';
      harness.detectChanges();
      expect(page.querySelector('.route-map__tiles')).toBe(tiles);
      expect(palette()).toEqual(daytime);
    } finally {
      if (savedTheme === null) root.removeAttribute('data-theme');
      else root.setAttribute('data-theme', savedTheme);
    }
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
});
