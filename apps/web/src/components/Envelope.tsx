"use client";
import { useState } from "react";

/** After Hours entrance: a brown interoffice envelope on the diner counter. */
export function Envelope() {
  const [open, setOpen] = useState(false);
  return (
    <main className="counter">
      <div className="surface">
        <button className={`envelope${open ? " open" : ""}`} onClick={() => setOpen(true)} aria-expanded={open} aria-label="Interoffice envelope labeled ONE ITEM ENCLOSED. Open it.">
          <span className="flap" aria-hidden="true" />
          <span className="routing" aria-hidden="true">
            FROM: BUREAU OF TEXTILE RECOVERY<br />TO: ______________<br />DEPT: DOMESTIC INTELLIGENCE
          </span>
          <span className="label">ONE ITEM ENCLOSED</span>
        </button>
        {open && (
          <div className="inside">
            <p className="empty">The envelope is empty.</p>
            <p>The Bureau regrets the discrepancy and has opened an investigation.</p>
            <a className="btn primary" href="/workstation/?case=C0042">Open case C0042 →</a>
          </div>
        )}
      </div>
    </main>
  );
}
