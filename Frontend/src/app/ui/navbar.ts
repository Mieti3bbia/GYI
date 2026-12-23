import { Component, DOCUMENT, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { UiIcon } from './ui-icon';

@Component({
  selector: 'app-navbar',
  imports: [RouterLink, UiIcon],
  template: `
    <a class="skip-link" routerLink="." fragment="main-content">Vai al contenuto</a>
    <header class="site-navbar">
      <div class="page-width navbar-content">
        <a class="workspace-brand" routerLink="/home" aria-label="GYI, torna alla home">
          <strong><app-ui-icon name="route" /> GYI.</strong>
          @if (context()) {
            <span class="brand-context">{{ context() }}</span>
          }
        </a>
        <nav class="navbar-links" aria-label="Navigazione principale">
          <ng-content select="[nav-links]" />
        </nav>
        <div class="navbar-actions">
          <ng-content select="[nav-notifications]" />
          <button
            type="button"
            class="theme-switch"
            role="switch"
            aria-label="Modalità notte"
            [attr.aria-checked]="night"
            [title]="night ? 'Passa alla modalità giorno' : 'Passa alla modalità notte'"
            (click)="toggleTheme()"
          >
            <app-ui-icon name="sun" />
            <app-ui-icon name="moon" />
          </button>
          <ng-content select="[nav-actions]" />
        </div>
      </div>
    </header>
  `,
})
export class Navbar {
  readonly context = input('');
  private readonly root = inject(DOCUMENT).documentElement;
  protected night = this.root.dataset['theme'] === 'dark';

  protected toggleTheme(): void {
    this.night = !this.night;
    const theme = this.night ? 'dark' : 'light';
    this.root.dataset['theme'] = theme;
    try {
      localStorage.setItem('gyi-theme', theme);
    } catch {
      // The document keeps the selection during navigation even without storage.
    }
  }
}
