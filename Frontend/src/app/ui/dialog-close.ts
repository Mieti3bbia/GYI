import { Component } from '@angular/core';
import { UiIcon } from './ui-icon';

@Component({
  selector: 'button[appDialogClose]',
  imports: [UiIcon],
  host: { type: 'button', class: 'secondary dialog-close', 'aria-label': 'Chiudi' },
  template: '<app-ui-icon name="close" />',
})
export class DialogClose {}
