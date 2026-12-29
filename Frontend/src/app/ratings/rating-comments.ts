import { Component, input, linkedSignal, output } from '@angular/core';
import type { RatingComment } from '../api/ratings';
import { timestampFormatter } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';

export interface HideComment {
  commentId: string;
  reason: string;
}

/** One active moderation form for the comments of the current experience. */
@Component({
  selector: 'section[appRatingComments]',
  imports: [UiIcon],
  templateUrl: './rating-comments.html',
  styleUrl: './rating-comments.css',
})
export class RatingComments {
  readonly comments = input.required<readonly RatingComment[]>();
  readonly moderation = input.required<boolean>();
  readonly saving = input.required<boolean>();
  readonly hide = output<HideComment>();
  readonly targetChanged = output<void>();

  protected readonly target = linkedSignal({ source: this.comments, computation: () => '' });
  protected readonly reason = linkedSignal({ source: this.target, computation: () => '' });
  protected readonly formatDate = timestampFormatter('short');

  protected moderate(commentId: string): void {
    this.target.set(commentId);
    this.targetChanged.emit();
  }

  protected submit(event: Event): void {
    event.preventDefault();
    const reason = this.reason().trim();
    const commentId = this.target();
    if (!this.saving() && this.moderation() && commentId && reason)
      this.hide.emit({ commentId, reason });
  }
}
