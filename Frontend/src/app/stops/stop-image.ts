import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, map, Observable, of, switchMap, timeout } from 'rxjs';
import { type Place, stopSource, wikipediaReference } from './stop-reference';

interface WikiPage {
  title?: string;
  index?: number;
  pageimage?: string;
  thumbnail?: { source: string };
  coordinates?: { lat: number; lon: number }[];
  imageinfo?: {
    thumburl?: string;
    extmetadata?: { Artist?: { value: string }; LicenseShortName?: { value: string } };
  }[];
}

interface WikiResponse {
  query?: { pages?: WikiPage[] };
}

interface StopPhoto {
  url: string;
  attribution?: string;
  filePage?: string;
}

function normalizedTitle(title: string): string {
  return title
    .normalize('NFD')
    .replace(/\p{M}/gu, '')
    .toLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .trim();
}

function isThumbnail(url?: string): url is string {
  return !!url && /^https:\/\/(upload|thumb)\.wikimedia\.org\//.test(url);
}

function photoFrom(
  page: WikiPage,
  host: string,
  url = page.imageinfo?.[0]?.thumburl,
): StopPhoto | null {
  const metadata = page.imageinfo?.[0]?.extmetadata;
  const artist = metadata?.Artist?.value;
  const license = metadata?.LicenseShortName?.value;
  if (!page.title || !isThumbnail(url) || !artist || !license) return null;
  const name = new DOMParser().parseFromString(artist, 'text/html').body.textContent?.trim();
  return name
    ? {
        url,
        attribution: `${name} · ${license}`,
        filePage: `https://${host}/wiki/${encodeURIComponent(page.title)}`,
      }
    : null;
}

const metadataParams = {
  prop: 'imageinfo',
  iiprop: 'extmetadata',
  iiextmetadatafilter: 'Artist|LicenseShortName',
};

@Injectable({ providedIn: 'root' })
export class StopImage {
  private readonly http = inject(HttpClient);

  lookup(place: Place): Observable<StopPhoto | null> {
    const cover = stopSource(place.coverImageUrl);
    if (cover) return of({ url: cover.href });

    const wiki = wikipediaReference(place);
    const search =
      wiki.search && place.municipality
        ? this.commons(place.name, place.municipality).pipe(catchError(() => of(null)))
        : of(null);
    return search.pipe(
      switchMap((photo) => (photo ? of(photo) : this.wikipedia(place, wiki))),
      timeout(7000),
      catchError(() => of(null)),
    );
  }

  private commons(name: string, municipality: string) {
    // Catalog names often include a dedication in quotes that is absent from photo titles.
    const subject = name
      .replace(/\s+["“«].*["”»]$/u, '')
      .replaceAll('"', '')
      .trim();
    if (!subject) return of(null);
    const host = 'commons.wikimedia.org';
    return this.query(host, {
      ...metadataParams,
      generator: 'search',
      gsrnamespace: '6',
      gsrsearch: `"${subject}" ${municipality}`,
      gsrlimit: '5',
      iiprop: 'url|extmetadata',
      iiurlwidth: '320',
    }).pipe(
      map(({ query }) => {
        const normalized = normalizedTitle(subject);
        const relevance = (page: WikiPage) =>
          Number(normalizedTitle(page.title ?? '').includes(normalized));
        const pages = (query?.pages ?? [])
          .filter((page) => /\.(jpe?g|png|webp)$/i.test(page.title ?? ''))
          .sort((a, b) => relevance(b) - relevance(a) || (a.index ?? 0) - (b.index ?? 0));
        for (const page of pages) {
          const photo = photoFrom(page, host);
          if (photo) return photo;
        }
        return null;
      }),
    );
  }

  private wikipedia(place: Place, wiki: ReturnType<typeof wikipediaReference>) {
    const name = normalizedTitle(place.name);
    const locality = normalizedTitle(place.municipality ?? '');
    const knownArticle = !wiki.search && wiki.url.pathname.startsWith('/wiki/');
    const languageHost = knownArticle ? wiki.url.hostname : 'it.wikipedia.org';
    const article = knownArticle ? wiki.url.pathname.slice('/wiki/'.length) : '';
    let title = place.name;
    try {
      if (article) title = decodeURIComponent(article);
    } catch {
      return of(null);
    }
    const titles =
      !knownArticle && place.municipality ? `${title}|${title} (${place.municipality})` : title;
    const photoParams = {
      prop: 'pageimages|coordinates',
      piprop: 'name|thumbnail',
      pithumbsize: '320',
      pilicense: 'free',
    };
    const eligible = (candidate: WikiPage) => {
      if (!candidate.pageimage || !isThumbnail(candidate.thumbnail?.source)) return false;
      if (knownArticle) return true;
      const candidateName = normalizedTitle(candidate.title ?? '');
      const exact =
        candidateName === name || (!!locality && candidateName === `${name} ${locality}`);
      const coords = candidate.coordinates?.[0];
      if (!coords || place.latitude === undefined || place.longitude === undefined) return exact;
      return (
        (exact || ` ${candidateName} `.includes(` ${name} `)) &&
        Math.abs(coords.lat - place.latitude) <= 0.06 &&
        Math.abs(coords.lon - place.longitude) <= 0.08
      );
    };
    return this.query(languageHost, { ...photoParams, titles, redirects: '1' }).pipe(
      switchMap(({ query }) => {
        const page = query?.pages?.find(eligible);
        if (page || knownArticle || !name) return of(page);
        return this.query(languageHost, {
          ...photoParams,
          generator: 'search',
          gsrsearch: wiki.url.searchParams.get('search') ?? place.name,
          gsrnamespace: '0',
          gsrlimit: '8',
        }).pipe(map(({ query }) => query?.pages?.find(eligible)));
      }),
      switchMap((page) => {
        const url = page?.thumbnail?.source;
        if (!page?.pageimage || !isThumbnail(url)) return of(null);
        const host = url.includes('/wikipedia/commons/') ? 'commons.wikimedia.org' : languageHost;
        const file = 'File:' + page.pageimage;
        return this.query(host, { ...metadataParams, titles: file }).pipe(
          map(({ query }) => photoFrom({ ...query?.pages?.[0], title: file }, host, url)),
        );
      }),
    );
  }

  private query(host: string, params: Record<string, string>) {
    return this.http.get<WikiResponse>(`https://${host}/w/api.php`, {
      params: { action: 'query', format: 'json', formatversion: '2', origin: '*', ...params },
    });
  }
}
