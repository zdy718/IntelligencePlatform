"use client";

import { useEffect, useState } from "react";
import { cutQuery, type CaseSummary, type CaseView, type Cut, type Inspection, type Recommendations, type ReplayState, type ReportView, type Sighting } from "./api";
import { byType, canWrite, label, lateText, nowLocalInput, readParam, toIso, useDesk, when, writeParams } from "./desk";
import { CutBar, ReplayPanel, ReplayView } from "./Replay";
import CaseGraph from "./CaseGraph";
import { HistoryView, QuestionsView } from "./History";
import FloorPlan from "./FloorPlan";
import { CorrectInspection } from "./Correct";

type View = "case" | "replay" | "graph" | "map" | "questions" | "history";
const VIEWS: [View, string][] = [["case", "Case"], ["replay", "Replay"], ["graph", "Graph"], ["map", "Floor plan"], ["questions", "Questions"], ["history", "History"]];

export default function Cases() {
  const { api, tick } = useDesk();
  const [status, setStatus] = useState("active");
  const [cases, setCases] = useState<CaseSummary[]>([]);
  const [selected, setSelected] = useState<string | null>(() => readParam("case"));

  useEffect(() => {
    api.get<CaseSummary[]>(`/cases?status=${readParam("case") && status === "active" ? "all" : status}`).then((c) => {
      setCases(status === "active" ? c.filter((x) => x.status !== "closed" || x.number === readParam("case")) : c);
      setSelected((s) => s ?? c[0]?.number ?? null);
    }).catch(() => {});
  }, [api, tick, status]);
  useEffect(() => { if (selected) writeParams({ case: selected }); }, [selected]);

  return (
    <div className="hh-split">
      <aside className="panel">
        <h2>Watch desk</h2>
        <select value={status} onChange={(e) => setStatus(e.target.value)} aria-label="Show cases">
          <option value="active">Active</option><option value="closed">Closed</option><option value="all">All</option>
        </select>
        {cases.length === 0 && <p className="muted">{status === "active" ? "No active cases. Nothing is currently unaccounted for." : `No ${status === "all" ? "" : status} cases.`}</p>}
        {cases.map((c) => (
          <button key={c.id} className="case-row" aria-current={selected === c.number} onClick={() => setSelected(c.number)}>
            <span className="id">{c.number} · {c.load}</span> <span className={`status ${c.status}`}>{c.status.replace("_", " ")}</span>
            <div className="title">{c.subjectKind === "individual" ? c.subject : `${c.missingQuantity} × ${c.subject}`}</div>
          </button>
        ))}
      </aside>
      <section>{selected ? <CaseDetail number={selected} /> : null}</section>
    </div>
  );
}

function CaseDetail({ number }: { number: string }) {
  const [view, setView] = useState<View>(() => (VIEWS.map((v) => v[0]) as string[]).includes(readParam("view") ?? "") ? readParam("view") as View : "case");
  const [cut, setCut] = useState<Cut>(() => ({ at: readParam("at") ?? undefined, retro: readParam("retro") === "1" }));
  useEffect(() => { writeParams({ view: view === "case" ? null : view, at: cut.at ?? null, retro: cut.retro ? "1" : null }); }, [view, cut]);

  return (
    <div>
      <nav className="subtabs" role="tablist" aria-label={`${number} views`}>
        {VIEWS.map(([id, name]) => <button key={id} role="tab" className="tab" aria-selected={view === id} onClick={() => setView(id)}>{name}</button>)}
      </nav>
      {view !== "history" && <CutBar number={number} cut={cut} onCut={setCut} />}
      {view === "case" && (cut.at ? <PastCase number={number} cut={cut} /> : <LiveCase number={number} />)}
      {view === "replay" && <ReplayView number={number} cut={cut} onCut={setCut} />}
      {view === "graph" && <CaseGraph number={number} cut={cut} />}
      {view === "map" && <FloorPlan number={number} cut={cut} />}
      {view === "questions" && <QuestionsView number={number} cut={cut} />}
      {view === "history" && <HistoryView number={number} />}
    </div>
  );
}

/** A past moment is read-only: actions belong to the present. */
function PastCase({ number, cut }: { number: string; cut: Cut }) {
  const { api, tick } = useDesk();
  const [state, setState] = useState<ReplayState | null>(null);
  useEffect(() => {
    api.get<ReplayState>(`/cases/${number}/replay${cutQuery(cut)}`).then(setState).catch(() => setState(null));
  }, [api, number, cut, tick]);
  if (!state) return <p className="muted">Rewinding…</p>;
  return <ReplayPanel state={state} heading={`${number} at ${when(cut.at)}`} />;
}

