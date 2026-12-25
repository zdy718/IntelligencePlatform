// Scenario clock. Times are stored as local ISO strings without an offset
// (the scenario carries its utcOffset) and handled internally as seconds
// relative to midnight of the scenario date. Earlier dates are negative.

const DAY = 86_400;

export function toSec(iso: string, baseDate: string): number {
  const [d, t = "00:00"] = iso.split("T");
  const [h, m, s = "0"] = t.split(":");
  const days = (Date.UTC(...ymd(d)) - Date.UTC(...ymd(baseDate))) / (DAY * 1000);
  return days * DAY + Number(h) * 3600 + Number(m) * 60 + Number(s);
}

function ymd(d: string): [number, number, number] {
  const [y, m, day] = d.split("-").map(Number);
  return [y, m - 1, day];
}

export function fromSec(sec: number, baseDate: string): string {
  const days = Math.floor(sec / DAY);
  const rem = sec - days * DAY;
  const base = new Date(Date.UTC(...ymd(baseDate)) + days * DAY * 1000);
  const date = base.toISOString().slice(0, 10);
  return `${date}T${clock(rem, true)}`;
}

/** "21:58" or "21:58:30" when seconds are non-zero and asked for. */
export function clock(sec: number, withSeconds = false): string {
  const rem = ((sec % DAY) + DAY) % DAY;
  const h = Math.floor(rem / 3600);
  const m = Math.floor((rem % 3600) / 60);
  const s = Math.round(rem % 60);
  const hm = `${pad(h)}:${pad(m)}`;
  return withSeconds || s !== 0 ? `${hm}:${pad(s)}` : hm;
}

export function fmtTime(iso: string, baseDate: string): string {
  const sec = toSec(iso, baseDate);
  if (sec < 0 || sec >= DAY) return iso.replace("T", " ");
  return clock(sec);
}

function pad(n: number) {
  return String(n).padStart(2, "0");
}

/** URL form "2158" ↔ seconds. */
export function parseUrlTime(v: string | null): number | null {
  if (!v || !/^\d{4}(\d{2})?$/.test(v)) return null;
  return Number(v.slice(0, 2)) * 3600 + Number(v.slice(2, 4)) * 60 + Number(v.slice(4, 6) || 0);
}

export function urlTime(sec: number): string {
  return clock(sec, true).replace(/:/g, "").replace(/00$/, "");
}

export function duration(sec: number): string {
  const m = Math.floor(sec / 60);
  const s = Math.round(sec % 60);
  return m ? `${m} min ${s} s` : `${s} s`;
}
