import { DOCUMENT } from '@angular/common';
import { afterNextRender, Component, DestroyRef, ElementRef, inject } from '@angular/core';

@Component({
  selector: 'app-elastic-cursor',
  template: '',
  host: { 'aria-hidden': 'true' },
  styles: `
    :host {
      position: fixed;
      z-index: 2000;
      inset: 0 auto auto 0;
      margin: 0;
      padding: 0;
      border: 0;
      background: transparent;
      width: 1.15rem;
      aspect-ratio: 1;
      mix-blend-mode: difference;
      opacity: 0;
      pointer-events: none;
      transition: opacity 140ms ease;
    }

    :host::before {
      display: block;
      height: 100%;
      border-radius: 50%;
      background: #fff;
      transition: scale 160ms ease;
      content: '';
    }

    :host(.visible) {
      opacity: 1;
    }
    :host(.interactive)::before {
      scale: 1.12;
    }
    :host(.pressed)::before {
      scale: 0.8;
    }

    @media (prefers-reduced-motion: reduce), (forced-colors: active) {
      :host {
        display: none;
      }
    }
  `,
})
export class ElasticCursor {
  private readonly document = inject(DOCUMENT);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    afterNextRender(() => {
      const view = this.document.defaultView;
      if (!view?.matchMedia) return;

      const enabled = view.matchMedia(
        '(any-pointer: fine) and (prefers-reduced-motion: no-preference)',
      );
      const listeners = new AbortController();
      let frame: number | undefined;
      let visible = false;
      let x = 0;
      let y = 0;
      let targetX = 0;
      let targetY = 0;
      let angle = 0;
      let previousTime = 0;

      // Modal dialogs sit above ordinary fixed elements, regardless of z-index.
      let activeDialog: Element | null = null;
      const syncLayer = (dialog: Element | null) => {
        if (dialog === activeDialog || !this.host.showPopover) return;
        this.host.removeAttribute('popover');
        activeDialog = dialog;
        if (dialog) {
          this.host.popover = 'manual';
          this.host.showPopover();
        }
      };
      const hide = () => {
        syncLayer(null);
        visible = false;
        this.host.classList.remove('visible', 'interactive', 'pressed');
        if (frame !== undefined) view.cancelAnimationFrame(frame);
        frame = undefined;
        previousTime = 0;
      };

      const draw = (time: number) => {
        frame = undefined;
        const dx = targetX - x;
        const dy = targetY - y;
        const distance = Math.hypot(dx, dy);
        const elapsed = previousTime ? Math.min(time - previousTime, 40) : 16;
        const ease = 1 - Math.exp(-elapsed / 46);
        previousTime = time;
        x += dx * ease;
        y += dy * ease;
        if (distance > 1) angle = Math.atan2(dy, dx);

        const stretch = Math.min(distance / 135, 0.65);
        this.host.style.transform = `translate3d(${x}px, ${y}px, 0) translate(-50%, -50%) rotate(${angle}rad) scale(${1 + stretch}, ${1 / (1 + stretch)})`;
        if (distance > 0.25) frame = view.requestAnimationFrame(draw);
        else previousTime = 0;
      };

      this.document.addEventListener(
        'pointermove',
        (event) => {
          if (!enabled.matches || event.pointerType !== 'mouse') {
            hide();
            return;
          }
          const target = event.target instanceof Element ? event.target : null;
          if (target?.closest('.leaflet-dragging, .login-trigger, .theme-switch')) {
            hide();
            return;
          }

          syncLayer(target?.closest('dialog[open]') ?? null);
          targetX = event.clientX;
          targetY = event.clientY;
          if (!visible) {
            x = targetX;
            y = targetY;
            visible = true;
            this.host.classList.add('visible');
          }
          this.host.classList.toggle(
            'interactive',
            Boolean(target?.closest('a[href], button:enabled, [role="button"]')),
          );
          frame ??= view.requestAnimationFrame(draw);
        },
        { passive: true, signal: listeners.signal },
      );

      this.document.addEventListener(
        'pointerdown',
        (event) => {
          if (visible && event.pointerType === 'mouse') this.host.classList.add('pressed');
        },
        { signal: listeners.signal },
      );
      view.addEventListener('pointerup', () => this.host.classList.remove('pressed'), {
        signal: listeners.signal,
      });
      this.document.documentElement.addEventListener('pointerleave', hide, {
        signal: listeners.signal,
      });
      view.addEventListener('blur', hide, { signal: listeners.signal });
      enabled.addEventListener('change', hide, { signal: listeners.signal });
      this.destroyRef.onDestroy(() => {
        listeners.abort();
        hide();
      });
    });
  }
}
