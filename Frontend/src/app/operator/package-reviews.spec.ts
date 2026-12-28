import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { PackageReview } from '../editor/package-review';
import { configureAppTests, openOperator } from '../testing/app-test';
import { collaboration, experience, pendingExperience } from '../testing/itinerary-fixtures';
import { OperatorPackages } from './operator-packages';

const second = { ...experience, id: 'second', name: 'Pranzo', price: 30 };
const live = {
  ...pendingExperience,
  status: 'approved',
  id: 'bundle',
  name: 'Visita al borgo',
  price: 34,
  departureStopId: 'a',
  arrivalStopId: 'b',
  experiences: [experience, second],
  experienceIds: [experience.id, second.id],
  individualTotal: 42.5,
};
const pending = {
  ...live,
  status: 'pending',
  revision: 2,
  activeVersion: live,
  price: 29,
  name: 'Nuova visita',
};

describe('US10 · workspaces', () => {
  configureAppTests();

  it('delivers the reason to the owner without offering to resubmit a single experience', async () => {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    http.expectOne('/api/economic-stops/mine').flush([]);
    http.expectOne('/api/economic-stops/notifications').flush({
      caps: [],
      notificationsEnabled: true,
      notifications: [
        {
          id: 'notice',
          itineraryId: 'trip',
          itineraryTitle: collaboration.title,
          read: false,
          open: true,
          outcome: 'rejected',
          rejectionReason: 'Specifica le attività',
          createdAt: '2026-01-03T10:00:00Z',
          packageId: 'bundle',
          packageRevision: 2,
          proposalName: pending.name,
          matchingCaps: [],
        },
      ],
    });
    harness.detectChanges();
    const inbox = harness.routeNativeElement!.querySelector('#operator-inbox')!;
    expect(inbox.textContent).toContain('Modifica rifiutata');
    expect(inbox.textContent).toContain('Versione 2');
    expect(inbox.textContent).toContain('Specifica le attività');
    expect(inbox.textContent).toContain('Storico versioni');
    expect(inbox.textContent).not.toContain('Proponi una tappa');
    expect(inbox.textContent).not.toContain('Riproponi');
  });

  it('disables a second modification and loads the operator history on demand', () => {
    const fixture = TestBed.createComponent(OperatorPackages);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/packages/mine').flush([pending]);
    http
      .expectOne('/api/economic-stops/mine')
      .flush(
        [experience, second].map((stop) => ({ ...pendingExperience, status: 'approved', stop })),
      );
    http.expectOne('/api/economic-stops/open').flush([collaboration]);
    fixture.detectChanges();
    const page: HTMLElement = fixture.nativeElement;
    expect(page.querySelector('.live')?.textContent).toContain(live.name);
    expect(page.querySelector<HTMLButtonElement>('.action-edit')?.disabled).toBe(true);
    expect(page.textContent).toContain('Attendi la decisione');
    http.expectNone('/api/packages/mine/bundle/history');
    const details = page.querySelector<HTMLDetailsElement>('app-package-history details')!;
    details.open = true;
    details.dispatchEvent(new Event('toggle'));
    http.expectOne('/api/packages/mine/bundle/history').flush([
      {
        package: live,
        authorName: 'Operatore di prova',
        createdAt: '2026-01-01T10:00:00Z',
        reviewedAt: '2026-01-02T10:00:00Z',
        outcome: 'approved',
      },
    ]);
    fixture.detectChanges();
    expect(details.textContent).toContain('Operatore di prova');
    expect(details.textContent).toContain('Versione 1');
  });

  it('compares the live and pending offer and reviews only the submitted version', () => {
    const fixture = TestBed.createComponent(PackageReview);
    fixture.componentRef.setInput('packages', [pending]);
    fixture.componentRef.setInput('open', true);
    fixture.detectChanges();
    const page: HTMLElement = fixture.nativeElement;
    expect(page.querySelector('.live')?.textContent).toContain('34,00');
    expect(page.querySelector('.price')?.textContent).toContain('29,00');
    page.querySelector<HTMLButtonElement>('.action-positive')!.click();
    const review = TestBed.inject(HttpTestingController).expectOne({
      method: 'PUT',
      url: '/api/packages/itinerary/trip/bundle',
    });
    expect(review.request.body).toEqual({ approve: true, revision: 2 });
    review.flush(null);
  });
});
