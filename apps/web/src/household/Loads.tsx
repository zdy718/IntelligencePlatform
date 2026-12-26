"use client";

import { useEffect, useState } from "react";
import type { LoadSummary, LoadView, CheckpointResult, CheckpointRow } from "./api";
import { byType, canWrite, label, lateText, nowLocalInput, toIso, useDesk, when } from "./desk";
import { CorrectCheckpoint } from "./Correct";

const STAGES = ["planned", "washing", "transferring", "drying", "folding"] as const;
const STAGE_LABEL: Record<string, string> = { planned: "intake", washing: "washing", transferring: "transferring", drying: "drying", folding: "folding", reconciled: "reconciled" };

export default function Loads() {
  const { api, tick, role } = useDesk();
  const [loads, setLoads] = useState<LoadSummary[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);

  useEffect(() => {
    api.get<LoadSummary[]>("/loads").then((l) => { setLoads(l); setSelected((s) => s ?? l[0]?.displayCode ?? null); }).catch(() => {});
  }, [api, tick]);

  return (
    <div className="hh-split">
      <aside className="panel">
        <h2>Loads</h2>
        {loads.length === 0 && <p className="muted">No loads yet.</p>}
        {loads.map((l) => (
          <button key={l.id} className="case-row" aria-current={!creating && selected === l.displayCode} onClick={() => { setCreating(false); setSelected(l.displayCode); }}>
            <span className="title mono">{l.displayCode}</span> <span className={`status ${l.stage === "reconciled" ? "closed" : "open"}`}>{STAGE_LABEL[l.stage]}</span>
            <div className="id">{when(l.openedAt)}</div>
          </button>
        ))}
        {canWrite(role) && <button className="btn small" onClick={() => setCreating(true)}>+ Open a load</button>}
      </aside>
      <section>{!creating && selected ? <LoadDetail code={selected} />
        : canWrite(role) ? <OpenLoad onOpened={(code) => { setCreating(false); setSelected(code); }} /> : <p className="muted">No loads to show.</p>}</section>
    </div>
  );
}

function OpenLoad({ onOpened }: { onOpened: (code: string) => void }) {
  const { objects, run } = useDesk();
  const [code, setCode] = useState("");
  const [socks, setSocks] = useState<string[]>([]);
  const [groups, setGroups] = useState<Record<string, number>>({});
  const [travelers, setTravelers] = useState<string[]>([]);
  const toggle = (list: string[], set: (l: string[]) => void, v: string) => set(list.includes(v) ? list.filter((x) => x !== v) : [...list, v]);

  async function open(e: React.FormEvent) {
    e.preventDefault();
    const r = await run<LoadView>("Open load " + code, "POST", "/loads", {
      displayCode: code, socks,
      groups: Object.entries(groups).filter(([, q]) => q > 0).map(([groupId, quantity]) => ({ groupId, quantity })),
      travelers,
    });
    if (r) onOpened(r.displayCode);
  }

  const sockList = byType(objects, "sock");
  return (
    <form className="panel" onSubmit={open} aria-label="Open a load">
      <h2>Open a load and record the expected manifest</h2>
      <label>Load code<input required value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} placeholder="L17" /></label>
      <fieldset><legend>Socks expected, by ID</legend>
        {sockList.length === 0 && <p className="muted">Register socks in the Inventory tab first.</p>}
        {sockList.length > 0 && <button type="button" className="btn small ghost" onClick={() => setSocks(socks.length === sockList.length ? [] : sockList.map((s) => s.displayCode))}>{socks.length === sockList.length ? "Clear" : "Select all"}</button>}
        <div className="hh-checks">
          {sockList.map((s) => <label key={s.id} className="inline"><input type="checkbox" checked={socks.includes(s.displayCode)} onChange={() => toggle(socks, setSocks, s.displayCode)} /> {label(s)}</label>)}
        </div>
      </fieldset>
      {byType(objects, "group").length > 0 && (
        <fieldset><legend>Interchangeable socks, by count</legend>
          {byType(objects, "group").map((g) => (
            <label key={g.id} className="inline">{label(g)} <input type="number" min={0} max={200} value={groups[g.displayCode] ?? 0} onChange={(e) => setGroups({ ...groups, [g.displayCode]: Number(e.target.value) })} className="hh-num" /></label>
          ))}
        </fieldset>
      )}
      <fieldset><legend>Also traveling (bedding, baskets)</legend>
        <div className="hh-checks">
          {byType(objects, "garment", "container").map((o) => <label key={o.id} className="inline"><input type="checkbox" checked={travelers.includes(o.displayCode)} onChange={() => toggle(travelers, setTravelers, o.displayCode)} /> {label(o)}</label>)}
        </div>
      </fieldset>
      <button className="btn primary" type="submit">Open load</button>
    </form>
  );
}

