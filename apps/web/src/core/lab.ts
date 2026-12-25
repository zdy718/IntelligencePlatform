// Counterfactual laboratory. Every function here works on an isolated branch:
// nothing it computes can close the real case or touch the household record.

import type { Checkpoint, HiddenOutcome, Scenario } from "./types";
import { initialState, reduce, type CaseState } from "./reducer";
import { lossInterval } from "./reconcile";

let branchCounter = 0;
export function newBranchId(caseId: string): string {
  branchCounter += 1;
  return `${caseId}-SIM-${String(branchCounter).padStart(2, "0")}`;
}

/** Replay with added information: inject a hypothetical complete count at `at`. */
export function injectCount(s: Scenario, slot: string, at: string) {
  const before = lossInterval(s.manifest, s.checkpoints, slot);
  const hypothetical: Checkpoint = {
    id: "CP-HYP",
    stage: "hypothetical",
    label: "Hypothetical count",
    at,
    scope: "Hypothetical complete count (SIMULATED)",
    complete: true,
    evidenceId: "SIM",
    observations: s.manifest.map((m, i) => (m.subjectId ? { id: `h${i}`, subjectId: m.subjectId } : { id: `h${i}`, group: m.groups[0] })),
  };
  const after = lossInterval(s.manifest, [...s.checkpoints, hypothetical], slot);
  return { before, after };
}

/** Replay with a different decision: run a fixed search order on the same hidden scene. */
export function simulatePolicy(s: Scenario, hidden: HiddenOutcome, order: string[]) {
  let st: CaseState = initialState(s);
  const steps: { targetId: string; methodId: string; seconds: number; found: boolean }[] = [];
  for (const targetId of order) {
    const target = s.search.targets.find((t) => t.id === targetId);
    if (!target) continue;
    for (const m of target.methods.filter((x) => !x.extra)) {
      const before = st.searchSeconds;
      st = reduce(s, hidden, st, { type: "inspect", targetId, methodId: m.id });
      const found = st.status === "candidate_found";
      steps.push({ targetId, methodId: m.id, seconds: st.searchSeconds - before, found });
      if (found) return { seconds: st.searchSeconds, searches: steps.length, found: true, steps };
    }
  }
  return { seconds: st.searchSeconds, searches: steps.length, found: false, steps };
}

/** Seeded PRNG (mulberry32) so every policy and arm sees the same scenes. */
export function rng(seed: number) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export interface MeshAssumptions {
  seed: number;
  trials: number;
  socksPerLoad: number;
  escapeWithoutBag: number; // assumed per-sock probability of separating from the load
  escapeWithBag: number;
}

/** Paired synthetic loads with common random numbers: both arms share each draw. */
export function meshBagTrial(a: MeshAssumptions) {
  const rand = rng(a.seed);
  let lossesWithout = 0;
  let lossesWith = 0;
  for (let i = 0; i < a.trials; i++) {
    for (let j = 0; j < a.socksPerLoad; j++) {
      const u = rand();
      if (u < a.escapeWithoutBag) lossesWithout++;
      if (u < a.escapeWithBag) lossesWith++;
    }
  }
  return {
    ...a,
    lossesPer100Without: (100 * lossesWithout) / a.trials,
    lossesPer100With: (100 * lossesWith) / a.trials,
    avoidedPer100: (100 * (lossesWithout - lossesWith)) / a.trials,
  };
}

export function meshSensitivity(base: MeshAssumptions, multipliers = [0.5, 1, 2]) {
  return multipliers.flatMap((mNo) =>
    multipliers.map((mBag) =>
      meshBagTrial({ ...base, escapeWithoutBag: base.escapeWithoutBag * mNo, escapeWithBag: base.escapeWithBag * mBag }),
    ),
  );
}

/** External audit: what if we had just checked the duvet (or the scripted winning target) first? */
export function whatIfJustChecked(s: Scenario, hidden: HiddenOutcome, actual: CaseState) {
  const direct = simulatePolicy(s, hidden, [hidden.found.targetId]);
  const actualSearches = actual.inspections.length;
  return {
    direct,
    actualSeconds: actual.searchSeconds,
    actualSearches,
    avoidableSeconds: Math.max(0, actual.searchSeconds - direct.seconds),
    avoidableSearches: Math.max(0, actualSearches - direct.searches),
    infrastructureCost: 0, // static demo: no servers were harmed
  };
}
