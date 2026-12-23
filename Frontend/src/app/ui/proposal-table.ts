import { Component, computed, input, signal, type Signal } from '@angular/core';
import { type EconomicStopProposal, proposalStatus } from '../api/itinerary';

const columns = {
  experience: { label: 'Esperienza', value: (item: EconomicStopProposal) => item.stop.name },
  itinerary: { label: 'Itinerario', value: (item: EconomicStopProposal) => item.itineraryTitle },
  operator: { label: 'Operatore', value: (item: EconomicStopProposal) => item.operatorName },
  segment: {
    label: 'Segmento',
    value: (item: EconomicStopProposal) => `${item.departureName} ${item.arrivalName}`,
  },
  status: { label: 'Stato', value: (item: EconomicStopProposal) => proposalStatus[item.status] },
  price: { label: 'Prezzo a persona', value: (item: EconomicStopProposal) => item.stop.price },
  updated: {
    label: 'Aggiornata',
    value: (item: EconomicStopProposal) => Date.parse(item.updatedAt) || 0,
  },
};

export type ProposalColumn = keyof typeof columns;
const collator = new Intl.Collator('it', { numeric: true, sensitivity: 'base' });

/** Shared sort order and status filter for both proposal tables. */
export class ProposalTable {
  readonly filter = signal('');
  readonly columns: ProposalColumn[];
  readonly current = signal<{ column: ProposalColumn; direction: 'ascending' | 'descending' }>({
    column: 'updated',
    direction: 'descending',
  });
  readonly visible = computed(() => {
    const filter = this.filter();
    const matching = this.proposals().filter(({ status }) =>
      filter === 'history'
        ? status !== 'pending' && status !== 'approved'
        : !filter || status === filter,
    );
    return this.order(matching);
  });

  constructor(
    private readonly proposals: Signal<readonly EconomicStopProposal[]>,
    group: 'itinerary' | 'operator',
  ) {
    this.columns = ['experience', group, 'segment', 'status', 'price', 'updated'];
  }

  change(column: ProposalColumn): void {
    this.current.update((current) => ({
      column,
      direction:
        current.column === column && current.direction === 'ascending' ? 'descending' : 'ascending',
    }));
  }

  private order(items: EconomicStopProposal[]): EconomicStopProposal[] {
    const { column, direction } = this.current();
    const value = columns[column].value;
    const multiplier = direction === 'ascending' ? 1 : -1;
    return items.sort((a, b) => {
      const left = value(a);
      const right = value(b);
      return (
        multiplier *
        (typeof left === 'number' && typeof right === 'number'
          ? left - right
          : collator.compare(String(left), String(right)))
      );
    });
  }
}

@Component({
  selector: 'th[appProposalColumn]',
  host: {
    scope: 'col',
    '[attr.aria-sort]': 'direction()',
  },
  template: `
    <button class="proposal-sort" type="button" (click)="sort().change(column())">
      {{ columns[column()].label }}
      <span aria-hidden="true">{{
        direction() === 'ascending' ? '↑' : direction() === 'descending' ? '↓' : '↕'
      }}</span>
    </button>
  `,
})
export class ProposalColumnHeader {
  readonly column = input.required<ProposalColumn>({ alias: 'appProposalColumn' });
  readonly sort = input.required<ProposalTable>();
  protected readonly columns = columns;

  protected direction(): 'ascending' | 'descending' | null {
    const { column, direction } = this.sort().current();
    return column === this.column() ? direction : null;
  }
}
