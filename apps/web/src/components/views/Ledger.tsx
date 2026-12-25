"use client";
import { useCtx, Ref } from "../ctx";
import { SockPortrait, Figure } from "../Figure";
import { reconcile } from "@/core/reconcile";
import { fmtTime } from "@/core/time";

export function Ledger() {
  const { s, isKnown, retro } = useCtx();
  const rows = [...s.checkpoints].sort((a, b) => a.at.localeCompare(b.at));
  let firstShort: string | null = null;
  return (
    <div>
      <section className="panel">
        <h3>Load ledger · {s.loadId}</h3>
        <p className="muted">Expected, observed and unverified quantities are kept in separate columns. A partial view proves a lower bound and nothing about absence.</p>
        <div style={{ overflowX: "auto" }}>
          <table className="data">
            <thead>
              <tr>
                <th>Time</th><th>Checkpoint</th><th>Scope</th><th>Coverage</th>
                <th className="num">Expected</th><th className="num">Observed</th><th className="num">Matched</th>
                <th className="num">Unverified</th><th className="num">Short</th><th className="num">Surplus</th><th>Source</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((cp) => {
                const known = isKnown(cp.evidenceId);
                if (!known && !retro)
                  return (
                    <tr key={cp.id}><td className="mono">{fmtTime(cp.at, s.date)}</td><td colSpan={10} className="faint">Not yet recorded at this time.</td></tr>
                  );
                const r = reconcile(s.manifest, cp);
                const isFirstShort = r.shortage > 0 && !firstShort;
                if (isFirstShort) firstShort = cp.id;
                return (
                  <tr key={cp.id} className={isFirstShort ? "selected" : undefined}>
                    <td className="mono">{fmtTime(cp.at, s.date)}</td>
                    <td>{cp.label}{isFirstShort && <div className="amber" style={{ fontSize: "0.78rem" }}>earliest definitely short</div>}</td>
                    <td className="muted">{cp.scope}</td>
                    <td>{cp.complete ? "complete" : cp.observations.length ? <span className="amber">partial</span> : <span className="amber">not counted</span>}</td>
                    <td className="num">{r.expectedQuantity}</td>
                    <td className="num">{cp.complete || cp.observations.length ? (cp.complete ? r.observedQuantity : `≥ ${r.lowerBound}`) : "–"}</td>
                    <td className="num">{r.matched}</td>
                    <td className="num amber">{r.unverified || ""}</td>
                    <td className="num red">{r.shortage || ""}</td>
                    <td className="num blue">{r.surplus || ""}</td>
                    <td><Ref id={cp.evidenceId} /></td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        <p className="mono faint" style={{ fontSize: "0.78rem", marginTop: 8 }}>
          expected = verified baseline + confirmed additions − confirmed removals · shortage = max(0, expected − matched) · surplus = observed − matched
        </p>
      </section>
      <ShortageDetail />
    </div>
  );
}

function ShortageDetail() {
  const { s } = useCtx();
  const folding = s.checkpoints.filter((c) => c.complete).at(-1)!;
  const r = reconcile(s.manifest, folding);
  return (
    <section className="panel">
      <h3>Reconciliation at {fmtTime(folding.at, s.date)}</h3>
      {r.subjectKind === "individual" ? (
        <p>Every maximum matching of observations to expected slots leaves <strong className="amber">{r.subject}</strong> unmatched. This is an individual shortage. One active case: {s.caseId}.</p>
      ) : (
        <>
          <p>
            Maximum matching leaves {r.shortage} slot unmatched, but different optimal solutions leave different slots unmatched:{" "}
            <span className="mono">{r.possiblyMissing.join(", ")}</span>.
          </p>
          <p className="amber">Group shortage of {r.shortage} against {r.subject}. Individual identity: any one of {r.possiblyMissing.length}. No missing ID has been invented.</p>
        </>
      )}
      {r.surplus > 0 && <p className="blue">Surplus: {r.surplus} observation with no compatible slot, held in the intake queue while the case remains open.</p>}
    </section>
  );
}

export function Registry() {
  const { s, st, select } = useCtx();
  const socks = s.objects.filter((o) => o.type === "sock");
  return (
    <div>
      <section className="panel">
        <h3>Registry</h3>
        <p className="muted">“Left” and “right” are optional manufacturer markings. Most socks have no permanent foot assignment.</p>
        <div className="grid-3">
          {socks.map((o) => {
            const pair = s.pairs.find((p) => p.members.includes(o.id));
            const group = s.groups.find((g) => g.members.includes(o.id));
            const unregistered = o.features?.includes("not in registry");
            return (
              <button key={o.id} className="evcard" style={{ textAlign: "left", cursor: "pointer", borderColor: o.id === s.subject.id ? "var(--amber)" : undefined }} onClick={() => select(o.id)}>
                <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
                  <SockPortrait obj={o} size={60} />
                  <div>
                    <div className="mono blue">{o.id}</div>
                    <div style={{ fontWeight: 600 }}>{o.label}</div>
                    <div className="muted" style={{ fontSize: "0.82rem" }}>{o.size} · {o.cuff} · {o.pattern}</div>
                  </div>
                </div>
                {o.features?.length ? <div className="amber" style={{ fontSize: "0.82rem", marginTop: 4 }}>{o.features.join("; ")}</div> : <div className="faint" style={{ fontSize: "0.82rem", marginTop: 4 }}>No distinguishing features</div>}
                <div className="muted" style={{ fontSize: "0.82rem" }}>
                  {pair && <>Pair {pair.id} since {pair.validFrom}{pair.history ? ` · ${pair.history}` : ""}</>}
                  {group && <>Interchangeable group {group.id} ({group.rule})</>}
                  {unregistered && <span className="blue">In intake queue (surplus)</span>}
                  {o.id === s.subject.id && st.status !== "closed" && <div className="amber">Subject of {s.caseId}</div>}
                </div>
              </button>
            );
          })}
        </div>
      </section>
      {s.evidence.some((e) => e.figure === "heel-intake") && (
        <section className="panel">
          <h3>Distinctive views · S042</h3>
          <div className="grid-2">
            <div><div className="muted">Repair close-up <Ref id="R42" /></div><Figure kind="heel-intake" /></div>
            <div><div className="muted">Front</div><SockPortrait obj={s.objects.find((o) => o.id === "S042")} size={120} /></div>
          </div>
        </section>
      )}
      {s.groups.map((g) => (
        <section key={g.id} className="panel">
          <h3>Group {g.id}</h3>
          <p>{g.rule}. Baseline quantity {g.baseline}. Members are registered individually but cannot be told apart by any recorded feature.</p>
        </section>
      ))}
    </div>
  );
}
