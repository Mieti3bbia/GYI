import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';

/** Hosts the public page and both reserved workspaces through the router. */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {}
