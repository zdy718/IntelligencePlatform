"use client";
import { useCtx, EvidenceCard, Ref } from "../ctx";
import { Figure } from "../Figure";

export function EvidenceDesk() {
  const { s, h, st, known, evidence, retro, dispatch } = useCtx();
  const candidate = st.candidate ? evidence.find((e) => e.id === st.candidate!.evidenceId) : null;
  const individual = h.candidateKind === "individual";
  const pending = st.candidate && (st.candidate.status === "pending" || st.candidate.status === "deferred") && st.status === "candidate_found";
  const hiddenCount = evidence.length - known.length;

  return (
    <div>
      {candidate && (
        <section className="panel" style={{ borderColor: pending ? "var(--blue)" : undefined }}>
          <h3>Identification review · <Ref id={candidate.id} /></h3>
          <p className="muted">Individual identity: <strong className={individual ? undefined : "amber"}>{s.subject.identityPanel.split(" · ")[0]}</strong></p>
          <Figure kind={individual ? "heel-compare" : "plain-compare"} />
          {individual ? (
            <p style={{ marginTop: 8 }}>
              Compare the heel repair in the intake photograph <Ref id="R42" /> with the recovered item <Ref id={candidate.id} />. A similar cuff is not enough: only the repair distinguishes S042 from S041.
            </p>
          ) : (
            <p style={{ marginTop: 8 }}>
              The recovered sock matches the G09 compatibility rule. Six candidates share the same alibi; accepting it restores the count without naming an individual.
            </p>
          )}
          {pending ? (
            <div className="methods">
              <button className="btn good" onClick={() => dispatch({ type: "judge", verdict: "confirm" })}>
                {individual ? `Confirm ${s.subject.id}` : `Accept into ${s.subject.id}`}
              </button>
              <button className="btn" onClick={() => dispatch({ type: "judge", verdict: "different" })}>{individual ? "Different item" : "Not compatible"}</button>
              <button className="btn" onClick={() => dispatch({ type: "judge", verdict: "cannot_tell" })}>Cannot tell</button>
              {st.candidate?.status === "deferred" && <span className="amber" style={{ alignSelf: "center" }}>Deferred: the review remains open.</span>}
            </div>
          ) : st.candidate?.status === "rejected" ? (
            <div className="methods">
              <span className="muted" style={{ alignSelf: "center" }}>Match rejected. The item is in the intake queue.</span>
              <button className="btn small" onClick={() => dispatch({ type: "reexamine" })} disabled={st.status !== "investigating"}>Re-examine candidate</button>
            </div>
          ) : (
            <p className="green">{individual ? `Confirmed: ${s.subject.id}.` : `Accepted into ${s.subject.id}. Individual identity unresolved.`}</p>
          )}
        </section>
      )}

      <section className="panel">
        <h3>Evidence on file</h3>
        {hiddenCount > 0 && !retro && (
          <p className="amber" style={{ fontSize: "0.85rem" }}>
            {hiddenCount} record{hiddenCount > 1 ? "s are" : " is"} hidden because the Bureau had not learned of {hiddenCount > 1 ? "them" : "it"} at the replay time.
          </p>
        )}
        <div className="grid-2">
          {(retro ? evidence : known).map((e) => <EvidenceCard key={e.id} e={e} />)}
        </div>
      </section>

      {st.reports.some((r) => r.withdrawn) && (
        <section className="panel">
          <h3>Corrections</h3>
          <ul>
            {st.reports.filter((r) => r.withdrawn).map((r) => (
              <li key={r.revision}>Revision {r.revision} withdrawn: {r.withdrawn!.reason} <Ref id={r.withdrawn!.evidenceId} /></li>
            ))}
          </ul>
        </section>
      )}
    </div>
  );
}
