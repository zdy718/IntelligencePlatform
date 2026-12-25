"use client";
import { useCallback, useEffect, useMemo, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { CASES, CASE_IDS } from "@/core/scenarios";
import { allEvidence, replay, type Action, type CaseState } from "@/core/reducer";
import { knownEvidence, visibility } from "@/core/knowledge";
import { reconcile } from "@/core/reconcile";
import { clock, parseUrlTime, toSec, urlTime } from "@/core/time";
import { CtxProvider, VIEWS, type Ctx, type View } from "./ctx";
import { Timeline } from "./Timeline";
import { Inspector } from "./Inspector";
import { Overview } from "./views/Overview";
import { Registry, Ledger } from "./views/Ledger";
import { GraphView } from "./views/Graph";
import { FloorPlan } from "./views/FloorPlan";
import { EvidenceDesk } from "./views/Evidence";
import { Briefing } from "./views/Briefing";
import { ReviewBoard, Laboratory } from "./views/Review";

const KEY = (c: string) => `sip:actions:${c}`;
const OPENED = (c: string) => `sip:opened:${c}`;

function loadLog(caseId: string): Action[] {
  try {
    return JSON.parse(sessionStorage.getItem(KEY(caseId)) ?? "[]");
  } catch {
    return [];
  }
}

export default function Workstation() {
  const params = useSearchParams();
  const router = useRouter();
  const caseId = CASE_IDS.includes(params.get("case") ?? "") ? params.get("case")! : "C0042";
  const { scenario: s, hidden: h } = CASES[caseId];

  const [logs, setLogs] = useState<Record<string, Action[]>>({});
  const [loaded, setLoaded] = useState(false);
  const [now, setNow] = useState(() => Date.now());
  const [sheetOpen, setSheetOpen] = useState(false);
  const [exported, setExported] = useState(false);
  const [mobile, setMobile] = useState(false);

  useEffect(() => {
    setLogs(Object.fromEntries(CASE_IDS.map((c) => [c, loadLog(c)])));
    setMobile(window.matchMedia("(max-width: 900px)").matches);
    setLoaded(true);
  }, []);
  useEffect(() => {
    if (!sessionStorage.getItem(OPENED(caseId))) sessionStorage.setItem(OPENED(caseId), String(Date.now()));
    const id = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(id);
  }, [caseId]);

  const states = useMemo(() => {
    const out: Record<string, CaseState> = {};
    for (const c of CASE_IDS) out[c] = replay(CASES[c].scenario, CASES[c].hidden, logs[c] ?? []);
    return out;
  }, [logs]);
  const st = states[caseId];
  const actions = logs[caseId] ?? [];

  const setParams = useCallback(
    (updates: Record<string, string | null>) => {
      const q = new URLSearchParams(params.toString());
      for (const [k, v] of Object.entries(updates)) (v === null ? q.delete(k) : q.set(k, v));
      router.replace(`/workstation/?${q.toString()}`, { scroll: false });
    },
    [params, router],
  );

  const persist = (c: string, log: Action[]) => {
    sessionStorage.setItem(KEY(c), JSON.stringify(log));
    setLogs((prev) => ({ ...prev, [c]: log }));
  };

  const dispatch = (a: Action) => {
    persist(caseId, [...actions, a]);
    setExported(false);
  };

  const urlT = parseUrlTime(params.get("t"));
  const live = urlT === null;
  const cursor = urlT ?? st.clock;
  const retro = params.get("retro") === "1";
  const evidence = allEvidence(s, st);
  const known = knownEvidence(evidence, cursor, s.date, retro);
  const view = (VIEWS.some((v) => v.id === params.get("view")) ? params.get("view") : mobile ? "search" : "overview") as View;
  const selected = params.get("obj");
  useEffect(() => {
    document.getElementById("main")?.scrollTo({ top: 0 });
  }, [view, caseId]);
  const opened = loaded ? Number(sessionStorage.getItem(OPENED(caseId)) ?? now) : now;

  const ctx: Ctx = {
    s, h, st, actions, dispatch, cursor, live, retro, evidence, known,
    isKnown: (id) => {
      const e = evidence.find((x) => x.id === id);
      return !e || retro || visibility(e, cursor, s.date) === "known";
    },
    selected,
    select: (id) => {
      setParams({ obj: id });
      if (id) setSheetOpen(true);
    },
    view,
    setView: (v) => setParams({ view: v }),
    setTime: (sec) => setParams({ t: sec === null ? null : urlTime(sec) }),
    setRetro: (b) => setParams({ retro: b ? "1" : null }),
    elapsedMs: Math.max(0, now - opened),
    reset: () => {
      persist(caseId, []);
      sessionStorage.setItem(OPENED(caseId), String(Date.now()));
      setParams({ t: null, obj: null, retro: null });
    },
    replayFromFirstDecision: () => {
      const idx = st.firstDecisionIndex ?? actions.length;
      persist(caseId, actions.slice(0, idx));
      setParams({ t: null, view: "search" });
    },
    exportCase: () => {
      const body = JSON.stringify({ caseId, scenario: s.operation, version: st.version, actions, events: st.log, reports: st.reports }, null, 2);
      const url = URL.createObjectURL(new Blob([body], { type: "application/json" }));
      const a = document.createElement("a");
      a.href = url;
      a.download = `${caseId}-record.json`;
      a.click();
      URL.revokeObjectURL(url);
      setExported(true);
    },
    exported,
  };

  const viewEl = {
    overview: <Overview />, registry: <Registry />, ledger: <Ledger />, graph: <GraphView />, search: <FloorPlan />,
    evidence: <EvidenceDesk />, briefing: <Briefing />, review: <ReviewBoard />, lab: <Laboratory />,
  }[view];

  return (
    <CtxProvider value={ctx}>
      <div className="shell">
        <header className="topbar">
          <a href="/" className="seal" style={{ textDecoration: "none" }}>Bureau of Textile Recovery</a>
          <strong>{s.operation}</strong>
          <span className={`status ${st.status}`}>{st.status.replace("_", " ")}</span>
          <span className="spacer" />
          <span className="mono muted" title="Investigation clock">{live ? "now" : "replay"} {clock(cursor)}</span>
          {!live && <button className="btn small" onClick={() => ctx.setTime(null)}>Return to now</button>}
          <label className="muted" style={{ display: "flex", gap: 6, alignItems: "center" }}>
            <input type="checkbox" checked={retro} onChange={(e) => ctx.setRetro(e.target.checked)} />
            Retrospective
          </label>
          <button className="btn small warn" onClick={ctx.reset} title="Erase this session's actions for this case">Reset case</button>
        </header>

        <CaseList states={states} current={caseId} onOpen={(c) => router.replace(`/workstation/?case=${c}`, { scroll: false })} />

        <main className="main" id="main">
          <nav className="tabs no-print" role="tablist" aria-label="Workstation views">
            {VIEWS.map((v) => (
              <button key={v.id} role="tab" className="tab" aria-selected={view === v.id} onClick={() => ctx.setView(v.id)} title={v.question}>
                {v.label}
              </button>
            ))}
          </nav>
          {st.notice && (
            <div className={`notice ${st.notice.kind}`} role="status" aria-live="polite">
              {st.notice.text}
              {st.notice.refs?.length ? <span className="muted"> · </span> : null}
              {st.notice.refs?.map((r) => (
                <button key={r} className="ref" onClick={() => ctx.select(r)}>{r}</button>
              ))}
            </div>
          )}
          {viewEl}
        </main>

        <aside className={`inspector${sheetOpen ? " open" : ""}`} aria-label="Evidence inspector">
          <button className="sheet-toggle" onClick={() => setSheetOpen((o) => !o)} aria-expanded={sheetOpen}>
            {sheetOpen ? "▾ close evidence" : "▴ evidence inspector"}
          </button>
          <Inspector />
        </aside>

        <section className="timeline" aria-label="Timeline">
          <Timeline />
        </section>
      </div>
    </CtxProvider>
  );
}

type SortKey = "age" | "missing" | "activity";

function CaseList({ states, current, onOpen }: { states: Record<string, CaseState>; current: string; onOpen: (c: string) => void }) {
  const [sort, setSort] = useState<SortKey>("age");
  const rows = CASE_IDS.map((c) => {
    const { scenario } = CASES[c];
    const st = states[c];
    const last = scenario.checkpoints.filter((cp) => cp.complete).at(-1)!;
    const r = reconcile(scenario.manifest, last);
    return {
      id: c,
      title: scenario.operation,
      st,
      missing: st.status === "closed" ? 0 : r.shortage,
      opened: toSec(scenario.openedAt, "2026-12-20"),
      activity: st.log.length ? toSec(st.log.at(-1)!.occurredAt, "2026-12-20") : toSec(scenario.openedAt, "2026-12-20"),
    };
  }).sort((a, b) => (sort === "age" ? a.opened - b.opened : sort === "missing" ? b.missing - a.missing : b.activity - a.activity));
  const allClosed = rows.every((r) => r.st.status === "closed");

  return (
    <nav className="cases" aria-label="Watch desk">
      <h3>Watch desk</h3>
      <label className="sorter muted" style={{ display: "block", fontSize: "0.8rem", marginBottom: 8 }}>
        Sort by{" "}
        <select value={sort} onChange={(e) => setSort(e.target.value as SortKey)} style={{ background: "var(--panel-2)", color: "var(--text)", border: "1px solid var(--line)" }}>
          <option value="age">age</option>
          <option value="missing">missing count</option>
          <option value="activity">last activity</option>
        </select>
      </label>
      {allClosed && <p className="green" style={{ fontSize: "0.85rem" }}>All known feet are provisionally supported.</p>}
      {rows.map((r) => (
        <button key={r.id} className="case-row" aria-current={r.id === current} onClick={() => onOpen(r.id)}>
          <div className="id">{r.id} · {CASES[r.id].scenario.loadId}</div>
          <div className="title">{r.title}</div>
          <div className={`status ${r.st.status}`}>
            {r.st.status === "closed" ? r.st.disposition?.replace("_", " ") : `${r.missing} unresolved`}
          </div>
        </button>
      ))}
      <div className="case-row archived" aria-disabled="true">
        <div className="id">C0031 · L09 · archived</div>
        <div className="title">Operation Loose Thread</div>
        <div className="status muted">written off · 41 days</div>
        <div className="faint" style={{ fontSize: "0.8rem" }}>Next of pair has been informed.</div>
      </div>
    </nav>
  );
}
