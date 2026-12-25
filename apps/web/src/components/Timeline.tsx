"use client";
import { useCtx } from "./ctx";
import { timelineBounds, visibility } from "@/core/knowledge";
import { clock, toSec } from "@/core/time";

export function Timeline() {
  const { s, st, evidence, cursor, retro, setTime, select, selected } = useCtx();
  const [t0, t1Base] = timelineBounds(s, st.discovered);
  const t1 = Math.max(t1Base, st.clock + 120);
  const W = 1000;
  const x = (t: number) => ((t - t0) / (t1 - t0)) * W;
  const ticks: number[] = [];
  for (let t = Math.ceil(t0 / 600) * 600; t <= t1; t += 600) ticks.push(t);

  const marks = evidence
    .map((e) => ({ e, t: toSec(e.occurred, s.date), vis: visibility(e, cursor, s.date) }))
    .filter((m) => m.t >= t0 && m.t <= t1);
  const inspections = st.inspections.filter((i) => i.outcome === "not_found");

  return (
    <div>
      <div style={{ display: "flex", alignItems: "center", gap: 12, fontSize: "0.8rem" }} className="muted">
        <span>Timeline · occurrence time</span>
        <span className="faint">Future events are dimmed{retro ? "; retrospective mode shows later records" : " and later records hidden"}.</span>
      </div>
      <svg viewBox={`0 0 ${W} 70`} width="100%" height={78} preserveAspectRatio="none" aria-hidden="true">
        <line x1={0} x2={W} y1={40} y2={40} stroke="#3a4957" />
        <rect x={0} y={34} width={Math.max(0, x(cursor))} height={12} fill="rgba(138,189,235,0.08)" />
        {ticks.map((t) => (
          <g key={t}>
            <line x1={x(t)} x2={x(t)} y1={36} y2={44} stroke="#3a4957" />
            <text x={x(t)} y={62} fill="#66737d" fontSize={10} textAnchor="middle" fontFamily="monospace">{clock(t)}</text>
          </g>
        ))}
        {inspections.map((i) => (
          <circle key={i.eventId} cx={x(i.at)} cy={40} r={4} fill="none" stroke="#f2be65" strokeWidth={1.5} opacity={i.at <= cursor || retro ? 1 : 0.3} />
        ))}
        {marks.map(({ e, t, vis }, i) => {
          const hidden = vis !== "known" && !retro;
          const color = e.incomplete ? "#f2be65" : e.id === st.candidate?.evidenceId || e.type === "Identification" || e.type === "Group acceptance" ? "#83c6a0" : "#8abdeb";
          return (
            <g key={e.id} opacity={hidden ? 0.25 : 1} style={{ cursor: "pointer" }} onClick={() => select(e.id)}>
              <line x1={x(t)} x2={x(t)} y1={i % 2 ? 22 : 14} y2={40} stroke={color} strokeWidth={selected === e.id ? 2.5 : 1} />
              <circle cx={x(t)} cy={40} r={selected === e.id ? 6 : 4.5} fill={color} />
              <text x={x(t)} y={i % 2 ? 18 : 10} fill={color} fontSize={10} textAnchor="middle" fontFamily="monospace">{e.id}</text>
            </g>
          );
        })}
        <line x1={x(cursor)} x2={x(cursor)} y1={4} y2={50} stroke="#e9ede9" strokeWidth={1.5} />
      </svg>
      <label className="sr-only" htmlFor="time-cursor">Replay time</label>
      <input
        id="time-cursor"
        type="range"
        min={t0}
        max={t1}
        step={60}
        value={Math.min(Math.max(cursor, t0), t1)}
        onChange={(e) => {
          const v = Number(e.target.value);
          setTime(v >= st.clock ? null : v);
        }}
        aria-valuetext={clock(cursor)}
        style={{ width: "100%", marginTop: -6, accentColor: "#8abdeb" }}
      />
      <div className="no-print" style={{ display: "flex", gap: 6, flexWrap: "wrap", marginTop: 2 }}>
        {evidence.filter((e) => toSec(e.occurred, s.date) >= t0 && toSec(e.occurred, s.date) <= t1).map((e) => (
          <button key={e.id} className="btn small ghost mono" onClick={() => { setTime(toSec(e.recorded, s.date) >= st.clock ? null : toSec(e.recorded, s.date)); select(e.id); }} title={`Rewind to ${e.id}`}>
            {e.id} {clock(toSec(e.occurred, s.date))}
          </button>
        ))}
      </div>
    </div>
  );
}
