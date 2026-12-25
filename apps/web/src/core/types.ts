// Ontology types for the public case file. See docs/ontology.md.

export type ObjectType =
  | "sock" | "pair" | "group" | "garment" | "container" | "appliance" | "load" | "operator";

export interface DomainObject {
  id: string;
  type: ObjectType;
  label: string;
  pattern?: string;
  color?: string;
  size?: string;
  cuff?: string;
  features?: string[];
  repair?: boolean;
  category?: string;
  concealment?: string[];
  portable?: boolean;
  room?: string;
  rule?: string;
  baseline?: number;
}

export interface Pair { id: string; members: string[]; validFrom: string; validTo?: string; reason: string; history?: string }
export interface Group { id: string; members: string[]; rule: string; baseline: number }

export interface Place {
  id: string;
  label: string;
  parent: string | null;
  kind: "room" | "fixture" | "zone";
  polygon: [number, number][];
}

export interface Evidence {
  id: string;
  occurred: string; // local ISO without offset, e.g. 2026-12-20T21:10
  recorded: string; // when the Bureau learned of it
  type: string;
  title: string;
  establishes: string;
  detail: string;
  source: string;
  subjects: string[];
  figure?: string;
  incomplete?: boolean;
  supersededBy?: string;
}

export interface ManifestSlot { slot: string; subjectId?: string; groups: string[] }

export interface Observation { id: string; subjectId?: string; group?: string; label?: string }

export interface Checkpoint {
  id: string;
  stage: string;
  label: string;
  at: string;
  scope: string;
  complete: boolean;
  evidenceId: string;
  observations: Observation[];
}

export interface SearchMethod {
  id: string;
  label: string;
  coverage: string;
  detection?: number;
  seconds: number;
  instruction: string;
  extra?: boolean;
}

export interface SearchTarget {
  id: string;
  label: string;
  objectId?: string;
  place?: string;
  prior?: number;
  rule?: string;
  reasons: string[];
  methods: SearchMethod[];
}

export interface SearchConfig {
  kind: "probabilistic" | "heuristic";
  model: string;
  assumptionNote: string;
  targets: SearchTarget[];
  elsewhere: { id: string; label: string; prior?: number; rule?: string; reasons: string[] };
}

export interface GraphEdge {
  id: string;
  from: string;
  predicate: string;
  to: string;
  evidence: string[];
  validFrom: string;
  derived?: boolean;
  /** Derived edges only appear once this node has been expanded. */
  via?: string;
  note?: string;
}

export interface ApplianceHistory { priorLosses: number; loads: number; loadsUsingAppliance: number; alternativeAppliances: number }

export interface Scenario {
  caseId: string;
  operation: string;
  household: string;
  date: string;
  utcOffset: string;
  loadId: string;
  subject: { kind: "individual" | "group"; id: string; label: string; identityPanel: string };
  openedAt: string;
  investigationStartsAt: string;
  startPosition: string;
  objects: DomainObject[];
  pairs: Pair[];
  groups: Group[];
  places: Place[];
  navigation: { from: string; to: string; seconds: number }[];
  locations: Record<string, string>;
  evidence: Evidence[];
  manifest: ManifestSlot[];
  checkpoints: Checkpoint[];
  search: SearchConfig;
  applianceHistory: Record<string, ApplianceHistory>;
  graph: { focus: string; layout: Record<string, [number, number]>; edges: GraphEdge[] };
}

export interface HiddenOutcome {
  caseId: string;
  note: string;
  found: { targetId: string; methodId: string };
  misses: Record<string, string>;
  candidateKind: "individual" | "group";
  discovery: Omit<Evidence, "occurred" | "recorded">;
  confirmation: Omit<Evidence, "occurred" | "recorded">;
  recoveredFrom: string;
  stamp: string;
  report: { findingPhrase: string; confirmationPhrase: string; closingLine: string; recommendation: string };
}

export type CaseStatus = "open" | "investigating" | "candidate_found" | "closed";
export type Disposition = "recovered" | "count_reconciled" | "false_alarm" | "written_off";
