import { TestBed } from '@angular/core/testing';
import { Map as LeafletMap } from 'leaflet';
import { RouteMap } from './route-map';
import { configureAppTests } from '../testing/app-test';
import { routeStops } from '../testing/itinerary-fixtures';

describe('Route map', () => {
  configureAppTests();

  it('keeps the stops in view after dragging around the globe in either direction', () => {
    const fit = vi.spyOn(LeafletMap.prototype, 'fitBounds');
    try {
      const fixture = TestBed.createComponent(RouteMap);
      fixture.componentRef.setInput('stops', routeStops);
      fixture.detectChanges();
      TestBed.tick();
      const map = fit.mock.contexts[0] as LeafletMap;
      map.options.inertia = false;
      map.setZoom(3, { animate: false });
      const width = map.getPixelWorldBounds().getSize().x;
      const mouse = (type: string, clientX: number) => {
        const event = new MouseEvent(type, { bubbles: true, clientX, buttons: 1 });
        Object.defineProperty(event, 'which', { value: 1 });
        map.getContainer().dispatchEvent(event);
      };
      const dragged = vi.fn();
      map.on('dragend', dragged);
      for (const offset of [width, -2 * width]) {
        mouse('mousedown', 0);
        mouse('mousemove', offset);
        mouse('mouseup', offset);
        for (const stop of routeStops) {
          expect(map.getBounds().contains([stop.latitude, stop.longitude])).toBe(true);
        }
      }
      expect(dragged).toHaveBeenCalledTimes(2);
    } finally {
      fit.mockRestore();
    }
  });

  it('keeps nearby pins separate until their coordinates are almost coincident', () => {
    const fixture = TestBed.createComponent(RouteMap);
    const page = fixture.nativeElement as HTMLElement;
    const degreesPerPixel = 360 / (256 * 2 ** 18);
    const render = (pixels: number) => {
      fixture.componentRef.setInput('stops', [
        { ...routeStops[0], latitude: 0, longitude: 0 },
        { ...routeStops[1], latitude: 0, longitude: pixels * degreesPerPixel },
      ]);
      fixture.detectChanges();
      TestBed.tick();
    };
    render(30);
    expect(page.querySelectorAll('.route-map__marker.route-map__compact')).toHaveLength(2);
    expect(page.querySelector('.route-map__cluster')).toBeNull();
    render(6);
    expect(page.querySelectorAll('.route-map__marker.route-map__compact')).toHaveLength(2);
    render(3);
    expect(page.querySelector('.route-map__cluster')?.textContent).toBe('2');
  });

  it('shows all nine stops of aperto in the Marche view and one group over central Italy', () => {
    const coordinates = [
      [43.41119, 13.081544],
      [43.311127, 13.3125],
      [43.597897, 13.503655],
      [42.9839, 13.688529],
      [43.032005, 13.683705],
      [43.158867, 13.197106],
      [43.616543, 12.672243],
      [43.51331, 13.62102],
      [42.958023, 13.881977],
    ];
    const fixture = TestBed.createComponent(RouteMap);
    const page = fixture.nativeElement as HTMLElement;
    const fit = vi.spyOn(LeafletMap.prototype, 'fitBounds');
    try {
      fixture.componentRef.setInput(
        'stops',
        coordinates.map(([latitude, longitude], index) => ({
          id: String(index),
          name: 'Tappa ' + (index + 1),
          latitude,
          longitude,
        })),
      );
      fixture.detectChanges();
      TestBed.tick();
      const map = fit.mock.contexts[0] as LeafletMap;
      const numbers = () =>
        Array.from(page.querySelectorAll('.route-map__marker'), (pin) => pin.textContent);
      const all = ['1', '2', '3', '4', '5', '6', '7', '8', '9'];
      expect(numbers()).toEqual(all);
      map.setZoom(9, { animate: false });
      fixture.detectChanges();
      expect(numbers()).toEqual(all);
      map.setZoom(8, { animate: false });
      fixture.detectChanges();
      expect(numbers()).toEqual([]);
      const group = page.querySelector<HTMLElement>('.route-map__cluster')!;
      expect(group.textContent).toBe('9');
      expect(page.querySelector('.leaflet-overlay-pane path')).toBeNull();
      group.click();
      fixture.detectChanges();
      expect(numbers()).toEqual(all);
    } finally {
      fit.mockRestore();
    }
  });

  it('supports fullscreen without the browser API and closes it with Escape', () => {
    const fixture = TestBed.createComponent(RouteMap);
    fixture.componentRef.setInput('stops', routeStops);
    fixture.detectChanges();
    TestBed.tick();
    const page = fixture.nativeElement as HTMLElement;
    const toggle = page.querySelector<HTMLButtonElement>('.route-map__fullscreen')!;
    toggle.click();
    fixture.detectChanges();
    expect(page.querySelector('.route-map--fullscreen')).toBeTruthy();
    expect(toggle.getAttribute('aria-label')).toBe('Esci da schermo intero');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(page.querySelector('.route-map--fullscreen')).toBeNull();
    expect(toggle.getAttribute('aria-label')).toBe('Schermo intero');
  });

  it('groups close stops at low zoom and restores the original numbers on expansion', () => {
    const fixture = TestBed.createComponent(RouteMap);
    fixture.componentRef.setInput('stops', [
      ...routeStops,
      { id: 'distant', name: 'Lontana', latitude: 12, longitude: 12 },
    ]);
    fixture.detectChanges();
    TestBed.tick();
    const page = fixture.nativeElement as HTMLElement;
    const numbers = () =>
      Array.from(page.querySelectorAll('.route-map__marker'), (pin) => pin.textContent);
    expect(numbers()).toEqual(['3']);
    const cluster = page.querySelector<HTMLElement>('.route-map__cluster')!;
    expect(cluster.textContent).toBe('2');
    cluster.click();
    fixture.detectChanges();
    expect(numbers()).toEqual(['1', '2', '3']);
    expect(page.querySelector('.route-map__marker[style*="translate:"]')).toBeNull();
    page.querySelector<HTMLButtonElement>('.route-map__center')!.click();
    fixture.detectChanges();
    expect(numbers()).toEqual(['3']);
    expect(page.querySelector('.route-map__cluster')?.textContent).toBe('2');
  });

  it('lists every stop at identical coordinates in visit order', () => {
    const fixture = TestBed.createComponent(RouteMap);
    fixture.componentRef.setInput('stops', [
      routeStops[0],
      { ...routeStops[0], id: 'second', name: 'Museo' },
    ]);
    fixture.detectChanges();
    TestBed.tick();
    const page = fixture.nativeElement as HTMLElement;
    page.querySelector<HTMLElement>('.route-map__cluster')!.click();
    expect(
      Array.from(page.querySelectorAll('.route-map__choices button'), (b) => b.textContent),
    ).toEqual(['1 · Rocca', '2 · Museo']);
  });
});
