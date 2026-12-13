import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { StopImage } from './stop-image';

describe('StopImage', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it.each([
    ['Museo diocesano "Mons. Cesare Recanatini"', 'Ancona', '"Museo diocesano" Ancona'],
    ["Abbazia di Sant'Urbano", 'Apiro', `"Abbazia di Sant'Urbano" Apiro`],
  ])(
    'requests a fresh Commons thumbnail for %s on each lookup',
    async (name, municipality, query) => {
      const service = TestBed.inject(StopImage);
      const http = TestBed.inject(HttpTestingController);
      for (const id of [1, 2]) {
        const photo = firstValueFrom(service.lookup({ name, municipality }));
        const request = http.expectOne(
          (req) =>
            req.url === 'https://commons.wikimedia.org/w/api.php' &&
            req.params.get('gsrsearch') === query,
        );
        const thumburl = `https://thumb.wikimedia.org/wikipedia/commons/thumb/${id}.jpg`;
        const extmetadata = {
          Artist: { value: 'Autore' },
          LicenseShortName: { value: 'CC BY 4.0' },
        };
        request.flush({
          query: { pages: [{ title: 'File:Example.jpg', imageinfo: [{ thumburl, extmetadata }] }] },
        });
        expect(await photo).toMatchObject({ url: thumburl, attribution: 'Autore · CC BY 4.0' });
      }
    },
  );

  it('uses the editor cover without a Wikimedia request', async () => {
    const coverImageUrl = 'https://example.com/cover.jpg';
    const result = await firstValueFrom(
      TestBed.inject(StopImage).lookup({ name: 'Rocca', municipality: 'Apiro', coverImageUrl }),
    );
    expect(result?.url).toBe(coverImageUrl);
  });

  it('leaves the preview without a photo if the APIs fail', async () => {
    const http = TestBed.inject(HttpTestingController);
    const result = firstValueFrom(
      TestBed.inject(StopImage).lookup({ name: 'Rocca', municipality: 'Apiro' }),
    );
    for (const host of ['commons.wikimedia.org', 'it.wikipedia.org']) {
      http
        .expectOne((req) => req.url === `https://${host}/w/api.php`)
        .flush(null, { status: 503, statusText: 'Unavailable' });
    }
    expect(await result).toBeNull();
  });
});