function ResultLine({ r }: { r: CheckpointResult }) {
  const cls = r.status === "short" ? "amber" : r.status === "partial" ? "blue" : "green";
  return <span className={cls}>{r.summary}</span>;
}

function LoadDetail({ code }: { code: string }) {
  const { api, tick, role } = useDesk();
  const [load, setLoad] = useState<LoadView | null>(null);
  const [correcting, setCorrecting] = useState<CheckpointRow | null>(null);
  useEffect(() => { api.get<LoadView>(`/loads/${code}`).then(setLoad).catch(() => setLoad(null)); }, [api, code, tick]);
  if (!load) return <p className="muted">Loading {code}…</p>;
  const ids = load.manifest.slots.filter((s) => s.subject).map((s) => s.subject!);
  const groupCounts = Object.entries(load.manifest.slots.filter((s) => s.group).reduce<Record<string, number>>((a, s) => ({ ...a, [s.group!]: (a[s.group!] ?? 0) + 1 }), {}));

  return (
    <div>
      <section className="panel">
        <h2><span className="mono">{load.displayCode}</span> <span className={`status ${load.stage === "reconciled" ? "closed" : "open"}`}>{STAGE_LABEL[load.stage]}</span> <span className="faint mono">v{load.version}</span></h2>
        <p className="muted">
          Expected {load.manifest.expected}: {ids.join(", ")}{groupCounts.map(([g, n]) => ` ${n} × ${g}`).join(",")}
          {load.manifest.travelers.length > 0 && <> · traveling with {load.manifest.travelers.map((t) => t.displayCode).join(", ")}</>}
          {load.skippedStages.length > 0 && <> · skipped: {load.skippedStages.join(", ")}</>}
        </p>
        <h3>Chain of custody</h3>
        <p className="faint">Counts appear in the order they happened. A count entered late is placed where it belongs and marked.</p>
        {load.checkpoints.length === 0 ? <p className="muted">No checkpoints yet. Count at intake first.</p> : (
          <ol className="hh-chain">
            {load.checkpoints.map((c) => (
              <li key={c.sequence} className={c.complete ? "" : "partial"}>
                <span className="mono">{c.label}</span>{c.revision > 1 && <span className="chip">rev {c.revision}</span>} <strong>{STAGE_LABEL[c.stage]}</strong> {c.location && <span className="chip">{c.location}</span>} <span className="faint">{when(c.occurredAt)} · {c.complete ? "complete" : "partial"} · {c.scope}</span>
                {c.evidence && <span className="ref"> {c.evidence}</span>}
                {c.late && <span className="chip amber">entered late</span>}
                {lateText(c.minutesLate) && <span className="faint"> · {lateText(c.minutesLate)}</span>}
                {canWrite(role) && <button className="btn small ghost" onClick={() => setCorrecting(c)} aria-label={`Correct ${c.label}`}>Correct…</button>}
                <div><ResultLine r={c.result} /></div>
              </li>
            ))}
          </ol>
        )}
        {load.history.length > 0 && (
          <details>
            <summary className="faint">{load.history.length} superseded revision{load.history.length === 1 ? "" : "s"} (kept, not erased)</summary>
            <ul>{load.history.map((c) => (
              <li key={`${c.sequence}.${c.revision}`} className="superseded">
                <span className="mono">{c.label}</span> <span className="chip">rev {c.revision}</span> {STAGE_LABEL[c.stage]} · {when(c.occurredAt)} · <ResultLine r={c.result} />
                {c.correction && <div className="faint">{c.correction.action === "retract" ? "Withdrawn" : "Restated"} {when(c.supersededAt)}: {c.correction.reason}</div>}
              </li>
            ))}</ul>
          </details>
        )}
        {load.cases.length > 0 && (
          <p>Cases: {load.cases.map((c) => <span key={c.id} className="chip">{c.number} · {c.status}{c.disposition ? ` (${c.disposition})` : ""}</span>)}</p>
        )}
      </section>
      {correcting && <CorrectCheckpoint load={load} cp={correcting} onDone={() => setCorrecting(null)} />}
      {canWrite(role) && <CheckpointForm load={load} />}
    </div>
  );
}

