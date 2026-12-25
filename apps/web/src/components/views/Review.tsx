"use client";
import { useMemo, useState } from "react";
import { useCtx, Ref } from "../ctx";
import { ApplianceHistoryPanel } from "../Inspector";
import { injectCount, meshBagTrial, meshSensitivity, newBranchId, simulatePolicy, whatIfJustChecked, type MeshAssumptions } from "@/core/lab";
import { clock, duration, fmtTime } from "@/core/time";

export function ReviewBoard() {
  const { s, h, st } = useCtx();
  const [audit, setAudit] = useState(false);
  const misses = st.inspections.filter((i) => i.outcome === "not_found");
  const result = audit ? whatIfJustChecked(s, h, st) : null;
  const target = s.search.targets.find((t) => t.id === h.found.targetId);

  return (
    <div>
      <section className="panel">
        <h3>Model register</h3>
        <table className="data">
          <thead><tr><th>Model</th><th>Kind</th><th>Basis</th><th className="num">Inspections scored</th></tr></thead>
          <tbody>
            <tr><td className="mono">{s.search.model}</td><td>{s.search.kind}</td><td className="muted">{s.search.assumptionNote}</td><td className="num">{st.inspections.length}</td></tr>
          </tbody>
        </table>
      </section>

      <section className="panel">
        <h3>Failed searches</h3>
        {misses.length === 0 ? <p className="faint">None recorded in this session.</p> : (
          <table className="data">
            <thead><tr><th>Event</th><th>Time</th><th>Target</th><th>Method</th><th>Coverage</th>{s.search.kind === "probabilistic" && <><th className="num">Before</th><th className="num">After</th></>}</tr></thead>
            <tbody>
              {misses.map((m) => (
                <tr key={m.eventId}>
                  <td><Ref id={m.eventId} /></td>
                  <td className="mono">{clock(m.at)}</td>
                  <td>{s.search.targets.find((t) => t.id === m.targetId)?.label}</td>
                  <td>{m.methodId}</td>
                  <td className="mono">{m.coverage}</td>
                  {m.prior && m.posterior && <><td className="num">{(m.prior[m.targetId] * 100).toFixed(2)}%</td><td className="num">{(m.posterior[m.targetId] * 100).toFixed(2)}%</td></>}
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <div className="grid-2">
        <section className="panel">
          <h3>Appliance review</h3>
          <ApplianceHistoryPanel id="Y01" />
          <ApplianceHistoryPanel id="W01" />
          <p className="muted" style={{ fontSize: "0.85rem" }}>Incidents per 100 comparable loads cannot be compared across appliances when every load used every appliance.</p>
        </section>
        <section className="panel">
          <h3>Reopened cases</h3>
          {st.reports.filter((r) => r.withdrawn).length === 0 ? <p className="faint">No revision of {s.caseId} has been withdrawn.</p> : (
            <ul>{st.reports.filter((r) => r.withdrawn).map((r) => <li key={r.revision}>Revision {r.revision}: {r.withdrawn!.reason} <Ref id={r.withdrawn!.evidenceId} /></li>)}</ul>
          )}
        </section>
      </div>

      <section className="panel">
        <h3>External audit</h3>
        <button className="btn warn" onClick={() => setAudit(true)}>
          What if we had just checked {target?.objectId === "D03" ? "the duvet" : target?.label.toLowerCase()}?
        </button>
        {result && (
          <table className="data" style={{ marginTop: 10, maxWidth: 560 }}>
            <tbody>
              <tr><td>Searches performed in this session</td><td className="num">{result.actualSearches}</td></tr>
              <tr><td>Scenario search effort in this session</td><td className="num">{duration(result.actualSeconds)}</td></tr>
              <tr><td>Direct route ({target?.label}, first)</td><td className="num">{result.direct.searches} search · {duration(result.direct.seconds)}</td></tr>
              <tr><td>Avoidable searches</td><td className="num">{result.avoidableSearches}</td></tr>
              <tr><td>Avoidable minutes</td><td className="num">{(result.avoidableSeconds / 60).toFixed(2)}</td></tr>
              <tr><td>Avoidable infrastructure expense</td><td className="num">$0.00 (static page)</td></tr>
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}

export function Laboratory() {
  const { s, h } = useCtx();
  const branchId = useMemo(() => newBranchId(s.caseId), [s.caseId]);
  const slot = s.subject.kind === "individual" ? s.subject.id : s.manifest[0].slot;
  const transfer = s.checkpoints.find((c) => !c.complete && c.observations.length === 0);
  const [injected, setInjected] = useState(false);
  const inj = useMemo(() => (transfer ? injectCount(s, slot, transfer.at) : null), [s, slot, transfer]);
  const orders = useMemo(() => {
    const winner = h.found.targetId;
    const others = s.search.targets.map((t) => t.id).filter((id) => id !== winner);
    return [
      { name: `${s.search.targets.find((t) => t.id === winner)?.label} first`, result: simulatePolicy(s, h, [winner, ...others]) },
      { name: `${s.search.targets.find((t) => t.id === others[0])?.label} first`, result: simulatePolicy(s, h, [others[0], winner, ...others.slice(1)]) },
    ];
  }, [s, h]);
  const [mesh, setMesh] = useState<MeshAssumptions>({ seed: 17, trials: 5000, socksPerLoad: 6, escapeWithoutBag: 0.01, escapeWithBag: 0.003 });
  const [ran, setRan] = useState<null | { base: ReturnType<typeof meshBagTrial>; sens: ReturnType<typeof meshSensitivity> }>(null);
  const t = (iso: string | null) => (iso ? fmtTime(iso, s.date) : "–");

  return (
    <div>
      <div className="sim-banner" role="note">SIMULATED · BRANCH {branchId} · CANNOT CLOSE THE REAL CASE OR TRAIN ANY MODEL</div>

      {inj && transfer && (
        <section className="panel">
          <h3>Replay with added information</h3>
          <p>Inject a hypothetical complete count at {t(transfer.at)} (dryer intake) and recompute the possible loss interval.</p>
          <button className="btn" onClick={() => setInjected(true)} disabled={injected}>Inject count at {t(transfer.at)}</button>
          <table className="data" style={{ marginTop: 10, maxWidth: 560 }}>
            <thead><tr><th></th><th>Last seen</th><th>First missing</th></tr></thead>
            <tbody>
              <tr><td>Recorded evidence</td><td className="mono">{t(inj.before.lastSeen)}</td><td className="mono">{t(inj.before.firstMissing)}</td></tr>
              {injected && <tr><td className="amber">With hypothetical count</td><td className="mono amber">{t(inj.after.lastSeen)}</td><td className="mono amber">{t(inj.after.firstMissing)}</td></tr>}
            </tbody>
          </table>
          {injected && <p className="muted" style={{ marginTop: 8 }}>The interval narrows under that assumption. It establishes nothing about what actually happened.</p>}
        </section>
      )}

      <section className="panel">
        <h3>Replay with a different decision</h3>
        <p className="muted">Both routes search the same hidden scene with the scripted outcomes.</p>
        <table className="data" style={{ maxWidth: 560 }}>
          <thead><tr><th>Order</th><th className="num">Searches</th><th className="num">Seconds to recovery</th></tr></thead>
          <tbody>
            {orders.map((o) => <tr key={o.name}><td>{o.name}</td><td className="num">{o.result.searches}</td><td className="num">{o.result.found ? o.result.seconds : "not found"}</td></tr>)}
          </tbody>
        </table>
      </section>

      <section className="panel">
        <h3>Simulate a prevention policy: mesh laundry bag</h3>
        <p className="muted">Paired synthetic loads share every random draw (common random numbers). The escape rates are invented assumptions.</p>
        <div className="grid-3">
          {([
            ["seed", "Seed", 1], ["trials", "Trials", 100], ["socksPerLoad", "Socks per load", 1],
            ["escapeWithoutBag", "Assumed escape rate without bag", 0.001], ["escapeWithBag", "Assumed escape rate with bag", 0.001],
          ] as const).map(([k, label, step]) => (
            <label key={k} className="muted" style={{ fontSize: "0.85rem" }}>
              {label}
              <input type="number" step={step} value={mesh[k]} onChange={(e) => setMesh({ ...mesh, [k]: Number(e.target.value) })} style={{ display: "block", width: "100%", background: "var(--panel-2)", color: "var(--text)", border: "1px solid var(--line)", padding: "0.3rem" }} />
            </label>
          ))}
        </div>
        <button className="btn" style={{ marginTop: 10 }} onClick={() => setRan({ base: meshBagTrial(mesh), sens: meshSensitivity(mesh) })}>Run {mesh.trials.toLocaleString()} paired trials</button>
        {ran && (
          <>
            <p style={{ marginTop: 10 }} className="mono">
              Losses per 100 loads: {ran.base.lossesPer100Without.toFixed(2)} without · {ran.base.lossesPer100With.toFixed(2)} with · {ran.base.avoidedPer100.toFixed(2)} avoided
            </p>
            <h3>Sensitivity to the assumptions</h3>
            <table className="data" style={{ maxWidth: 620 }}>
              <thead><tr><th className="num">Rate without</th><th className="num">Rate with</th><th className="num">Avoided per 100 loads</th></tr></thead>
              <tbody>
                {ran.sens.map((r, i) => <tr key={i}><td className="num">{r.escapeWithoutBag.toFixed(4)}</td><td className="num">{r.escapeWithBag.toFixed(4)}</td><td className="num">{r.avoidedPer100.toFixed(2)}</td></tr>)}
              </tbody>
            </table>
            <p className="muted" style={{ marginTop: 8 }}>A replay shows the consequences of assumptions. It cannot establish that the dryer caused a historical loss.</p>
          </>
        )}
      </section>
    </div>
  );
}
