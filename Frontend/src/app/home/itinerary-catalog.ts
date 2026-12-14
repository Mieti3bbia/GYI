import {
  afterRenderEffect,
  ElementRef,
  viewChild,
  Component,
  input,
  output,
  signal,
} from '@angular/core';
import type { CatalogFilters, PublishedItinerary } from '../api/itinerary';
import { itineraryTheme, itineraryThemes } from '../api/itinerary-theme';
import { UiIcon } from '../ui/ui-icon';

@Component({
  selector: 'div[appItineraryCatalog]',
  imports: [UiIcon],
  templateUrl: './itinerary-catalog.html',
  styleUrl: './catalog.css',
})
export class ItineraryCatalog {
  readonly itineraries = input.required<readonly PublishedItinerary[]>();
  readonly selectedId = input.required<string>();
  readonly loading = input.required<boolean>();
  readonly failed = input.required<boolean>();
  protected readonly themes = itineraryThemes;
  readonly search = output<CatalogFilters>();
  protected readonly filters = signal<CatalogFilters>({ q: '', theme: '' });
  readonly selected = output<string>();

  private readonly choices = viewChild<ElementRef<HTMLElement>>('choices');
  protected readonly canScrollBack = signal(false);
  protected readonly canScrollForward = signal(false);

  constructor() {
    afterRenderEffect((cleanup) => {
      const list = this.choices()?.nativeElement;
      if (!list || !this.itineraries().length) return;
      this.updateScroll(list);
      if (typeof ResizeObserver === 'undefined') return;
      const observer = new ResizeObserver(() => this.updateScroll(list));
      observer.observe(list);
      cleanup(() => observer.disconnect());
    });
  }

  protected page(list: HTMLElement, direction: 1 | -1): void {
    const [first, second] = list.querySelectorAll('li');
    if (!second) return;
    const stride = second.offsetLeft - first.offsetLeft;
    if (stride > 0)
      list.scrollBy(direction * stride * Math.max(1, Math.floor(list.clientWidth / stride)), 0);
  }

  protected scrollCatalog(event: WheelEvent): void {
    const list = this.choices()?.nativeElement;
    if (
      !list ||
      event.ctrlKey ||
      event.shiftKey ||
      !event.deltaY ||
      Math.abs(event.deltaX) >= Math.abs(event.deltaY)
    )
      return;
    const remaining = list.scrollWidth - list.clientWidth - list.scrollLeft;
    if (event.deltaY > 0 ? remaining <= 1 : list.scrollLeft <= 1) return;
    const unit = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? list.clientWidth : 1;
    event.preventDefault();
    list.scrollBy({ left: event.deltaY * unit, behavior: 'instant' });
  }

  protected updateScroll(list: HTMLElement) {
    this.canScrollBack.set(list.scrollLeft > 1);
    this.canScrollForward.set(list.scrollLeft + list.clientWidth < list.scrollWidth - 1);
  }

  protected selectTheme(value: string): void {
    this.apply({ theme: itineraryTheme(value) ?? '' });
  }

  protected apply(filters: Partial<CatalogFilters> = {}): void {
    this.filters.update((current) => ({ ...current, ...filters }));
    this.search.emit(this.filters());
  }
}
