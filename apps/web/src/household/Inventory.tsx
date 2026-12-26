"use client";

import { useState } from "react";
import { byType, canWrite, label, useDesk } from "./desk";

const TYPES = [
  ["sock", "Sock"], ["pair", "Pair"], ["group", "Interchangeable group"], ["garment", "Garment (bedding, clothing)"],
  ["container", "Container (basket, bag)"], ["appliance", "Appliance"], ["place", "Place (room, surface)"],
] as const;
const LOCATABLE = ["container", "appliance", "place", "garment"];

export default function Inventory() {
  const { objects, run, role } = useDesk();
  const [type, setType] = useState<string>("sock");
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [features, setFeatures] = useState("");
  const [groups, setGroups] = useState<string[]>([]);
  const [members, setMembers] = useState<string[]>(["", ""]);
  const [locatedIn, setLocatedIn] = useState("");
  const [filter, setFilter] = useState("");

  async function register(e: React.FormEvent) {
    e.preventDefault();
    const attributes: Record<string, string> = {};
    if (name) attributes.name = name;
    if (features) attributes.features = features;
    const body: Record<string, unknown> = { type, displayCode: code, attributes };
    if (type === "sock" && groups.length) body.groups = groups;
    if (type === "pair") body.members = members;
    if (LOCATABLE.includes(type) && locatedIn) body.locatedIn = locatedIn;
    const r = await run("Register " + code, "POST", "/objects", body);
    if (r) { setCode(""); setName(""); setFeatures(""); setGroups([]); setMembers(["", ""]); }
  }

  const shown = objects.filter((o) => !filter || o.type === filter);
  const socks = byType(objects, "sock");

  return (
    <div className="grid-2 hh-wide">
      {canWrite(role) && (
        <form className="panel" onSubmit={register} aria-label="Register an object">
          <h2>Manual registration</h2>
          <label>Type
            <select value={type} onChange={(e) => setType(e.target.value)}>
              {TYPES.map(([v, n]) => <option key={v} value={v}>{n}</option>)}
            </select>
          </label>
          <label>Display code<input required value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} placeholder={type === "sock" ? "S042" : type === "pair" ? "P21" : type === "group" ? "G09" : "D03"} maxLength={40} /></label>
          <label>Name <span className="faint">(optional)</span><input value={name} onChange={(e) => setName(e.target.value)} placeholder={type === "sock" ? "black crew" : "Duvet cover"} /></label>
          {type === "sock" && <label>Distinctive features <span className="faint">(optional)</span><input value={features} onChange={(e) => setFeatures(e.target.value)} placeholder="yellow heel repair" /></label>}
          {type === "sock" && byType(objects, "group").length > 0 && (
            <fieldset><legend>Interchangeable with</legend>
              {byType(objects, "group").map((g) => (
                <label key={g.id} className="inline"><input type="checkbox" checked={groups.includes(g.displayCode)}
                  onChange={(e) => setGroups(e.target.checked ? [...groups, g.displayCode] : groups.filter((x) => x !== g.displayCode))} /> {label(g)}</label>
              ))}
            </fieldset>
          )}
          {type === "pair" && [0, 1].map((i) => (
            <label key={i}>Sock {i + 1}
              <select required value={members[i]} onChange={(e) => setMembers(members.map((m, j) => (j === i ? e.target.value : m)))}>
                <option value="">Choose…</option>
                {socks.filter((s) => !s.pair).map((s) => <option key={s.id} value={s.displayCode}>{label(s)}</option>)}
              </select>
            </label>
          ))}
          {LOCATABLE.includes(type) && (
            <label>Located in <span className="faint">(optional)</span>
              <select value={locatedIn} onChange={(e) => setLocatedIn(e.target.value)}>
                <option value="">Nowhere in particular</option>
                {byType(objects, ...LOCATABLE).map((o) => <option key={o.id} value={o.displayCode}>{label(o)} ({o.type})</option>)}
              </select>
            </label>
          )}
          <button className="btn primary" type="submit">Register</button>
        </form>
      )}
      <section className="panel" aria-label="Registry">
        <h2>Registry <span className="faint">({objects.length})</span></h2>
        <label className="inline">Show
          <select value={filter} onChange={(e) => setFilter(e.target.value)}>
            <option value="">everything</option>
            {TYPES.map(([v, n]) => <option key={v} value={v}>{n}</option>)}
          </select>
        </label>
        {shown.length === 0 ? <p className="muted">Nothing registered yet. Start with the socks, then the places they travel through.</p> : (
          <table className="hh-table">
            <thead><tr><th>Code</th><th>Type</th><th>Name</th><th>Relations</th></tr></thead>
            <tbody>
              {shown.map((o) => (
                <tr key={o.id} className={o.retiredAt ? "faint" : ""}>
                  <td className="mono">{o.displayCode}</td>
                  <td>{o.type}</td>
                  <td>{o.name ?? ""}{o.retiredAt ? " (retired)" : ""}</td>
                  <td className="muted">
                    {[o.pair && `pair ${o.pair}`, o.groups.length > 0 && `group ${o.groups.join(", ")}`, o.locatedIn && `in ${o.locatedIn}`, o.members?.length && `members ${o.members.join(", ")}`].filter(Boolean).join(" · ")}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </div>
  );
}
