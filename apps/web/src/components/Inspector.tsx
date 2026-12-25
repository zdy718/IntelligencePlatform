"use client";
import { useCtx, Ref, Refs, WithRefs } from "./ctx";
import { Figure, SockPortrait } from "./Figure";
import { fmtTime, clock } from "@/core/time";
import { visibility } from "@/core/knowledge";
import { buildBriefing } from "@/core/report";
import { roomOf } from "@/core/reducer";

export function Inspector() {
  const ctx = useCtx();
  const { s, st, selected, evidence, cursor, retro, select } = ctx;
  if (!selected) return <CaseSummary />;

  const ev = evidence.find((e) => e.id === selected);
  if (ev) {
    const vis = visibility(ev, cursor, s.date);
    if (vis !== "known" && !retro) {
      return (
        <div>
          <h3>{ev.id}</h3>
          <p className="amber">
            {vis === "late"
              ? `This record describes something at or before ${clock(cursor)} but the Bureau did not learn of it until ${fmtTime(ev.recorded, s.date)}.`
              : `This record lies in the future relative to ${clock(cursor)}.`}{" "}
            It is hidden in historical knowledge mode.
          </p>
          <button className="btn small" onClick={() => ctx.setRetro(true)}>Show retrospectively</button>
        </div>
      );
    }
    const dependents = [...st.reports.map((r) => r.report), buildBriefing(s, st, retro ? Infinity : cursor)]
      .flatMap((r) => r.paragraphs.flat().filter((x) => x.refs.some((ref) => ref === ev.id || (ref.includes("–") && inRange(ref, ev.id)))).map((x) => ({ text: x.text, where: r.revision ? `Revision ${r.revision}` : "Preliminary briefing" })));
    return (
      <div>
        <h3>Evidence {ev.id}</h3>
        <div style={{ fontWeight: 600, marginBottom: 4 }}>{ev.title}</div>
        <div className="clocks" style={{ marginBottom: 8 }}>
          Occurred {fmtTime(ev.occurred, s.date)} · Recorded {fmtTime(ev.recorded, s.date)}
        </div>
        <Figure kind={ev.figure} objects={s.objects} />
        <dl style={{ margin: "0.75rem 0" }}>
          <dt className="muted">Establishes</dt>
          <dd style={{ margin: "0 0 0.5rem" }}>{ev.establishes}.</dd>
          <dt className="muted">Detail</dt>
          <dd style={{ margin: "0 0 0.5rem" }}><WithRefs text={ev.detail} /></dd>
          <dt className="muted">Source</dt>
          <dd style={{ margin: "0 0 0.5rem" }}>{ev.source} · {ev.type}</dd>
          <dt className="muted">Concerns</dt>
          <dd style={{ margin: 0, display: "flex", flexWrap: "wrap", gap: 4 }}>
            {ev.subjects.map((x) => <button key={x} className="btn small mono" onClick={() => select(x)}>{x}</button>)}
          </dd>
        </dl>
        {dependents.length > 0 && (
          <>
            <h3>Claims that depend on {ev.id}</h3>
            <ul style={{ paddingLeft: "1.1rem", margin: 0 }}>
              {dependents.map((d, i) => <li key={i}><span className="faint">{d.where}:</span> {d.text}</li>)}
            </ul>
          </>
        )}
      </div>
    );
  }

  const insp = st.inspections.find((i) => i.eventId === selected);
  if (insp) {
    const target = s.search.targets.find((t) => t.id === insp.targetId)!;
    const method = target.methods.find((m) => m.id === insp.methodId)!;
    return (
      <div>
        <h3>Inspection {insp.eventId}</h3>
        <p><strong>{target.label}</strong> · {method.label}</p>
        <p className="clocks">Completed {clock(insp.at)} · {insp.walk}s walking + {insp.seconds}s searching · coverage <code>{insp.coverage}</code> · model <code>{insp.model}</code></p>
        <p>Outcome: <strong className={insp.outcome === "candidate" ? "green" : "amber"}>{insp.outcome === "candidate" ? "candidate found" : "not found"}</strong></p>
        {insp.prior && insp.posterior && <WeightsTable prior={insp.prior} posterior={insp.posterior} />}
      </div>
    );
  }

  const target = s.search.targets.find((t) => t.id === selected);
  if (target) return <TargetCard id={target.id} />;

  const obj = s.objects.find((o) => o.id === selected);
  const place = s.places.find((p) => p.id === selected);
  if (!obj && !place) return <CaseSummary />;
  const id = (obj ?? place)!.id;
  const edges = [...s.graph.edges, ...dynamicEdges(ctx)].filter((e) => (e.from === id || e.to === id) && (retro || e.evidence.every(ctx.isKnown)));
  const hist = s.applianceHistory[id];
  const linkedTargets = s.search.targets.filter((t) => t.objectId === id);
  const chain: string[] = [];
  let cur: string | undefined = st.locations[id] ?? place?.parent ?? undefined;
  while (cur && chain.length < 6) {
    chain.push(cur);
    const here: string = cur;
    const p = s.places.find((x) => x.id === here);
    cur = p ? p.parent ?? undefined : st.locations[here];
  }

  return (
    <div>
      <h3>{obj ? obj.type : place!.kind} {id}</h3>
      <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
        {obj?.type === "sock" && <SockPortrait obj={obj} size={64} />}
        <div>
          <div style={{ fontWeight: 600 }}>{obj?.label ?? place?.label}</div>
          {obj?.features?.length ? <div className="muted">{obj.features.join("; ")}</div> : null}
          {obj?.concealment && <div className="muted">Concealment: {obj.concealment.join(", ")}</div>}
          {obj?.rule && <div className="muted">Rule: {obj.rule}</div>}
        </div>
      </div>
      {chain.length > 0 && (
        <p className="mono" style={{ fontSize: "0.82rem", marginTop: 8 }}>
          Located in {chain.map((c, i) => <span key={c}>{i > 0 && " ⊂ "}<button className="ref" onClick={() => select(c)}>{s.places.find((p) => p.id === c)?.label ?? c}</button></span>)}
          {id === "D03" && <> · <Ref id="E06" /></>}
        </p>
      )}
      {id === "D03" && ctx.isKnown("E04") && (
        <div className="panel" style={{ padding: "0.6rem" }}>
          <div className="muted" style={{ fontSize: "0.8rem" }}>Unloading image <Ref id="E04" /></div>
          <Figure kind="unloading-photo" />
        </div>
      )}
      {linkedTargets.map((t) => <TargetCard key={t.id} id={t.id} compact />)}
      {hist && <ApplianceHistoryPanel id={id} />}
      {obj && ["load", "garment", "container", "appliance", "sock", "group", "pair"].includes(obj.type) && (
        <button className="btn small" style={{ margin: "0.5rem 0" }} onClick={() => ctx.dispatch({ type: "expand", nodeId: id })} disabled={st.expanded.includes(id)}>
          {st.expanded.includes(id) ? "Expanded in graph" : "Expand one hop in graph"}
        </button>
      )}
      <h3 style={{ marginTop: "0.75rem" }}>Relationships</h3>
      {edges.length === 0 && <p className="faint">None known at this time.</p>}
      <ul style={{ listStyle: "none", padding: 0, margin: 0, fontSize: "0.88rem" }}>
        {edges.map((e) => (
          <li key={e.id} style={{ marginBottom: 4 }}>
            <button className="ref" onClick={() => select(e.from)}>{e.from}</button>{" "}
            <span className="mono faint">{e.predicate}</span>{" "}
            <button className="ref" onClick={() => select(e.to)}>{e.to}</button>
            {e.note && <span className="muted"> ({e.note})</span>}
            <Refs ids={e.evidence} />
          </li>
        ))}
      </ul>
    </div>
  );
}

