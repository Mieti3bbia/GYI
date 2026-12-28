import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { configureAppTests, dialogIn, openOperator } from '../testing/app-test';
import { collaboration, experience, pendingExperience } from '../testing/itinerary-fixtures';

const proposals = '/api/economic-stops';
const mine = proposals + '/mine';
const deadline = mine + '/experience/cancellation-deadline';
const detail = '/api/itineraries/public/trip';

describe('US11 · cancellation terms', () => {
  configureAppTests();

  async function workspace(status = 'approved') {
    const http = TestBed.inject(HttpTestingController);
    const harness = await openOperator(http);
    const refresh = (hours: number | null) => {
      http.expectOne(proposals + '/open').flush([collaboration]);
      http.expectOne(mine).flush([
        {
          ...pendingExperience,
          status,
          stop: { ...experience, cancellationDeadlineHours: hours },
        },
      ]);
      harness.detectChanges();
    };
    http
      .expectOne(proposals + '/notifications')
      .flush({ caps: [], notifications: [], notificationsEnabled: true });
    refresh(12);
    const page = harness.routeNativeElement!;
    const composer = page.querySelector<HTMLElement>('#operator-compose')!;
    const submit = composer.querySelector<HTMLButtonElement>('button[type=submit]')!;
    const fill = (id: string, value: string, event = 'input') => {
      const field = page.querySelector<HTMLInputElement>('#' + id)!;
      field.value = value;
      field.dispatchEvent(new Event(event, { bubbles: true }));
      harness.detectChanges();
    };
    return { harness, http, page, composer, submit, fill, refresh };
  }

  it('rejects invalid text and sends zero as an integer on a new free experience', async () => {
    const { harness, http, page, composer, submit, fill } = await workspace();
    page.querySelector<HTMLButtonElement>('.new-experience')!.click();
    harness.detectChanges();
    fill('economic-itinerary', collaboration.id, 'change');
    http.expectOne(detail).flush(collaboration);
    harness.detectChanges();
    fill('economic-segment', '1', 'change');
    fill('economic-name', experience.name);
    fill('economic-description', experience.description);
    fill('economic-latitude', '43');
    fill('economic-longitude', '13');
    composer.querySelector<HTMLInputElement>('[value=Free]')!.click();
    harness.detectChanges();
    expect(submit.disabled).toBe(false);
    for (const invalid of ['-1', '2.5', '12h', 'test', '2147483648']) {
      fill('economic-cancellation-deadline', invalid);
      expect(submit.disabled).toBe(true);
      expect(composer.querySelector('app-deadline-field [role=alert]')?.textContent).toContain(
        'intero',
      );
    }
    http.expectNone(proposals);
    fill('economic-cancellation-deadline', '0');
    submit.click();
    const create = http.expectOne({ method: 'POST', url: proposals });
    expect(create.request.body).toMatchObject({ price: 0, cancellationDeadlineHours: 0 });
    create.flush({ id: 'new', status: 'pending' }, { status: 201, statusText: 'Created' });
    http.expectOne(proposals + '/open').flush([collaboration]);
    http.expectOne(mine).flush([]);
  });

  it('edits just the deadline on the same approved version and still submits content for review', async () => {
    const { harness, http, page, composer, submit, fill, refresh } = await workspace();
    page.querySelector<HTMLButtonElement>('button[aria-label="Modifica Degustazione"]')!.click();
    http.expectOne(detail).flush(collaboration);
    harness.detectChanges();
    const id = 'economic-cancellation-deadline';
    expect(composer.querySelector<HTMLInputElement>('#' + id)!.value).toBe('12');
    expect(submit.disabled).toBe(true);
    for (const hours of [24, 0, null]) {
      fill(id, hours?.toString() ?? '');
      expect(submit.textContent).toContain('Salva termine');
      submit.click();
      const change = http.expectOne({ method: 'PUT', url: deadline });
      expect(change.request.body).toEqual({ cancellationDeadlineHours: hours });
      change.flush(null, { status: 204, statusText: 'No Content' });
      refresh(hours);
      expect(composer.textContent).toContain('stato della proposta è invariato');
      expect(submit.disabled).toBe(true);
    }
    fill(id, '4');
    fill('economic-price', '14');
    submit.click();
    const update = http.expectOne({ method: 'PUT', url: mine + '/experience' });
    expect(update.request.body).toMatchObject({
      price: 14,
      revision: 1,
      cancellationDeadlineHours: 4,
    });
    update.flush(null, { status: 204, statusText: 'No Content' });
    refresh(4);
    expect(composer.textContent).toContain('Modifica inviata e in attesa di approvazione');
  });

  it('omits an untouched term on a content edit so changes in another tab survive', async () => {
    const { harness, http, page, submit, fill, refresh } = await workspace();
    page.querySelector<HTMLButtonElement>('button[aria-label="Modifica Degustazione"]')!.click();
    http.expectOne(detail).flush(collaboration);
    harness.detectChanges();
    fill('economic-description', 'Visita guidata');
    submit.click();
    const request = http.expectOne({ method: 'PUT', url: mine + '/experience' });
    expect(request.request.body).not.toHaveProperty('cancellationDeadlineHours');
    request.flush(null, { status: 204, statusText: 'No Content' });
    refresh(18);
  });

  it('allows clearing a term on a rejected proposal without a resubmission and retries a failed write', async () => {
    const { harness, http, page, fill, refresh } = await workspace('rejected');
    const dialog = dialogIn(page, '#deadline-dialog');
    const trigger = page.querySelector<HTMLButtonElement>('.deadline-trigger')!;
    expect(trigger.textContent).toContain('12 h prima');
    trigger.click();
    harness.detectChanges();
    const save = dialog.querySelector<HTMLButtonElement>('button[type=submit]')!;
    expect(dialog.open).toBe(true);
    expect(save.disabled).toBe(true);
    fill('proposal-deadline', 'zero');
    expect(save.disabled).toBe(true);
    dialog.querySelector<HTMLButtonElement>('button.secondary:not(.dialog-close)')!.click();
    harness.detectChanges();
    save.click();
    const update = http.expectOne({ method: 'PUT', url: deadline });
    expect(update.request.body).toEqual({ cancellationDeadlineHours: null });
    update.flush({}, { status: 503, statusText: 'Unavailable' });
    harness.detectChanges();
    expect(dialog.querySelector('[role=alert]')?.textContent).toContain('Riprova');
    save.click();
    http.expectOne(deadline).flush(null, { status: 204, statusText: 'No Content' });
    refresh(null);
    expect(dialog.open).toBe(false);
    expect(page.querySelector('.deadline-trigger')?.textContent).toContain('Sempre');
    expect(page.querySelector('.proposal-table .status-tag')?.textContent).toContain('Rifiutata');
  });
});
