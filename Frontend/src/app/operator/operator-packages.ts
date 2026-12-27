import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import type { EconomicStopProposal, ExperiencePackage } from '../api/itinerary';
import { ItinerariesApi } from '../api/itineraries-api';
import { bindRequest } from '../api/request';
import { hasCentPrecision } from '../stops/validators';
import { euros, formatPrice } from '../ui/format';
import { PackageCard } from '../ui/package-card';
import { UiIcon } from '../ui/ui-icon';

interface SegmentChoices {
  key: string;
  itineraryId: string;
  open: boolean;
  label: string;
  proposals: EconomicStopProposal[];
}

function segmentKey(itineraryId: string, from: string, to: string) {
  return [itineraryId, from, to].join('/');
}

/** Equal stop names or even the same directed pair on different itineraries must not merge. */
function packageSegments(proposals: EconomicStopProposal[], open: Set<string>): SegmentChoices[] {
  const groups = new Map<string, SegmentChoices>();
  for (const proposal of proposals) {
    const { itineraryId, status, stop, itineraryTitle, departureName, arrivalName } = proposal;
    if (status !== 'approved') continue;
    const key = segmentKey(itineraryId, stop.departureStopId, stop.arrivalStopId);
    if (!groups.has(key)) {
      groups.set(key, {
        key,
        itineraryId,
        open: open.has(itineraryId),
        label: itineraryTitle + ' · ' + departureName + ' → ' + arrivalName,
        proposals: [],
      });
    }
    groups.get(key)!.proposals.push(proposal);
  }
  return [...groups.values()].filter((group) => group.proposals.length >= 2);
}

@Component({
  selector: 'app-operator-packages',
  imports: [FormsModule, PackageCard, UiIcon],
  templateUrl: './operator-packages.html',
  styleUrl: './operator-packages.css',
})
export class OperatorPackages {
  readonly createExperience = output<void>();
  readonly saving = model(false);
  private readonly api = inject(ItinerariesApi);
  private readonly injector = inject(Injector);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');
  private readonly nameInput = viewChild<ElementRef<HTMLInputElement>>('nameInput');
  protected readonly euros = euros;
  protected readonly formatPrice = formatPrice;
  protected readonly items = signal<ExperiencePackage[]>([]);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly deleting = signal<string | null>(null);
  protected readonly composing = signal(false);
  protected readonly editing = signal<ExperiencePackage | undefined>(undefined);
  protected readonly selectedKey = signal('');
  protected readonly name = signal('');
  protected readonly price = signal<number | null>(null);
  protected readonly ids = signal<string[]>([]);
  private readonly load = bindRequest(this.loading);
  private readonly write = bindRequest(this.saving);
  private readonly groups = signal<SegmentChoices[]>([]);
  protected readonly segments = computed(() => {
    const offer = this.editing();
    return this.groups().filter((group) =>
      offer ? group.itineraryId === offer.itineraryId : group.open,
    );
  });
  protected readonly segment = computed(() =>
    this.segments().find((item) => item.key === this.selectedKey()),
  );
  protected readonly totalCents = computed(
    () =>
      this.segment()?.proposals.reduce(
        (sum, { stop }) =>
          this.ids().includes(stop.id) ? sum + Math.round(stop.price * 100) : sum,
        0,
      ) ?? 0,
  );
  protected readonly maximum = computed(() => Math.max(0, this.totalCents() - 1) / 100);
  protected readonly validPrice = computed(() => {
    const price = this.price();
    return price !== null && price > 0 && price <= this.maximum() && hasCentPrecision(price);
  });

  constructor() {
    this.refresh();
    afterNextRender(() => this.heading().nativeElement.focus());
  }

  protected refresh(): void {
    this.error.set('');
    this.deleting.set(null);
    this.load(
      forkJoin({
        items: this.api.operatorPackages(),
        proposals: this.api.operatorProposals(),
        routes: this.api.openItineraries(),
      }),
      {
        next: ({ items, proposals, routes }) => {
          this.items.set(items);
          this.groups.set(packageSegments(proposals, new Set(routes.map((route) => route.id))));
        },
        error: () => this.error.set('Impossibile aggiornare i pacchetti. Riprova.'),
      },
    );
  }

  protected canEdit(offer: ExperiencePackage): boolean {
    return this.groups().some((group) => group.itineraryId === offer.itineraryId);
  }

  protected start(offer?: ExperiencePackage): void {
    this.deleting.set(null);
    this.editing.set(offer);
    this.name.set(offer?.name ?? '');
    this.price.set(offer?.price ?? null);
    this.error.set('');
    this.notice.set('');
    const original =
      offer && segmentKey(offer.itineraryId, offer.departureStopId, offer.arrivalStopId);
    const group = this.segments().find((item) => item.key === original) ?? this.segments()[0];
    this.selectedKey.set(group.key);
    this.ids.set(
      offer?.experienceIds.filter((id) => group.proposals.some((p) => p.stop.id === id)) ?? [],
    );
    this.composing.set(true);
    afterNextRender(() => this.nameInput()?.nativeElement.focus(), { injector: this.injector });
  }

  protected toggle(id: string, checked: boolean): void {
    this.ids.update((ids) => (checked ? [...ids, id] : ids.filter((other) => other !== id)));
    this.error.set('');
  }

  protected cancel(): void {
    this.composing.set(false);
    this.editing.set(undefined);
    this.error.set('');
    this.heading().nativeElement.focus();
  }

  protected submit(): void {
    const name = this.name().trim();
    const price = this.price();
    if (this.saving() || !name || this.ids().length < 2 || !this.validPrice() || price === null)
      return;
    this.error.set('');
    this.write(this.api.savePackage({ name, price, experienceIds: this.ids() }, this.editing()), {
      next: () => {
        this.cancel();
        this.notice.set('Pacchetto inviato all’editor per l’approvazione.');
        this.refresh();
      },
      error: ({ error }) =>
        this.error.set(
          error?.errors?.price?.[0] ??
            error?.errors?.experienceIds?.[0] ??
            error?.errors?.name?.[0] ??
            error?.detail ??
            'Impossibile inviare il pacchetto. Aggiorna l’elenco e riprova.',
        ),
    });
  }

  protected remove(offer: ExperiencePackage): void {
    if (this.saving() || this.deleting() !== offer.id) return;
    this.error.set('');
    this.write(this.api.deletePackage(offer.id), {
      next: () => {
        this.items.update((items) => items.filter((item) => item.id !== offer.id));
        this.notice.set('Pacchetto eliminato. Le esperienze singole sono rimaste invariate.');
        this.deleting.set(null);
      },
      error: () =>
        this.error.set('Impossibile eliminare il pacchetto. Aggiorna l’elenco e riprova.'),
    });
  }
}
