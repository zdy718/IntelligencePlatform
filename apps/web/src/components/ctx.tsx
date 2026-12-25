"use client";
import { createContext, useContext, type ReactNode } from "react";
import type { Evidence, HiddenOutcome, Scenario } from "@/core/types";
import type { Action, CaseState } from "@/core/reducer";
import { Figure } from "./Figure";
import { fmtTime } from "@/core/time";
import { visibility } from "@/core/knowledge";

export type View = "overview" | "registry" | "ledger" | "graph" | "search" | "evidence" | "briefing" | "review" | "lab";

export const VIEWS: { id: View; label: string; question: string }[] = [
  { id: "overview", label: "Case", question: "What happened?" },
  { id: "registry", label: "Registry", question: "Which sock are we talking about?" },
  { id: "ledger", label: "Load ledger", question: "Where did the count change?" },
  { id: "graph", label: "Relationship graph", question: "What traveled together?" },
  { id: "search", label: "Floor plan & search", question: "Where should I look?" },
  { id: "evidence", label: "Evidence desk", question: "Can we trust this claim?" },
  { id: "briefing", label: "Briefing room", question: "What can we responsibly conclude?" },
  { id: "review", label: "Review board", question: "How often are we wrong?" },
  { id: "lab", label: "Laboratory", question: "What if?" },
];

export interface Ctx {
  s: Scenario;
  h: HiddenOutcome;
  st: CaseState;
  actions: Action[];
  dispatch: (a: Action) => void;
  cursor: number;
  live: boolean;
  retro: boolean;
  evidence: Evidence[];
  known: Evidence[];
  isKnown: (id: string) => boolean;
  selected: string | null;
  select: (id: string | null) => void;
  view: View;
  setView: (v: View) => void;
  setTime: (sec: number | null) => void;
  setRetro: (b: boolean) => void;
  elapsedMs: number;
  reset: () => void;
  replayFromFirstDecision: () => void;
  exportCase: () => void;
  exported: boolean;
}

const C = createContext<Ctx | null>(null);
export const CtxProvider = ({ value, children }: { value: Ctx; children: ReactNode }) => <C.Provider value={value}>{children}</C.Provider>;
export function useCtx(): Ctx {
  const v = useContext(C);
  if (!v) throw new Error("No case context");
  return v;
}

export function Ref({ id }: { id: string }) {
  const { select } = useCtx();
  if (!id) return null;
  if (id.includes("–")) {
    const [a, b] = id.split("–");
    return (
      <>
        <Ref id={a} />–<Ref id={b} />
      </>
    );
  }
  return (
    <button type="button" className="ref" onClick={() => select(id)} title={`Inspect ${id}`}>
      {id}
    </button>
  );
}

export function Refs({ ids }: { ids: string[] }) {
  if (!ids.length) return null;
  return (
    <span className="refs">
      {" "}[
      {ids.map((id, i) => (
        <span key={id}>
          {i > 0 && ", "}
          <Ref id={id} />
        </span>
      ))}
      ]
    </span>
  );
}

/** Render text containing bracketed evidence IDs like "[E01, E04]" with clickable refs. */
export function WithRefs({ text }: { text: string }) {
  const parts = text.split(/(\[[A-Z]{1,2}\d{2,3}(?:[,–\s]+[A-Z]{1,2}\d{2,3})*\])/g);
  return (
    <>
      {parts.map((p, i) =>
        /^\[/.test(p) ? <Refs key={i} ids={p.slice(1, -1).split(/,\s*/)} /> : <span key={i}>{p}</span>,
      )}
    </>
  );
}

export function EvidenceCard({ e, compact = false }: { e: Evidence; compact?: boolean }) {
  const { s, cursor, retro, select, selected } = useCtx();
  const vis = visibility(e, cursor, s.date);
  const dim = vis !== "known";
  return (
    <article className={`evcard${dim ? " dim" : ""}`} aria-label={`${e.id}: ${e.title}`} style={selected === e.id ? { borderColor: "var(--blue)" } : undefined}>
      <div className="evhead">
        <button className="ref" onClick={() => select(e.id)} style={{ fontSize: "0.9rem" }}>{e.id}</button>
        <span className="chip">{e.type}</span>
        {e.incomplete && <span className="chip amber">uncounted</span>}
        {dim && <span className="chip amber">{vis === "late" ? "recorded later" : "future"}{retro ? " · retrospective" : ""}</span>}
      </div>
      <div style={{ fontWeight: 600 }}>{e.title}</div>
      <div className="clocks">
        occurred {fmtTime(e.occurred, s.date)} · recorded {fmtTime(e.recorded, s.date)}
      </div>
      {!compact && (
        <>
          <figure><Figure kind={e.figure} objects={s.objects} /></figure>
          <p className="muted" style={{ marginBottom: 0 }}>{e.establishes}.</p>
        </>
      )}
    </article>
  );
}
