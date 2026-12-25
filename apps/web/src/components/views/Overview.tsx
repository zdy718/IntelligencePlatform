"use client";
import { useCtx, EvidenceCard, Ref, WithRefs } from "../ctx";
import { SockPortrait } from "../Figure";
import { reconcile } from "@/core/reconcile";
import { clock, toSec } from "@/core/time";
import { ApplianceHistoryPanel } from "../Inspector";
import { NextAction } from "./FloorPlan";

export function Overview() {
  const { s, st, known, select, setView, dispatch, isKnown } = useCtx();
  const completeKnown = s.checkpoints.filter((c) => c.complete && isKnown(c.evidenceId));
  const first = completeKnown[0];
  const last = completeKnown.at(-1);
  const r = last ? reconcile(s.manifest, last) : null;
  const resolved = st.status === "closed";
  const subj = s.objects.find((o) => o.id === s.subject.id);
  const partner = s.pairs.find((p) => p.members.includes(s.subject.id))?.members.find((m) => m !== s.subject.id);

  return (
    <div>
      <h1 className="sr-only">{s.operation}</h1>
      <div className="grid-2" style={{ alignItems: "start" }}>
        <section className="panel">
          <h3>Discrepancy · load {s.loadId}</h3>
          {r ? (
            <div className="discrepancy" aria-label="Discrepancy summary">
              <span>{s.manifest.length} entered</span>
              <span className="sep">·</span>
              <span>{resolved ? s.manifest.length : r.matched} accounted for</span>
              <span className="sep">·</span>
              <span className={resolved ? "green" : "amber"}>{resolved ? 0 : r.shortage} unresolved</span>
              {r.surplus > 0 && <><span className="sep">·</span><span className="blue">{r.surplus} surplus</span></>}
            </div>
          ) : (
            <p className="amber">No complete count is known at this time.</p>
          )}
          <div style={{ display: "flex", gap: 14, alignItems: "center" }}>
            {subj?.type === "sock" ? <SockPortrait obj={subj} size={96} /> : (
              <div style={{ display: "flex" }}>{Array.from({ length: 6 }, (_, i) => <SockPortrait key={i} obj={s.objects.find((o) => o.id === `S10${i + 1}`)} size={44} />)}</div>
            )}
            <div>
              <div style={{ fontWeight: 600 }}>{s.subject.label}</div>
              <div className={s.subject.kind === "group" ? "amber" : "muted"}>
                Individual identity: <strong>{s.subject.identityPanel.split(" · ")[0]}</strong>
              </div>
              {partner && (
                <div className="muted">
                  Partner <button className="ref" onClick={() => select(partner)}>{partner}</button> is in protective custody, otherwise known as the top drawer.
                </div>
              )}
              {r?.subjectKind === "group" && <div className="muted">Six candidates share the same alibi.</div>}
            </div>
          </div>
        </section>
        <NextAction />
      </div>

      {first && last && first !== last && (
        <section className="panel">
          <h3>Where the evidence stops</h3>
          <div className="grid-2">
            <EvidenceCard e={s.evidence.find((e) => e.id === first.evidenceId)!} />
            <EvidenceCard e={s.evidence.find((e) => e.id === last.evidenceId)!} />
          </div>
        </section>
      )}

      <TransferView />

      <div className="grid-2">
        <section className="panel">
          <h3>Leading theory</h3>
          <p>
            Popular opinion holds that dryer <button className="ref" onClick={() => select("Y01")}>Y01</button> is responsible. The Bureau gives every appliance a fair hearing.
          </p>
          <ApplianceHistoryPanel id="Y01" />
        </section>
        <section className="panel">
          <h3>Overlooked passengers</h3>
          {st.expanded.includes(s.loadId) ? (
            <>
              <p>Load {s.loadId} contained:</p>
              <ul style={{ paddingLeft: "1.1rem" }}>
                {s.graph.edges.filter((e) => e.to === s.loadId && e.predicate === "MANIFESTED_IN" && isKnown(e.evidence[0])).map((e) => (
                  <li key={e.id}>
                    <button className="ref" onClick={() => select(e.from)}>{e.from}</button> {s.objects.find((o) => o.id === e.from)?.label}
                    {s.objects.find((o) => o.id === e.from)?.type === "garment" && <strong className="amber"> · interior never inspected</strong>}
                  </li>
                ))}
              </ul>
              {s.objects.some((o) => o.type === "garment") && (
                <button className="btn small primary" onClick={() => select("D03")}>Follow D03</button>
              )}
            </>
          ) : (
            <>
              <p className="muted">The load is shown as a single dashed path after the transfer. Expand it to see what traveled inside.</p>
              <button className="btn small" onClick={() => dispatch({ type: "expand", nodeId: s.loadId })}>Expand load {s.loadId}</button>
            </>
          )}
          <p style={{ marginTop: "0.75rem" }}>
            <button className="btn small ghost" onClick={() => setView("graph")}>Open relationship graph →</button>
          </p>
        </section>
      </div>
      <p className="faint" style={{ fontSize: "0.8rem" }}>{known.length} records known at this time.</p>
    </div>
  );
}