function Stop({ s, kind }: { s: Sighting; kind: string }) {
  return (
    <li>
      <span className="faint">{kind}:</span> <span className="mono">CP{s.checkpoint}</span>{s.revision > 1 && <span className="chip">rev {s.revision}</span>} {when(s.at)}: {s.statement}{" "}
      {s.location && <span className="chip">{s.location.code}</span>} <span className="ref">{s.evidence}</span>
    </li>
  );
}

function LiveCase({ number }: { number: string }) {
  const { api, tick, role } = useDesk();
  const [c, setC] = useState<CaseView | null>(null);
  const [recs, setRecs] = useState<Recommendations | null>(null);
  const [report, setReport] = useState<ReportView | null>(null);
  const [poll, setPoll] = useState(0);
  const [correcting, setCorrecting] = useState<Inspection | null>(null);

  useEffect(() => {
    api.get<CaseView>(`/cases/${number}`).then((v) => {
      setC(v);
      if (v.status !== "closed") api.get<Recommendations>(`/cases/${number}/recommendations`).then(setRecs).catch(() => setRecs(null));
      else setRecs(null);
      if (v.latestReportRevision) api.get<ReportView>(`/cases/${number}/reports/${v.latestReportRevision}`).then(setReport).catch(() => setReport(null));
      else setReport(null);
    }).catch(() => setC(null));
  }, [api, number, tick, poll]);

  // The memorandum is issued by a background job: check back until the current revision arrives.
  const awaitingReport = c?.status === "closed" && (!c.latestReportRevision || (report !== null && report.status !== "current"));
  useEffect(() => {
    if (!awaitingReport || poll > 15) return;
    const t = setTimeout(() => setPoll((p) => p + 1), 2000);
    return () => clearTimeout(t);
  }, [awaitingReport, poll]);

  if (!c) return <p className="muted">Opening {number}…</p>;
  const can = (a: string) => c.availableActions.includes(a);
  const flagged = new Map((report?.dependsOnCorrected ?? []).map((d) => [d.sentence, d]));

  return (
    <div>
      <section className="panel">
        <p className="mono muted">{c.number} · load {c.load.code} · <span className={`status ${c.status}`}>{c.status.replace("_", " ")}</span>{c.disposition ? ` · ${c.disposition.replace("_", " ")}` : ""} <span className="faint">v{c.version}</span></p>
        <h2>{c.subjectKind === "individual" ? <>Missing: <span className="mono">{c.subject.code}</span>{c.subject.name ? ` · ${c.subject.name}` : ""}</> : <>Missing: one of <span className="mono">{c.subject.code}</span> (identity unresolved)</>}</h2>
        <p className="discrepancy">{c.discrepancy}</p>
        <h3>Where the evidence stops</h3>
        <p>{c.evidenceStops.summary}</p>
        <ul>
          {c.evidenceStops.lastSeen && <Stop s={c.evidenceStops.lastSeen} kind="Last seen" />}
          {c.evidenceStops.firstShort && <Stop s={c.evidenceStops.firstShort} kind="First short" />}
          {c.evidenceStops.resolvedBy && <Stop s={c.evidenceStops.resolvedBy} kind="Accounted for" />}
        </ul>
        {c.candidate && (
          <div className="notice comparison">
            Candidate from <span className="mono">{c.candidate.target.code}</span>{c.candidate.description ? `: ${c.candidate.description}` : ""}. Compare it against the subject before declaring victory.
          </div>
        )}
      </section>

      {can("identify") && <Identify c={c} />}
      {recs && <RecommendationList recs={recs} />}
      {can("record_inspection") && <InspectionForm c={c} recs={recs} />}

      {c.inspections.length > 0 && (
        <section className="panel">
          <h3>Inspections</h3>
          <table className="hh-table">
            <thead><tr><th>When</th><th>Target</th><th>Method</th><th>Coverage</th><th>Outcome</th><th>By</th><th /></tr></thead>
            <tbody>{c.inspections.map((i) => (
              <tr key={i.id}>
                <td>{when(i.occurredAt)}{lateText(Math.round((Date.parse(i.recordedAt) - Date.parse(i.occurredAt)) / 60000)) && <div className="faint">{lateText(Math.round((Date.parse(i.recordedAt) - Date.parse(i.occurredAt)) / 60000))}</div>}</td>
                <td className="mono">{i.target.code}{i.revision > 1 && <span className="chip">rev {i.revision}</span>}</td><td>{i.method}</td><td>{i.coverage}</td>
                <td className={i.outcome === "not_found" ? "muted" : "green"}>{i.outcome.replace("_", " ")}</td><td>{i.investigator}</td>
                <td>{canWrite(role) && <button className="btn small ghost" onClick={() => setCorrecting(i)}>Correct…</button>}</td>
              </tr>
            ))}</tbody>
          </table>
        </section>
      )}
      {correcting && <CorrectInspection number={c.number} version={c.version} insp={correcting} onDone={() => setCorrecting(null)} />}

      {report && (
        <section className="panel memo">
          <p className="mono muted">{report.body.title} · revision {report.revision} · basis v{report.basisVersion} · {when(report.issuedAt)} · {report.status.toUpperCase()}</p>
          {report.note && <p className="faint">{report.note}</p>}
          {report.body.sentences.map((s, i) => (
            <p key={i}>{s.text} {s.refs.map((r) => <span key={r} className={`ref ${flagged.get(i)?.refs.includes(r) ? "corrected" : ""}`}>{r}</span>)}
              {flagged.has(i) && <span className="chip red" title={flagged.get(i)!.why.join("; ")}>rests on a corrected record</span>}</p>
          ))}
        </section>
      )}
      {awaitingReport && <p className="muted">The {report ? "restated" : "closing"} memorandum is being prepared by the Bureau&apos;s back office.</p>}

      {(can("close") || can("reopen")) && <Disposition c={c} />}
    </div>
  );
}

