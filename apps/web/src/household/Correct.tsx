"use client";

import { useState } from "react";
import type { CheckpointRow, Inspection, LoadView } from "./api";
import { byType, label, toIso, useDesk } from "./desk";

type Result = { notice?: string; cases?: Record<string, string[]> };

function localInput(iso: string) {
  // API times carry the household offset; keep their wall-clock part for the input.
  return iso.slice(0, 16);
}

function isoFromHouseholdLocal(local: string, original: string) {
  // Re-attach the household's offset from the original time so the wall clock is preserved.
  const offset = original.match(/([+-]\d\d:\d\d|Z)$/)?.[1] ?? "";
  return offset ? `${local}:00${offset}` : toIso(local);
}

/** Correct a count: retract it as recorded in error, or restate it as a new revision. */
export function CorrectCheckpoint({ load, cp, onDone }: { load: LoadView; cp: CheckpointRow; onDone: () => void }) {
  const { run, say } = useDesk();
  const [action, setAction] = useState<"amend" | "retract">("amend");
  const [reason, setReason] = useState("");
  const [at, setAt] = useState(localInput(cp.occurredAt));
  const [complete, setComplete] = useState(cp.complete);
  const ids = load.manifest.slots.filter((s) => s.subject).map((s) => s.subject!);
  const [recount, setRecount] = useState(false);
  const [seen, setSeen] = useState<string[]>([]);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const body: Record<string, unknown> = { action, reason };
    if (action === "amend") {
      if (at !== localInput(cp.occurredAt)) body.occurredAt = isoFromHouseholdLocal(at, cp.occurredAt);
      if (complete !== cp.complete) body.complete = complete;
      if (recount) body.observations = seen.map((subjectId) => ({ subjectId }));
    }
    const r = await run<Result>(`Correction of ${cp.label}`, "POST", `/events/${cp.eventId}/corrections`, body, load.version);
    if (r) {
      const closed = r.cases?.closed?.length ? ` Closed: ${r.cases.closed.join(", ")}.` : "";
      const opened = r.cases?.opened?.length ? ` Opened: ${r.cases.opened.join(", ")}.` : "";
      say("info", `${r.notice ?? "Corrected."}${closed}${opened}`);
      onDone();
    }
  }

  return (
    <form className="panel correction" onSubmit={submit} aria-label={`Correct ${cp.label}`}>
      <h3>Correct {cp.label} ({cp.stage})</h3>
      <p className="faint">The original count is kept and marked superseded. Cases, recommendations and memos built on it are recomputed.</p>
      <div className="row">
        <label className="inline"><input type="radio" checked={action === "amend"} onChange={() => setAction("amend")} /> Restate it (new revision)</label>
        <label className="inline"><input type="radio" checked={action === "retract"} onChange={() => setAction("retract")} /> Withdraw it (recorded in error)</label>
      </div>
      <label>What was wrong<input required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="S042 was hidden under S041 and counted as one" /></label>
      {action === "amend" && (
        <>
          <div className="grid-2">
            <label>When it really happened<input type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} /></label>
            <label className="inline"><input type="checkbox" checked={complete} onChange={(e) => setComplete(e.target.checked)} /> Complete count</label>
          </div>
          {ids.length > 0 && (
            <fieldset><legend><label className="inline"><input type="checkbox" checked={recount} onChange={(e) => setRecount(e.target.checked)} /> Replace what was identified</label></legend>
              {recount && <div className="hh-checks">{ids.map((s) => <label key={s} className="inline"><input type="checkbox" checked={seen.includes(s)} onChange={() => setSeen(seen.includes(s) ? seen.filter((x) => x !== s) : [...seen, s])} /> <span className="mono">{s}</span></label>)}</div>}
            </fieldset>
          )}
        </>
      )}
      <button className="btn warn" type="submit">{action === "amend" ? "Record correction" : "Withdraw count"}</button>{" "}
      <button className="btn ghost" type="button" onClick={onDone}>Cancel</button>
    </form>
  );
}

/** Correct a search: withdraw it, or restate target, method, coverage or outcome. */
export function CorrectInspection({ number, version, insp, onDone }: { number: string; version: number; insp: Inspection; onDone: () => void }) {
  const { run, say, objects } = useDesk();
  const [action, setAction] = useState<"amend" | "retract">("retract");
  const [reason, setReason] = useState("");
  const [target, setTarget] = useState(insp.target.code);
  const [method, setMethod] = useState(insp.method);
  const [coverage, setCoverage] = useState(insp.coverage);
  const [outcome, setOutcome] = useState(insp.outcome);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const body: Record<string, unknown> = { action, reason };
    if (action === "amend") {
      if (target !== insp.target.code) body.targetId = target;
      if (method !== insp.method) body.method = method;
      if (coverage !== insp.coverage) body.coverage = coverage;
      if (outcome !== insp.outcome) body.outcome = outcome;
    }
    const r = await run<Result>(`Correction of the ${insp.target.code} search`, "POST", `/events/${insp.eventId}/corrections`, body, version);
    if (r) { say("info", r.notice ?? "Corrected."); onDone(); }
  }

  return (
    <form className="panel correction" onSubmit={submit} aria-label="Correct a search">
      <h3>Correct the {insp.target.code} search</h3>
      <div className="row">
        <label className="inline"><input type="radio" checked={action === "retract"} onChange={() => setAction("retract")} /> Withdraw it (recorded in error)</label>
        <label className="inline"><input type="radio" checked={action === "amend"} onChange={() => setAction("amend")} /> Restate it</label>
      </div>
      <label>What was wrong<input required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="That was the other basket" /></label>
      {action === "amend" && (
        <div className="grid-3">
          <label>Target<select value={target} onChange={(e) => setTarget(e.target.value)}>
            {byType(objects, "garment", "container", "appliance", "place").map((o) => <option key={o.id} value={o.displayCode}>{label(o)}</option>)}
          </select></label>
          <label>Method<input value={method} onChange={(e) => setMethod(e.target.value)} /></label>
          <label>Coverage<input value={coverage} onChange={(e) => setCoverage(e.target.value)} /></label>
          <label>Outcome<select value={outcome} onChange={(e) => setOutcome(e.target.value)}>
            <option value="not_found">Nothing found</option><option value="candidate_found">Found a candidate</option>
          </select></label>
        </div>
      )}
      <button className="btn warn" type="submit">{action === "amend" ? "Record correction" : "Withdraw search"}</button>{" "}
      <button className="btn ghost" type="button" onClick={onDone}>Cancel</button>
    </form>
  );
}
