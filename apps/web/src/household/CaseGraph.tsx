"use client";

import { useEffect, useMemo, useState } from "react";
import { cutQuery, type CaseGraph as Graph, type Cut, type GraphEdge } from "./api";
import { useDesk, when } from "./desk";

const W = 720, H = 440;

/** The relationship graph: one hop at a time, with a keyboard-friendly list of the same edges. */
export default function CaseGraph({ number, cut }: { number: string; cut: Cut }) {
  const { api, tick } = useDesk();
  const [focus, setFocus] = useState<string | null>(null);
  const [hops, setHops] = useState(1);
  const [kinds, setKinds] = useState<string[]>(["observed", "derived", "proposed"]);
  const [graph, setGraph] = useState<Graph | null>(null);
  const [edge, setEdge] = useState<GraphEdge | null>(null);

  useEffect(() => {
    const q = new URLSearchParams({ hops: String(hops), include: kinds.join(",") });
    if (focus) q.set("focus", focus);
    api.get<Graph>(`/cases/${number}/graph?${q}${cutQuery(cut, "&")}`).then(setGraph).catch(() => setGraph(null));
  }, [api, number, cut, focus, hops, kinds, tick]);

  const pos = useMemo(() => {
    const p = new Map<string, { x: number; y: number }>();
    if (!graph) return p;
    const rings = new Map<number, string[]>();
    for (const n of graph.nodes) rings.set(n.hop, [...(rings.get(n.hop) ?? []), n.id]);
    for (const [hop, ids] of rings) {
      ids.forEach((id, i) => {
        if (hop === 0) { p.set(id, { x: W / 2, y: H / 2 }); return; }
        const r = Math.min(W, H) * (hop === 1 ? 0.33 : 0.46);
        const a = (2 * Math.PI * i) / ids.length - Math.PI / 2 + (hop - 1) * 0.3;
        p.set(id, { x: W / 2 + r * 1.35 * Math.cos(a), y: H / 2 + r * Math.sin(a) });
      });
    }
    return p;
  }, [graph]);

  if (!graph) return <p className="muted">Drawing the graph…</p>;
  const code = new Map(graph.nodes.map((n) => [n.id, n.code]));
  const toggle = (k: string) => setKinds(kinds.includes(k) ? kinds.filter((x) => x !== k) : [...kinds, k]);

  return (
    <section className="panel">
      <h3>What traveled together</h3>
      <p className="faint">{graph.notice} Select a node to centre on it and expand one hop at a time; select a line for its source.</p>
      <div className="row">
        {(["observed", "derived", "proposed"] as const).map((k) => (
          <label key={k} className="inline"><input type="checkbox" checked={kinds.includes(k)} onChange={() => toggle(k)} disabled={kinds.length === 1 && kinds.includes(k)} /> <span className={`legend-key ${k}`} /> {k}</label>
        ))}
        <label className="inline">Hops <select value={hops} onChange={(e) => setHops(Number(e.target.value))}>{[1, 2, 3].map((h) => <option key={h}>{h}</option>)}</select></label>
        {focus && <button className="btn small ghost" onClick={() => setFocus(null)}>Back to the subject</button>}
        {graph.truncated && <span className="chip amber">showing the first {graph.limit} nodes</span>}
      </div>
      <svg viewBox={`0 0 ${W} ${H}`} className="graph-svg" role="img" aria-label="Relationship graph; the table below lists the same relationships">
        {graph.edges.map((e) => {
          const a = pos.get(e.from), b = pos.get(e.to);
          if (!a || !b) return null;
          return (
            <line key={e.id} x1={a.x} y1={a.y} x2={b.x} y2={b.y} className={`g-edge ${e.kind} ${edge?.id === e.id ? "sel" : ""}`}
              onClick={() => setEdge(e)}><title>{`${code.get(e.from)} ${e.predicate} ${code.get(e.to)}: ${e.detail}`}</title></line>
          );
        })}
        {graph.nodes.map((n) => {
          const p = pos.get(n.id)!;
          return (
            <g key={n.id} className={`g-node ${n.type} ${n.focus ? "focus" : ""}`} transform={`translate(${p.x},${p.y})`} onClick={() => setFocus(n.id)}>
              <circle r={n.focus ? 22 : 16} />
              <text y={4} textAnchor="middle">{n.code}</text>
              {n.hiddenNeighbors > 0 && <text y={30} textAnchor="middle" className="g-more">+{n.hiddenNeighbors}</text>}
              <title>{`${n.label} (${n.type})${n.hiddenNeighbors ? ` · ${n.hiddenNeighbors} more to expand` : ""}`}</title>
            </g>
          );
        })}
      </svg>
      <ul className="legend faint">{graph.legend.map((l, i) => <li key={i}>{l}</li>)}</ul>
      {edge && (
        <div className="notice info" role="status">
          <strong className="mono">{code.get(edge.from)} {edge.predicate} {code.get(edge.to)}</strong> · {edge.kind} · {edge.detail}
          {edge.validFrom && <> · from {when(edge.validFrom)}</>}{edge.validTo && <> to {when(edge.validTo)}</>}
          {edge.recordedAt && <> · recorded {when(edge.recordedAt)}</>}{edge.learnedLater && <> · <span className="chip blue">learned later</span></>}
          {" "}Source: {edge.sources.length ? edge.sources.map((s) => <span key={s} className="ref">{s}</span>) : <span className="faint">registration</span>}
        </div>
      )}
      <table className="hh-table">
        <caption className="faint">The same relationships as a list</caption>
        <thead><tr><th>From</th><th>Relationship</th><th>To</th><th>Kind</th><th>Detail</th><th>Source</th></tr></thead>
        <tbody>{graph.edges.map((e) => (
          <tr key={e.id}>
            <td><button className="linkish mono" onClick={() => setFocus(e.from)}>{code.get(e.from)}</button></td>
            <td className="mono">{e.predicate}</td>
            <td><button className="linkish mono" onClick={() => setFocus(e.to)}>{code.get(e.to)}</button></td>
            <td>{e.kind}</td><td>{e.detail}</td><td>{e.sources.map((s) => <span key={s} className="ref">{s}</span>)}</td>
          </tr>
        ))}</tbody>
      </table>
    </section>
  );
}