function CheckpointForm({ load }: { load: LoadView }) {
  const { objects, run } = useDesk();
  // Earlier stages stay available for counts that happened earlier and are entered late.
  const current = load.stage === "reconciled" ? STAGES.length : STAGES.indexOf(load.stage as typeof STAGES[number]);
  const allowed = [...STAGES.filter((s) => STAGES.indexOf(s) >= current), ...STAGES.filter((s) => STAGES.indexOf(s) < current)]
    .filter((s) => !load.skippedStages.includes(s));
  const [stage, setStage] = useState<string>(allowed[0] ?? "folding");
  const isLate = STAGES.indexOf(stage as typeof STAGES[number]) < current;
  const [scope, setScope] = useState("");
  const [complete, setComplete] = useState(true);
  const [location, setLocation] = useState("");
  const [at, setAt] = useState(nowLocalInput);
  const [seen, setSeen] = useState<string[]>([]);
  const [groupSeen, setGroupSeen] = useState<Record<string, number>>({});
  const [unknown, setUnknown] = useState(0);
  const [unknownDesc, setUnknownDesc] = useState("");
  const [unspecified, setUnspecified] = useState(0);
  const [skipped, setSkipped] = useState<string[]>([]);
  const [last, setLast] = useState<{ result: CheckpointResult; cases: Record<string, string[]> } | null>(null);

  useEffect(() => { if (!allowed.includes(stage as typeof allowed[number])) setStage(allowed[0] ?? "folding"); }, [load.stage]); // eslint-disable-line react-hooks/exhaustive-deps

  const ids = load.manifest.slots.filter((s) => s.subject).map((s) => s.subject!);
  const groups = [...new Set(load.manifest.slots.filter((s) => s.group).map((s) => s.group!))];
  const between = isLate || load.stage === "reconciled" ? [] : STAGES.filter((s) => STAGES.indexOf(s) > STAGES.indexOf(load.stage as typeof STAGES[number]) && STAGES.indexOf(s) < STAGES.indexOf(stage as typeof STAGES[number]));

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const observations: unknown[] = [
      ...seen.map((subjectId) => ({ subjectId })),
      ...Object.entries(groupSeen).filter(([, q]) => q > 0).map(([groupId, quantity]) => ({ groupId, quantity })),
      ...(unknown > 0 ? [{ kind: "unknown", quantity: unknown, description: unknownDesc || undefined }] : []),
      ...(unspecified > 0 ? [{ kind: "unspecified", quantity: unspecified }] : []),
    ];
    const r = await run<{ checkpoint: { result: CheckpointResult }; cases: Record<string, string[]> }>(
      `${STAGE_LABEL[stage]} checkpoint for ${load.displayCode}`, "POST", `/loads/${load.displayCode}/checkpoints`,
      { stage, scope, complete, locationId: location || undefined, occurredAt: toIso(at), skippedStages: skipped.filter((s) => between.includes(s as typeof between[number])), observations },
      load.version);
    if (r) { setLast({ result: r.checkpoint.result, cases: r.cases }); setSeen([]); setGroupSeen({}); setUnknown(0); setUnspecified(0); setScope(""); setAt(nowLocalInput()); }
  }

  return (
    <form className="panel" onSubmit={submit} aria-label="Record a checkpoint">
      <h2>{load.stage === "reconciled" ? "Enter a count that happened earlier" : "Record a checkpoint"}</h2>
      {(isLate || load.stage === "reconciled") && <p className="notice info">An earlier stage is a late entry: set <strong>When</strong> to the time it really happened. It will be placed there and attached to this load&apos;s cases; the latest count still decides them.</p>}
      {last && (
        <div className={`notice ${last.result.status === "short" ? "duplicate" : "found"}`}>
          <ResultLine r={last.result} />
          {last.cases.opened?.length > 0 && <> Case opened: {last.cases.opened.join(", ")}.</>}
          {last.cases.refined?.length > 0 && <> Refined to an individual: {last.cases.refined.join(", ")}.</>}
          {last.cases.closed?.length > 0 && <> Closed by this count: {last.cases.closed.join(", ")}.</>}
          {last.cases.unchanged?.length > 0 && <> Already under investigation: {last.cases.unchanged.join(", ")}.</>}
          {last.cases.annotated?.length > 0 && <> Attached as late evidence to: {last.cases.annotated.join(", ")}.</>}
        </div>
      )}
      <div className="grid-3">
        <label>Stage
          <select value={stage} onChange={(e) => setStage(e.target.value)}>{allowed.map((s) => <option key={s} value={s}>{STAGE_LABEL[s]}</option>)}</select>
        </label>
        <label>Where
          <select value={location} onChange={(e) => setLocation(e.target.value)}>
            <option value="">(not recorded)</option>
            {byType(objects, "appliance", "container", "place", "garment").map((o) => <option key={o.id} value={o.displayCode}>{label(o)}</option>)}
          </select>
        </label>
        <label>When<input type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} /></label>
      </div>
      {between.length > 0 && (
        <fieldset><legend>Stages this load did not go through</legend>
          {between.map((s) => <label key={s} className="inline"><input type="checkbox" checked={skipped.includes(s)} onChange={(e) => setSkipped(e.target.checked ? [...skipped, s] : skipped.filter((x) => x !== s))} /> {STAGE_LABEL[s]} skipped (line dried, hand washed…)</label>)}
        </fieldset>
      )}
      <label>Scope <span className="faint">(required, even for a partial count)</span><input required value={scope} onChange={(e) => setScope(e.target.value)} placeholder="everything on the folding surface" /></label>
      <label className="inline"><input type="checkbox" checked={complete} onChange={(e) => setComplete(e.target.checked)} /> Complete count: every item in scope was checked</label>
      {!complete && <p className="faint">A partial count proves a lower bound. It cannot prove anything is missing.</p>}

      {ids.length > 0 && (
        <fieldset><legend>Identified ({seen.length} of {ids.length})</legend>
          <button type="button" className="btn small ghost" onClick={() => setSeen(seen.length === ids.length ? [] : ids)}>{seen.length === ids.length ? "Clear" : "All present"}</button>
          <div className="hh-checks">
            {ids.map((s) => <label key={s} className="inline"><input type="checkbox" checked={seen.includes(s)} onChange={() => setSeen(seen.includes(s) ? seen.filter((x) => x !== s) : [...seen, s])} /> <span className="mono">{s}</span></label>)}
          </div>
        </fieldset>
      )}
      {groups.length > 0 && (
        <fieldset><legend>Counted without telling them apart</legend>
          {groups.map((g) => <label key={g} className="inline"><span className="mono">{g}</span> <input className="hh-num" type="number" min={0} max={200} value={groupSeen[g] ?? 0} onChange={(e) => setGroupSeen({ ...groupSeen, [g]: Number(e.target.value) })} /></label>)}
        </fieldset>
      )}
      <fieldset><legend>Anything else</legend>
        <label className="inline">Socks that match nothing registered <input className="hh-num" type="number" min={0} max={200} value={unknown} onChange={(e) => setUnknown(Number(e.target.value))} /></label>
        {unknown > 0 && <label className="inline">Description <input value={unknownDesc} onChange={(e) => setUnknownDesc(e.target.value)} placeholder="red ankle sock" /></label>}
        <label className="inline">Socks counted without checking identity <input className="hh-num" type="number" min={0} max={200} value={unspecified} onChange={(e) => setUnspecified(Number(e.target.value))} /></label>
      </fieldset>
      <button className="btn primary" type="submit">Record {STAGE_LABEL[stage]} checkpoint</button>
    </form>
  );
}
