import { Component, computed, input } from '@angular/core';
import { type Place, wikipediaReference } from './stop-reference';

@Component({
  selector: 'app-stop-links',
  template: `
    <a
      [href]="wikipedia().url.href"
      target="_blank"
      rel="noopener noreferrer"
      [title]="wikipedia().search ? 'Cerca su Wikipedia' : 'Apri su Wikipedia'"
      [attr.aria-label]="'Wikipedia · ' + place().name"
    >
      <img src="wikipedia.svg" width="26" height="26" alt="" />
    </a>
    @if (directions(); as url) {
      <a
        [href]="url"
        title="Indicazioni su Google Maps"
        target="_blank"
        rel="noopener noreferrer"
        [attr.aria-label]="'Indicazioni su Google Maps per ' + place().name"
      >
        <img src="google-maps.svg" width="17" height="24" alt="" />
      </a>
    }
  `,
  styles: `
    :host {
      display: flex;
      gap: 0.5rem;
      margin-top: 0.25rem;
    }

    a {
      display: grid;
      place-items: center;
      width: var(--link-size, 2.5rem);
      height: var(--link-size, 2.5rem);
      border: 1px solid var(--ui-line);
      border-radius: 0.65rem;
      background: var(--ui-surface);
    }

    :host-context([data-theme='dark']) img[src='wikipedia.svg'] {
      filter: invert(1);
    }

    a:hover,
    a:focus-visible {
      background: var(--link-bg, var(--ui-accent-soft));
      border-color: var(--link-accent, var(--ui-accent));
      box-shadow: 0 2px 6px #19334d1a;
    }

    @media (prefers-reduced-motion: no-preference) {
      a {
        transition:
          background-color 160ms,
          border-color 160ms,
          translate 160ms;
      }
      a:hover {
        translate: 0 -2px;
      }
    }
  `,
})
export class StopLinks {
  readonly place = input.required<Place>();
  protected readonly wikipedia = computed(() => wikipediaReference(this.place()));
  protected readonly directions = computed(() => {
    const { latitude, longitude } = this.place();
    if (!Number.isFinite(latitude) || !Number.isFinite(longitude)) return null;
    const url = new URL('https://www.google.com/maps/dir/');
    url.searchParams.set('api', '1');
    url.searchParams.set('destination', `${latitude},${longitude}`);
    return url.href;
  });
}