function RecommendationList({ recs }: { recs: Recommendations }) {
  return (
    <section className="panel">
      <h3>Where to look next <span className="chip">{recs.model}</span></h3>
      <p className="faint">{recs.disclaimer}</p>
      <ol className="ranked">
        {recs.targets.map((t) => (
          <li key={t.rank} className={t.alreadySearchedWith.length ? "done" : ""}>
            <div className="row"><strong>{t.rank}. {t.label}</strong> <span className="faint">{t.instruction}</span></div>
            <ul className="muted">{t.reasons.map((r, i) => <li key={i}>{r}</li>)}</ul>
            {t.basis.length > 0 && <div>{t.basis.map((b) => <span key={b} className="ref">{b}</span>)}</div>}
          </li>
        ))}
      </ol>
      <details><summary className="faint">Assumptions</summary><ul className="faint">{recs.assumptions.map((a, i) => <li key={i}>{a}</li>)}</ul></details>
    </section>
  );
}

function InspectionForm({ c, recs }: { c: CaseView; recs: Recommendations | null }) {
  const { objects, run, say } = useDesk();
  const first = recs?.targets.find((t) => t.target && t.alreadySearchedWith.length === 0)?.target?.code ?? "";
  const [target, setTarget] = useState(first);
  const [method, setMethod] = useState("");
  const [coverage, setCoverage] = useState("");
  const [outcome, setOutcome] = useState("not_found");
  const [description, setDescription] = useState("");
  const [at, setAt] = useState(nowLocalInput);
  useEffect(() => { if (!target) setTarget(first); }, [first]); // eslint-disable-line react-hooks/exhaustive-deps

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const r = await run<{ duplicate: boolean; notice?: string; nextAction?: { label: string; instruction: string } }>(
      `Inspection of ${target}`, "POST", `/cases/${c.number}/inspections`,
      { targetId: target, method, coverage, outcome, description: description || undefined, occurredAt: toIso(at) }, c.version);
    if (!r) return;
    if (r.duplicate) say("duplicate", r.notice ?? "Repeated search ignored.");
    else if (outcome === "candidate_found") say("found", "Candidate recorded. Confirm or reject the identification.");
    else say("info", `Nothing in ${target}. Next: ${r.nextAction?.label ?? "Elsewhere"}. ${r.nextAction?.instruction ?? ""}`);
    setMethod(""); setCoverage(""); setDescription(""); setAt(nowLocalInput());
  }

  return (
    <form className="panel" onSubmit={submit} aria-label="Record an inspection">
      <h3>Record a search</h3>
      <div className="grid-3">
        <label>Target
          <select required value={target} onChange={(e) => setTarget(e.target.value)}>
            <option value="">Choose…</option>
            {byType(objects, "garment", "container", "appliance", "place").map((o) => <option key={o.id} value={o.displayCode}>{label(o)}</option>)}
          </select>
        </label>
        <label>Method<input required value={method} onChange={(e) => setMethod(e.target.value)} placeholder="unfold, empty, shake…" list="methods" /></label>
        <label>Coverage<input required value={coverage} onChange={(e) => setCoverage(e.target.value)} placeholder="both inner corners" /></label>
      </div>
      <datalist id="methods"><option value="unfold" /><option value="shake" /><option value="empty_and_inspect" /><option value="invert" /><option value="seal_fold" /><option value="visual" /></datalist>
      <div className="grid-3">
        <label>Outcome
          <select value={outcome} onChange={(e) => setOutcome(e.target.value)}>
            <option value="not_found">Nothing found</option><option value="candidate_found">Found a candidate sock</option>
          </select>
        </label>
        {outcome === "candidate_found" && <label>What it looks like<input value={description} onChange={(e) => setDescription(e.target.value)} placeholder="black crew, yellow heel repair" /></label>}
        <label>When<input type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} /></label>
      </div>
      <button className="btn primary" type="submit">Record search</button>
    </form>
  );
}

