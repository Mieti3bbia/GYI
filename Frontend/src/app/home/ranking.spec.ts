import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { RouterTestingHarness } from '@angular/router/testing';
import { RouteMap } from '../map/route-map';
import { configureAppTests, dialogIn } from '../testing/app-test';
import { collaboration, experience } from '../testing/itinerary-fixtures';

const catalog = '/api/itineraries/public';
const trip = catalog + '/trip';
const tasting = { ...experience, averageScore: null, ratingCount: 0, position: 2 };
const walk = {
  ...experience,
  id: 'walk',
  name: 'Passeggiata',
  averageScore: 4,
  ratingCount: 2,
  position: 1,
};
const ranked = {
  ...collaboration,
  segments: [{ ...collaboration.segments[0], rankingEnabled: true }],
  variants: [walk, tasting],
};
const latest = {
  ...ranked,
  variants: [
    { ...tasting, averageScore: 5, ratingCount: 1, position: 1 },
    { ...walk, position: 2 },
  ],
};

describe('US14 · classifica delle esperienze', () => {
  configureAppTests();

  async function home() {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(catalog).flush([collaboration]);
    http.expectOne(trip).flush(ranked);
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const map = harness.routeDebugElement!.query(By.directive(RouteMap))
      .componentInstance as RouteMap;
    const mapped = () => map.stops().map((item) => item.id);
    const cards = () => Array.from(page.querySelectorAll<HTMLElement>('.variant-card'));
    const names = () => cards().map((card) => card.querySelector('strong')?.textContent?.trim());
    const click = (element: HTMLElement) => {
      element.click();
      harness.detectChanges();
    };
    const toggle = (index: number) => click(cards()[index].querySelector('input')!);
    const refresh = (data: object) => {
      window.dispatchEvent(new Event('focus'));
      http.expectOne(trip).flush(data);
      harness.detectChanges();
    };
    return { harness, http, page, mapped, cards, names, click, toggle, refresh };
  }

  it('displays positions, votes and unrated choices and refreshes the ranking after a vote', async () => {
    const { harness, http, page, mapped, cards, names, click, toggle } = await home();
    const dialog = dialogIn(page, '.ratings-dialog');
    expect(names()).toEqual([walk.name, tasting.name]);
    expect(cards().map((card) => card.querySelector('.rank')?.textContent)).toEqual(['#1', '#2']);
    expect(cards()[0].textContent).toContain('4,0');
    expect(cards()[0].textContent).toContain('2 voti');
    expect(cards()[1].textContent).toContain('Nessun voto');
    toggle(1);
    toggle(0);
    const order = ['a', walk.id, tasting.id, 'b'];
    expect(mapped()).toEqual(order);
    const date = cards()[1].querySelector<HTMLInputElement>('app-visit-date input')!;
    date.value = '2030-07-08T14:00';
    date.dispatchEvent(new Event('input'));
    const total = page.querySelector('.route-total')?.textContent;
    const ratings = '/api/economic-stops/experience/ratings';
    click(cards()[1].querySelector<HTMLButtonElement>('.rating-trigger')!);
    http.expectOne(ratings).flush({ averageScore: null, ratingCount: 0, comments: [], mine: null });
    harness.detectChanges();
    http.expectNone(trip);
    click(dialog.querySelector<HTMLInputElement>('input[value="5"]')!);
    click(dialog.querySelector<HTMLButtonElement>('button[type=submit]')!);
    http.expectOne({ method: 'PUT', url: ratings + '/mine' }).flush(null);
    http
      .expectOne(ratings)
      .flush({ averageScore: 5, ratingCount: 1, comments: [], mine: { score: 5 } });
    http.expectOne(trip).flush(latest);
    harness.detectChanges();
    expect(names()).toEqual([tasting.name, walk.name]);
    expect(cards()[0].textContent).toContain('5,0');
    expect(mapped()).toEqual(order);
    expect(page.querySelector('.route-total')?.textContent).toBe(total);
    expect(cards()[0].querySelector<HTMLInputElement>('app-visit-date input')?.value).toBe(
      '2030-07-08T14:00',
    );
  });

  it('changes the personal order without moving ranked cards and restores catalog order on disable', async () => {
    const { page, mapped, names, click, toggle, refresh } = await home();
    toggle(0);
    toggle(1);
    click(page.querySelector<HTMLButtonElement>('[aria-label="Sposta su Degustazione"]')!);
    expect(names()).toEqual([walk.name, tasting.name]);
    expect(mapped()).toEqual(['a', tasting.id, walk.id, 'b']);
    refresh({ ...collaboration, variants: [{ ...walk, position: null }, experience] });
    expect(names()).toEqual([walk.name, tasting.name]);
    expect(page.querySelector('.rank')).toBeNull();
    expect(page.querySelector('.ranking-heading')).toBeNull();
    expect(mapped()).toEqual(['a', tasting.id, walk.id, 'b']);
    click(page.querySelector<HTMLButtonElement>('[aria-label="Sposta su Passeggiata"]')!);
    expect(names()).toEqual([walk.name, tasting.name]);
    expect(mapped()).toEqual(['a', walk.id, tasting.id, 'b']);
  });

  it('removes unavailable selections and discovers approved experiences again on an empty ranked leg', async () => {
    const { page, mapped, cards, names, toggle, refresh } = await home();
    toggle(0);
    toggle(1);
    refresh({ ...ranked, variants: [{ ...tasting, position: 1 }] });
    expect(names()).toEqual([tasting.name]);
    expect(cards()[0].querySelector('.rank')?.textContent).toBe('#1');
    expect(mapped()).toEqual(['a', tasting.id, 'b']);
    refresh({ ...ranked, variants: [] });
    expect(page.querySelector('.route-variants')).toBeNull();
    expect(mapped()).toEqual(['a', 'b']);
    refresh(latest);
    expect(names()).toEqual([tasting.name, walk.name]);
    expect(page.querySelector('.variant-card.selected')).toBeNull();
    expect(mapped()).toEqual(['a', 'b']);
  });
});
