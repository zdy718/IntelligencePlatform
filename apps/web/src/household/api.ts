// Client for the household API (milestones 4–5). Private mode: nothing here runs in the public case file.

export const API_BASE = (process.env.NEXT_PUBLIC_SOCK_API ?? "http://localhost:5234").replace(/\/$/, "");

export type Problem = { status: number; title?: string; detail?: string; latestVersion?: number; missingPrerequisite?: string };

export class ApiFailure extends Error {
  constructor(public problem: Problem) {
    super(problem.detail ?? problem.title ?? `HTTP ${problem.status}`);
  }
}

/** The server could not be reached. The request was not saved. */
export class Unreachable extends Error {}

export type Draft = {
  id: string;
  label: string;
  method: Method;
  path: string;
  body: unknown;
  ifMatch?: number;
  key: string; // reused on retry so an offline retry never counts twice
  error: string;
};

function newKey() {
  return typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
}

export type Method = "POST" | "PUT" | "DELETE";

export class Api {
  constructor(private token: string | null) {}

  private async request<T>(method: string, path: string, body?: unknown, headers: Record<string, string> = {}): Promise<T> {
    let res: Response;
    try {
      res = await fetch(`${API_BASE}/api/v1${path}`, {
        method,
        headers: {
          ...(body !== undefined ? { "Content-Type": "application/json" } : {}),
          ...(this.token ? { Authorization: `Bearer ${this.token}` } : {}),
          ...headers,
        },
        body: body !== undefined ? JSON.stringify(body) : undefined,
      });
    } catch {
      throw new Unreachable("The Bureau's records are unreachable. Nothing was saved.");
    }
    if (res.status === 204) return undefined as T;
    const text = await res.text();
    const data = text ? JSON.parse(text) : undefined;
    if (!res.ok) {
      if (res.status >= 500) throw new Unreachable(`The server failed (${res.status}). Nothing was saved.`);
      throw new ApiFailure({ status: res.status, ...(data ?? {}) });
    }
    return data as T;
  }

  get<T>(path: string) {
    return this.request<T>("GET", path);
  }

  del(path: string) {
    return this.request<void>("DELETE", path);
  }

  /** A mutation with an idempotency key. Pass the key of a draft to retry it. */
  mutate<T>(method: Method, path: string, body: unknown, ifMatch?: number, key: string = newKey()) {
    const headers: Record<string, string> = { "Idempotency-Key": key };
    if (ifMatch !== undefined) headers["If-Match"] = `"${ifMatch}"`;
    return { key, result: this.request<T>(method, path, body, headers) };
  }

  /** Bootstrap and member creation carry no idempotency key: their responses hold one-time tokens. */
  plainPost<T>(path: string, body: unknown) {
    return this.request<T>("POST", path, body);
  }
}

export const newDraftId = newKey;

// ---- Response shapes (only the fields the console reads) ----

export type ObjectView = {
  id: string; type: string; displayCode: string; name?: string; version: number; retiredAt?: string;
  locatedIn?: string; pair?: string; groups: string[]; members?: string[];
};

export type CheckpointResult = {
  status: string; expected: number; observed: number; matched: number; shortage: number; surplus: number;
  lowerBound: number; subjectKind: string; definitelyMissing: string[]; possiblyMissing: string[]; summary: string;
};

export type CheckpointRow = {
  sequence: number; revision: number; label: string; stage: string; scope: string; complete: boolean; location?: string; evidence?: string;
  eventId: string; occurredAt: string; recordedAt: string; minutesLate: number; late: boolean; result: CheckpointResult;
  supersededAt?: string; correction?: { id: string; action: string; reason: string };
};

export type LoadView = {
  id: string; displayCode: string; stage: string; skippedStages: string[]; version: number; openedAt: string;
  manifest: { expected: number; slots: { slot: string; subject?: string; group?: string }[]; travelers: { displayCode: string; type: string }[] };
  checkpoints: CheckpointRow[];
  history: CheckpointRow[];
  cases: { id: string; number: string; status: string; disposition?: string; subjectKind: string; missingQuantity: number; version: number }[];
};

export type LoadSummary = { id: string; displayCode: string; stage: string; version: number; openedAt: string };

export type CaseSummary = {
  id: string; number: string; status: string; disposition?: string; version: number; subject: string;
  subjectKind: string; missingQuantity: number; load: string; openedAt: string;
};

export type ObjectRef = { id: string; code: string; type: string; name?: string };
export type Sighting = { checkpoint: number; stage: string; at: string; location?: ObjectRef; evidence?: string; statement: string; revision: number; learnedLater: boolean };
export type EvidenceStops = { lastSeen?: Sighting; firstShort?: Sighting; resolvedBy?: Sighting; summary: string };
export type Inspection = {
  id: string; eventId: string; target: ObjectRef; method: string; coverage: string; scene: number; outcome: string;
  occurredAt: string; recordedAt: string; investigator: string; revision: number; learnedLater: boolean;
};

