import { afterNextRender, Component, DestroyRef, ElementRef, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ElasticCursor } from './elastic-cursor';

/** Hosts the public page and both reserved workspaces through the router. */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ElasticCursor],
  template: `
    <router-outlet />
    <footer class="site-footer">© {{ year }} GYI. All rights reserved.</footer>
    <app-elastic-cursor />
  `,
})
export class App {
  protected readonly year = new Date().getFullYear();

  constructor() {
    const root = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      const pointer = window.matchMedia?.(
        '(hover: hover) and (prefers-reduced-motion: no-preference)',
      );
      if (!pointer) return;
      const illuminate = (event: PointerEvent) => {
        if (!pointer.matches || event.pointerType !== 'mouse') return;
        const button =
          event.target instanceof Element
            ? event.target.closest<HTMLElement>('button:enabled')
            : null;
        if (!button) return;
        const rect = button.getBoundingClientRect();
        button.style.setProperty('--glow-x', `${event.clientX - rect.left}px`);
        button.style.setProperty('--glow-y', `${event.clientY - rect.top}px`);
      };
      const motion = window.matchMedia('(prefers-reduced-motion: no-preference)');
      const pulse = (event: MouseEvent) => {
        if (!motion.matches || !(event.target instanceof Element)) return;
        const button = event.target.closest<HTMLElement>('button:enabled');
        if (!button?.animate) return;
        const color = getComputedStyle(button).borderTopColor;
        button.animate(
          [
            { boxShadow: `0 0 0 0 color-mix(in srgb, ${color} 45%, #517aff55)` },
            { boxShadow: '0 0 0 9px transparent' },
          ],
          { duration: 390, easing: 'ease-out' },
        );
      };
      root.addEventListener('pointermove', illuminate, { passive: true });
      root.addEventListener('click', pulse);
      destroyRef.onDestroy(() => {
        root.removeEventListener('pointermove', illuminate);
        root.removeEventListener('click', pulse);
      });
    });
  }
}
