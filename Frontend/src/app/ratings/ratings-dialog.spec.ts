import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RouterTestingHarness } from '@angular/router/testing';
import { configureAppTests, dialogIn, loginEditor } from '../testing/app-test';
import { collaboration, experience, pendingExperience } from '../testing/itinerary-fixtures';

const catalog = '/api/itineraries/public';
const path = '/api/economic-stops/experience/ratings';
const editorPath = '/api/economic-stops/itinerary/trip/experience/ratings';
const empty = { averageScore: null, ratingCount: 0, mine: null, comments: [] };
const mine = { score: 4, comment: 'Ottima guida', commentHidden: false };
const entry = { score: 4, comment: mine.comment, updatedAt: '2026-12-27T13:15:00Z' };
const rated = { averageScore: 4, ratingCount: 1, mine, comments: [entry] };
const stats = { averageScore: 4.5, ratingCount: 2 };

describe('US13 · valutazioni delle esperienze', () => {
  configureAppTests();

  function controls(harness: RouterTestingHarness) {
    const page = harness.routeNativeElement!;
    const dialog = dialogIn(page, '.ratings-dialog');
    const trigger = page.querySelector<HTMLButtonElement>('.rating-trigger')!;
    const click = (selector: string) => {
      dialog.querySelector<HTMLElement>(selector)!.click();
      harness.detectChanges();
    };
    const enter = (value: string) => {
      const field = dialog.querySelector('textarea')!;
      field.value = value;
      field.dispatchEvent(new Event('input'));
      harness.detectChanges();
    };
    const submit = () => dialog.querySelector<HTMLButtonElement>('button[type=submit]')!;
    const http = TestBed.inject(HttpTestingController);
    const refresh = (data: object, url = path) => {
      http.expectOne({ method: 'GET', url }).flush(data);
      harness.detectChanges();
    };
    return { harness, http, page, dialog, trigger, click, enter, submit, refresh };
  }

  async function home() {
    const harness = await RouterTestingHarness.create('/home');
    const http = TestBed.inject(HttpTestingController);
    http.expectOne(catalog).flush([collaboration]);
    http.expectOne(catalog + '/trip').flush({
      ...collaboration,
      variants: [experience, { ...experience, ...stats, id: 'walk', name: 'Passeggiata' }],
    });
    harness.detectChanges();
    return controls(harness);
  }

  async function editor() {
    await loginEditor();
    const harness = await RouterTestingHarness.create('/editor/trip');
    TestBed.inject(HttpTestingController)
      .expectOne('/api/itineraries/trip')
      .flush({
        ...collaboration,
        proposals: [
          { ...pendingExperience, status: 'approved', stop: { ...experience, ...stats } },
        ],
      });
    harness.detectChanges();
    return controls(harness);
  }

  it('loads ratings on demand, submits a vote and updates the card without selecting it', async () => {
    const { http, page, dialog, trigger, click, enter, submit, refresh } = await home();
    http.expectNone(path);
    expect(trigger.textContent).toContain('Nessun voto');
    expect(page.querySelectorAll('.rating-trigger')[1].textContent).toContain('4,5');
    trigger.click();
    refresh(empty);
    expect(dialog.open).toBe(true);
    expect(submit().disabled).toBe(true);
    click('input[value="4"]');
    enter('🌼'.repeat(500));
    expect(submit().disabled).toBe(false);
    enter('🌼'.repeat(501));
    expect(submit().disabled).toBe(true);
    expect(dialog.querySelector('[role=alert]')?.textContent).toContain('500');
    enter('  Ottima guida  ');
    click('button[type=submit]');
    const vote = http.expectOne({ method: 'PUT', url: path + '/mine' });
    expect(vote.request.body).toEqual({ score: 4, comment: mine.comment });
    expect(submit().disabled).toBe(true);
    vote.flush(null);
    refresh(rated);
    expect(trigger.textContent).toContain('4,0');
    expect(trigger.textContent).toContain('1 voto');
    expect(dialog.querySelector('article')?.textContent).toContain(mine.comment);
    expect(dialog.querySelector('article button')).toBeNull();
    expect(page.querySelector<HTMLInputElement>('.variant-card input')!.checked).toBe(false);
    expect(page.querySelector('app-visit-date')).toBeNull();
  });

  it('prefills the session vote, allows a score only and confirms removal', async () => {
    const { http, dialog, trigger, click, enter, refresh } = await home();
    trigger.click();
    refresh(rated);
    expect(dialog.querySelector<HTMLInputElement>('input:checked')?.value).toBe('4');
    expect(dialog.querySelector('textarea')?.value).toBe(mine.comment);
    click('input[value="5"]');
    enter(' ');
    click('button[type=submit]');
    const edit = http.expectOne({ method: 'PUT', url: path + '/mine' });
    expect(edit.request.body).toEqual({ score: 5, comment: null });
    edit.flush(null);
    refresh({
      ...empty,
      ratingCount: 1,
      averageScore: 5,
      mine: { ...mine, score: 5, comment: null },
    });
    expect(trigger.textContent).toContain('5,0');
    click('button.action-danger');
    http.expectNone(path + '/mine');
    click('button.action-danger');
    http.expectOne({ method: 'DELETE', url: path + '/mine' }).flush(null);
    refresh(empty);
    expect(trigger.textContent).toContain('Nessun voto');
    expect(dialog.querySelector('button.action-danger')).toBeNull();
    expect(dialog.querySelector('input:checked')).toBeNull();
  });

  it('refreshes other visitors’ ratings without losing the selection, visit input or price', async () => {
    const { harness, http, page, trigger } = await home();
    const selected = page.querySelector<HTMLInputElement>('.variant-card input[type=checkbox]')!;
    selected.click();
    harness.detectChanges();
    const date = page.querySelector<HTMLInputElement>('app-visit-date input')!;
    date.value = '2030-07-08T14:00';
    date.dispatchEvent(new Event('input'));
    const total = page.querySelector('.route-total')!.textContent;
    window.dispatchEvent(new Event('focus'));
    http.expectOne(catalog + '/trip').flush({
      ...collaboration,
      variants: [
        { ...experience, ...stats },
        { ...experience, id: 'walk', name: 'Passeggiata' },
      ],
    });
    harness.detectChanges();
    expect(trigger.textContent).toContain('4,5');
    expect(selected.checked).toBe(true);
    expect(page.querySelector<HTMLInputElement>('app-visit-date input')?.value).toBe(
      '2030-07-08T14:00',
    );
    expect(page.querySelector('.route-total')!.textContent).toBe(total);
  });

  it('cancels a slow read on close and isolates drafts and errors by experience', async () => {
    const { page, harness, http, dialog, trigger, refresh, click, enter } = await home();
    trigger.click();
    const pending = http.expectOne(path);
    dialog.close();
    expect(pending.cancelled).toBe(true);
    trigger.click();
    refresh(empty);
    click('input[value="3"]');
    enter('Bozza');
    click('button[type=submit]');
    http.expectOne(path + '/mine').flush(null, { status: 404, statusText: 'Not Found' });
    harness.detectChanges();
    expect(dialog.querySelector('[role=alert]')?.textContent).toContain('cambiati');
    expect(dialog.querySelector('textarea')?.value).toBe('Bozza');
    dialog.close();
    page.querySelectorAll<HTMLButtonElement>('.rating-trigger')[1].click();
    refresh({ ...empty, ...stats }, '/api/economic-stops/walk/ratings');
    expect(dialog.querySelector('textarea')?.value).toBe('');
    expect(dialog.querySelector('input:checked')).toBeNull();
    expect(dialog.querySelector('[role=alert]')).toBeNull();
  });

  it('keeps the existing score visible to the author after moderation', async () => {
    const { dialog, trigger, refresh } = await home();
    trigger.click();
    refresh({ ...rated, mine: { score: 4, comment: null, commentHidden: true }, comments: [] });
    expect(dialog.textContent).toContain('nascosto');
    expect(dialog.querySelector<HTMLInputElement>('input:checked')?.value).toBe('4');
    expect(dialog.querySelector('article')).toBeNull();
    expect(dialog.querySelector('textarea')?.value).toBe('');
  });

  it('keeps unsaved changes when deletion is cancelled and clears them after a fresh read', async () => {
    const { harness, http, dialog, trigger, refresh, click, enter } = await home();
    trigger.click();
    refresh(rated);
    click('input[value="2"]');
    enter('Da completare');
    click('button.action-danger');
    click('form .actions button.secondary');
    expect(dialog.querySelector('textarea')?.value).toBe('Da completare');
    expect(dialog.querySelector<HTMLInputElement>('input:checked')?.value).toBe('2');
    dialog.close();
    trigger.click();
    http.expectOne(path).flush(null, { status: 503, statusText: 'Unavailable' });
    harness.detectChanges();
    expect(dialog.querySelector('textarea')).toBeNull();
    click('button.secondary:not(.dialog-close)');
    refresh(rated);
    expect(dialog.querySelector('textarea')?.value).toBe(mine.comment);
    expect(dialog.querySelector<HTMLInputElement>('input:checked')?.value).toBe('4');
  });

  it('clears the moderation reason and error when the editor targets a different comment', async () => {
    const { harness, http, dialog, trigger, click, enter, submit, refresh } = await editor();
    trigger.click();
    refresh(
      {
        ...stats,
        comments: [
          { ...entry, commentId: 'first' },
          { ...entry, commentId: 'second', comment: 'Altro testo' },
        ],
      },
      editorPath,
    );
    click('article button');
    enter('Prima motivazione');
    click('button[type=submit]');
    http
      .expectOne(editorPath + '/first/hide')
      .flush(null, { status: 404, statusText: 'Not Found' });
    harness.detectChanges();
    expect(dialog.querySelector('[role=alert]')?.textContent).toContain('cambiati');
    click('article:last-child button');
    expect(dialog.querySelector('[role=alert]')).toBeNull();
    expect(dialog.querySelector('textarea')?.value).toBe('');
    expect(submit().disabled).toBe(true);
    enter('Seconda motivazione');
    click('button[type=submit]');
    const hide = http.expectOne({ method: 'PUT', url: editorPath + '/second/hide' });
    expect(hide.request.body).toEqual({ reason: 'Seconda motivazione' });
    hide.flush(null);
    refresh(empty, editorPath);
  });

  it('moderates a comment from its proposal with a mandatory reason, preserving the score', async () => {
    const { http, dialog, trigger, click, enter, submit, refresh } = await editor();
    const comment = { ...entry, commentId: 'message' };
    trigger.click();
    refresh({ ...stats, comments: [comment] }, editorPath);
    expect(dialog.querySelector('.vote')).toBeNull();
    click('article button');
    enter('  ');
    expect(submit().disabled).toBe(true);
    enter(' Offensivo ');
    click('button[type=submit]');
    const hide = http.expectOne({ method: 'PUT', url: editorPath + '/message/hide' });
    expect(hide.request.body).toEqual({ reason: 'Offensivo' });
    hide.flush(null);
    refresh({ ...stats, comments: [{ ...comment, hiddenReason: 'Offensivo' }] }, editorPath);
    expect(dialog.querySelector('.hidden-reason')?.textContent).toContain('Offensivo');
    expect(dialog.querySelector('article button')).toBeNull();
    expect(trigger.textContent).toContain('4,5');
    expect(trigger.textContent).toContain('2 voti');
  });
});
