"use client";
import { useState } from "react";
import { useCtx, WithRefs, Ref } from "../ctx";
import { rankOptions, type SortMode } from "@/core/search";
import { targetRoom } from "@/core/reducer";
import { WeightsTable } from "../Inspector";
import { duration } from "@/core/time";
import type { SearchTarget } from "@/core/types";

function useRanking(mode: SortMode) {
  const { s, st } = useCtx();
  return rankOptions({
    config: s.search,
    weights: st.weights,
    mode: s.search.kind === "heuristic" ? "rule" : mode,
    roomOf: (t) => targetRoom(s, st.locations, t),
    position: st.position,
    nav: s.navigation,
    done: new Set(st.inspections.map((i) => i.key)),
    sceneOf: () => 0,
  });
}

/** A useful action beside every recommendation. */
export function NextAction() {
  const { s, st, dispatch, setView } = useCtx();
  const ranked = useRanking("likely");
  if (st.status === "candidate_found")
    return (
      <section className="panel" style={{ borderColor: "var(--green)" }}>
        <h3>Next action</h3>
        <p>A candidate is waiting at the evidence desk. Compare it before searching further.</p>
        <button className="btn good" onClick={() => setView("evidence")}>Verify the recovery</button>
      </section>
    );
  if (st.status === "closed")
    return (
      <section className="panel" style={{ borderColor: "var(--green)" }}>
        <h3>Disposition</h3>
        <p className="green">{st.disposition === "recovered" ? `${s.subject.id} recovered.` : "Inventory reconciled. Individual identity unresolved."}</p>
        <button className="btn good" onClick={() => setView("briefing")}>Read the finding</button>
      </section>
    );
  const top = ranked.find((o) => !o.alreadyDone) ?? ranked[0];
  return (
    <section className="panel" style={{ borderColor: "var(--blue)" }}>
      <h3>Recommended next action</h3>
      <p style={{ fontSize: "1.05rem", marginBottom: 4 }}><strong>{top.method.instruction}</strong></p>
      <p className="muted">
        {top.target.label}
        {top.probability !== null ? ` · ${(top.probability * 100).toFixed(1)}% under demo assumptions` : ` · ${top.target.rule} (heuristic)`}
        {" · "}
        {top.walk ? `${top.walk}s walk + ` : ""}{top.method.seconds}s
      </p>
      <ul style={{ paddingLeft: "1rem", margin: "0 0 0.5rem" }}>{top.target.reasons.map((r) => <li key={r}><WithRefs text={r} /></li>)}</ul>
      <div className="methods">
        <button className="btn primary" onClick={() => dispatch({ type: "inspect", targetId: top.target.id, methodId: top.method.id })}>Perform inspection</button>
        <button className="btn ghost" onClick={() => setView("search")}>Choose another target</button>
      </div>
    </section>
  );
}

