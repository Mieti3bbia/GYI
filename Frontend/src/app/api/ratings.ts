/** Only this aggregate travels with an experience or a package member. */
export interface RatingSummary {
  averageScore: number | null;
  ratingCount: number;
}

export type RatingUpdate = RatingSummary & { id: string };

export interface RatingInput {
  score: number;
  comment: string | null;
}

export interface PersonalRating extends RatingInput {
  commentHidden: boolean;
}

export interface RatingComment {
  score: number;
  comment: string;
  updatedAt: string;
  // Only the itinerary's editor receives moderation details.
  commentId?: string;
  hiddenReason?: string;
}

export interface Ratings extends RatingSummary {
  mine: PersonalRating | null;
  comments: RatingComment[];
}
