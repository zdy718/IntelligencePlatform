// Case lifecycle and containment rules.

import type { CaseStatus } from "./types";

export type CaseCommand =
  | "start_investigation"
  | "record_negative_inspection"
  | "record_candidate"
  | "reject_match"
  | "defer_match"
  | "confirm_match"
  | "reopen";

export class TransitionError extends Error {}

export function transition(
  from: CaseStatus,
  command: CaseCommand,
  args: { reason?: string; evidenceId?: string } = {},
): CaseStatus {
  const active = from === "open" || from === "investigating";
  switch (command) {
    case "start_investigation":
      if (from === "closed") throw new TransitionError("Case is closed");
      return from === "open" ? "investigating" : from;
    case "record_negative_inspection":
      if (from === "closed") throw new TransitionError("Case is closed");
      return from === "open" ? "investigating" : from;
    case "record_candidate":
      if (from === "closed") throw new TransitionError("Case is closed");
      if (from === "candidate_found") throw new TransitionError("A candidate is already awaiting identification");
      return "candidate_found";
    case "reject_match":
      if (from !== "candidate_found") throw new TransitionError("No candidate awaiting identification");
      return "investigating";
    case "defer_match":
      if (from !== "candidate_found") throw new TransitionError("No candidate awaiting identification");
      return "candidate_found";
    case "confirm_match":
      if (from !== "candidate_found") throw new TransitionError("No candidate awaiting identification");
      return "closed";
    case "reopen":
      if (from !== "closed") throw new TransitionError("Only a closed case can be reopened");
      if (!args.reason?.trim() || !args.evidenceId?.trim())
        throw new TransitionError("Reopening requires a reason and an evidence reference");
      return "investigating";
    default:
      void active;
      throw new TransitionError(`Unknown command ${command satisfies never}`);
  }
}

/**
 * Containment graph (LOCATED_IN). Each child has one immediate parent.
 * Rejects any placement that would create a cycle.
 */
export class Containment {
  private parent = new Map<string, string>();

  constructor(edges: [string, string][] = []) {
    for (const [c, p] of edges) this.place(c, p);
  }

  place(child: string, parent: string): void {
    if (child === parent) throw new TransitionError(`${child} cannot be placed inside itself`);
    for (let cur: string | undefined = parent; cur; cur = this.parent.get(cur))
      if (cur === child) throw new TransitionError(`Placing ${child} in ${parent} would create a containment cycle`);
    this.parent.set(child, parent);
  }

  immediate(child: string): string | undefined {
    return this.parent.get(child);
  }

  /** Immediate container first, then each enclosing place. */
  chain(child: string): string[] {
    const out: string[] = [];
    for (let cur = this.parent.get(child); cur; cur = this.parent.get(cur)) out.push(cur);
    return out;
  }
}
