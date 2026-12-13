import { Component, input } from '@angular/core';

const icons = {
  sun: 'M17 12a5 5 0 1 1-10 0 5 5 0 1 1 10 0 M12 2v2 M12 20v2 M2 12h2 M20 12h2 M5 5l1.5 1.5 M17.5 17.5 19 19 M5 19l1.5-1.5 M17.5 6.5 19 5',
  moon: 'M20.9 13A9 9 0 0 1 11 3.1 9 9 0 1 0 20.9 13Z',
  route:
    'M6 17a3 3 0 1 0 0 .01 M18 7a3 3 0 1 0 0 .01 M8 17h8a2.5 2.5 0 1 0 0-5h-8a2.5 2.5 0 1 1 0-5h7',
  pin: 'M20 10c0 5-8 10-8 10s-8-5-8-10a8 8 0 1 1 16 0Z M15 10a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z',
  map: 'm3 6 6-3 6 3 6-3v15l-6 3-6-3-6 3V6Z M9 3v15 M15 6v15',
  list: 'M9 6h11 M9 12h11 M9 18h11 M4 6h.01 M4 12h.01 M4 18h.01',
  layers: 'm12 3 9 5-9 5-9-5 9-5Z M3 12l9 5 9-5 M3 16l9 5 9-5',
  external: 'M13 5h6v6 M19 5l-8 8 M19 13v5a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1h5',
  search: 'm21 21-4.3-4.3 M18 11a7 7 0 1 1-14 0 7 7 0 0 1 14 0Z',
  up: 'M12 20V4m-7 7 7-7 7 7',
  down: 'M12 4v16m-7-7 7 7 7-7',
  arrowLeft: 'm11 5-7 7 7 7 M4 12h16',
  chevron: 'm9 6 6 6-6 6',
  login: 'M10 4h7a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-7 M4 12h10 m-4-4 4 4-4 4',
  logout: 'M13 4H6a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h7 M10 12h11 m-4-4 4 4-4 4',
  plus: 'M12 5v14 M5 12h14',
  expand: 'M9 4H4v5 M15 4h5v5 M20 15v5h-5 M9 20H4v-5',
  shrink: 'M4 9h5V4 M15 4v5h5 M20 15h-5v5 M9 20v-5H4',
  edit: 'm14 5 5 5 M4 20l5-1L21 7l-4-4L5 15l-1 5Z',
  crosshair: 'M12 2v4 M12 18v4 M2 12h4 M18 12h4 M19 12a7 7 0 1 1-14 0 7 7 0 0 1 14 0Z M12 12h.01',
  settings:
    'M10 2h4l.6 2.4 1.8.8 2.2-1.3 2.8 3-1.3 2.2.7 1.8 2.2.5v3.2l-2.2.5-.7 1.8 1.3 2.2-2.8 2.8-2.2-1.3-1.8.7L14 23h-4l-.6-1.7-1.8-.7-2.2 1.3-2.8-2.8 1.3-2.2-.7-1.8-2.2-.5v-3.2l2.2-.5.7-1.8-1.3-2.2 2.8-3 2.2 1.3 1.8-.8Z M16 12.5a4 4 0 1 1-8 0 4 4 0 1 1 8 0Z',
  bell: 'M18 8a6 6 0 0 0-12 0c0 7-3 8-3 9h18c0-1-3-2-3-9 M10 21h4',
  close: 'm6 6 12 12 M18 6 6 18',
  check: 'm5 12 4 4L19 6',
  trash: 'M4 7h16 M9 7V4h6v3 M6 7l1 13h10l1-13 M10 11v5 M14 11v5',
} as const;

@Component({
  selector: 'app-ui-icon',
  host: { 'aria-hidden': 'true' },
  template: `
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
      focusable="false"
    >
      <path [attr.d]="paths[name()]" />
    </svg>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      width: 1.15em;
      height: 1.15em;
    }
    svg {
      width: 100%;
      height: 100%;
    }
  `,
})
export class UiIcon {
  readonly name = input.required<keyof typeof icons>();
  protected readonly paths = icons;
}
