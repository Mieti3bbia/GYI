import type { ExperiencePackage, PackageChange } from '../api/packages';

export interface MissingPackage {
  id?: string;
  name: string;
}

interface PackageSelection {
  selected: readonly ExperiencePackage[];
  unavailable: readonly MissingPackage[];
  modifications: ReadonlyMap<string, PackageChange>;
}

/** Resolve a catalog refresh without mutating the plan. Unchanged offers keep the current share link. */
export function reconcilePackages(
  current: readonly ExperiencePackage[],
  incoming: readonly ExperiencePackage[],
  { selected, unavailable, modifications }: PackageSelection,
) {
  const latest = new Map(
    incoming.filter((offer) => offer.status === 'approved').map((offer) => [offer.id, offer]),
  );
  const changed = (offer: ExperiencePackage) => latest.get(offer.id)?.revision !== offer.revision;
  if (current.length === latest.size && !current.some(changed)) return null;

  const retained = new Set<string>();
  const included = new Set<string>();
  const changes: PackageChange[] = [];
  const missing = unavailable.filter((item) => !item.id || !latest.has(item.id));
  // As on the server, replacements win conflicts. Preserve the visitor's original price across refreshes.
  for (const offer of [...selected].sort((a, b) => Number(changed(b)) - Number(changed(a)))) {
    const replacement = latest.get(offer.id);
    if (!replacement || replacement.experienceIds.some((id) => included.has(id))) {
      missing.push({ id: offer.id, name: offer.name });
      continue;
    }
    retained.add(offer.id);
    for (const id of replacement.experienceIds) included.add(id);
    const old = modifications.get(offer.id);
    if (old || changed(offer)) {
      changes.push({
        id: offer.id,
        name: replacement.name,
        previousPrice: old?.previousPrice ?? offer.price,
        previousRevision: old?.previousRevision ?? offer.revision,
        newPrice: replacement.price,
        revision: replacement.revision,
      });
    }
  }

  return {
    packageIds: selected.map((offer) => offer.id).filter((id) => retained.has(id)),
    included,
    missing,
    changes,
  };
}

/** The server infers revisions for a fresh selection. A modified visit keeps its original comparison prices. */
export function originalRevisions(
  offers: readonly ExperiencePackage[],
  changes: ReadonlyMap<string, PackageChange>,
): number[] {
  return changes.size
    ? offers.map(({ id, revision }) => changes.get(id)?.previousRevision ?? revision)
    : [];
}
