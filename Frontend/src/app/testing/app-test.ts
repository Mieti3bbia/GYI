import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Browser, Map as LeafletMap, Point } from 'leaflet';
import { firstValueFrom } from 'rxjs';
import { afterAll, afterEach, beforeAll, beforeEach, vi } from 'vitest';
import { App } from '../app';
import { routes } from '../app.routes';
import { DemoSession } from '../auth/demo-session';

export function configureAppTests(): void {
  const svgSupport = Browser.svg;
  beforeAll(() => {
    // Let Leaflet render pins and paths in jsdom, which lacks layout and SVG feature detection.
    Object.assign(Browser, { svg: true });
    vi.spyOn(LeafletMap.prototype, 'getSize').mockImplementation(() => new Point(960, 640));
    vi.stubGlobal(
      'ResizeObserver',
      class {
        observe() {}
        disconnect() {}
      },
    );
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
}

export async function loginEditor(): Promise<string> {
  const response = firstValueFrom(TestBed.inject(DemoSession).login('editor', 'editor'));
  TestBed.inject(HttpTestingController)
    .expectOne({ method: 'POST', url: '/api/session' })
    .flush({ id: 'f0820e61-db30-478b-a0b1-8870abc7e00e', role: 'Editor' });
  return (await response).id;
}

export const operatorIdentity = { id: 'operator', role: 'EconomicOperator' };

export function expectSessionCheck(http: HttpTestingController) {
  return vi.waitFor(() => http.expectOne({ method: 'GET', url: '/api/session' }));
}

export async function openOperator(http: HttpTestingController): Promise<RouterTestingHarness> {
  const harness = await RouterTestingHarness.create();
  const navigation = harness.navigateByUrl('/operatore');
  (await expectSessionCheck(http)).flush(operatorIdentity);
  await navigation;
  return harness;
}

export function dialogIn(page: ParentNode, selector = '.delete-dialog'): HTMLDialogElement {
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
