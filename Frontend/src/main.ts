import { bootstrapApplication } from '@angular/platform-browser';
import { appConfig } from './app/app.config';
import { App } from './app/app';

// Mount the router outlet with the shared application providers.
bootstrapApplication(App, appConfig)
  .catch((err) => console.error(err));
