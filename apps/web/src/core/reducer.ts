// The public case reducer. Pure and deterministic: the same scenario, hidden
// outcome and action sequence always produce the same state. The browser
// session stores only the action log and replays it.

import type { CaseStatus, Disposition, Evidence, HiddenOutcome, Scenario, SearchMethod, SearchTarget } from "./types";
import { inspectionKey, priors, updateAfterMiss, walkSeconds, type Weights } from "./search";
import { Containment, transition, TransitionError } from "./lifecycle";
import { fromSec, toSec } from "./time";
import { buildReport, type Report } from "./report";

export type Action =
  | { type: "inspect"; targetId: string; methodId: string }
  | { type: "judge"; verdict: "confirm" | "different" | "cannot_tell" }
  | { type: "reexamine" }
  | { type: "expand"; nodeId: string }
  | { type: "open_history"; applianceId: string }
  | { type: "expand_comparison"; applianceId: string }
  | { type: "move"; objectId: string; placeId: string }
  | { type: "reopen"; reason: string; evidenceId: string };

export interface InspectionRecord {
  eventId: string;
  targetId: string;
  methodId: string;
  coverage: string;
  outcome: "not_found" | "candidate";
  at: number; // scenario seconds when the inspection finished
  walk: number;
  seconds: number;
  prior: Weights | null;
  posterior: Weights | null;
  model: string;
  key: string;
}

export interface Notice {
  kind: "info" | "duplicate" | "miss" | "found" | "error" | "confirmed" | "reopened" | "comparison";
  text: string;
  refs?: string[];
}

export interface ReportRevision {
  revision: number;
  issuedAt: number;
  basisVersion: number;
  report: Report;
  withdrawn?: { reason: string; evidenceId: string; at: number };
}

export interface LogEvent {
  eventId: string;
  version: number;
  kind: string;
  occurredAt: string;
  recordedAt: string;
  payload: Record<string, unknown>;
}

export interface CaseState {
  caseId: string;
  status: CaseStatus;
  disposition: Disposition | null;
  version: number;
  clock: number;
  position: string;
  weights: Weights;
  inspections: InspectionRecord[];
  discovered: Evidence[];
  candidate: null | { evidenceId: string; status: "pending" | "deferred" | "rejected" | "confirmed" };
  expanded: string[];
  history: Record<string, "opened" | "expanded">;
  locations: Record<string, string>;
  reports: ReportRevision[];
  intakeQueue: { id: string; label: string; source: string }[];
  notice: Notice | null;
  investigativeActions: number;
  searchSeconds: number;
  firstDecisionIndex: number | null;
  actionIndex: number;
  log: LogEvent[];
}

export function initialState(s: Scenario): CaseState {
  const start = toSec(s.investigationStartsAt, s.date);
  const intake = s.checkpoints
    .flatMap((cp) => cp.observations)
    .filter((o) => o.group && o.group !== "*" && !s.manifest.some((m) => m.groups.includes(o.group!)))
    .map((o) => ({ id: o.id, label: o.label ?? o.group!, source: "folding count" }));
  return {
    caseId: s.caseId,
    status: "open",
    disposition: null,
    version: 1,
    clock: start,
    position: s.startPosition,
    weights: s.search.kind === "probabilistic" ? priors(s.search) : {},
    inspections: [],
    discovered: [],
    candidate: null,
    expanded: [s.graph.focus],
    history: {},
    locations: { ...s.locations },
    reports: [],
    intakeQueue: intake,
    notice: null,
    investigativeActions: 0,
    searchSeconds: 0,
    firstDecisionIndex: null,
    actionIndex: 0,
    log: [],
  };
}

export function roomOf(s: Scenario, locations: Record<string, string>, placeOrObject: string): string {
  let cur: string | undefined = locations[placeOrObject] ?? placeOrObject;
  for (let guard = 0; cur && guard < 20; guard++) {
    const place = s.places.find((p) => p.id === cur);
    if (place?.kind === "room") return place.id;
    cur = place ? place.parent ?? undefined : locations[cur];
  }
  return s.startPosition;
}

