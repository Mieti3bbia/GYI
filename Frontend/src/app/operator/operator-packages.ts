import {
  afterNextRender,
  Component,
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
import { EconomicStopsApi } from '../api/economic-stops-api';
import type { ExperiencePackage } from '../api/itinerary';
import { PackagesApi } from '../api/packages-api';
import { bindRequest } from '../api/request';
import { euros, formatPrice } from '../ui/format';
import { PackageCard } from '../ui/package-card';
import { UiIcon } from '../ui/ui-icon';
import { PackageDraft } from './package-draft';
import { PackageHistory } from './package-history';

@Component({
  selector: 'app-operator-packages',
  imports: [FormsModule, PackageCard, PackageHistory, UiIcon],
  templateUrl: './operator-packages.html',
  styleUrl: './operator-packages.css',
})
export class OperatorPackages {
  readonly createExperience = output<void>();
  readonly saving = model(false);
  private readonly proposals = inject(EconomicStopsApi);
  private readonly api = inject(PackagesApi);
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
  protected readonly draft = new PackageDraft();
  private readonly load = bindRequest(this.loading);
  private readonly write = bindRequest(this.saving);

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
        proposals: this.proposals.operatorProposals(),
        routes: this.proposals.openItineraries(),
      }),
      {
        next: ({ items, proposals, routes }) => {
          this.items.set(items);
          this.draft.setChoices(proposals, routes);
        },
        error: () => this.error.set('Impossibile aggiornare i pacchetti. Riprova.'),
      },
    );
  }

  protected start(offer?: ExperiencePackage): void {
    if (offer && !this.draft.canEdit(offer)) return;
    this.deleting.set(null);
    this.draft.start(offer);
    this.error.set('');
    this.notice.set('');
    this.composing.set(true);
    afterNextRender(() => this.nameInput()?.nativeElement.focus(), { injector: this.injector });
  }

  protected cancel(): void {
    this.composing.set(false);
    this.draft.editing.set(undefined);
    this.error.set('');
    this.heading().nativeElement.focus();
  }

  protected submit(): void {
    const input = this.draft.input();
    if (this.saving() || !input) return;
    this.error.set('');
    this.write(this.api.savePackage(input, this.draft.editing()), {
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
