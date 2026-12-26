"use client";

import { useEffect, useMemo, useState } from "react";
import { cutQuery, type Cut, type ReplayState, type Timeline } from "./api";
import { lateText, useDesk, when } from "./desk";

/**
 * The time control shared by every case view: a slider over the moments the case knows
 * about, on the occurrence clock, with a separate retrospective switch for the record clock.
 */
export function CutBar({ number, cut, onCut }: { number: string; cut: Cut; onCut: (c: Cut) => void }) {
  const { api, tick } = useDesk();
  const [timeline, setTimeline] = useState<Timeline | null>(null);
  useEffect(() => { api.get<Timeline>(`/cases/${number}/timeline`).then(setTimeline).catch(() => setTimeline(null)); }, [api, number, tick]);

  const instants = timeline?.instants ?? [];
  const index = cut.at ? Math.max(0, instants.findIndex((t) => t >= cut.at!)) : instants.length;
  const set = (i: number) => onCut(i >= instants.length ? { retro: cut.retro } : { at: instants[i], retro: cut.retro });
  const moment = cut.at ? timeline?.moments.filter((m) => m.occurredAt === cut.at || m.recordedAt === cut.at) ?? [] : [];

  return (
    <div className={`cutbar ${cut.at ? "past" : ""}`} role="group" aria-label="Replay time">
      <span className="mono">{cut.at ? (cut.retro ? "RETROSPECTIVE" : "AS KNOWN AT") : "NOW"}</span>
      <button className="btn small ghost" onClick={() => set(Math.max(0, index - 1))} disabled={instants.length === 0 || index === 0} aria-label="Earlier moment">◀</button>
      <input type="range" min={0} max={instants.length} value={index} onChange={(e) => set(Number(e.target.value))}
        aria-label="Moment" aria-valuetext={cut.at ? when(cut.at) : "now"} disabled={instants.length === 0} />
      <button className="btn small ghost" onClick={() => set(index + 1)} disabled={index >= instants.length} aria-label="Later moment">▶</button>
      <strong className="mono">{cut.at ? when(cut.at) : "now"}</strong>
      {moment.length > 0 && <span className="faint">{moment.map((m) => m.label).join(" · ")}</span>}
      <label className="inline"><input type="checkbox" checked={cut.retro} disabled={!cut.at} onChange={(e) => onCut({ ...cut, retro: e.target.checked })} /> Retrospective (reveal records entered later)</label>
      {cut.at && <button className="btn small" onClick={() => onCut({ retro: false })}>Back to now</button>}
    </div>
  );
}

export function ReplayView({ number, cut, onCut }: { number: string; cut: Cut; onCut: (c: Cut) => void }) {
  const { api, tick } = useDesk();
  const [timeline, setTimeline] = useState<Timeline | null>(null);
  const [a, setA] = useState<string>("");
  const [b, setB] = useState<string>("");
  const [left, setLeft] = useState<ReplayState | null>(null);
  const [right, setRight] = useState<ReplayState | null>(null);
  const [single, setSingle] = useState<ReplayState | null>(null);

  useEffect(() => { api.get<Timeline>(`/cases/${number}/timeline`).then(setTimeline).catch(() => setTimeline(null)); }, [api, number, tick]);
  useEffect(() => { api.get<ReplayState>(`/cases/${number}/replay${cutQuery(cut)}`).then(setSingle).catch(() => setSingle(null)); }, [api, number, cut, tick]);

  // A late record is the natural "before and after": suggest the moment just before it was entered.
  // Late means out of order: entered after a record of something that happened later.
  const lateMoments = useMemo(() => {
    const facts = (timeline?.moments ?? []).filter((m) => m.kind !== "case");
    return facts.filter((m) => facts.some((o) => o.recordedAt < m.recordedAt && o.occurredAt > m.occurredAt))
      .sort((x, y) => x.recordedAt.localeCompare(y.recordedAt));
  }, [timeline]);
  useEffect(() => {
    if (!timeline || a) return;
    const late = lateMoments[lateMoments.length - 1];
    const before = late ? timeline.instants.filter((t) => t < late.recordedAt).pop() : timeline.instants[Math.max(0, timeline.instants.length - 2)];
    if (before) setA(before);
  }, [timeline, lateMoments, a]);

  useEffect(() => {
    if (!a) return;
    api.get<ReplayState>(`/cases/${number}/replay?at=${encodeURIComponent(a)}`).then(setLeft).catch(() => setLeft(null));
    api.get<ReplayState>(`/cases/${number}/replay${b ? `?at=${encodeURIComponent(b)}` : ""}`).then(setRight).catch(() => setRight(null));
  }, [api, number, a, b, tick]);

  const instants = timeline?.instants ?? [];
  return (
    <div>
      {single && <ReplayPanel state={single} heading={cut.at ? `The case at ${when(cut.at)}` : "The case now"} />}

      <section className="panel">
        <h3>Compare two moments</h3>
        <p className="faint">Each side shows what the Bureau knew at that moment. Records entered later stay hidden on the earlier side.</p>
        {lateMoments.length > 0 && (
          <p className="muted">Late records in this case: {lateMoments.map((m) => <span key={`${m.kind}:${m.eventId}:${m.label}`} className="chip amber">{m.label}: happened {when(m.occurredAt)}, entered {when(m.recordedAt)}</span>)}</p>
        )}
        <div className="grid-2">
          <label>Before
            <select value={a} onChange={(e) => setA(e.target.value)}>
              {instants.map((t) => <option key={t} value={t}>{when(t)}{labelFor(timeline, t)}</option>)}
            </select>
          </label>
          <label>After
            <select value={b} onChange={(e) => setB(e.target.value)}>
              <option value="">Now (everything known)</option>
              {instants.map((t) => <option key={t} value={t}>{when(t)}{labelFor(timeline, t)}</option>)}
            </select>
          </label>
        </div>
        {left && right && <Differences left={left} right={right} />}
        <div className="grid-2 compare">
          {left && <ReplayPanel state={left} heading={`Before · ${when(a)}`} compact onFocus={() => onCut({ at: a, retro: false })} />}
          {right && <ReplayPanel state={right} heading={b ? `After · ${when(b)}` : "After · now"} compact onFocus={() => onCut(b ? { at: b, retro: false } : { retro: false })} />}
        </div>
      </section>
    </div>
  );
}