export function targetRoom(s: Scenario, locations: Record<string, string>, t: SearchTarget): string {
  return roomOf(s, locations, t.place ?? t.objectId ?? s.startPosition);
}

function containment(s: Scenario, locations: Record<string, string>): Containment {
  const c = new Containment();
  for (const p of s.places) if (p.parent) c.place(p.id, p.parent);
  for (const [child, parent] of Object.entries(locations)) c.place(child, parent);
  return c;
}

function stamp(state: CaseState, s: Scenario, kind: string, payload: Record<string, unknown>): CaseState {
  const version = state.version + 1;
  const eventId = `EV${101 + state.log.length}`;
  const at = fromSec(state.clock, s.date);
  return {
    ...state,
    version,
    log: [...state.log, { eventId, version, kind, occurredAt: at, recordedAt: at, payload }],
  };
}

function lastEventId(state: CaseState): string {
  return state.log[state.log.length - 1].eventId;
}

export function reduce(s: Scenario, hidden: HiddenOutcome, state: CaseState, action: Action): CaseState {
  const next = reduceInner(s, hidden, { ...state, notice: null }, action);
  return { ...next, actionIndex: state.actionIndex + 1 };
}

function reduceInner(s: Scenario, hidden: HiddenOutcome, state: CaseState, action: Action): CaseState {
  try {
    switch (action.type) {
      case "inspect":
        return inspect(s, hidden, state, action.targetId, action.methodId);
      case "judge":
        return judge(s, hidden, state, action.verdict);
      case "reexamine": {
        if (!state.candidate || state.candidate.status !== "rejected")
          return { ...state, notice: { kind: "error", text: "There is no rejected candidate to re-examine." } };
        const status = transition(state.status, "record_candidate");
        const st = stamp(
          { ...state, status, candidate: { ...state.candidate, status: "pending" }, investigativeActions: state.investigativeActions + 1 },
          s,
          "CandidateReexamined",
          { evidenceId: state.candidate.evidenceId },
        );
        return { ...st, notice: { kind: "info", text: "The candidate has been returned to the evidence desk for review.", refs: [state.candidate.evidenceId] } };
      }
      case "expand":
        if (state.expanded.includes(action.nodeId)) return state;
        return { ...state, expanded: [...state.expanded, action.nodeId], investigativeActions: state.investigativeActions + 1 };
      case "open_history":
        if (state.history[action.applianceId]) return state;
        return {
          ...state,
          history: { ...state.history, [action.applianceId]: "opened" },
          investigativeActions: state.investigativeActions + 1,
        };
      case "expand_comparison": {
        const h = s.applianceHistory[action.applianceId];
        if (!h) return state;
        return {
          ...state,
          history: { ...state.history, [action.applianceId]: "expanded" },
          investigativeActions: state.investigativeActions + 1,
          notice:
            h.loadsUsingAppliance === h.loads && h.alternativeAppliances === 0
              ? {
                  kind: "comparison",
                  text: `Comparison withdrawn for lack of a control group. The ${action.applianceId === "Y01" ? "dryer" : "appliance"} was present on all ${words(h.loads)} occasions. So was the floor.`,
                }
              : { kind: "comparison", text: "Comparison available." },
        };
      }
      case "move": {
        const locations = { ...state.locations, [action.objectId]: action.placeId };
        containment(s, locations); // throws on a cycle
        const st = stamp({ ...state, locations }, s, "ObjectMoved", { objectId: action.objectId, placeId: action.placeId });
        return {
          ...st,
          notice: {
            kind: "info",
            text: `${action.objectId} moved to ${s.places.find((p) => p.id === action.placeId)?.label ?? action.placeId}. Its contents moved with it; no probability was duplicated.`,
          },
        };
      }
      case "reopen": {
        const status = transition(state.status, "reopen", action);
        const reports = state.reports.map((r, i) =>
          i === state.reports.length - 1 ? { ...r, withdrawn: { reason: action.reason, evidenceId: action.evidenceId, at: state.clock } } : r,
        );
        const candidate = state.candidate ? { ...state.candidate, status: "rejected" as const } : null;
        const st = stamp({ ...state, status, disposition: null, reports, candidate }, s, "CaseReopened", action);
        return { ...st, notice: { kind: "reopened", text: "Previous declaration of victory withdrawn.", refs: [action.evidenceId] } };
      }
    }
  } catch (e) {
    if (e instanceof TransitionError) return { ...state, notice: { kind: "error", text: e.message } };
    throw e;
  }
}

