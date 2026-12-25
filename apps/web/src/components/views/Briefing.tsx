"use client";
import { useState } from "react";
import { useCtx, Refs } from "../ctx";
import { SockPortrait } from "../Figure";
import { buildBriefing, type Report } from "@/core/report";
import { clock, duration, toSec } from "@/core/time";

export function Briefing() {
  const { s, st, cursor, retro, live, elapsedMs, replayFromFirstDecision, exportCase, exported, evidence, dispatch } = useCtx();
  const [revision, setRevision] = useState<number | null>(null);
  const [asked, setAsked] = useState(false);
  const [reason, setReason] = useState("");
  const [refId, setRefId] = useState("");
  const issued = st.reports;
  const chosen = revision ? issued.find((r) => r.revision === revision) : issued.at(-1);
  const showIssued = chosen && (live || retro);
  const report: Report = showIssued ? chosen.report : buildBriefing(s, st, retro ? Infinity : cursor);

  return (
    <div>
      <div className="no-print methods" style={{ marginBottom: "1rem" }}>
        {issued.length > 0 && (
          <label className="muted">
            Revision{" "}
            <select value={chosen?.revision ?? ""} onChange={(e) => setRevision(Number(e.target.value))} style={{ background: "var(--panel-2)", color: "var(--text)", border: "1px solid var(--line)" }}>
              {issued.map((r) => <option key={r.revision} value={r.revision}>{r.revision}{r.withdrawn ? " (withdrawn)" : ""}</option>)}
            </select>
          </label>
        )}
        <button className="btn small" onClick={() => window.print()}>Print</button>
        <button className="btn small" onClick={exportCase}>Export record</button>
        {exported && <span className="green" style={{ alignSelf: "center" }}>A permanent record of this inconvenience has been created.</span>}
      </div>

      {!live && issued.length > 0 && !retro && (
        <p className="amber no-print">Showing what could be concluded at {clock(cursor)}. Return to now or enable retrospective mode to read issued revisions.</p>
      )}

      <Memo report={report} withdrawn={showIssued ? chosen.withdrawn : undefined} />

      {st.status === "closed" && showIssued && (
        <section className="panel no-print" style={{ maxWidth: 760, marginTop: "1rem" }}>
          <h3>Finding issued</h3>
          <p className="mono">
            {report.investigativeActions} investigative actions · {duration(report.searchSeconds)} of scenario search effort · {duration(Math.round(elapsedMs / 1000))} elapsed in this session
          </p>
          <div className="methods">
            <button className="btn" onClick={replayFromFirstDecision} disabled={st.firstDecisionIndex === null}>Replay from just before your first decision</button>
          </div>
          <details style={{ marginTop: "0.75rem" }}>
            <summary className="muted">Reopen this case</summary>
            <p className="muted" style={{ fontSize: "0.85rem" }}>Reopening requires a reason and an evidence reference. The current revision is preserved and marked withdrawn.</p>
            <div className="methods">
              <input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Reason" aria-label="Reason for reopening" style={{ flex: 1, background: "var(--panel-2)", color: "var(--text)", border: "1px solid var(--line)", padding: "0.3rem" }} />
              <select value={refId} onChange={(e) => setRefId(e.target.value)} aria-label="Evidence reference" style={{ background: "var(--panel-2)", color: "var(--text)", border: "1px solid var(--line)" }}>
                <option value="">Evidence…</option>
                {evidence.map((e) => <option key={e.id} value={e.id}>{e.id}</option>)}
              </select>
              <button className="btn warn" disabled={!reason.trim() || !refId} onClick={() => { dispatch({ type: "reopen", reason: reason.trim(), evidenceId: refId }); setReason(""); setRefId(""); setRevision(null); }}>Reopen</button>
            </div>
          </details>
        </section>
      )}

      {st.status === "closed" && report.certificate && showIssued && !chosen.withdrawn && <Certificate />}
      {st.status === "closed" && !report.certificate && showIssued && (
        <p className="muted no-print" style={{ marginTop: "1rem" }}>Certificate of reunification suppressed: the individual identity is unresolved.</p>
      )}

      {s.subject.kind === "group" && (
        <section className="panel no-print" style={{ maxWidth: 760, marginTop: "1rem" }}>
          <h3>Ask the system</h3>
          <button className="btn" onClick={() => setAsked(true)}>Which one is missing?</button>
          {asked && (
            <blockquote style={{ borderLeft: "3px solid var(--amber)", margin: "0.75rem 0 0", padding: "0.3rem 0.9rem" }}>
              <p><strong>The Bureau does not possess sufficient evidence to identify the individual.</strong></p>
              <p style={{ margin: 0 }}><strong>The Bureau has nevertheless prepared a report.</strong></p>
            </blockquote>
          )}
        </section>
      )}
    </div>
  );
}

