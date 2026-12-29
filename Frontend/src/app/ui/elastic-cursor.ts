import { DOCUMENT } from '@angular/common';
import { afterNextRender, Component, DestroyRef, ElementRef, inject } from '@angular/core';

const enabledQuery =
  '(any-pointer: fine) and (prefers-reduced-motion: no-preference) and (forced-colors: none)';

/** Decorative mouse follower. The native pointer keeps all hit testing and focus behavior. */
@Component({
  selector: 'app-elastic-cursor',
  template: '',
  host: { 'aria-hidden': 'true' },
  styleUrl: './elastic-cursor.css',
})
export class ElasticCursor {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private activeDialog: Element | null = null;
  private frame?: number;
  private lastTime = 0;
  private x = 0;
  private y = 0;
  private targetX = 0;
  private targetY = 0;
  private angle = 0;

  constructor() {
    const document = inject(DOCUMENT);
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      if (!window.matchMedia) return;
      const enabled = window.matchMedia(enabledQuery);
      const listeners = new AbortController();
      const { signal } = listeners;
      const hide = () => this.hide();
      document.addEventListener(
        'pointermove',
        (event) => {
          const target = event.target instanceof Element ? event.target : null;
          if (
            !enabled.matches ||
            event.pointerType !== 'mouse' ||
            target?.closest('.leaflet-dragging, .login-trigger, .theme-switch')
          ) {
            this.hide();
            return;
          }
          this.follow(event, target);
        },
        { passive: true, signal },
      );
      document.addEventListener(
        'pointerdown',
        (event) => {
          if (event.pointerType !== 'mouse') this.hide();
          else if (this.host.classList.contains('visible')) this.host.classList.add('pressed');
        },
        { signal },
      );
      window.addEventListener('pointerup', () => this.host.classList.remove('pressed'), { signal });
      document.documentElement.addEventListener('pointerleave', hide, { signal });
      window.addEventListener('pointercancel', hide, { signal });
      window.addEventListener('blur', hide, { signal });
      // The preference event can arrive just after the first mouse move on re-enabling motion.
      enabled.addEventListener(
        'change',
        () => {
          if (!enabled.matches) this.hide();
        },
        { signal },
      );
      destroyRef.onDestroy(() => {
        listeners.abort();
        this.hide();
      });
    });
  }

  private follow(event: PointerEvent, target: Element | null): void {
    this.syncLayer(target?.closest('dialog[open]') ?? null);
    this.targetX = event.clientX;
    this.targetY = event.clientY;
    if (!this.host.classList.contains('visible')) {
      this.x = this.targetX;
      this.y = this.targetY;
      this.host.classList.add('visible');
    }
    this.host.classList.toggle(
      'interactive',
      Boolean(target?.closest('a[href], button:enabled, [role="button"]')),
    );
    this.frame ??= requestAnimationFrame(this.draw);
  }

  // A modal lives above all ordinary fixed elements. A manual popover can follow it there.
  private syncLayer(dialog: Element | null): void {
    if (dialog === this.activeDialog || !this.host.showPopover) return;
    this.host.removeAttribute('popover');
    this.activeDialog = dialog;
    if (dialog) {
      this.host.popover = 'manual';
      this.host.showPopover();
    }
  }

  private hide(): void {
    this.syncLayer(null);
    this.host.classList.remove('visible', 'interactive', 'pressed');
    if (this.frame !== undefined) cancelAnimationFrame(this.frame);
    this.frame = undefined;
    this.lastTime = 0;
  }

  // Ease by elapsed time so the trail behaves consistently at different refresh rates.
  private readonly draw = (time: number): void => {
    const dx = this.targetX - this.x;
    const dy = this.targetY - this.y;
    const distance = Math.hypot(dx, dy);
    const elapsed = this.lastTime ? Math.min(time - this.lastTime, 40) : 16;
    const settled = distance <= 0.25;
    const ease = settled ? 1 : 1 - Math.exp(-elapsed / 46);
    this.x += dx * ease;
    this.y += dy * ease;
    if (distance > 1) this.angle = Math.atan2(dy, dx);

    const scale = settled ? 1 : 1 + Math.min(distance / 135, 0.65);
    this.host.style.transform =
      `translate3d(${this.x}px, ${this.y}px, 0) translate(-50%, -50%) ` +
      `rotate(${this.angle}rad) scale(${scale}, ${1 / scale})`;
    this.lastTime = settled ? 0 : time;
    this.frame = settled ? undefined : requestAnimationFrame(this.draw);
  };
}