function inRange(range: string, id: string): boolean {
  const [a, b] = range.split("–");
  const n = (x: string) => Number(x.replace(/\D/g, ""));
  return id[0] === a[0] && n(id) >= n(a) && n(id) <= n(b);
}

export function dynamicEdges(ctx: ReturnType<typeof useCtx>) {
  const { s, h, st } = ctx;
  const out: { id: string; from: string; predicate: string; to: string; evidence: string[]; validFrom: string; note?: string }[] = [];
  const disc = st.discovered.find((e) => e.id === h.discovery.id);
  if (disc) out.push({ id: "dyn1", from: s.subject.id, predicate: "OBSERVED_IN", to: h.recoveredFrom, evidence: [disc.id], validFrom: disc.occurred, note: st.candidate?.status === "rejected" ? "match rejected" : "candidate" });
  const conf = st.discovered.find((e) => e.id === h.confirmation.id);
  if (conf && st.status === "closed") out.push({ id: "dyn2", from: s.subject.id, predicate: "RECOVERED_FROM", to: h.recoveredFrom, evidence: [conf.id], validFrom: conf.occurred });
  return out;
}

function CaseSummary() {
  const { s, st, select } = useCtx();
  const subj = s.objects.find((o) => o.id === s.subject.id);
  return (
    <div>
      <h3>Case {s.caseId}</h3>
      <div className="panel">
        <div className="muted" style={{ fontSize: "0.8rem" }}>Individual identity</div>
        <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
          {subj?.type === "sock" && <SockPortrait obj={subj} size={56} />}
          <strong className={s.subject.kind === "group" ? "amber" : undefined}>{s.subject.identityPanel}</strong>
        </div>
      </div>
      <p className="muted">Select any ID, edge, room or timeline mark to see what supports it.</p>
      <p className="mono" style={{ fontSize: "0.82rem" }}>
        version {st.version} · {st.inspections.length} inspections · location {roomOf(s, st.locations, st.position)}
      </p>
      {st.intakeQueue.length > 0 && (
        <>
          <h3>Intake queue</h3>
          <ul style={{ paddingLeft: "1rem" }}>
            {st.intakeQueue.map((i) => <li key={i.id}>{i.label} <span className="faint">({i.source})</span></li>)}
          </ul>
        </>
      )}
      <button className="btn small" onClick={() => select(s.subject.id)}>Inspect subject {s.subject.id}</button>
    </div>
  );
}

