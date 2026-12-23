/** Public labels of ItineraryTheme in display order. Both selectors use the same list. */
export const itineraryThemes = [
  'Culinario',
  'Religioso',
  'Naturalistico',
  'Storico',
  'Artistico',
  'Architettonico',
  'Archeologico',
  'Letterario',
  'Enologico',
  'Musicale',
  'Cinematografico',
  'Sportivo',
  'Escursionistico',
  'Cicloturistico',
  'Paesaggistico',
  'Medievale',
  'Folcloristico',
  'Artigianale',
  'Scientifico',
  'Termale e benessere',
] as const;

export type ItineraryTheme = (typeof itineraryThemes)[number];

/** Never expose a legacy free-text value as an itinerary theme. */
export function itineraryTheme(value: string | null | undefined): ItineraryTheme | null {
  const label = value?.trim().toLowerCase();
  return itineraryThemes.find((theme) => theme.toLowerCase() === label) ?? null;
}