function Identify({ c }: { c: CaseView }) {
  const { run } = useDesk();
  const [note, setNote] = useState("");
  const decide = (decision: string) => run(`Identification (${decision})`, "POST", `/cases/${c.number}/identifications`, { decision, note: note || undefined }, c.version);
  return (
    <section className="panel">
      <h3>Identification review</h3>
      <p>Is the candidate from <span className="mono">{c.candidate?.target.code}</span> {c.subjectKind === "individual" ? <>actually <span className="mono">{c.subject.code}</span></> : <>one of <span className="mono">{c.subject.code}</span></>}?</p>
      <label>Note <span className="faint">(what matched or didn&apos;t)</span><input value={note} onChange={(e) => setNote(e.target.value)} /></label>
      <button className="btn good" onClick={() => decide("confirm")}>{c.subjectKind === "individual" ? `Confirm ${c.subject.code}` : `Accept into ${c.subject.code}`}</button>{" "}
      <button className="btn" onClick={() => decide("reject")}>Different sock</button>{" "}
      <button className="btn ghost" onClick={() => decide("defer")}>Cannot tell yet</button>
    </section>
  );
}

function Disposition({ c }: { c: CaseView }) {
  const { run } = useDesk();
  const [reason, setReason] = useState(c.status === "closed" ? "" : "written_off");
  const [note, setNote] = useState("");

  async function close(e: React.FormEvent) {
    e.preventDefault();
    await run(`Close ${c.number}`, "POST", `/cases/${c.number}/dispositions`, { action: "close", reason, note }, c.version);
  }

  async function reopen(e: React.FormEvent) {
    e.preventDefault();
    // Reopening needs an evidence reference: record the note as evidence first.
    const ev = await run<{ code: string }>("Evidence for reopening", "POST", "/evidence", { sourceType: "note", note });
    if (ev) await run(`Reopen ${c.number}`, "POST", `/cases/${c.number}/dispositions`, { action: "reopen", reason, evidenceId: ev.code }, c.version);
  }

  return c.status === "closed" ? (
    <form className="panel" onSubmit={reopen}>
      <h3>Reopen</h3>
      <p className="faint">The current memorandum is kept and marked withdrawn. The next closure issues a new revision.</p>
      <label>Reason<input required value={reason} onChange={(e) => setReason(e.target.value)} placeholder="recovered sock has no heel repair" /></label>
      <label>Evidence<input required value={note} onChange={(e) => setNote(e.target.value)} placeholder="What you observed that overturns the finding" /></label>
      <button className="btn warn" type="submit">Reopen case</button>
    </form>
  ) : (
    <form className="panel" onSubmit={close}>
      <h3>Close without a recovery</h3>
      <label>Reason
        <select value={reason} onChange={(e) => setReason(e.target.value)}>
          <option value="written_off">Written off (the loss stays on record)</option>
          <option value="false_alarm">False alarm</option>
        </select>
      </label>
      <label>Note<input required value={note} onChange={(e) => setNote(e.target.value)} /></label>
      <button className="btn warn" type="submit">Close case</button>
    </form>
  );
}
