"use client";

import Link from "next/link";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Api, ApiFailure, API_BASE, Draft, newDraftId, ObjectView, Unreachable } from "./api";
import { DeskContext, Desk, Say, readParam, writeParams } from "./desk";
import Inventory from "./Inventory";
import Loads from "./Loads";
import Cases from "./Cases";
import Members from "./Members";
import FloorPlan from "./FloorPlan";

const TOKEN_KEY = "sip:household-token";
const DRAFTS_KEY = "sip:household-drafts";
type Tab = "loads" | "cases" | "plan" | "inventory" | "members";
const TABS: Tab[] = ["loads", "cases", "plan", "inventory", "members"];
type Me = { household: { id: string; name: string; timeZone: string }; me: { id: string; pseudonym: string; role: string } };

function readToken() {
  if (typeof window === "undefined") return null;
  return sessionStorage.getItem(TOKEN_KEY) ?? localStorage.getItem(TOKEN_KEY);
}

export default function Household() {
  const [token, setToken] = useState<string | null>(null);
  const [me, setMe] = useState<Me | null>(null);
  // Rendered only after sign-in on the client, so reading the URL here cannot mismatch hydration.
  const [tab, setTab] = useState<Tab>(() => {
    const t = readParam("tab");
    return t && (TABS as string[]).includes(t) ? (t as Tab) : "loads";
  });
  const [notice, setNotice] = useState<{ kind: string; text: string } | null>(null);
  const [drafts, setDrafts] = useState<Draft[]>([]);
  const [objects, setObjects] = useState<ObjectView[]>([]);
  const [tick, setTick] = useState(0);
  const [offline, setOffline] = useState(false);

  useEffect(() => { if (me) writeParams({ tab }); }, [tab, me]);

  useEffect(() => {
    setToken(readToken());
    try { setDrafts(JSON.parse(localStorage.getItem(DRAFTS_KEY) ?? "[]")); } catch { /* ignore */ }
  }, []);
  useEffect(() => { localStorage.setItem(DRAFTS_KEY, JSON.stringify(drafts)); }, [drafts]);

  const api = useMemo(() => new Api(token), [token]);
  const say: Say = useCallback((kind, text) => setNotice({ kind, text }), []);
  const reload = useCallback(() => setTick((t) => t + 1), []);

  const signOut = useCallback(() => {
    sessionStorage.removeItem(TOKEN_KEY);
    localStorage.removeItem(TOKEN_KEY);
    setToken(null);
    setMe(null);
  }, []);

  useEffect(() => {
    if (!token) return;
    api.get<Me>("/household").then((m) => { setMe(m); setOffline(false); }).catch((e) => {
      if (e instanceof ApiFailure && e.problem.status === 401) { signOut(); say("error", "That token is unknown or revoked."); }
      else if (e instanceof Unreachable) setOffline(true);
    });
  }, [api, token, tick, say, signOut]);

  useEffect(() => {
    if (!me) return;
    api.get<ObjectView[]>("/objects").then(setObjects).catch(() => setOffline(true));
  }, [api, me, tick]);

  const send = useCallback(async <T,>(draft: Draft): Promise<T | undefined> => {
    const { result } = api.mutate<T>(draft.method, draft.path, draft.body, draft.ifMatch, draft.key);
    try {
      const r = await result;
      setDrafts((ds) => ds.filter((d) => d.id !== draft.id));
      setOffline(false);
      reload();
      return r;
    } catch (e) {
      if (e instanceof Unreachable) {
        setOffline(true);
        setDrafts((ds) => [...ds.filter((d) => d.id !== draft.id), { ...draft, error: e.message }]);
        say("error", `Not saved: ${draft.label}. Kept as an unsent draft below; retrying will not count twice.`);
        return undefined;
      }
      setDrafts((ds) => ds.filter((d) => d.id !== draft.id));
      if (e instanceof ApiFailure) {
        const p = e.problem;
        if (p.status === 412) { say("error", `${p.detail ?? "Someone else changed this first."} Reloaded the latest version.`); reload(); }
        else say("error", `${p.title ?? "Refused"}: ${p.detail ?? ""}${p.missingPrerequisite ? ` (needs: ${p.missingPrerequisite})` : ""}`);
      }
      return undefined;
    }
  }, [api, reload, say]);

  const run = useCallback(<T,>(label: string, method: Draft["method"], path: string, body: unknown, ifMatch?: number) =>
    send<T>({ id: newDraftId(), label, method, path, body, ifMatch, key: newDraftId(), error: "" }), [send]);

  if (!token || !me) return <SignIn api={api} offline={offline} notice={notice} onToken={(t, remember) => {
    sessionStorage.setItem(TOKEN_KEY, t);
    if (remember) localStorage.setItem(TOKEN_KEY, t);
    setNotice(null);
    setToken(t);
  }} say={say} />;

  const desk: Desk = { api, run, say, tick, reload, role: me.me.role, objects };
  const tabs: [Tab, string][] = [["loads", "Loads & checkpoints"], ["cases", "Cases"], ["plan", "Floor plan"], ["inventory", "Inventory"], ...(me.me.role === "owner" ? [["members", "Members"] as [Tab, string]] : [])];

  return (
    <DeskContext.Provider value={desk}>
      <div className="household">
        <header className="topbar">
          <span className="seal">Bureau of Textile Recovery · Household desk</span>
          <strong>{me.household.name}</strong>
          <span className="spacer" />
          <span className="muted">{me.me.pseudonym} · <span className="chip">{me.me.role}</span></span>
          <Link className="btn small ghost" href="/workstation/">Public case file</Link>
          <button className="btn small" onClick={signOut}>Sign out</button>
        </header>
        <main className="hh-main">
          {offline && <div className="notice error" role="status">The Bureau&apos;s records at {API_BASE} are unreachable. Anything you submit is kept as an unsent draft, not saved.</div>}
          {notice && (
            <div className={`notice ${notice.kind}`} role="status">
              {notice.text} <button className="btn small ghost" onClick={() => setNotice(null)} aria-label="Dismiss">×</button>
            </div>
          )}
          {drafts.length > 0 && (
            <section className="panel drafts" aria-label="Unsent drafts">
              <h2>Unsent drafts <span className="chip red">NOT SAVED</span></h2>
              <ul>
                {drafts.map((d) => (
                  <li key={d.id}>
                    <strong>{d.label}</strong> <span className="faint mono">{d.method} {d.path}</span>
                    <div className="muted">{d.error}</div>
                    <button className="btn small primary" onClick={() => send(d)}>Retry with the same key</button>{" "}
                    <button className="btn small ghost" onClick={() => setDrafts((ds) => ds.filter((x) => x.id !== d.id))}>Discard</button>
                  </li>
                ))}
              </ul>
            </section>
          )}
          <nav className="tabs" role="tablist">
            {tabs.map(([id, name]) => (
              <button key={id} role="tab" className="tab" aria-selected={tab === id} onClick={() => setTab(id)}>{name}</button>
            ))}
          </nav>
          {tab === "loads" && <Loads />}
          {tab === "cases" && <Cases />}
          {tab === "plan" && <FloorPlan />}
          {tab === "inventory" && <Inventory />}
          {tab === "members" && <Members household={me.household} onDeleted={signOut} />}
        </main>
      </div>
    </DeskContext.Provider>
  );
}

