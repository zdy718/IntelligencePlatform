// Two clocks: occurrence time (when it happened) and record time (when the
// Bureau learned of it). Replays at a past moment show only what was known.

import type { Evidence, GraphEdge, Scenario } from "./types";
import { toSec } from "./time";

export type Visibility = "known" | "future" | "late"; // late = happened before t but recorded after

export function visibility(e: Evidence, at: number, base: string): Visibility {
  const occurred = toSec(e.occurred, base);
  const recorded = toSec(e.recorded, base);
  if (recorded <= at) return "known";
  return occurred <= at ? "late" : "future";
}

/** Evidence visible at `at`. Retrospective mode reveals later records too. */
export function knownEvidence(all: Evidence[], at: number, base: string, retrospective: boolean): Evidence[] {
  return retrospective ? all : all.filter((e) => visibility(e, at, base) === "known");
}

export function edgeKnown(edge: GraphEdge, evidence: Evidence[], at: number, base: string, retrospective: boolean): boolean {
  if (retrospective) return true;
  return edge.evidence.every((id) => {
    const e = evidence.find((x) => x.id === id);
    return e ? visibility(e, at, base) === "known" : false;
  });
}

export function timelineBounds(s: Scenario, extra: Evidence[]): [number, number] {
  const times = [...s.evidence, ...extra]
    .map((e) => toSec(e.occurred, s.date))
    .filter((t) => t >= 0 && t < 86400);
  return [Math.min(...times) - 300, Math.max(...times, toSec(s.investigationStartsAt, s.date)) + 300];
}
