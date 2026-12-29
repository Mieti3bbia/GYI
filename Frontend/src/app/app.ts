import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { ButtonEffects } from './ui/button-effects';
import { ElasticCursor } from './ui/elastic-cursor';

/** Hosts the public page and both reserved workspaces through the router. */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet, ElasticCursor],
  hostDirectives: [ButtonEffects],
  template: `
    <router-outlet />
    <footer class="site-footer">© {{ year }} GYI. All rights reserved.</footer>
    <app-elastic-cursor />
  `,
})
export class App {
  protected readonly year = new Date().getFullYear();
}
