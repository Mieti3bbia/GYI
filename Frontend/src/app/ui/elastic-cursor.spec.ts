import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, vi } from 'vitest';
import { App } from '../app';

describe('Elastic cursor', () => {
  let media: EventTarget & { matches: boolean };

  beforeEach(() => {
    media = Object.assign(new EventTarget(), { matches: true });
    vi.stubGlobal('matchMedia', () => media);
    TestBed.configureTestingModule({ imports: [App], providers: [provideRouter([])] });
  });

  afterEach(() => vi.unstubAllGlobals());

  function mount() {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    const cursor = root.querySelector<HTMLElement>('app-elastic-cursor')!;
    const move = (target: Element = root, pointerType = 'mouse') =>
      target.dispatchEvent(
        new PointerEvent('pointermove', { bubbles: true, clientX: 48, clientY: 72, pointerType }),
      );
    return { fixture, root, cursor, move };
  }

  it('follows the mouse from the first frame and releases the listeners on teardown', async () => {
    const { fixture, cursor, move } = mount();
    expect(cursor.getAttribute('aria-hidden')).toBe('true');
    move();
    await vi.waitFor(() => expect(cursor.style.transform).toContain('translate3d(48px, 72px'));
    expect(cursor.classList.contains('visible')).toBe(true);
    window.dispatchEvent(new Event('blur'));
    expect(cursor.classList.contains('visible')).toBe(false);
    fixture.destroy();
    move(document.body);
    expect(cursor.classList.contains('visible')).toBe(false);
  });

  it('reacts to nested button targets and leaves the existing button glow in place', () => {
    const { root, cursor, move } = mount();
    const button = root.appendChild(document.createElement('button'));
    const label = button.appendChild(document.createElement('span'));
    move(label);
    expect(cursor.classList.contains('interactive')).toBe(true);
    expect(button.style.getPropertyValue('--glow-x')).toBe('48px');
    label.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, pointerType: 'mouse' }));
    expect(cursor.classList.contains('pressed')).toBe(true);
    window.dispatchEvent(new PointerEvent('pointerup'));
    expect(cursor.classList.contains('pressed')).toBe(false);
    button.className = 'theme-switch';
    move(label);
    expect(cursor.classList.contains('visible')).toBe(false);
  });

  it('hides for touch, pointer exit and changes to accessibility preferences', () => {
    const { root, cursor, move } = mount();
    const visible = () => cursor.classList.contains('visible');
    move();
    expect(visible()).toBe(true);
    document.documentElement.dispatchEvent(new PointerEvent('pointerleave'));
    expect(visible()).toBe(false);
    move();
    move(root, 'touch');
    expect(visible()).toBe(false);
    move();
    media.matches = false;
    media.dispatchEvent(new Event('change'));
    expect(visible()).toBe(false);
    move();
    expect(visible()).toBe(false);
    media.matches = true;
    move();
    media.dispatchEvent(new Event('change'));
    expect(visible()).toBe(true);
  });
});
