import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import type {
  ExperiencePackage,
  PackageHistoryEntry,
  PackageInput,
  ReviewDecision,
} from './experiences';

@Injectable({ providedIn: 'root' })
export class PackagesApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/packages';

  operatorPackages() {
    return this.http.get<ExperiencePackage[]>(`${this.path}/mine`);
  }

  history(id: string) {
    return this.http.get<PackageHistoryEntry[]>(`${this.path}/mine/${id}/history`);
  }

  savePackage(input: PackageInput, existing?: ExperiencePackage) {
    return existing
      ? this.http.put<void>(`${this.path}/mine/${existing.id}`, {
          ...input,
          revision: existing.revision,
        })
      : this.http.post<void>(this.path, input);
  }

  deletePackage(id: string) {
    return this.http.delete<void>(`${this.path}/mine/${id}`);
  }

  reviewPackage(offer: ExperiencePackage, decision: ReviewDecision) {
    return this.http.put<void>(`${this.path}/itinerary/${offer.itineraryId}/${offer.id}`, {
      ...decision,
      revision: offer.revision,
    });
  }
}
