import type { FixedStop } from '../api/itineraries-api';

export type Place = Pick<FixedStop, 'name'> &
  Partial<
    Pick<
      FixedStop,
      | 'description'
      | 'municipality'
      | 'province'
      | 'sourceUrl'
      | 'coverImageUrl'
      | 'latitude'
      | 'longitude'
    >
  >;

export function stopSource(value?: string | null): URL | null {
  const url = value && URL.canParse(value) ? new URL(value) : null;
  return url && ['http:', 'https:'].includes(url.protocol) && !url.username && !url.password
    ? url
    : null;
}

export function wikipediaReference({ sourceUrl, name, municipality }: Place) {
  const source = stopSource(sourceUrl);
  if (
    source &&
    (source.hostname === 'wikipedia.org' || source.hostname.endsWith('.wikipedia.org')) &&
    !source.port
  ) {
    source.protocol = 'https:';
    return { url: source, search: false };
  }

  const url = new URL('https://it.wikipedia.org/w/index.php');
  const query =
    municipality && !name.toLowerCase().includes(municipality.toLowerCase())
      ? `${name} ${municipality}`
      : name;
  url.searchParams.set('search', query);
  return { url, search: true };
}
