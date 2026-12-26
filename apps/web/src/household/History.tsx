"use client";

import { useEffect, useState } from "react";
import { cutQuery, type CaseHistory, type Cut, type QuestionSet, type ReportView } from "./api";
import { useDesk, when } from "./desk";

/** Revision history: every case version, every correction and every memo revision, none erased. */
export function HistoryView({ number }: { number: string }) {
  const { api, tick } = useDesk();
  const [h, setH] = useState<CaseHistory | null>(null);
  const [a, setA] = useState<number | null>(null);
  const [b, setB] = useState<number | null>(null);
  const [ra, setRa] = useState<ReportView | null>(null);
  const [rb, setRb] = useState<ReportView | null>(null);

  useEffect(() => {
    api.get<CaseHistory>(`/cases/${number}/history`).then((x) => {
      setH(x);
      const revs = x.reports.map((r) => r.revision);
      setB(revs[revs.length - 1] ?? null);
      setA(revs.length > 1 ? revs[revs.length - 2] : null);
    }).catch(() => setH(null));
  }, [api, number, tick]);
  useEffect(() => { if (a) api.get<ReportView>(`/cases/${number}/reports/${a}`).then(setRa).catch(() => setRa(null)); else setRa(null); }, [api, number, a, tick]);
  useEffect(() => { if (b) api.get<ReportView>(`/cases/${number}/reports/${b}`).then(setRb).catch(() => setRb(null)); else setRb(null); }, [api, number, b, tick]);

  if (!h) return <p className="muted">Reading the record…</p>;
  return (
    <div>
      <section className="panel">
        <h3>Case versions</h3>
        <table className="hh-table">
          <thead><tr><th>v</th><th>What happened</th><th>Happened</th><th>Recorded</th><th>By</th><th>Changed</th><th>Source</th></tr></thead>
          <tbody>{h.versions.map((v) => (
            <tr key={v.version}>
              <td className="mono">{v.version}</td><td>{v.kind.replace(/([A-Z])/g, " $1").trim()}</td>
              <td className="mono">{when(v.occurredAt)}</td><td className="mono">{when(v.recordedAt)}</td><td>{v.actor ?? "—"}</td>
              <td>{v.changes.length ? v.changes.join("; ") : <span className="faint">{v.version === 1 ? `opened: ${v.status}, ${v.subject}` : "no change in status"}</span>}</td>
              <td><span className="ref">{v.reference}</span></td>
            </tr>
          ))}</tbody>
        </table>
      </section>

      {h.corrections.length > 0 && (
        <section className="panel">
          <h3>Corrections</h3>
          <p className="faint">A correction never edits a record. The original is kept with the time it was superseded.</p>
          <ul>{h.corrections.map((k) => (
            <li key={k.id}><span className="chip">{k.action}</span> {k.targetKind} · {k.reason} <span className="faint">— {k.actor}, {when(k.recordedAt)}</span> <span className="ref">{k.evidence}</span></li>
          ))}</ul>
        </section>
      )}

      <section className="panel">
        <h3>Memo revisions</h3>
        {h.reports.length === 0 ? <p className="muted">No memorandum has been issued for this case.</p> : (
          <>
            <ul>{h.reports.map((r) => (
              <li key={r.revision}>Revision {r.revision} <span className={`chip ${r.status === "current" ? "green" : r.status === "withdrawn" ? "red" : "amber"}`}>{r.status}</span> <span className="faint">basis v{r.basisVersion} · issued {when(r.issuedAt)}{r.note ? ` · ${r.note}` : ""}</span></li>
            ))}</ul>
            {h.reports.length > 1 && (
              <div className="grid-2">
                <label>Compare revision <select value={a ?? ""} onChange={(e) => setA(Number(e.target.value))}>{h.reports.map((r) => <option key={r.revision} value={r.revision}>{r.revision}</option>)}</select></label>
                <label>with revision <select value={b ?? ""} onChange={(e) => setB(Number(e.target.value))}>{h.reports.map((r) => <option key={r.revision} value={r.revision}>{r.revision}</option>)}</select></label>
              </div>
            )}
            {rb && <MemoDiff older={ra} newer={rb} />}
          </>
        )}
      </section>
    </div>
  );
}

function MemoDiff({ older, newer }: { older: ReportView | null; newer: ReportView }) {
  const oldTexts = new Set(older?.body.sentences.map((s) => s.text) ?? []);
  const newTexts = new Set(newer.body.sentences.map((s) => s.text));
  const flagged = new Map(newer.dependsOnCorrected.map((d) => [d.sentence, d]));
  return (
    <div className="memo">
      <p className="mono muted">{newer.body.title} · revision {newer.revision}{older ? ` compared with revision ${older.revision}` : ""} · {newer.status.toUpperCase()}</p>
      {older?.body.sentences.filter((s) => !newTexts.has(s.text)).map((s, i) => <p key={`o${i}`} className="removed">{s.text} {s.refs.map((r) => <span key={r} className="ref">{r}</span>)}</p>)}
      {newer.body.sentences.map((s, i) => (
        <p key={i} className={older && !oldTexts.has(s.text) ? "added" : ""}>
          {s.text} {s.refs.map((r) => <span key={r} className={`ref ${flagged.get(i)?.refs.includes(r) ? "corrected" : ""}`}>{r}</span>)}
          {flagged.has(i) && <span className="chip red" title={flagged.get(i)!.why.join("; ")}>rests on a corrected record</span>}
        </p>
      ))}
    </div>
  );
}

/** The five questions of §4, answered at the selected moment. */
export function QuestionsView({ number, cut }: { number: string; cut: Cut }) {
  const { api, tick } = useDesk();
  const [q, setQ] = useState<QuestionSet | null>(null);
  useEffect(() => { api.get<QuestionSet>(`/cases/${number}/questions${cutQuery(cut)}`).then(setQ).catch(() => setQ(null)); }, [api, number, cut, tick]);
  if (!q) return <p className="muted">Asking the record…</p>;
  return (
    <section className="panel">
      <h3>Questions the graph must answer</h3>
      <p className="faint">{q.notice}</p>
      <ol className="answers">
        {q.answers.map((a) => (
          <li key={a.number}>
            <strong>{a.question}</strong>
            <p>{a.text} {a.refs.map((r) => <span key={r} className="ref">{r}</span>)}</p>
            {a.items.length > 1 && <ul className="muted">{a.items.map((x, i) => <li key={i}>{x}</li>)}</ul>}
          </li>
        ))}
      </ol>
    </section>
  );
}
