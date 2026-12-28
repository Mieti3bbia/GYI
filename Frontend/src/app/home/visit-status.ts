import { Component, input } from '@angular/core';
import { cancellationStatus, type PlannedVisit } from '../api/visits';
import { formatVisitTime } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';

/** Same server-confirmed date, expiry and informational status on the card and in the live summary. */
@Component({
  selector: 'app-visit-status',
  imports: [UiIcon],
  templateUrl: './visit-status.html',
  styleUrl: './visit-status.css',
})
export class VisitStatus {
  readonly visit = input<PlannedVisit>();
  protected readonly status = cancellationStatus;
  protected readonly format = formatVisitTime;
}
