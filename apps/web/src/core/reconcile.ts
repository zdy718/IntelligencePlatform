// Checkpoint reconciliation.
//
// Observations are matched to expected slots as a bipartite graph:
//   * an identified observation (subjectId) may only fill the slot for that subject;
//   * an anonymous observation (group) may fill any slot belonging to that group;
//     group "*" means "some sock, identity unknown" and fits any slot.
// We maximize the number of matches, so one observation never satisfies two
// slots. We then ask which slots could be the missing ones across *all*
// maximum matchings: if every optimum leaves the same individual unmatched the
// shortage is individual; otherwise it is a group shortage and no ID is invented.

import type { ManifestSlot, Observation } from "./types";

export interface ReconcileResult {
  status: "balanced" | "short" | "surplus" | "partial";
  complete: boolean;
  expectedQuantity: number;
  observedQuantity: number;
  matched: number;
  shortage: number;
  surplus: number;
  lowerBound: number;
  unverified: number;
  definitelyMissing: string[];
  possiblyMissing: string[];
  subjectKind: "individual" | "group" | "none";
  subject: string | null;
  surplusObservations: string[];
  assignment: Record<string, string>; // observation id -> slot id
}

function fits(o: Observation, s: ManifestSlot): boolean {
  if (o.subjectId) return s.subjectId === o.subjectId;
  if (o.group === "*") return true;
  return !!o.group && s.groups.includes(o.group);
}

/** Kuhn's augmenting-path maximum bipartite matching. Sizes here are tiny. */
function maxMatching(
  slots: ManifestSlot[],
  obs: Observation[],
  excludedSlots: Set<string> = new Set(),
  excludedObs: Set<string> = new Set(),
): { size: number; slotOf: Map<string, string> } {
  const slotOwner = new Map<string, string>(); // slot -> obs
  const adj = new Map<string, ManifestSlot[]>();
  // Identified observations first, as the spec asks; then anonymous ones.
  const ordered = [...obs].sort((a, b) => Number(!a.subjectId) - Number(!b.subjectId));
  for (const o of ordered)
    adj.set(o.id, slots.filter((s) => !excludedSlots.has(s.slot) && fits(o, s)));

  const tryAssign = (oid: string, seen: Set<string>): boolean => {
    for (const s of adj.get(oid) ?? []) {
      if (seen.has(s.slot)) continue;
      seen.add(s.slot);
      const owner = slotOwner.get(s.slot);
      if (owner === undefined || tryAssign(owner, seen)) {
        slotOwner.set(s.slot, oid);
        return true;
      }
    }
    return false;
  };
  for (const o of ordered) if (!excludedObs.has(o.id)) tryAssign(o.id, new Set());
  const slotOf = new Map<string, string>();
  for (const [slot, oid] of slotOwner) slotOf.set(oid, slot);
  return { size: slotOwner.size, slotOf };
}

export function reconcile(
  manifest: ManifestSlot[],
  checkpoint: { complete: boolean; observations: Observation[] },
): ReconcileResult {
  const obs = checkpoint.observations;
  const { size: M, slotOf } = maxMatching(manifest, obs);
  const expectedQuantity = manifest.length;
  const observedQuantity = obs.length;
  const assignment = Object.fromEntries(slotOf);
  const surplusObservations = obs.filter((o) => !slotOf.has(o.id)).map((o) => o.id);

  if (!checkpoint.complete) {
    // A partial view proves a lower bound and nothing about absence.
    return {
      status: "partial",
      complete: false,
      expectedQuantity,
      observedQuantity,
      matched: M,
      shortage: 0,
      surplus: 0,
      lowerBound: observedQuantity,
      unverified: Math.max(0, expectedQuantity - M),
      definitelyMissing: [],
      possiblyMissing: [],
      subjectKind: "none",
      subject: null,
      surplusObservations: [],
      assignment,
    };
  }

  const shortage = Math.max(0, expectedQuantity - M);
  const surplus = observedQuantity - M;

  const possiblyMissing: string[] = [];
  const definitelyMissing: string[] = [];
  if (shortage > 0) {
    for (const s of manifest) {
      // Unmatched in some maximum matching ⇔ removing the slot keeps the optimum.
      const without = maxMatching(manifest, obs, new Set([s.slot])).size;
      if (without !== M) continue;
      possiblyMissing.push(s.slot);
      // Matched in some maximum matching ⇔ pinning it to a compatible observation keeps the optimum.
      const canBeMatched = obs.some(
        (o) => fits(o, s) && 1 + maxMatching(manifest, obs, new Set([s.slot]), new Set([o.id])).size === M,
      );
      if (!canBeMatched) definitelyMissing.push(s.slot);
    }
  }

  let subjectKind: ReconcileResult["subjectKind"] = "none";
  let subject: string | null = null;
  if (shortage > 0) {
    const slotById = new Map(manifest.map((s) => [s.slot, s]));
    const individuals = definitelyMissing.filter((id) => slotById.get(id)?.subjectId);
    if (individuals.length === shortage && possiblyMissing.length === shortage) {
      subjectKind = "individual";
      subject = shortage === 1 ? slotById.get(individuals[0])!.subjectId! : individuals.join(",");
    } else {
      subjectKind = "group";
      const groupSets = possiblyMissing.map((id) => new Set(slotById.get(id)!.groups));
      const common = [...(groupSets[0] ?? [])].filter((g) => groupSets.every((gs) => gs.has(g)));
      subject = common[0] ?? "load";
    }
  }

  return {
    status: shortage > 0 ? "short" : surplus > 0 ? "surplus" : "balanced",
    complete: true,
    expectedQuantity,
    observedQuantity,
    matched: M,
    shortage,
    surplus,
    lowerBound: observedQuantity,
    unverified: 0,
    definitelyMissing,
    possiblyMissing,
    subjectKind,
    subject,
    surplusObservations,
    assignment,
  };
}

/**
 * The interval in which a subject could have been lost: from the last complete
 * checkpoint at which it was matched to the first complete checkpoint at which
 * it was definitely or possibly missing.
 */
export function lossInterval(
  manifest: ManifestSlot[],
  checkpoints: { id: string; at: string; complete: boolean; observations: Observation[] }[],
  slot: string,
): { lastSeen: string | null; firstMissing: string | null; lastSeenCheckpoint: string | null; firstMissingCheckpoint: string | null } {
  let lastSeen: string | null = null;
  let lastSeenCheckpoint: string | null = null;
  const sorted = [...checkpoints].sort((a, b) => a.at.localeCompare(b.at));
  for (const cp of sorted) {
    if (!cp.complete) continue;
    const r = reconcile(manifest, cp);
    if (r.possiblyMissing.includes(slot)) {
      return { lastSeen, lastSeenCheckpoint, firstMissing: cp.at, firstMissingCheckpoint: cp.id };
    }
    lastSeen = cp.at;
    lastSeenCheckpoint = cp.id;
  }
  return { lastSeen, lastSeenCheckpoint, firstMissing: null, firstMissingCheckpoint: null };
}
