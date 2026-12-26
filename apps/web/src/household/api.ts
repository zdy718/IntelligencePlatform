// Client for the household API (milestone 4). Private mode: nothing here runs in the public case file.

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
  method: "POST" | "PUT";
  path: string;
  body: unknown;
  ifMatch?: number;
  key: string; // reused on retry so an offline retry never counts twice
  error: string;
};

function newKey() {
  return typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
}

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
  mutate<T>(method: "POST" | "PUT", path: string, body: unknown, ifMatch?: number, key: string = newKey()) {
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

export type LoadView = {
  id: string; displayCode: string; stage: string; skippedStages: string[]; version: number; openedAt: string;
  manifest: { expected: number; slots: { slot: string; subject?: string; group?: string }[]; travelers: { displayCode: string; type: string }[] };
  checkpoints: { sequence: number; label: string; stage: string; scope: string; complete: boolean; location?: string; evidence?: string; occurredAt: string; result: CheckpointResult }[];
  cases: { id: string; number: string; status: string; disposition?: string; subjectKind: string; missingQuantity: number; version: number }[];
};

export type LoadSummary = { id: string; displayCode: string; stage: string; version: number; openedAt: string };

export type CaseSummary = {
  id: string; number: string; status: string; disposition?: string; version: number; subject: string;
  subjectKind: string; missingQuantity: number; load: string; openedAt: string;
};

export type ObjectRef = { id: string; code: string; type: string; name?: string };
export type Sighting = { checkpoint: number; stage: string; at: string; location?: ObjectRef; evidence?: string; statement: string };

export type CaseView = {
  id: string; number: string; status: string; disposition?: string; version: number;
  subject: ObjectRef; subjectKind: string; missingQuantity: number; load: { id: string; code: string; stage: string };
  discrepancy: string; evidenceStops: { lastSeen?: Sighting; firstShort: Sighting; summary: string };
  candidate?: { inspectionId: string; target: ObjectRef; description?: string; at: string };
  availableActions: string[];
  inspections: { id: string; target: ObjectRef; method: string; coverage: string; scene: number; outcome: string; occurredAt: string; investigator: string }[];
  openedAt: string; closedAt?: string; latestReportRevision?: number;
};

export type Recommendations = {
  model: string; heuristic: boolean; disclaimer: string; assumptions: string[];
  targets: { rank: number; target?: ObjectRef; label: string; rule: string; instruction: string; reasons: string[]; basis: string[]; alreadySearchedWith: string[] }[];
};

export type ReportView = {
  revision: number; basisVersion: number; issuedAt: string; withdrawnAt?: string; status: string;
  body: { title: string; caseNumber: string; disposition: string; sentences: { text: string; refs: string[] }[] };
};

export type Member = { id: string; pseudonym: string; role: string; createdAt: string; revoked: boolean };
