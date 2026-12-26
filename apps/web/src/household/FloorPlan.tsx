"use client";

import { useEffect, useState } from "react";
import { cutQuery, type Cut, type FloorPlanView } from "./api";
import { byType, canWrite, label, useDesk } from "./desk";

const W = 720, H = 460;

/** Floor plan (§8). Standalone as a tab, or inside a case with targets and walking routes. */
export default function FloorPlan({ number, cut }: { number?: string; cut?: Cut }) {
  const { api, tick, role } = useDesk();
  const [plan, setPlan] = useState<FloorPlanView | null>(null);
  const [from, setFrom] = useState("");
  const [sort, setSort] = useState<"rank" | "code" | "zone" | "walk">("rank");

  useEffect(() => {
    const q = new URLSearchParams();
    if (number) q.set("case", number);
    if (from) q.set("from", from);
    const s = q.toString();
    api.get<FloorPlanView>(`/map${s ? `?${s}` : ""}${cutQuery(cut ?? { retro: false }, s ? "&" : "?")}`).then(setPlan).catch(() => setPlan(null));
  }, [api, number, cut, from, tick]);

  if (!plan) return <p className="muted">Unrolling the floor plan…</p>;
  const routes = new Map(plan.routes.map((r) => [r.target, r]));
  const zone = new Map(plan.zones.map((z) => [z.code, z]));
  const rows = [...plan.items.filter((i) => !number || i.rank !== undefined), ...plan.zones.filter((z) => number && z.targets.includes(z.code)).map((z) => ({
    id: z.id, code: z.code, label: z.label, anchor: z.code, precision: "exact zone", rank: plan.items.length + 1, searched: false,
  }))];
  const rankOf = (code: string) => plan.items.find((i) => i.code === code)?.rank ?? (zone.get(code)?.targets.includes(code) ? zone.get(code)?.tier : undefined);
  rows.sort((a, b) => sort === "code" ? a.code.localeCompare(b.code)
    : sort === "zone" ? (a.anchor ?? "~").localeCompare(b.anchor ?? "~")
    : sort === "walk" ? (routes.get(a.code)?.seconds ?? 1e9) - (routes.get(b.code)?.seconds ?? 1e9)
    : (rankOf(a.code) ?? 1e9) - (rankOf(b.code) ?? 1e9));
  const maxTier = Math.max(1, ...plan.zones.map((z) => z.tier ?? 0));
  const x = (v: number) => v * W, y = (v: number) => v * H;

  return (
    <div>
      <section className="panel">
        <h3>{number ? "Where to look, on the floor plan" : "Floor plan"}</h3>
        <p className="faint">{plan.notice}</p>
        {plan.zones.length === 0 ? (
          <p className="muted">No rooms are drawn yet. {canWrite(role) ? "Draw a room below: give its rectangle as fractions of the plan." : "Ask an investigator to draw the rooms."}</p>
        ) : (
          <svg viewBox={`0 0 ${W} ${H}`} className="plan-svg" role="img" aria-label="Floor plan; the table lists the same targets">
            {plan.zones.map((z) => (
              <polygon key={z.id} points={z.polygon.map((p) => `${x(p[0])},${y(p[1])}`).join(" ")}
                className={`p-zone ${z.kind}`} style={z.tier ? { fillOpacity: 0.12 + 0.5 * (1 - (z.tier - 1) / maxTier) } : undefined}>
                <title>{`${z.label}${z.tier ? ` · best target rank ${z.tier}` : ""}`}</title>
              </polygon>
            ))}
            {plan.links.map((l) => {
              const a = zone.get(l.a), b = zone.get(l.b);
              if (!a || !b) return null;
              return <line key={l.id} x1={x(a.centroid[0])} y1={y(a.centroid[1])} x2={x(b.centroid[0])} y2={y(b.centroid[1])} className="p-link"><title>{`${l.a} – ${l.b}: ${l.seconds} s walk`}</title></line>;
            })}
            {plan.zones.map((z) => (
              <g key={`t${z.id}`} transform={`translate(${x(z.centroid[0])},${y(z.centroid[1])})`}>
                <text className={`p-label ${z.kind}`} textAnchor="middle" y={z.kind === "room" ? -y(0.02) : -4}>{z.code}</text>
                {z.items.map((code, i) => {
                  const item = plan.items.find((it) => it.code === code)!;
                  return (
                    <text key={code} className={`p-item ${item.rank ? "target" : ""} ${item.searched ? "searched" : ""}`} textAnchor="middle" y={12 + i * 13}>
                      {item.rank ? `${item.rank}. ` : ""}{code}{item.searched ? " ✓" : ""}
                    </text>
                  );
                })}
              </g>
            ))}
            {plan.origin && zone.get(plan.origin) && (
              <circle cx={x(zone.get(plan.origin)!.centroid[0])} cy={y(zone.get(plan.origin)!.centroid[1])} r={5} className="p-origin"><title>Routes start here</title></circle>
            )}
          </svg>
        )}
        <ul className="legend faint">{plan.legend.map((l, i) => <li key={i}>{l}</li>)}</ul>
        {number && (
          <label>Walking routes start at
            <select value={from} onChange={(e) => setFrom(e.target.value)}>
              <option value="">{plan.origin ? `${plan.origin} (where the shortage was counted)` : "where the shortage was counted"}</option>
              {plan.zones.map((z) => <option key={z.id} value={z.code}>{z.label}</option>)}
            </select>
          </label>
        )}
        <table className="hh-table">
          <caption className="faint">{number ? "Targets, sortable" : "Movable items and where they are"}</caption>
          <thead><tr>
            {number && <th><button className="linkish" onClick={() => setSort("rank")}>Rank</button></th>}
            <th><button className="linkish" onClick={() => setSort("code")}>Item</button></th>
            <th><button className="linkish" onClick={() => setSort("zone")}>Drawn zone</button></th>
            <th>Precision</th>
            {number && <th><button className="linkish" onClick={() => setSort("walk")}>Walk</button></th>}
          </tr></thead>
          <tbody>{rows.map((r) => {
            const route = routes.get(r.code);
            return (
              <tr key={r.id}>
                {number && <td className="mono">{rankOf(r.code) ?? "—"}</td>}
                <td>{r.label}{r.searched ? <span className="faint"> · searched</span> : null}</td>
                <td className="mono">{r.anchor ?? "—"}</td>
                <td className="faint">{r.precision}</td>
                {number && <td className="faint">{route ? (route.reachable ? `${route.seconds} s via ${route.path.join(" › ")}` : route.via) : "—"}</td>}
              </tr>
            );
          })}</tbody>
        </table>
      </section>
      {!number && canWrite(role) && <PlanEditor plan={plan} />}
    </div>
  );
}

