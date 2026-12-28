import { map, type Observable } from 'rxjs';
import type { EconomicStopsApi } from '../api/economic-stops-api';
import type { EconomicStopInput } from '../api/itinerary';
import type { ProposalEdit } from './proposal-destination';

export type ProposalChange = 'content' | 'deadline' | 'unchanged';

interface SavedProposal {
  id: string;
  revision: number;
  notice: string;
}

/** Keep the saved ID and revision available for the next edit, even before the list refreshes. */
export function saveProposal(
  api: EconomicStopsApi,
  source: ProposalEdit | null,
  input: EconomicStopInput,
  change: Exclude<ProposalChange, 'unchanged'>,
): Observable<SavedProposal> {
  if (!source) return api.submitProposal(input).pipe(map(created('Proposta')));
  const id = source.stop.id;
  if (source.mode === 'copy') return api.copyProposal(id, input).pipe(map(created('Copia')));
  if (source.mode === 'resubmit')
    return api.resubmitProposal(id, input).pipe(map(created('Proposta')));

  const { cancellationDeadlineHours, ...content } = input;
  const hours = cancellationDeadlineHours ?? null;
  if (change === 'deadline') {
    return api.setCancellationDeadline(id, hours).pipe(
      map(() => ({
        id,
        revision: source.revision,
        notice: 'Termine di cancellazione aggiornato. Lo stato della proposta è invariato.',
      })),
    );
  }

  // Another session can update the deadline without bumping the content revision.
  const revision = hours === (source.stop.cancellationDeadlineHours ?? null) ? content : input;
  return api.reviseProposal(id, revision, source.revision).pipe(
    map(() => ({
      id,
      revision: source.revision + 1,
      notice: 'Modifica inviata e in attesa di approvazione.',
    })),
  );
}

function created(label: 'Proposta' | 'Copia') {
  return ({ id }: { id: string }): SavedProposal => ({
    id,
    revision: 1,
    notice: label + ' inviata e in attesa di approvazione.',
  });
}