function Memo({ report, withdrawn }: { report: Report; withdrawn?: { reason: string; evidenceId: string } }) {
  return (
    <article className="memo" aria-label="Briefing">
      {report.stamp && !withdrawn && <div className={`stamp${report.disposition === "Count reconciled" ? " reconciled" : ""}`}>{report.stamp}</div>}
      {withdrawn && <div className="stamp withdrawn">WITHDRAWN</div>}
      <div className="memo-head">
        <div><strong>{report.heading}</strong></div>
        <div><strong>Disposition</strong> — {report.disposition}</div>
        <div><strong>Subject</strong> — {report.subject}</div>
      </div>
      {report.paragraphs.map((p, i) => (
        <p key={i}>
          {p.map((sent, j) => (
            <span key={j}>{sent.text}<Refs ids={sent.refs} />{" "}</span>
          ))}
        </p>
      ))}
      {report.recommendation && (
        <>
          <h4>Recommendation</h4>
          <p>{report.recommendation.text}</p>
        </>
      )}
      {report.dissent.length > 0 && (
        <>
          <h4>Dissent and corrections</h4>
          <div className="dissent">
            {report.dissent.map((d, i) => <p key={i}>{d.text}<Refs ids={d.refs} /></p>)}
          </div>
        </>
      )}
      {report.unresolved.length > 0 && (
        <>
          <h4>Unresolved questions</h4>
          <ul>{report.unresolved.map((u) => <li key={u}>{u}</li>)}</ul>
        </>
      )}
      {withdrawn && <p><em>Withdrawn: {withdrawn.reason} [{withdrawn.evidenceId}]. Previous declaration of victory withdrawn.</em></p>}
    </article>
  );
}

function Certificate() {
  const { s, st, h } = useCtx();
  const subj = s.objects.find((o) => o.id === s.subject.id);
  const partnerId = s.pairs.find((p) => p.members.includes(s.subject.id))?.members.find((m) => m !== s.subject.id);
  const partner = s.objects.find((o) => o.id === partnerId);
  const conf = st.discovered.find((e) => e.id === h.confirmation.id);
  const separated = conf ? toSec(conf.occurred, s.date) - toSec(s.openedAt, s.date) : 0;
  return (
    <section className="certificate">
      <div style={{ letterSpacing: "0.2em", fontSize: "0.8rem" }}>BUREAU OF TEXTILE RECOVERY</div>
      <h2 style={{ fontSize: "1.6rem", margin: "0.3rem 0" }}>Certificate of Reunification</h2>
      <div className="portraits">
        <div><SockPortrait obj={partner} size={90} /><div className="mono">{partner?.id}</div></div>
        <div style={{ alignSelf: "center", fontSize: "1.5rem" }}>⟷</div>
        <div><SockPortrait obj={subj} size={90} /><div className="mono">{subj?.id}</div></div>
      </div>
      <p>Pair P21 is hereby restored after a separation of {duration(separated)}.</p>
      <p style={{ marginTop: "2rem" }}>______________________<br /><span style={{ fontSize: "0.8rem" }}>Operator signature</span></p>
    </section>
  );
}
