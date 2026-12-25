"use client";
import { useState } from "react";
import { useCtx, Refs } from "../ctx";
import { dynamicEdges } from "../Inspector";

const STYLE: Record<string, { color: string; dash?: string; label: string }> = {
  OBSERVED_IN: { color: "#8abdeb", label: "observed in (evidence + time)" },
  MANIFESTED_IN: { color: "#9aa6ae", dash: "6 5", label: "manifested in (expectation, not a sighting)" },
  CO_TRAVELED_WITH: { color: "#f2be65", dash: "2 4", label: "co-traveled (derived from load records)" },
  MEMBER_OF: { color: "#66737d", label: "member of" },
  LOCATED_IN: { color: "#66737d", dash: "1 3", label: "located in" },
  CARRIED_BY: { color: "#66737d", label: "carried by (no inference of responsibility)" },
  RECOVERED_FROM: { color: "#83c6a0", label: "recovered from" },
};

export function GraphView() {
  const ctx = useCtx();
  const { s, st, select, selected, dispatch, isKnown, retro } = ctx;
  const [hidden, setHidden] = useState<Set<string>>(new Set());
  const edges = [...s.graph.edges, ...dynamicEdges(ctx)].filter(
    (e) =>
      !hidden.has(e.predicate) &&
      (retro || e.evidence.every(isKnown)) &&
      (!("via" in e) || !e.via || st.expanded.includes(e.via as string)),
  );
  // Visible: expanded nodes plus their one-hop neighbors.
  const visibleEdges = edges.filter((e) => st.expanded.includes(e.from) || st.expanded.includes(e.to));
  const nodes = new Set<string>(st.expanded);
  for (const e of visibleEdges) nodes.add(e.from).add(e.to);
  const pos = (id: string): [number, number] => s.graph.layout[id] ?? [0.5, 0.5];
  const W = 760, H = 520;
  const label = (id: string) => s.objects.find((o) => o.id === id)?.label ?? s.places.find((p) => p.id === id)?.label ?? id;
  const expandable = (id: string) => !st.expanded.includes(id) && edges.some((e) => (e.from === id || e.to === id) && !visibleEdges.includes(e));
  const nodeList = [...nodes].filter((n) => n in s.graph.layout || s.objects.some((o) => o.id === n));

  return (
    <div className="grid-2" style={{ gridTemplateColumns: "minmax(0, 2.2fr) minmax(220px, 1fr)", alignItems: "start" }}>
      <section className="panel">
        <h3>Relationship graph</h3>
        <svg viewBox={`0 0 ${W} ${H}`} width="100%" role="img" aria-label="Relationship graph; the list beside it is the keyboard equivalent">
          <defs>
            <marker id="arrow" viewBox="0 0 10 10" refX="26" refY="5" markerWidth="6" markerHeight="6" orient="auto-start-reverse">
              <path d="M0 0 L10 5 L0 10 z" fill="#66737d" />
            </marker>
          </defs>
          {visibleEdges.map((e) => {
            const [x1, y1] = pos(e.from), [x2, y2] = pos(e.to);
            const st2 = STYLE[e.predicate] ?? { color: "#66737d", label: e.predicate };
            return (
              <g key={e.id} style={{ cursor: "pointer" }} onClick={() => select(e.evidence[0])}>
                <line x1={x1 * W} y1={y1 * H} x2={x2 * W} y2={y2 * H} stroke="transparent" strokeWidth={12} />
                <line x1={x1 * W} y1={y1 * H} x2={x2 * W} y2={y2 * H} stroke={st2.color} strokeWidth={1.8} strokeDasharray={st2.dash} markerEnd="url(#arrow)" style={{ transition: "opacity 420ms" }} />
                <text x={((x1 + x2) / 2) * W} y={((y1 + y2) / 2) * H - 4} fill="#7d8a94" fontSize={10} textAnchor="middle" fontFamily="monospace">{e.predicate}</text>
              </g>
            );
          })}
          {nodeList.map((id) => {
            const [x, y] = pos(id);
            const isSubject = id === s.subject.id;
            const sel = selected === id;
            return (
              <g key={id} style={{ cursor: "pointer" }} onClick={() => select(id)} onDoubleClick={() => dispatch({ type: "expand", nodeId: id })}>
                <circle cx={x * W} cy={y * H} r={sel ? 24 : 21} fill={isSubject ? "#3a2e18" : "#1b252f"} stroke={sel ? "#8abdeb" : isSubject ? "#f2be65" : "#3a4957"} strokeWidth={2} style={{ transition: "r 420ms" }} />
                <text x={x * W} y={y * H + 4} fill="#e9ede9" fontSize={12} textAnchor="middle" fontFamily="monospace">{id.length > 6 ? id.slice(0, 5) + "…" : id}</text>
                {expandable(id) && <text x={x * W + 16} y={y * H - 12} fill="#8abdeb" fontSize={13} fontWeight={700}>+</text>}
              </g>
            );
          })}
        </svg>
        <div className="legend">
          {Object.entries(STYLE).map(([k, v]) => (
            <label key={k} style={{ display: "flex", alignItems: "center", gap: 4 }}>
              <input type="checkbox" checked={!hidden.has(k)} onChange={() => setHidden((h) => { const n = new Set(h); if (n.has(k)) n.delete(k); else n.add(k); return n; })} />
              <svg width={26} height={8}><line x1={0} x2={26} y1={4} y2={4} stroke={v.color} strokeWidth={2} strokeDasharray={v.dash} /></svg>
              {v.label}
            </label>
          ))}
        </div>
        <p className="faint" style={{ fontSize: "0.8rem" }}>
          Select a node to inspect it, double-click or use the list to expand one hop. Click an edge for its source. Edges whose evidence was recorded after the replay time are hidden.
        </p>
      </section>
      <section className="panel">
        <h3>Nodes (list equivalent)</h3>
        <ul style={{ listStyle: "none", padding: 0, margin: 0 }}>
          {nodeList.map((id) => (
            <li key={id} style={{ display: "flex", gap: 6, alignItems: "center", marginBottom: 4 }}>
              <button className="ref" onClick={() => select(id)}>{id}</button>
              <span className="muted" style={{ flex: 1, fontSize: "0.85rem" }}>{label(id)}</span>
              {expandable(id) && <button className="btn small" onClick={() => dispatch({ type: "expand", nodeId: id })}>Expand</button>}
            </li>
          ))}
        </ul>
        <h3 style={{ marginTop: "0.75rem" }}>Edges</h3>
        <ul style={{ listStyle: "none", padding: 0, margin: 0, fontSize: "0.85rem" }}>
          {visibleEdges.map((e) => (
            <li key={e.id} style={{ marginBottom: 3 }}>
              <span className="mono">{e.from}</span> <span className="faint mono">{e.predicate}</span> <span className="mono">{e.to}</span>
              {e.note && <span className="muted"> ({e.note})</span>}
              <Refs ids={e.evidence} />
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}