function inspect(s: Scenario, hidden: HiddenOutcome, state: CaseState, targetId: string, methodId: string): CaseState {
  const target = s.search.targets.find((t) => t.id === targetId);
  const method: SearchMethod | undefined = target?.methods.find((m) => m.id === methodId);
  if (!target || !method) return { ...state, notice: { kind: "error", text: `Unknown inspection ${targetId}/${methodId}` } };
  if (state.status === "closed") return { ...state, notice: { kind: "error", text: "Case is closed. Reopen it with a reason before searching again." } };
  if (state.status === "candidate_found")
    return { ...state, notice: { kind: "error", text: "A candidate is awaiting identification. Judge it before searching further." } };

  const key = inspectionKey(target.id, method.id, method.coverage);
  const firstDecisionIndex = state.firstDecisionIndex ?? state.actionIndex;
  const investigativeActions = state.investigativeActions + 1;
  if (state.inspections.some((i) => i.key === key)) {
    const what = target.objectId === "B02" ? "this basket" : target.label.toLowerCase().replace(/^inside /, "");
    return {
      ...state,
      firstDecisionIndex,
      investigativeActions,
      notice: { kind: "duplicate", text: `The Bureau acknowledges your continued distrust of ${what}. A repeated inspection adds no information.` },
    };
  }

  const room = targetRoom(s, state.locations, target);
  const walk = walkSeconds(s.navigation, state.position, room);
  const clock = state.clock + walk + method.seconds;
  const found = hidden.found.targetId === target.id && hidden.found.methodId === method.id && !state.discovered.some((e) => e.id === hidden.discovery.id);
  const base: CaseState = {
    ...state,
    status: transition(state.status, found ? "record_candidate" : "record_negative_inspection"),
    clock,
    position: room,
    firstDecisionIndex,
    investigativeActions,
    searchSeconds: state.searchSeconds + walk + method.seconds,
  };

  if (found) {
    const at = fromSec(clock, s.date);
    const evidence: Evidence = { ...hidden.discovery, occurred: at, recorded: at };
    const st = stamp({ ...base, discovered: [...state.discovered, evidence], candidate: { evidenceId: evidence.id, status: "pending" } }, s, "InspectionRecorded", {
      targetId, method: method.id, coverage: method.coverage, outcome: "candidate", evidenceId: evidence.id,
    });
    const rec: InspectionRecord = { eventId: lastEventId(st), targetId, methodId, coverage: method.coverage, outcome: "candidate", at: clock, walk, seconds: method.seconds, prior: s.search.kind === "probabilistic" ? state.weights : null, posterior: null, model: s.search.model, key };
    return { ...st, inspections: [...st.inspections, rec], notice: { kind: "found", text: `${evidence.title}. ${evidence.establishes}.`, refs: [evidence.id] } };
  }

  const probabilistic = s.search.kind === "probabilistic" && method.detection !== undefined;
  const posterior = probabilistic ? updateAfterMiss(state.weights, target.id, method.detection!) : state.weights;
  const st = stamp({ ...base, weights: posterior }, s, "InspectionRecorded", {
    targetId, method: method.id, coverage: method.coverage, outcome: "not_found", model: s.search.model,
  });
  const rec: InspectionRecord = { eventId: lastEventId(st), targetId, methodId, coverage: method.coverage, outcome: "not_found", at: clock, walk, seconds: method.seconds, prior: probabilistic ? state.weights : null, posterior: probabilistic ? posterior : null, model: s.search.model, key };
  const custom = hidden.misses[`${target.id}:${method.id}`];
  return {
    ...st,
    inspections: [...st.inspections, rec],
    notice: { kind: "miss", text: custom ?? `${target.label}: nothing found. ${probabilistic ? "Weights updated." : "Ordering updated."}`, refs: [rec.eventId] },
  };
}

