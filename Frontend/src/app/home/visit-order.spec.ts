import type { ItineraryDetail } from '../api/itinerary';
import { collaboration, experience } from '../testing/itinerary-fixtures';
import { VisitPlan } from './visit-plan';

const market = { ...experience, id: 'market' };
const museum = { ...experience, id: 'museum' };
const walk = { ...experience, id: 'walk', departureStopId: 'b', arrivalStopId: 'c' };
const itinerary: ItineraryDetail = {
  ...collaboration,
  status: 'confirmed',
  description: '',
  theme: null,
  geographicArea: null,
  stops: ['a', 'b', 'c'].map((id) => ({
    ...collaboration.stops[0],
    id,
    description: '',
    cap: null,
    price: 0,
    municipality: null,
    province: null,
    sourceUrl: null,
  })),
  segments: [...collaboration.segments, { order: 2, departureStopId: 'b', arrivalStopId: 'c' }],
  variants: [market, walk, experience, museum],
};

describe('Visit order across segments', () => {
  it('moves only the selected cards on the requested leg and inserts later choices in place', () => {
    const plan = new VisitPlan();
    plan.restore(itinerary, [market.id, walk.id, museum.id]);
    plan.moveVariant(plan.route()[0].selected, 1, -1);
    expect(plan.itinerary()?.variants).toEqual([museum, walk, experience, market]);
    plan.select(experience.id, true);
    expect(plan.shareSelection().experienceIds).toEqual([
      museum.id,
      experience.id,
      market.id,
      walk.id,
    ]);
    expect(plan.mappedStops().map(({ id }) => id)).toEqual([
      'a',
      museum.id,
      experience.id,
      market.id,
      'b',
      walk.id,
      'c',
    ]);
  });

  it('keeps the personal order and the same share selection on a deadline-only refresh', () => {
    const plan = new VisitPlan();
    plan.restore(itinerary, [market.id, museum.id, walk.id]);
    plan.moveVariant(plan.route()[0].selected, 0, 1);
    const selection = plan.shareSelection();
    const updated = { ...market, cancellationDeadlineHours: 24 };
    const catalog = { ...itinerary, variants: [updated, walk, experience, museum] };
    expect(plan.refresh(catalog)).toBe(true);
    expect(plan.economicStops()).toEqual([museum, updated, walk]);
    expect(plan.shareSelection()).toBe(selection);
    expect(plan.refresh(catalog)).toBe(false);
  });
});
