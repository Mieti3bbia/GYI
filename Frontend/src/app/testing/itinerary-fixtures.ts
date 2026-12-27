export const experience = {
  id: 'experience',
  name: 'Degustazione',
  description: 'Visita con assaggi',
  departureStopId: 'a',
  arrivalStopId: 'b',
  latitude: 43.5,
  longitude: 13.5,
  pricingType: 'Paid' as const,
  price: 12.5,
};
export const routeStops = [
  { id: 'a', name: 'Rocca', latitude: 43.49, longitude: 13.45 },
  { id: 'b', name: 'Museo', latitude: 43.53, longitude: 13.56 },
];
export const collaboration = {
  id: 'trip',
  title: 'Tra i borghi',
  status: 'confirmed',
  acceptsEconomicStops: true,
  stops: routeStops,
  segments: [{ order: 1, departureStopId: 'a', arrivalStopId: 'b' }],
};
export const pendingExperience = {
  stop: experience,
  itineraryId: collaboration.id,
  itineraryTitle: collaboration.title,
  operatorName: 'Operatore Demo',
  departureName: 'Rocca',
  arrivalName: 'Museo',
  status: 'pending',
  revision: 1,
  updatedAt: '2026-01-01T10:00:00Z',
};