function judge(s: Scenario, hidden: HiddenOutcome, state: CaseState, verdict: "confirm" | "different" | "cannot_tell"): CaseState {
  if (!state.candidate || state.status !== "candidate_found")
    return { ...state, notice: { kind: "error", text: "No candidate awaiting identification." } };
  const investigativeActions = state.investigativeActions + 1;
  const firstDecisionIndex = state.firstDecisionIndex ?? state.actionIndex;

  if (verdict === "cannot_tell") {
    const st = stamp({ ...state, status: transition(state.status, "defer_match"), candidate: { ...state.candidate, status: "deferred" }, investigativeActions, firstDecisionIndex }, s, "IdentificationDeferred", { evidenceId: state.candidate.evidenceId });
    return { ...st, notice: { kind: "info", text: "Identification deferred. The review remains open; the case is not closed.", refs: [state.candidate.evidenceId] } };
  }

  if (verdict === "different") {
    // The search found something, but not the subject. Treat it as a miss for the subject at that target.
    const rec = state.inspections.find((i) => i.outcome === "candidate");
    const target = s.search.targets.find((t) => t.id === rec?.targetId);
    const method = target?.methods.find((m) => m.id === rec?.methodId);
    let weights = state.weights;
    if (s.search.kind === "probabilistic" && target && method?.detection !== undefined) weights = updateAfterMiss(weights, target.id, method.detection);
    const st = stamp(
      {
        ...state,
        status: transition(state.status, "reject_match"),
        candidate: { ...state.candidate, status: "rejected" },
        weights,
        intakeQueue: [...state.intakeQueue, { id: state.candidate.evidenceId, label: "Rejected candidate", source: state.candidate.evidenceId }],
        investigativeActions,
        firstDecisionIndex,
      },
      s,
      "IdentificationRejected",
      { evidenceId: state.candidate.evidenceId },
    );
    return { ...st, notice: { kind: "info", text: "Match rejected. The item joins the intake queue and the investigation resumes.", refs: [state.candidate.evidenceId] } };
  }

  // confirm
  const at = fromSec(state.clock + 20, s.date);
  const evidence: Evidence = { ...hidden.confirmation, occurred: at, recorded: at };
  const disposition: Disposition = hidden.candidateKind === "individual" ? "recovered" : "count_reconciled";
  const discovered = state.discovered.some((e) => e.id === evidence.id) ? state.discovered : [...state.discovered, evidence];
  let st = stamp(
    { ...state, clock: state.clock + 20, status: transition(state.status, "confirm_match"), disposition, candidate: { ...state.candidate, status: "confirmed" }, discovered, investigativeActions, firstDecisionIndex },
    s,
    "CaseClosed",
    { disposition, evidenceId: evidence.id },
  );
  const revision = st.reports.length + 1;
  const report = buildReport(s, hidden, st, revision);
  st = { ...st, reports: [...st.reports, { revision, issuedAt: st.clock, basisVersion: st.version, report }] };
  return {
    ...st,
    notice: {
      kind: "confirmed",
      text: disposition === "recovered" ? `${s.subject.id} recovered. Case closed.` : "Inventory reconciled. Individual identity unresolved.",
      refs: [evidence.id],
    },
  };
}

export function replay(s: Scenario, hidden: HiddenOutcome, actions: Action[]): CaseState {
  return actions.reduce((st, a) => reduce(s, hidden, st, a), initialState(s));
}

/** All evidence known to the case: fixture plus anything discovered in this session. */
export function allEvidence(s: Scenario, state: CaseState): Evidence[] {
  return [...s.evidence, ...state.discovered];
}

function words(n: number): string {
  return ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"][n] ?? String(n);
}
