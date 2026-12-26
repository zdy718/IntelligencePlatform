"use client";

import { useEffect, useState } from "react";
import { ApiFailure, Member } from "./api";
import { useDesk, when } from "./desk";

export default function Members({ household, onDeleted }: { household: { name: string; timeZone: string }; onDeleted: () => void }) {
  const { api, tick, reload, say } = useDesk();
  const [members, setMembers] = useState<Member[]>([]);
  const [pseudonym, setPseudonym] = useState("");
  const [role, setRole] = useState("investigator");
  const [issued, setIssued] = useState<{ who: string; token: string } | null>(null);
  const [confirm, setConfirm] = useState("");

  useEffect(() => { api.get<Member[]>("/members").then(setMembers).catch(() => {}); }, [api, tick]);

  const fail = (e: unknown) => say("error", e instanceof ApiFailure ? e.problem.detail ?? e.message : (e as Error).message);

  async function add(e: React.FormEvent) {
    e.preventDefault();
    try {
      const r = await api.plainPost<{ token: string }>("/members", { pseudonym, role });
      setIssued({ who: pseudonym, token: r.token });
      setPseudonym("");
      reload();
    } catch (err) { fail(err); }
  }

  async function revoke(id: string) {
    try { await api.del(`/members/${id}`); reload(); } catch (err) { fail(err); }
  }

  async function destroy(e: React.FormEvent) {
    e.preventDefault();
    try { await api.del(`/household?confirm=${encodeURIComponent(confirm)}`); onDeleted(); } catch (err) { fail(err); }
  }

  return (
    <div className="grid-2 hh-wide">
      <section className="panel">
        <h2>Members</h2>
        <table className="hh-table">
          <thead><tr><th>Pseudonym</th><th>Role</th><th>Since</th><th /></tr></thead>
          <tbody>{members.map((m) => (
            <tr key={m.id} className={m.revoked ? "faint" : ""}>
              <td>{m.pseudonym}</td><td>{m.role}</td><td>{when(m.createdAt)}</td>
              <td>{m.revoked ? "revoked" : <button className="btn small ghost" onClick={() => revoke(m.id)}>Revoke</button>}</td>
            </tr>
          ))}</tbody>
        </table>
        <form onSubmit={add}>
          <h3>Add a member</h3>
          <p className="faint">Owners manage membership and deletion. Investigators record counts and searches. Viewers read cases.</p>
          <label>Pseudonym<input required maxLength={60} value={pseudonym} onChange={(e) => setPseudonym(e.target.value)} placeholder="Operator B" /></label>
          <label>Role
            <select value={role} onChange={(e) => setRole(e.target.value)}><option value="investigator">Investigator</option><option value="viewer">Viewer</option><option value="owner">Owner</option></select>
          </label>
          <button className="btn primary" type="submit">Issue token</button>
        </form>
        {issued && <div className="notice found">Token for {issued.who}, shown once: <code className="token">{issued.token}</code></div>}
      </section>
      <section className="panel">
        <h2>Household</h2>
        <p>{household.name} · times shown in <span className="mono">{household.timeZone}</span></p>
        <form onSubmit={destroy}>
          <h3 className="red">Delete everything</h3>
          <p className="faint">Removes the household, members, inventory, counts, cases, reports, queued jobs and stored requests. This cannot be undone.</p>
          <label>Type the household name to confirm<input value={confirm} onChange={(e) => setConfirm(e.target.value)} /></label>
          <button className="btn warn" type="submit" disabled={confirm !== household.name}>Delete household</button>
        </form>
      </section>
    </div>
  );
}
