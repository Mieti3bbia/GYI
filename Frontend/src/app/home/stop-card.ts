import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { startWith, switchMap } from 'rxjs';
import { StopImage } from './stop-image';
import { type Place } from './stop-reference';

@Component({
  selector: 'app-stop-card',
  template: `
    <article class="place-card" aria-hidden="true">
      @if (visiblePhoto(); as image) {
        <img
          class="cover"
          [src]="image.url"
          [alt]="place().name"
          [attr.title]="image.attribution ?? null"
          [attr.aria-description]="image.filePage ?? null"
          referrerpolicy="no-referrer"
          (error)="visiblePhoto.set(null)"
        />
      } @else {
        <svg
          class="cover placeholder"
          viewBox="0 0 64 64"
          role="img"
          aria-label="Foto non disponibile"
        >
          <circle cx="45" cy="18" r="7" fill="#eaba65" />
          <path d="M0 49 23 19 52 56H0Z" fill="#94b7cc" />
          <path d="M0 53 18 42 30 48 48 30 64 45V64H0Z" fill="#538b79" />
          <path d="M0 44Q30 46 64 62V64H0Z" fill="#326759" />
        </svg>
      }
      <header>
        <div>
          <strong>{{ place().name }}</strong>
          @if (locality(); as location) {
            <small>{{ location }}</small>
          }
        </div>
      </header>
      <p class="preview">
        {{ place().description?.trim() || 'Descrizione non disponibile.' }}
      </p>
    </article>
  `,
  styleUrl: './stop-card.css',
})
export class StopCard {
  readonly place = input.required<Place>();
  private readonly images = inject(StopImage);
  private readonly photo = toSignal(
    toObservable(this.place).pipe(
      switchMap((place) => this.images.lookup(place).pipe(startWith(null))),
    ),
  );
  protected readonly visiblePhoto = linkedSignal(this.photo);

  protected readonly locality = computed(() => {
    const { municipality, province } = this.place();
    return [municipality, province].filter(Boolean).join(' · ');
  });
}
