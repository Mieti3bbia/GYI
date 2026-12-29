import { afterNextRender, DestroyRef, Directive, ElementRef, inject } from '@angular/core';

function enabledButton(target: EventTarget | null): HTMLButtonElement | null {
  return target instanceof Element ? target.closest<HTMLButtonElement>('button:enabled') : null;
}

function illuminate(event: PointerEvent): void {
  const button = enabledButton(event.target);
  if (!button) return;
  const rect = button.getBoundingClientRect();
  button.style.setProperty('--glow-x', `${event.clientX - rect.left}px`);
  button.style.setProperty('--glow-y', `${event.clientY - rect.top}px`);
}

function pulse(event: MouseEvent): void {
  const button = enabledButton(event.target);
  if (!button?.animate) return;
  const color = getComputedStyle(button).borderTopColor;
  button.animate(
    [
      { boxShadow: `0 0 0 0 color-mix(in srgb, ${color} 45%, #517aff55)` },
      { boxShadow: '0 0 0 9px transparent' },
    ],
    { duration: 390, easing: 'ease-out' },
  );
}

/** Delegate effects to the application root so routed views need no per-button listeners. */
@Directive()
export class ButtonEffects {
  constructor() {
    const root = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      if (!window.matchMedia) return;
      const motion = window.matchMedia('(prefers-reduced-motion: no-preference)');
      const hover = window.matchMedia('(hover: hover)');
      const listeners = new AbortController();
      const { signal } = listeners;
      root.addEventListener(
        'pointermove',
        (event) => {
          if (motion.matches && hover.matches && event.pointerType === 'mouse') illuminate(event);
        },
        { passive: true, signal },
      );
      root.addEventListener(
        'click',
        (event) => {
          if (motion.matches) pulse(event);
        },
        { signal },
      );
      destroyRef.onDestroy(() => listeners.abort());
    });
  }
}
