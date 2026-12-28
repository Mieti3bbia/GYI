import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { RouteMap } from '../map/route-map';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { configureAppTests, dialogIn } from '../testing/app-test';
import { collaboration, experience } from '../testing/itinerary-fixtures';

const reference = '8b60c10b-f9d7-444c-82bc-145c0a6de996';
const expiresAt = new Date(Date.now() + 86400000).toISOString();
const address = '/riepilogo/' + reference;
const createUrl = '/api/itineraries/public/trip/shares';
const openUrl = '/api/itineraries/shared/' + reference;
const walk = {
  ...experience,
  id: 'walk',
  name: 'Passeggiata',
  pricingType: 'Free' as const,
  price: 0,
};
const lunch = { ...experience, id: 'lunch', name: 'Pranzo', price: 32 };
const itinerary = { ...collaboration, variants: [experience, lunch, walk] };
const selection = [walk.id, experience.id];
const shared = {
  itinerary,
  selectedExperienceIds: selection,
  unavailableExperiences: [],
  expiresAt,
};

describe('Shared visit summary', () => {
  configureAppTests();

  async function openHome() {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    http.expectOne('/api/itineraries/public/trip').flush(itinerary);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '#route-summary');
    const open = () => {
      page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
      if (page.querySelector('.variant-card.selected'))
        http.expectOne('/api/itineraries/public/trip').flush(itinerary);
    };
    const copy = () => dialog.querySelector<HTMLButtonElement>('app-route-share button')!.click();
    return { harness, http, page, dialog, open, copy };
  }

  it('shares only the ordered IDs, offers an absolute link and clears it when the order changes', async () => {
    const { harness, http, page, dialog, open, copy } = await openHome();
    const [tasting, , walking] = page.querySelectorAll<HTMLInputElement>('.route-variants input');
    tasting.click();
    walking.click();
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('[aria-label="Sposta su Passeggiata"]')!.click();
    harness.detectChanges();
    http.expectNone(createUrl);
    open();
    const post = http.expectOne({ method: 'POST', url: createUrl });
    expect(post.request.body).toEqual({ experienceIds: selection });
    post.flush({ reference, expiresAt });
    harness.detectChanges();
    const link = dialog.querySelector<HTMLInputElement>('input[readonly]')!;
    expect(link.value).toBe(new URL(address, document.baseURI).href);
    expect(dialog.textContent).toContain('fino al');
    const close = dialog.querySelector<HTMLButtonElement>('.dialog-close')!;
    expect(close.querySelector('svg')).not.toBeNull();
    expect(close.textContent?.trim()).toBe('');
    expect(close.getAttribute('aria-label')).toBe('Chiudi');
    close.click();
    open();
    http.expectNone(createUrl);
    const socials = Array.from(dialog.querySelectorAll<HTMLAnchorElement>('.socials a'));
    expect(socials.map((item) => item.textContent?.trim())).toEqual([
      'WhatsApp',
      'Telegram',
      'Instagram',
      'Facebook',
    ]);
    const targets = socials.map((item) => new URL(item.href));
    expect(targets[0].searchParams.get('text')).toBe(link.value);
    expect(targets[1].searchParams.get('url')).toBe(link.value);
    expect(targets[2].pathname).toBe('/direct/inbox/');
    expect(targets[3].searchParams.get('u')).toBe(link.value);
    const writeText = vi.fn().mockResolvedValue(undefined);
    const previous = Object.getOwnPropertyDescriptor(navigator, 'clipboard');
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    try {
      const click = new MouseEvent('click', { cancelable: true });
      click.preventDefault();
      socials[2].dispatchEvent(click);
      await harness.fixture.whenStable();
      harness.detectChanges();
      expect(dialog.textContent).toContain('chat di Instagram');
      expect(writeText).toHaveBeenCalledWith(link.value);
      copy();
      await harness.fixture.whenStable();
      harness.detectChanges();
      expect(writeText).toHaveBeenCalledWith(link.value);
      expect(dialog.textContent).toContain('Link copiato');

      writeText.mockRejectedValueOnce(new Error('Clipboard unavailable'));
      copy();
      await harness.fixture.whenStable();
      harness.detectChanges();
      expect(dialog.textContent).toContain('Copialo manualmente');
      expect(link.selectionStart).toBe(0);
      expect(link.selectionEnd).toBe(link.value.length);
    } finally {
      if (previous) Object.defineProperty(navigator, 'clipboard', previous);
      else Reflect.deleteProperty(navigator, 'clipboard');
    }
    dialog.querySelector<HTMLButtonElement>('[aria-label="Chiudi"]')!.click();
    page.querySelector<HTMLButtonElement>('[aria-label="Sposta giù Passeggiata"]')!.click();
    harness.detectChanges();
    expect(dialog.querySelector('input[readonly]')).toBeNull();
    http.expectNone(createUrl);
    open();
    const revised = http.expectOne(createUrl);
    expect(revised.request.body.experienceIds).toEqual([experience.id, walk.id]);
    revised.flush({ reference, expiresAt });
  });

  it('cancels a stale link request and reports selections that became unavailable', async () => {
    const { harness, http, page, dialog, open } = await openHome();
    open();
    const original = http.expectOne(createUrl);
    expect(original.request.body).toEqual({ experienceIds: [] });
    dialog.close();
    page.querySelector<HTMLInputElement>('.route-variants input')!.click();
    harness.detectChanges();
    expect(original.cancelled).toBe(true);
    open();
    http
      .expectOne(createUrl)
      .flush({ detail: 'Aggiorna il percorso.' }, { status: 409, statusText: 'Conflict' });
    harness.detectChanges();
    expect(dialog.querySelector('[role="alert"]')?.textContent).toContain('Aggiorna il percorso');
    expect(dialog.querySelector('input')).toBeNull();
  });

  it('refreshes cancellation terms for singles without changing the order, cost or anonymous link', async () => {
    const { harness, http, page, dialog, open } = await openHome();
    const choice = page.querySelector<HTMLInputElement>('.variant-card input')!;
    expect(page.querySelector('.variant-card .cancellation')?.textContent).toContain(
      'in qualsiasi momento',
    );
    choice.click();
    harness.detectChanges();
    open();
    http.expectOne(createUrl).flush({ reference, expiresAt });
    harness.detectChanges();
    for (const [hours, label] of [
      [24, '24 ore prima'],
      [1, '1 ora prima'],
      [0, 'fino all’inizio'],
      [null, 'in qualsiasi momento'],
    ] as const) {
      dialog.close();
      page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
      http.expectOne('/api/itineraries/public/trip').flush({
        ...itinerary,
        variants: [walk, lunch, { ...experience, cancellationDeadlineHours: hours }],
      });
      harness.detectChanges();
      await harness.fixture.whenStable();
      expect(page.querySelector('.variant-card .cancellation')?.textContent).toContain(label);
      expect(dialog.querySelector('.summary-experiences .cancellation')?.textContent).toContain(
        label,
      );
      expect(dialog.querySelector('.route-total strong')?.textContent).toContain('12,50');
      expect(dialog.querySelector<HTMLInputElement>('input[readonly]')?.value).toContain(reference);
      http.expectNone(createUrl);
    }
    dialog.close();
    choice.click();
    harness.detectChanges();
    expect(page.querySelector('.variant-card.selected')).toBeNull();
  });

  it('restores US13 anonymously in visit order and excludes unavailable, free and unselected items from the paid average', async () => {
    const harness = await RouterTestingHarness.create(address);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne({ method: 'GET', url: openUrl }).flush({
      ...shared,
      itinerary: {
        ...itinerary,
        variants: [{ ...experience, cancellationDeadlineHours: 6 }, lunch, walk],
      },
      unavailableExperiences: ['Laboratorio'],
    });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.stops().map((stop) => stop.id)).toEqual(['a', walk.id, experience.id, 'b']);
    expect(map.fitExperiences()).toBe(true);
    expect(page.querySelector('h3')?.textContent).toContain(itinerary.title);
    expect(
      Array.from(page.querySelectorAll('.summary-experiences li span'), (node) => node.textContent),
    ).toEqual([walk.name, experience.name]);
    expect(page.querySelector('.route-total strong')?.textContent).toContain('12,50');
    expect(page.querySelector('.average')?.textContent).toContain('12,50');
    expect(page.querySelector('.summary-experiences')?.textContent).toContain('6 ore prima');
    expect(page.querySelector('.unavailable')?.textContent).toContain('Laboratorio');
    expect(page.querySelector('.breakdown details')?.textContent).toContain(lunch.name);
    expect(page.querySelector('.ring strong')?.textContent).toBe('4');
    http.expectNone('/api/session');
  });

  it('shows zero cost and the names of lost experiences when none remain approved', async () => {
    const harness = await RouterTestingHarness.create(address);
    TestBed.inject(HttpTestingController)
      .expectOne(openUrl)
      .flush({
        ...shared,
        itinerary: { ...collaboration, variants: [] },
        selectedExperienceIds: [],
        unavailableExperiences: [experience.name, walk.name],
      });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.route-total strong')?.textContent).toContain('Gratuita');
    expect(page.querySelector('.summary-experiences')).toBeNull();
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    expect(map.stops().map((stop) => stop.id)).toEqual(['a', 'b']);
    expect(page.querySelectorAll('.unavailable li')).toHaveLength(2);
    expect(page.querySelector('.average')).toBeNull();
  });

  it('discards the previous summary for withdrawn, expired and malformed references', async () => {
    const harness = await RouterTestingHarness.create(address);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(openUrl).flush(shared);
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain(itinerary.title);
    for (const status of [410, 404]) {
      const other = reference.slice(0, -3) + status;
      await harness.navigateByUrl('/riepilogo/' + other);
      expect(harness.routeNativeElement!.querySelector('app-route-summary')).toBeNull();
      http
        .expectOne('/api/itineraries/shared/' + other)
        .flush({ detail: 'Itinerario ritirato.' }, { status, statusText: 'Unavailable' });
      harness.detectChanges();
      expect(harness.routeNativeElement!.textContent).not.toContain(itinerary.title);
      expect(harness.routeNativeElement!.querySelector('[role="alert"]')?.textContent).toContain(
        status === 410 ? 'ritirato' : 'scaduto',
      );
    }
    for (const path of ['/riepilogo', '/riepilogo/invalid', address + '/more']) {
      await harness.navigateByUrl(path);
      expect(harness.routeNativeElement!.querySelector('[role="alert"]')?.textContent).toContain(
        'non è valido',
      );
      expect(harness.routeNativeElement!.querySelector('app-route-summary')).toBeNull();
    }
    http.expectNone(() => true);
  });

  it('allows a retry after a temporary failure', async () => {
    const harness = await RouterTestingHarness.create(address);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(openUrl).flush({}, { status: 503, statusText: 'Down' });
    harness.detectChanges();
    harness.routeNativeElement!.querySelector<HTMLButtonElement>('article button')!.click();
    http.expectOne(openUrl).flush(shared);
    harness.detectChanges();
    expect(harness.routeNativeElement!.textContent).toContain(itinerary.title);
  });
});