export function FloorPlan() {
  const { s, st, dispatch, select, selected } = useCtx();
  const [mode, setMode] = useState<SortMode>("likely");
  const ranked = useRanking(mode);
  const probabilistic = s.search.kind === "probabilistic";
  const blocked = st.status === "closed" || st.status === "candidate_found";
  const lastMiss = [...st.inspections].reverse().find((i) => i.outcome === "not_found" && i.prior && i.posterior);
  const maxW = Math.max(...Object.values(st.weights), 0.0001);

  const targetZone = (t: SearchTarget): [number, number][] | null => {
    const placeId = t.place ?? (t.objectId ? st.locations[t.objectId] : undefined);
    const p = s.places.find((x) => x.id === placeId);
    if (!p) return null;
    if (t.objectId && (t.objectId === "D03" || t.objectId === "B02")) {
      // movable container drawn inset within its current zone
      const [[x0, y0], , [x1, y1]] = p.polygon;
      const cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, w = t.objectId === "D03" ? Math.min(0.12, (x1 - x0) / 2.4) : 0.05, hh = t.objectId === "D03" ? Math.min(0.12, (y1 - y0) / 2.4) : 0.05;
      return [[cx - w, cy - hh], [cx + w, cy - hh], [cx + w, cy + hh], [cx - w, cy + hh]];
    }
    return p.polygon;
  };
  const W = 800, H = 420;
  const pts = (poly: [number, number][]) => poly.map(([px, py]) => `${px * W},${py * H}`).join(" ");
  const roomCentre = (id: string) => {
    const p = s.places.find((x) => x.id === id)!;
    const xs = p.polygon.map((q) => q[0]), ys = p.polygon.map((q) => q[1]);
    return [((Math.min(...xs) + Math.max(...xs)) / 2) * W, (Math.max(...ys) - 0.06) * H];
  };
  const [px, py] = roomCentre(st.position);

  return (
    <div>
      <div className="grid-2" style={{ gridTemplateColumns: "minmax(0, 1.25fr) minmax(300px, 1fr)", alignItems: "start" }}>
        <section className="panel">
          <h3>Floor plan</h3>
          <svg viewBox={`0 0 ${W} ${H}`} width="100%" role="img" aria-label="Floor plan with search targets; the ranked list beside it carries the same information">
            {s.places.filter((p) => p.kind === "room").map((p) => (
              <g key={p.id}>
                <polygon points={pts(p.polygon)} fill="#151d25" stroke="#3a4957" strokeWidth={2} />
                <text x={p.polygon[0][0] * W + 8} y={p.polygon[0][1] * H + 18} fill="#66737d" fontSize={13}>{p.label}</text>
              </g>
            ))}
            {s.places.filter((p) => p.kind !== "room").map((p) => (
              <g key={p.id} style={{ cursor: "pointer" }} onClick={() => select(p.id)}>
                <polygon points={pts(p.polygon)} fill="#1b252f" stroke="#2a3642" strokeDasharray={p.kind === "zone" ? "4 3" : undefined} />
                <text x={p.polygon[0][0] * W + 5} y={p.polygon[2][1] * H - 6} fill="#66737d" fontSize={10}>{p.label}</text>
              </g>
            ))}
            {s.search.targets.map((t) => {
              const zone = targetZone(t);
              if (!zone) return null;
              const w = probabilistic ? st.weights[t.id] ?? 0 : 0.5;
              const sel = selected === t.id || selected === t.objectId;
              return (
                <g key={t.id} style={{ cursor: "pointer" }} onClick={() => select(t.id)}>
                  <polygon points={pts(zone)} fill={`rgba(242,190,101,${probabilistic ? 0.1 + 0.6 * (w / maxW) : 0.18})`} stroke={sel ? "#8abdeb" : "#f2be65"} strokeWidth={sel ? 3 : 1.2} style={{ transition: "fill 420ms" }} />
                  <text x={zone[0][0] * W + 4} y={zone[0][1] * H + 14} fill="#e9ede9" fontSize={11} fontFamily="monospace">
                    {t.objectId ?? "route"}{probabilistic ? ` ${(w * 100).toFixed(0)}%` : ""}
                  </text>
                </g>
              );
            })}
            <circle cx={px} cy={py} r={8} fill="#8abdeb" />
            <text x={px + 12} y={py + 4} fill="#8abdeb" fontSize={11}>investigator</text>
          </svg>
          <p className="faint" style={{ fontSize: "0.8rem", margin: "0.3rem 0" }}>
            Shading sums the weight of disjoint targets. Positions identify a zone, not a centimeter.
          </p>
          {s.objects.some((o) => o.id === "D03") && (
            <div className="methods">
              {st.locations.D03 === "bed" ? (
                <button className="btn small" onClick={() => dispatch({ type: "move", objectId: "D03", placeId: "chair" })}>Move D03 to the chair</button>
              ) : (
                <button className="btn small" onClick={() => dispatch({ type: "move", objectId: "D03", placeId: "bed" })}>Return D03 to the bed</button>
              )}
            </div>
          )}
        </section>

        <section>
          <div className="panel">
            <h3>Where should I look?</h3>
            {probabilistic ? (
              <div role="radiogroup" aria-label="Sort" className="methods" style={{ marginBottom: 8 }}>
                <button className={`btn small${mode === "likely" ? " primary" : ""}`} role="radio" aria-checked={mode === "likely"} onClick={() => setMode("likely")}>Most likely</button>
                <button className={`btn small${mode === "payoff" ? " primary" : ""}`} role="radio" aria-checked={mode === "payoff"} onClick={() => setMode("payoff")}>Quickest expected payoff</button>
              </div>
            ) : (
              <p className="amber" style={{ fontSize: "0.85rem" }}>Heuristic ordering. {s.search.assumptionNote.split(": ")[1]}</p>
            )}
            {probabilistic && (
              <p className="muted" style={{ fontSize: "0.82rem" }}>
                {mode === "likely"
                  ? "Sorted by probability alone. The duvet leads because it is the most likely hiding place."
                  : "Sorted by expected finds per minute: 60 × probability × detection ÷ (search + walking seconds). A quick basket check can beat a likelier but slower search. Greedy: it may be suboptimal across a whole route."}
              </p>
            )}
            <ol className="ranked">
              {ranked.map((o, i) => {
                const doneKeys = new Set(st.inspections.map((x) => `${x.targetId}|${x.methodId}`));
                return (
                  <li key={o.target.id} className={`${o.alreadyDone ? "done" : ""} ${selected === o.target.id ? "selected" : ""}`}>
                    <div className="row">
                      <span className="rank">{i + 1}</span>
                      <button className="name ref" style={{ fontFamily: "var(--sans)", fontSize: "0.95rem", textAlign: "left", color: "var(--text)" }} onClick={() => select(o.target.id)}>{o.target.label}</button>
                      {o.probability !== null ? (
                        <>
                          <div className="bar" style={{ width: 70 }}><span style={{ width: `${(o.probability / maxW) * 100}%` }} /></div>
                          <span className="metrics">{(o.probability * 100).toFixed(2)}%</span>
                        </>
                      ) : (
                        <span className="metrics">{o.target.rule}</span>
                      )}
                    </div>
                    <div className="metrics" style={{ marginTop: 4 }}>
                      {o.method.detection !== undefined && <>detect {o.method.detection} · </>}
                      {o.method.seconds}s{o.walk ? ` + ${o.walk}s walk` : ""}
                      {o.rate !== null && <> · {o.rate.toFixed(3)} finds/min{o.walk ? ` (${o.rawRate!.toFixed(3)} without walking)` : ""}</>}
                    </div>
                    <div className="methods">
                      {o.target.methods.map((m) => (
                        <button key={m.id} className="btn small primary" disabled={blocked} title={m.instruction} onClick={() => dispatch({ type: "inspect", targetId: o.target.id, methodId: m.id })}>
                          {doneKeys.has(`${o.target.id}|${m.id}`) ? "↻ " : ""}{m.label}{m.extra && m.detection !== undefined ? ` (d=${m.detection})` : ""}
                        </button>
                      ))}
                    </div>
                  </li>
                );
              })}
              <li>
                <div className="row">
                  <span className="rank">–</span>
                  <span className="name">{s.search.elsewhere.label}</span>
                  <span className="metrics">{probabilistic ? `${(st.weights[s.search.elsewhere.id] * 100).toFixed(2)}% · unranked` : "unranked"}</span>
                </div>
                <div className="metrics">Detection and search time unknown. {s.search.elsewhere.reasons[0]}.</div>
              </li>
            </ol>
            <p className="faint" style={{ fontSize: "0.78rem" }}>{s.search.assumptionNote} Model <code>{s.search.model}</code>.</p>
          </div>

          {lastMiss && (
            <div className="panel">
              <h3>After the last failed inspection <Ref id={lastMiss.eventId} /></h3>
              <p className="muted" style={{ fontSize: "0.85rem" }}>
                A sock actually there would be missed {Math.round((1 - (s.search.targets.find((t) => t.id === lastMiss.targetId)!.methods.find((m) => m.id === lastMiss.methodId)!.detection ?? 0)) * 100)}% of the time.
                Its weight is multiplied by that miss rate and all weights are renormalized.
              </p>
              <WeightsTable prior={lastMiss.prior!} posterior={lastMiss.posterior!} />
            </div>
          )}
          <p className="mono faint" style={{ fontSize: "0.8rem" }}>
            {st.inspections.length} inspections · {duration(st.searchSeconds)} of search effort
          </p>
        </section>
      </div>
    </div>
  );
}