function SignIn({ api, onToken, say, notice, offline }: { api: Api; onToken: (t: string, remember: boolean) => void; say: Say; notice: { kind: string; text: string } | null; offline: boolean }) {
  const [name, setName] = useState("");
  const [pseudonym, setPseudonym] = useState("");
  const [tz, setTz] = useState(() => Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC");
  const [paste, setPaste] = useState("");
  const [remember, setRemember] = useState(false);
  const [issued, setIssued] = useState<string | null>(null);

  async function create(e: React.FormEvent) {
    e.preventDefault();
    try {
      const r = await api.plainPost<{ token: string }>("/households", { name, timeZone: tz, ownerPseudonym: pseudonym });
      setIssued(r.token);
    } catch (err) {
      say("error", err instanceof ApiFailure ? `${err.problem.detail ?? err.message}` : (err as Error).message);
    }
  }

  return (
    <main className="hh-main hh-signin">
      <p className="seal mono muted">BUREAU OF TEXTILE RECOVERY · PRIVATE HOUSEHOLD MODE</p>
      <h1>Household desk</h1>
      <p className="muted">Register your own socks by hand, record counts at each laundry stage and let the Bureau reconcile them. Photos are disabled in this build. Use a pseudonym; the Bureau needs nothing else.</p>
      {offline && <div className="notice error">The API at {API_BASE} is unreachable. Start it with <code>dotnet run --project src/Sock.Api</code>.</div>}
      {notice && <div className={`notice ${notice.kind}`}>{notice.text}</div>}
      {issued ? (
        <section className="panel">
          <h2>Your owner token</h2>
          <p>Store it now. The Bureau keeps only a hash and cannot show it again.</p>
          <p><code className="token">{issued}</code></p>
          <label><input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} /> Remember on this device</label>
          <p><button className="btn primary" onClick={() => onToken(issued, remember)}>I have stored it. Open the desk</button></p>
        </section>
      ) : (
        <div className="grid-2">
          <form className="panel" onSubmit={create}>
            <h2>Open a household</h2>
            <label>Household name<input required maxLength={120} value={name} onChange={(e) => setName(e.target.value)} /></label>
            <label>Your pseudonym<input required maxLength={60} value={pseudonym} onChange={(e) => setPseudonym(e.target.value)} placeholder="Operator A" /></label>
            <label>Time zone<input required value={tz} onChange={(e) => setTz(e.target.value)} /></label>
            <button className="btn primary" type="submit">Open household</button>
          </form>
          <form className="panel" onSubmit={(e) => { e.preventDefault(); onToken(paste.trim(), remember); }}>
            <h2>Sign in with a token</h2>
            <label>Member token<input required value={paste} onChange={(e) => setPaste(e.target.value)} placeholder="sip_…" autoComplete="off" /></label>
            <label className="inline"><input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} /> Remember on this device</label>
            <button className="btn" type="submit">Sign in</button>
          </form>
        </div>
      )}
    </main>
  );
}
