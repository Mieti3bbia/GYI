import type { CatalogStop } from '../api/itinerary';

const italian = new Intl.Collator('it', { sensitivity: 'base', numeric: true });

/** Normalizes accents, case, and separators so Italian catalog names match typed terms. */
function searchText(value: string): string {
  return value
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLocaleLowerCase('it')
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim();
}

function nameMatch(name: string, query: string): number {
  if (name === query) return 3;
  if (name.startsWith(query)) return 2;
  return name.includes(query) ? 1 : 0;
}

/** Normalize and sort eligible stops once per catalog response, independent of the query. */
export function indexStops(stops: readonly CatalogStop[]) {
  return stops
    .filter((stop) => stop.canAddToItinerary)
    .map((stop) => ({
      stop,
      name: searchText(stop.name),
      text: searchText([stop.name, stop.municipality, stop.province, stop.cap].join(' ')),
    }))
    .sort(
      (a, b) =>
        italian.compare(a.stop.name, b.stop.name) ||
        italian.compare(a.stop.municipality ?? '', b.stop.municipality ?? ''),
    );
}

/** All terms must match. Exact names and prefixes win ties over location matches. */
export function searchStops(index: ReturnType<typeof indexStops>, value: string): CatalogStop[] {
  const query = searchText(value);
  if (!query) return index.map(({ stop }) => stop);
  const terms = query.split(' ');
  return index
    .filter(({ text }) => terms.every((term) => text.includes(term)))
    .sort((a, b) => nameMatch(b.name, query) - nameMatch(a.name, query))
    .map(({ stop }) => stop);
}
