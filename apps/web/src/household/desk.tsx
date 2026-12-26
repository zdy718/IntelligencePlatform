"use client";

import { createContext, useContext } from "react";
import type { Api, Method, ObjectView } from "./api";

export type Say = (kind: "info" | "error" | "found" | "duplicate", text: string) => void;

export type Run = <T>(label: string, method: Method, path: string, body: unknown, ifMatch?: number) => Promise<T | undefined>;

export type Desk = {
  api: Api;
  run: Run;
  say: Say;
  tick: number;
  reload: () => void;
  role: string;
  objects: ObjectView[];
};

export const DeskContext = createContext<Desk | null>(null);

export function useDesk(): Desk {
  const d = useContext(DeskContext);
  if (!d) throw new Error("useDesk outside DeskContext");
  return d;
}

export const canWrite = (role: string) => role === "owner" || role === "investigator";

export function byType(objects: ObjectView[], ...types: string[]) {
  return objects.filter((o) => types.includes(o.type) && !o.retiredAt);
}

export function label(o: { displayCode: string; name?: string }) {
  return o.name ? `${o.displayCode} · ${o.name}` : o.displayCode;
}

export function when(iso?: string) {
  if (!iso) return "";
  // The API already renders times in the household's zone; show its wall-clock part.
  return iso.replace("T", " ").slice(0, 16);
}

/** Local datetime input value (minute precision) for "now". */
export function nowLocalInput() {
  const d = new Date();
  d.setSeconds(0, 0);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
}

export function toIso(local: string) {
  return local ? new Date(local).toISOString() : undefined;
}

/** Reads and writes one query parameter so a refresh returns to the same question (§3). */
export function readParam(name: string): string | null {
  if (typeof window === "undefined") return null;
  return new URLSearchParams(window.location.search).get(name);
}

export function writeParams(values: Record<string, string | null | undefined>) {
  if (typeof window === "undefined") return;
  const p = new URLSearchParams(window.location.search);
  for (const [k, v] of Object.entries(values)) {
    if (v === null || v === undefined || v === "") p.delete(k);
    else p.set(k, v);
  }
  const q = p.toString();
  window.history.replaceState(null, "", `${window.location.pathname}${q ? `?${q}` : ""}`);
}

/** Minutes between two API times, for "entered 67 min after it happened". */
export function lateText(minutes: number) {
  if (minutes < 30) return "";
  return minutes < 120 ? `entered ${minutes} min after it happened` : `entered ${Math.round(minutes / 6) / 10} h after it happened`;
}
