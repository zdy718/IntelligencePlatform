// Search intelligence: weights over mutually exclusive locations, Bayesian
// update after a failed inspection, and the two greedy rankings.

import type { SearchConfig, SearchTarget, SearchMethod } from "./types";

export type Weights = Record<string, number>;

export function priors(config: SearchConfig): Weights {
  const w: Weights = {};
  for (const t of config.targets) w[t.id] = t.prior ?? 0;
  w[config.elsewhere.id] = config.elsewhere.prior ?? 0;
  return w;
}

export function normalize(w: Weights): Weights {
  const total = Object.values(w).reduce((a, b) => a + b, 0);
  if (!(total > 0)) throw new Error("Cannot normalize an empty or zero distribution");
  const out: Weights = {};
  for (const [k, v] of Object.entries(w)) {
    if (v < 0) throw new Error(`Negative weight for ${k}`);
    out[k] = v / total;
  }
  return out;
}

/** A sock actually at `targetId` would be missed with probability 1 − detection. */
export function updateAfterMiss(w: Weights, targetId: string, detection: number): Weights {
  if (!(targetId in w)) throw new Error(`Unknown target ${targetId}`);
  if (detection < 0 || detection > 1) throw new Error("Detection must be within [0, 1]");
  return normalize({ ...w, [targetId]: w[targetId] * (1 - detection) });
}

/** Expected finds per minute of search effort: 60 × p × d / seconds. A rate, not a probability. */
export function payoffRate(p: number, detection: number, seconds: number): number {
  return (60 * p * detection) / seconds;
}

export function inspectionKey(targetId: string, method: string, coverage: string, scene = 0): string {
  return `${targetId}|${method}|${coverage}|scene${scene}`;
}

/** Shortest walking seconds between rooms on the navigation graph (Dijkstra). */
export function walkSeconds(
  nav: { from: string; to: string; seconds: number }[],
  from: string,
  to: string,
): number {
  if (from === to) return 0;
  const dist = new Map<string, number>([[from, 0]]);
  const done = new Set<string>();
  while (true) {
    let cur: string | null = null;
    for (const [k, v] of dist) if (!done.has(k) && (cur === null || v < dist.get(cur)!)) cur = k;
    if (cur === null) return Infinity;
    if (cur === to) return dist.get(cur)!;
    done.add(cur);
    for (const e of nav) {
      const next = e.from === cur ? e.to : e.to === cur ? e.from : null;
      if (!next) continue;
      const d = dist.get(cur)! + e.seconds;
      if (d < (dist.get(next) ?? Infinity)) dist.set(next, d);
    }
  }
}

export interface RankedOption {
  target: SearchTarget;
  method: SearchMethod;
  room: string;
  probability: number | null;
  walk: number;
  rate: number | null; // with walking
  rawRate: number | null; // without walking, as in the spec table
  alreadyDone: boolean;
}

export type SortMode = "likely" | "payoff" | "rule";

export function rankOptions(args: {
  config: SearchConfig;
  weights: Weights;
  mode: SortMode;
  roomOf: (t: SearchTarget) => string;
  position: string;
  nav: { from: string; to: string; seconds: number }[];
  done: Set<string>;
  sceneOf: (t: SearchTarget) => number;
}): RankedOption[] {
  const { config, weights, mode, roomOf, position, nav, done, sceneOf } = args;
  const probabilistic = config.kind === "probabilistic";
  const opts: RankedOption[] = [];
  config.targets.forEach((target) => {
    // Rank each target by its first method not yet performed; fall back to the primary method.
    const method =
      target.methods.find((m) => !done.has(inspectionKey(target.id, m.id, m.coverage, sceneOf(target)))) ??
      target.methods[0];
    const room = roomOf(target);
    const walk = walkSeconds(nav, position, room);
    const p = probabilistic ? weights[target.id] ?? 0 : null;
    const d = method.detection ?? null;
    opts.push({
      target,
      method,
      room,
      probability: p,
      walk,
      rate: p !== null && d !== null ? payoffRate(p, d, method.seconds + walk) : null,
      rawRate: p !== null && d !== null ? payoffRate(p, d, method.seconds) : null,
      alreadyDone: done.has(inspectionKey(target.id, method.id, method.coverage, sceneOf(target))),
    });
  });
  const ruleIndex = (o: RankedOption) => config.targets.indexOf(o.target);
  const sorted = [...opts].sort((a, b) => {
    if (a.alreadyDone !== b.alreadyDone) return a.alreadyDone ? 1 : -1;
    if (!probabilistic || mode === "rule") return ruleIndex(a) - ruleIndex(b);
    if (mode === "likely") return (b.probability ?? 0) - (a.probability ?? 0) || ruleIndex(a) - ruleIndex(b);
    return (b.rate ?? 0) - (a.rate ?? 0) || ruleIndex(a) - ruleIndex(b);
  });
  return sorted;
}