export function ApplianceHistoryPanel({ id }: { id: string }) {
  const { s, st, dispatch } = useCtx();
  const h = s.applianceHistory[id];
  const state = st.history[id];
  return (
    <div className="panel" style={{ padding: "0.7rem" }}>
      <div className="muted" style={{ fontSize: "0.8rem" }}>Incident history · {id}</div>
      {!state && <button className="btn small" onClick={() => dispatch({ type: "open_history", applianceId: id })}>Open history</button>}
      {state && (
        <>
          <p style={{ margin: "0.3rem 0" }}>
            <strong className={state === "expanded" ? undefined : "red"}>{h.priorLosses} prior losses</strong> in {h.loads} loads.
          </p>
          {state === "opened" && (
            <button className="btn small" onClick={() => dispatch({ type: "expand_comparison", applianceId: id })}>Expand comparison</button>
          )}
          {state === "expanded" && (
            <>
              <table className="data" style={{ margin: "0.4rem 0" }}>
                <tbody>
                  <tr><td>Loads using {id}</td><td className="num">{h.loadsUsingAppliance} / {h.loads}</td></tr>
                  <tr><td>Loads without {id}</td><td className="num">{h.loads - h.loadsUsingAppliance}</td></tr>
                  <tr><td>Alternative appliances observed</td><td className="num">{h.alternativeAppliances}</td></tr>
                </tbody>
              </table>
              <p className="amber" style={{ margin: 0 }}>
                Comparison withdrawn for lack of a control group. The {id === "Y01" ? "dryer" : "appliance"} was present on all {h.loads} occasions. So was the floor.
              </p>
            </>
          )}
        </>
      )}
    </div>
  );
}

export function WeightsTable({ prior, posterior }: { prior: Record<string, number>; posterior: Record<string, number> }) {
  const { s } = useCtx();
  const label = (id: string) => s.search.targets.find((t) => t.id === id)?.label ?? s.search.elsewhere.label;
  const pct = (v: number) => `${(Math.round(v * 10000) / 100).toString()}%`;
  return (
    <table className="data">
      <thead><tr><th>Target</th><th className="num">Before</th><th className="num">After</th></tr></thead>
      <tbody>
        {Object.keys(prior).map((k) => (
          <tr key={k}><td>{label(k)}</td><td className="num">{pct(prior[k])}</td><td className="num">{pct(posterior[k])}</td></tr>
        ))}
      </tbody>
    </table>
  );
}

export function TargetCard({ id, compact = false }: { id: string; compact?: boolean }) {
  const { s, st, dispatch } = useCtx();
  const t = s.search.targets.find((x) => x.id === id)!;
  const done = new Set(st.inspections.map((i) => `${i.targetId}|${i.methodId}`));
  const blocked = st.status === "closed" || st.status === "candidate_found";
  return (
    <div className="panel" style={{ padding: "0.7rem" }}>
      <div className="muted" style={{ fontSize: "0.8rem" }}>Search target</div>
      <strong>{t.label}</strong>
      {s.search.kind === "probabilistic" && <span className="mono amber"> {(st.weights[t.id] * 100).toFixed(1)}%</span>}
      {!compact && <ul style={{ paddingLeft: "1rem", margin: "0.3rem 0" }}>{t.reasons.map((r) => <li key={r}><WithRefs text={r} /></li>)}</ul>}
      <div className="methods">
        {t.methods.map((m) => (
          <button key={m.id} className="btn small primary" disabled={blocked} onClick={() => dispatch({ type: "inspect", targetId: t.id, methodId: m.id })} title={m.instruction}>
            {done.has(`${t.id}|${m.id}`) ? "↻ " : ""}{m.label}
          </button>
        ))}
      </div>
      <p className="muted" style={{ fontSize: "0.82rem", margin: "0.4rem 0 0" }}>{t.methods[0].instruction}</p>
    </div>
  );
}