/** Six individual paths become a single dashed load path at the uncounted transfer. */
function TransferView() {
  const { s, h, st, cursor, retro, select, isKnown } = useCtx();
  const cps = [...s.checkpoints].sort((a, b) => a.at.localeCompare(b.at));
  const intake = cps.find((c) => c.complete)!;
  const transfer = cps.find((c) => !c.complete && c.observations.length === 0);
  const folding = cps.filter((c) => c.complete).at(-1)!;
  const tIntake = toSec(intake.at, s.date);
  const tTransfer = transfer ? toSec(transfer.at, s.date) : tIntake;
  const tFold = toSec(folding.at, s.date);
  const disc = st.discovered.find((e) => e.id === h.discovery.id);
  const tEnd = Math.max(tFold + 600, disc ? toSec(disc.occurred, s.date) + 240 : 0, st.clock + 60);
  const t0 = tIntake - 300;
  const W = 900, H = 210, padL = 70;
  const x = (t: number) => padL + ((t - t0) / (tEnd - t0)) * (W - padL - 10);
  const r = reconcile(s.manifest, folding);
  const group = s.subject.kind === "group";
  const lanes = group ? [{ id: `${s.manifest.length} × ${s.subject.id}`, slot: "group" }] : s.manifest.map((m) => ({ id: m.subjectId!, slot: m.slot }));
  const laneY = (i: number) => (group ? H / 2 : 24 + i * ((H - 48) / (lanes.length - 1)));
  const mid = H / 2;
  const cx = x(Math.min(cursor, tEnd));
  const future = (t: number) => t > cursor && !retro;
  const op = (t: number) => (future(t) ? 0.18 : 1);
  const foldKnown = isKnown(folding.evidenceId);
  const recovered = st.status === "closed";

  const rows = [
    { time: clock(tIntake), what: group ? `${s.manifest.length} anonymous ${s.subject.id} socks observed at washer` : "Six individually identified paths begin at the washer", line: "solid", ev: intake.evidenceId },
    ...(transfer ? [{ time: clock(tTransfer), what: "Paths merge into one load path; individual movement not observed", line: "dashed", ev: transfer.evidenceId }] : []),
    { time: clock(tFold), what: group ? `${r.matched} reappear at the folding surface; ${r.shortage} unknown` : `${r.matched} paths reappear; ${s.subject.id} has a gap: route unknown`, line: "gap", ev: folding.evidenceId },
    ...(disc ? [{ time: clock(toSec(disc.occurred, s.date)), what: `Candidate located inside ${h.recoveredFrom}`, line: "solid (recovery)", ev: disc.id }] : []),
  ];

  return (
    <section className="panel">
      <h3>Chain of custody</h3>
      <svg viewBox={`0 0 ${W} ${H}`} width="100%" role="img" aria-label="Chain of custody diagram; a text table follows">
        {[tIntake, tTransfer, tFold].map((t, i) => (
          <g key={i}>
            <line x1={x(t)} x2={x(t)} y1={6} y2={H - 14} stroke="#2a3642" strokeDasharray="2 4" />
            <text x={x(t)} y={H - 2} fontSize={10} fill="#66737d" textAnchor="middle" fontFamily="monospace">{clock(t)}</text>
          </g>
        ))}
        {lanes.map((lane, i) => {
          const y = laneY(i);
          const missing = group ? false : r.definitelyMissing.includes(lane.slot);
          const isSubject = lane.id === s.subject.id;
          const color = isSubject ? "#f2be65" : "#8abdeb";
          return (
            <g key={lane.id}>
              <text x={4} y={y + 4} fontSize={11} fill={isSubject ? "#f2be65" : "#9aa6ae"} fontFamily="monospace" style={{ cursor: "pointer" }} onClick={() => select(group ? s.subject.id : lane.id)}>
                {lane.id}
              </text>
              <path d={`M${x(tIntake)} ${y} L${x(tTransfer) - 30} ${y} Q${x(tTransfer) - 8} ${y} ${x(tTransfer)} ${mid}`} stroke={color} strokeWidth={group ? 6 : 2} fill="none" opacity={op(tIntake)} />
              {(!missing && foldKnown) && (
                <path d={`M${x(tFold) - 0} ${mid} Q${x(tFold) + 8} ${y} ${x(tFold) + 30} ${y} L${x(tEnd)} ${y}`} stroke={color} strokeWidth={group ? 5 : 2} fill="none" opacity={op(tFold)} />
              )}
              {missing && foldKnown && !recovered && (
                <text x={x(tFold) + 34} y={y + 4} fontSize={12} fill="#f2be65" fontFamily="monospace" opacity={op(tFold)}>? route unknown</text>
              )}
              {missing && disc && (
                <path d={`M${x(toSec(disc.occurred, s.date))} ${y} L${x(tEnd)} ${y}`} stroke="#83c6a0" strokeWidth={2.5} fill="none" opacity={op(toSec(disc.occurred, s.date))} />
              )}
            </g>
          );
        })}
        {group && foldKnown && (
          <g opacity={op(tFold)}>
            <path d={`M${x(tFold)} ${mid} Q${x(tFold) + 10} ${mid + 40} ${x(tFold) + 30} ${mid + 40}`} stroke="#f2be65" strokeWidth={2} strokeDasharray="1 6" fill="none" />
            <text x={x(tFold) + 34} y={mid + 44} fontSize={12} fill="#f2be65" fontFamily="monospace">1 × ? any one of six</text>
            <text x={x(tFold) + 34} y={mid - 10} fontSize={12} fill="#8abdeb" fontFamily="monospace">{r.matched} × {s.subject.id}</text>
            {disc && <path d={`M${x(toSec(disc.occurred, s.date))} ${mid + 40} L${x(tEnd)} ${mid + 40}`} stroke="#83c6a0" strokeWidth={3} />}
          </g>
        )}
        <path d={`M${x(tTransfer)} ${mid} L${x(tFold)} ${mid}`} stroke="#8abdeb" strokeWidth={group ? 6 : 5} strokeDasharray="8 7" fill="none" opacity={op(tTransfer)} />
        <text x={(x(tTransfer) + x(tFold)) / 2} y={mid - 10} fontSize={11} fill="#9aa6ae" textAnchor="middle" fontFamily="monospace" opacity={op(tTransfer)}>
          load {s.loadId} · contents not counted
        </text>
        <line x1={cx} x2={cx} y1={0} y2={H - 14} stroke="#e9ede9" strokeWidth={1.2} />
      </svg>
      <div className="legend">
        <span><svg width={28} height={8}><line x1={0} x2={28} y1={4} y2={4} stroke="#8abdeb" strokeWidth={2} /></svg>directly observed</span>
        <span><svg width={28} height={8}><line x1={0} x2={28} y1={4} y2={4} stroke="#8abdeb" strokeWidth={3} strokeDasharray="6 5" /></svg>proposed route (load as a unit)</span>
        <span><svg width={28} height={8}><text x={0} y={8} fill="#f2be65" fontSize={10}>?</text></svg>gap: route unknown</span>
        <span><svg width={28} height={8}><line x1={0} x2={28} y1={4} y2={4} stroke="#83c6a0" strokeWidth={2.5} /></svg>recovery</span>
      </div>
      <details>
        <summary className="muted">Text table equivalent</summary>
        <table className="data">
          <thead><tr><th>Time</th><th>Movement</th><th>Line</th><th>Source</th></tr></thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.time + row.what}><td className="mono">{row.time}</td><td>{row.what}</td><td>{row.line}</td><td><Ref id={row.ev} /></td></tr>
            ))}
          </tbody>
        </table>
      </details>
      {transfer && (
        <p className="muted" style={{ marginTop: 8 }}>
          <WithRefs text={`The basket arrived. Its passengers were not interviewed. [${transfer.evidenceId}]`} />
        </p>
      )}
    </section>
  );
}