export type CaseView = {
  id: string; number: string; status: string; disposition?: string; version: number;
  subject: ObjectRef; subjectKind: string; missingQuantity: number; load: { id: string; code: string; stage: string };
  discrepancy: string; evidenceStops: EvidenceStops;
  candidate?: { inspectionId: string; target: ObjectRef; description?: string; at: string };
  availableActions: string[];
  inspections: Inspection[];
  openedAt: string; closedAt?: string; latestReportRevision?: number;
};

export type Recommendations = {
  caseVersion?: number; model: string; heuristic: boolean; disclaimer: string; assumptions: string[];
  targets: { rank: number; target?: ObjectRef; label: string; rule: string; instruction: string; reasons: string[]; basis: string[]; alreadySearchedWith: string[] }[];
};

export type ReportView = {
  revision: number; basisVersion: number; issuedAt: string; withdrawnAt?: string; supersededAt?: string; status: string; note?: string;
  body: { title: string; caseNumber: string; disposition: string; sentences: { text: string; refs: string[] }[] };
  dependsOnCorrected: { sentence: number; refs: string[]; why: string[] }[];
};

export type ReportSummary = { revision: number; basisVersion: number; issuedAt: string; status: string; note?: string };

// ---- Milestone 5: the intelligence desk ----

export type ReplayCheckpoint = {
  sequence: number; revision: number; label: string; stage: string; scope: string; complete: boolean; location?: ObjectRef;
  evidence?: string; eventId: string; occurredAt: string; recordedAt: string; minutesLate: number; learnedLater: boolean;
  seenSubject: boolean; shortOfSubject: boolean; future: boolean; result: CheckpointResult;
};

export type ReplayState = {
  mode: "current" | "as_known_then" | "retrospective"; at?: string; knownAt?: string; notice: string;
  case?: { id: string; number: string; version: number; status: string; disposition?: string; subject: ObjectRef; subjectKind: string; missingQuantity: number; lastChange: string;
    candidate?: { target: ObjectRef; description?: string; at: string } };
  discrepancy?: string; evidenceStops?: EvidenceStops; checkpoints: ReplayCheckpoint[]; inspections: Inspection[];
  recommendations?: Recommendations; hiddenCount: number; hiddenKinds: string[]; futureCount: number;
};

export type Moment = { kind: string; label: string; occurredAt: string; recordedAt: string; supersededAt?: string; reference?: string; eventId: string; minutesLate: number };
export type Timeline = { caseId: string; timeZone: string; start?: string; end?: string; instants: string[]; moments: Moment[] };

export type CaseHistory = {
  caseId: string; version: number;
  versions: { version: number; kind: string; status: string; disposition?: string; subject: string; missingQuantity: number; occurredAt: string; recordedAt: string; actor?: string; reference: string; changes: string[] }[];
  reports: (ReportSummary & { withdrawnAt?: string; supersededAt?: string })[];
  corrections: { id: string; targetKind: string; action: string; reason: string; evidence: string; actor: string; recordedAt: string; targetEventId: string; correctionEventId: string }[];
};

export type GraphNode = { id: string; code: string; type: string; label: string; focus: boolean; hop: number; hiddenNeighbors: number };
export type GraphEdge = {
  id: string; from: string; to: string; predicate: string; kind: "observed" | "derived" | "proposed"; detail: string; sources: string[];
  validFrom?: string; validTo?: string; recordedAt?: string; learnedLater: boolean;
};
export type CaseGraph = { mode: string; notice: string; focus: string; hops: number; limit: number; truncated: boolean; nodes: GraphNode[]; edges: GraphEdge[]; legend: string[] };

export type Answer = { number: number; question: string; text: string; refs: string[]; items: string[] };
export type QuestionSet = { mode: string; notice: string; caseId: string; answers: Answer[] };

export type PlanZone = { id: string; code: string; type: string; label: string; kind: "room" | "zone"; parent?: string; polygon: number[][]; centroid: number[]; tier?: number; targets: string[]; items: string[] };
export type PlanItem = { id: string; code: string; type: string; label: string; location?: string; anchor?: string; precision: string; chain: string[]; rank?: number; searched: boolean; movable: boolean };
export type FloorPlanView = {
  mode: string; notice: string; origin?: string; zones: PlanZone[]; items: PlanItem[];
  links: { id: string; a: string; b: string; seconds: number }[];
  routes: { target: string; reachable: boolean; seconds?: number; path: string[]; via: string }[];
  legend: string[];
};

/** A point on both clocks. Empty means "now, with everything known". */
export type Cut = { at?: string; retro: boolean };

export function cutQuery(cut: Cut, prefix = "?") {
  if (!cut.at) return "";
  return `${prefix}at=${encodeURIComponent(cut.at)}${cut.retro ? "&retrospective=true" : ""}`;
}

export type Member = { id: string; pseudonym: string; role: string; createdAt: string; revoked: boolean };