function PlanEditor({ plan }: { plan: FloorPlanView }) {
  const { objects, run, say } = useDesk();
  const zones = byType(objects, "place", "appliance");
  const [target, setTarget] = useState("");
  const [rect, setRect] = useState({ x: 0.05, y: 0.05, w: 0.3, h: 0.3 });
  const [a, setA] = useState("");
  const [b, setB] = useState("");
  const [seconds, setSeconds] = useState(5);

  async function draw(e: React.FormEvent, clear = false) {
    e.preventDefault();
    const o = objects.find((x) => x.displayCode === target);
    if (!o) return;
    const { x, y, w, h } = rect;
    const polygon = clear ? null : [[x, y], [x + w, y], [x + w, y + h], [x, y + h]];
    if (await run(`Geometry of ${o.displayCode}`, "PUT", `/objects/${o.displayCode}/geometry`, { polygon }, o.version))
      say("info", clear ? `${o.displayCode} removed from the plan.` : `${o.displayCode} drawn.`);
  }

  async function link(e: React.FormEvent) {
    e.preventDefault();
    if (await run(`Link ${a}–${b}`, "POST", "/map/links", { a, b, seconds })) say("info", `Walking link ${a}–${b} recorded.`);
  }

  return (
    <div className="grid-2">
      <form className="panel" onSubmit={(e) => draw(e)} aria-label="Draw a zone">
        <h3>Draw a room or fixed zone</h3>
        <p className="faint">Only places and appliances are drawn. Baskets and bedding are shown inside whatever contains them.</p>
        <label>Zone<select required value={target} onChange={(e) => setTarget(e.target.value)}>
          <option value="">Choose…</option>{zones.map((o) => <option key={o.id} value={o.displayCode}>{label(o)}</option>)}
        </select></label>
        <div className="grid-3">
          {(["x", "y", "w", "h"] as const).map((k) => (
            <label key={k}>{k === "w" ? "width" : k === "h" ? "height" : k}<input type="number" step={0.01} min={0} max={1} value={rect[k]} onChange={(e) => setRect({ ...rect, [k]: Number(e.target.value) })} /></label>
          ))}
        </div>
        <button className="btn primary" type="submit">Draw</button>{" "}
        <button className="btn ghost" type="button" onClick={(e) => draw(e, true)}>Remove from plan</button>
      </form>
      <form className="panel" onSubmit={link} aria-label="Record a walking link">
        <h3>Walking links</h3>
        <div className="grid-3">
          <label>From<select required value={a} onChange={(e) => setA(e.target.value)}><option value="">…</option>{zones.map((o) => <option key={o.id} value={o.displayCode}>{o.displayCode}</option>)}</select></label>
          <label>To<select required value={b} onChange={(e) => setB(e.target.value)}><option value="">…</option>{zones.map((o) => <option key={o.id} value={o.displayCode}>{o.displayCode}</option>)}</select></label>
          <label>Seconds<input type="number" min={0} max={3600} value={seconds} onChange={(e) => setSeconds(Number(e.target.value))} /></label>
        </div>
        <button className="btn primary" type="submit">Record link</button>
        <ul>{plan.links.map((l) => (
          <li key={l.id}><span className="mono">{l.a} – {l.b}</span> {l.seconds} s{" "}
            <button className="btn small ghost" type="button" onClick={() => run(`Remove link ${l.a}–${l.b}`, "DELETE", `/map/links/${l.id}`, undefined)}>Remove</button></li>
        ))}</ul>
      </form>
    </div>
  );
}