function labelFor(t: Timeline | null, instant: string) {
  const entered = t?.moments.filter((m) => m.recordedAt === instant) ?? [];
  return entered.length ? ` — ${entered.map((m) => m.label).join(", ")} entered` : "";
}

function Differences({ left, right }: { left: ReplayState; right: ReplayState }) {
  const lines: string[] = [];
  if (left.evidenceStops?.summary !== right.evidenceStops?.summary)
    lines.push(`Where the evidence stops: "${left.evidenceStops?.summary ?? "—"}" became "${right.evidenceStops?.summary ?? "—"}"`);
  if (left.case?.status !== right.case?.status) lines.push(`Status: ${left.case?.status ?? "not open"} → ${right.case?.status ?? "not open"}`);
  const top = (s: ReplayState) => (s.recommendations?.targets ?? []).filter((t) => t.target).map((t) => t.target!.code);
  const [lt, rt] = [top(left), top(right)];
  const gone = lt.filter((x) => !rt.includes(x));
  const added = rt.filter((x) => !lt.includes(x));
  if (gone.length) lines.push(`No longer suggested: ${gone.join(", ")}`);
  if (added.length) lines.push(`Newly suggested: ${added.join(", ")}`);
  if (lt.join() !== rt.join() && !gone.length && !added.length) lines.push(`Search order changed: ${lt.join(" › ")} became ${rt.join(" › ")}`);
  const cps = (s: ReplayState) => s.checkpoints.filter((c) => !c.future).map((c) => `${c.label}r${c.revision}`);
  const newCps = cps(right).filter((x) => !cps(left).includes(x));
  if (newCps.length) lines.push(`Counts known only on the right: ${newCps.map((x) => x.replace(/r1$/, "").replace(/r(\d+)$/, " revision $1")).join(", ")}`);
  if (!lines.length) return <p className="muted">No difference in the case picture between these moments.</p>;
  return <ul className="diff">{lines.map((l, i) => <li key={i}>{l}</li>)}</ul>;
}

export function ReplayPanel({ state, heading, compact, onFocus }: { state: ReplayState; heading: string; compact?: boolean; onFocus?: () => void }) {
  const c = state.case;
  return (
    <section className={`panel replay ${state.mode}`} aria-label={heading}>
      <p className="mono muted">
        {heading} {state.mode !== "current" && <span className="chip amber">REPLAY</span>}{" "}
        {c && <><span className={`status ${c.status}`}>{c.status.replace("_", " ")}</span> <span className="faint">v{c.version} · {c.lastChange}</span></>}
        {onFocus && <> <button className="btn small ghost" onClick={onFocus}>View at this moment</button></>}
      </p>
      <p className="faint">{state.notice}</p>
      {!c ? null : (
        <>
          {state.discrepancy && <p className="discrepancy">{state.discrepancy}</p>}
          {state.evidenceStops && <p><strong>{state.evidenceStops.summary}</strong></p>}
          <ol className="hh-chain">
            {state.checkpoints.map((cp) => (
              <li key={`${cp.sequence}.${cp.revision}`} className={`${cp.complete ? "" : "partial"} ${cp.future ? "future" : ""}`}>
                <span className="mono">{cp.label}</span>{cp.revision > 1 && <span className="chip">rev {cp.revision}</span>} {cp.stage === "planned" ? "intake" : cp.stage}{" "}
                {cp.location && <span className="chip">{cp.location.code}</span>} <span className="faint">{when(cp.occurredAt)}</span>
                {cp.seenSubject && <span className="chip green">saw {c.subject.code}</span>}
                {cp.shortOfSubject && <span className="chip amber">short</span>}
                {cp.learnedLater && <span className="chip blue" title={`Entered ${when(cp.recordedAt)}`}>learned later</span>}
                {!compact && lateText(cp.minutesLate) && <span className="faint"> · {lateText(cp.minutesLate)}</span>}
                {cp.future && <span className="faint"> · had not happened yet</span>}
              </li>
            ))}
          </ol>
          {state.inspections.length > 0 && (
            <p className="muted">Searches: {state.inspections.map((i) => <span key={i.id} className={`chip ${i.outcome === "not_found" ? "" : "green"}`}>{i.target.code} · {i.outcome.replace("_", " ")}{i.learnedLater ? " · learned later" : ""}</span>)}</p>
          )}
          {state.recommendations && c.status !== "closed" && (
            <>
              <p className="faint">Where to look, as suggested then ({state.recommendations.model}):</p>
              <ol className="mini-ranked">
                {state.recommendations.targets.slice(0, compact ? 5 : 8).map((t) => (
                  <li key={t.rank} className={t.alreadySearchedWith.length ? "done" : ""}>{t.label} <span className="faint">{t.rule.replace(/([A-Z])/g, " $1").trim().toLowerCase()}</span></li>
                ))}
              </ol>
            </>
          )}
        </>
      )}
      {state.hiddenCount > 0 && <p className="hidden-note">{state.hiddenCount} later record{state.hiddenCount === 1 ? "" : "s"} hidden ({[...new Set(state.hiddenKinds)].join(", ")}).</p>}
    </section>
  );
}
