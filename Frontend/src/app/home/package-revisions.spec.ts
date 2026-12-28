import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import type { ExperiencePackage, ItineraryDetail } from '../api/itinerary';
import { configureAppTests, dialogIn } from '../testing/app-test';
import { collaboration, experience } from '../testing/itinerary-fixtures';
import { VisitPlan } from './visit-plan';

const lunch = { ...experience, id: 'lunch', name: 'Pranzo', price: 30 };
const walk = { ...experience, id: 'walk', name: 'Passeggiata', price: 16 };
const original: ExperiencePackage = {
  id: 'package',
  revision: 1,
  name: 'Mangiare al borgo',
  price: 35,
  status: 'approved',
  itineraryId: collaboration.id,
  itineraryTitle: collaboration.title,
  departureStopId: 'a',
  arrivalStopId: 'b',
  departureName: 'Rocca',
  arrivalName: 'Museo',
  experiences: [experience, lunch],
  experienceIds: [experience.id, lunch.id],
  individualTotal: 42.5,
};
const revised: ExperiencePackage = {
  ...original,
  revision: 2,
  name: 'Pranzo e passeggiata',
  price: 31,
  experiences: [lunch, walk],
  experienceIds: [lunch.id, walk.id],
  individualTotal: 46,
};
const detail = (packages: ExperiencePackage[]): ItineraryDetail => ({
  ...collaboration,
  status: 'confirmed',
  theme: null,
  geographicArea: 'Marche',
  description: 'Itinerario',
  stops: collaboration.stops.map((stop) => ({
    ...stop,
    price: 0,
    cap: null,
    municipality: null,
    province: null,
    sourceUrl: null,
    description: '',
  })),
  variants: [experience, lunch, walk],
  packages,
});
const expected = {
  id: 'package',
  name: revised.name,
  previousRevision: 1,
  revision: 2,
  previousPrice: 35,
  newPrice: 31,
};

describe('US10 · selected package revisions', () => {
  it('updates members and price once, preserves the original reference and allows immediate deselection', () => {
    const plan = new VisitPlan();
    plan.restore(detail([original]), [walk.id], [original.id]);
    expect(plan.costs().total).toBe(51);
    plan.refresh(detail([revised]));
    expect(plan.modifiedPackages().get(original.id)).toEqual(expected);
    expect(plan.unavailablePackages()).toEqual([]);
    expect(plan.costs().total).toBe(31);
    expect(plan.mappedStops().map((item) => item.id)).toEqual(['a', 'lunch', 'walk', 'b']);
    expect(plan.economicStops()).toEqual([]);
    plan.refresh(detail([{ ...revised, revision: 4, price: 32 }]));
    expect(plan.modifiedPackages().get(original.id)).toMatchObject({
      previousPrice: 35,
      newPrice: 32,
    });
    plan.selectPackage(original.id, false);
    expect(plan.costs().total).toBe(0);
    expect(plan.modifiedPackages().size).toBe(0);
    plan.selectPackage(original.id, true);
    expect(plan.costs().total).toBe(32);
    expect(plan.modifiedPackages().size).toBe(0);
  });

  it('keeps unavailable packages distinct from changed versions and permits selection after repair', () => {
    const plan = new VisitPlan();
    plan.restore(detail([original]), [], [original.id]);
    plan.refresh(detail([]));
    expect(plan.costs().total).toBe(0);
    expect(plan.unavailablePackages()).toEqual([original.name]);
    expect(plan.modifiedPackages().size).toBe(0);
    plan.refresh(detail([revised]));
    expect(plan.unavailablePackages()).toEqual([]);
    plan.selectPackage(revised.id, true);
    expect(plan.costs().total).toBe(31);
  });
});

describe('US10 · package summaries', () => {
  configureAppTests();
  const reference = '8b60c10b-f9d7-444c-82bc-145c0a6de996';
  const expiresAt = new Date(Date.now() + 86400000).toISOString();

  it('shows each new cancellation deadline inside a package without marking the offer as revised', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    const path = '/api/itineraries/public/trip';
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    http.expectOne(path).flush(detail([original]));
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '#route-summary');
    page.querySelector<HTMLInputElement>('.package-option input')!.click();
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
    http.expectOne(path).flush({
      ...detail([original]),
      variants: [
        { ...experience, cancellationDeadlineHours: 12 },
        { ...lunch, cancellationDeadlineHours: 0 },
        walk,
      ],
    });
    harness.detectChanges();
    await harness.fixture.whenStable();
    const share = http.expectOne(path + '/shares');
    expect(share.request.body).toEqual({ experienceIds: [], packageIds: [original.id] });
    share.flush({ reference, expiresAt });
    const content = dialog.querySelector('.summary-package')!.textContent;
    expect(content).toContain('12 ore prima');
    expect(content).toContain('fino all’inizio');
    expect(dialog.querySelector('.modified-package')).toBeNull();
    expect(dialog.querySelector('.route-total')?.textContent).toContain('35,00');
  });

  it('rechecks the package on opening the dialog and sends the selected revision without a client price', async () => {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/itineraries/public').flush([collaboration]);
    http.expectOne('/api/itineraries/public/trip').flush(detail([original]));
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '#route-summary');
    const option = () => page.querySelector<HTMLInputElement>('.package-option input')!;
    option().click();
    harness.detectChanges();
    page.querySelector<HTMLButtonElement>('.summary-trigger')!.click();
    http.expectOne('/api/itineraries/public/trip').flush(detail([revised]));
    harness.detectChanges();
    await harness.fixture.whenStable();
    const share = http.expectOne('/api/itineraries/public/trip/shares');
    expect(share.request.body).toEqual({
      experienceIds: [],
      packageIds: ['package'],
      packageRevisions: [1],
    });
    share.flush({ reference, expiresAt });
    expect(dialog.querySelector('.modified-package')?.textContent).toMatch(/35,00.*31,00/);
    expect(option().checked).toBe(true);
    dialog.close();
    option().click();
    harness.detectChanges();
    expect(page.querySelector('.modified-price')).toBeNull();
    expect(page.querySelector('.timeline-summary .route-total')?.textContent).not.toContain(
      '31,00',
    );
  });

  it('renders the same price comparison for an anonymous link', async () => {
    const harness = await RouterTestingHarness.create('/riepilogo/' + reference);
    TestBed.inject(HttpTestingController)
      .expectOne('/api/itineraries/shared/' + reference)
      .flush({
        itinerary: detail([revised]),
        selectedExperienceIds: [],
        unavailableExperiences: [],
        selectedPackageIds: ['package'],
        modifiedPackages: [expected],
        expiresAt,
      });
    harness.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('.modified-package')?.textContent).toMatch(/35,00.*31,00/);
    expect(page.querySelector('.route-total strong')?.textContent).toContain('31,00');
    expect(page.querySelector('.summary-package')?.textContent).toContain(walk.name);
  });
});
