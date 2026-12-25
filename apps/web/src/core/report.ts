// Intelligence products. Deterministic templates: every sentence carries the
// evidence IDs that support it.

import type { HiddenOutcome, Scenario } from "./types";
import type { CaseState } from "./reducer";
import { reconcile, lossInterval } from "./reconcile";
import { fmtTime, toSec, clock } from "./time";

export interface Sentence {
  text: string;
  refs: string[];
}

export interface Report {
  caseId: string;
  revision: number | null;
  heading: string;
  disposition: string;
  subject: string;
  paragraphs: Sentence[][];
  recommendation: Sentence | null;
  dissent: Sentence[];
  unresolved: string[];
  stamp: string | null;
  certificate: boolean;
  preliminary: boolean;
  investigativeActions: number;
  searchSeconds: number;
}

const DISPOSITION_LABEL: Record<string, string> = {
  recovered: "Recovered",
  count_reconciled: "Count reconciled",
  false_alarm: "False alarm",
  written_off: "Written off",
};

function objLabel(s: Scenario, id: string): string {
  return s.objects.find((o) => o.id === id)?.label ?? s.places.find((p) => p.id === id)?.label ?? id;
}

function shortCode(s: Scenario, id: string): string {
  return s.objects.some((o) => o.id === id) ? id : objLabel(s, id).toLowerCase();
}

function checkpointFacts(s: Scenario) {
  const complete = s.checkpoints.filter((c) => c.complete).sort((a, b) => a.at.localeCompare(b.at));
  const intake = complete[0];
  const folding = complete[complete.length - 1];
  const uncounted = s.checkpoints.filter((c) => !c.complete && c.at > intake.at && c.at < folding.at);
  return { intake, folding, uncounted };
}

/** Closing memorandum for a closed case. */
export function buildReport(s: Scenario, hidden: HiddenOutcome, state: CaseState, revision: number): Report {
  const { intake, folding, uncounted } = checkpointFacts(s);
  const discovery = state.discovered.find((e) => e.id === hidden.discovery.id);
  const confirmation = state.discovered.find((e) => e.id === hidden.confirmation.id);
  const individual = hidden.candidateKind === "individual";
  const t = (iso: string) => fmtTime(iso, s.date);
  const appliance = (cpEvidence: string) => s.evidence.find((e) => e.id === cpEvidence)?.subjects.find((x) => /^[WY]\d+$/.test(x)) ?? "the washer";
  const transferRefs = uncounted.map((c) => c.evidenceId);
  const range = transferRefs.length > 1 ? `${transferRefs[0]}–${transferRefs[transferRefs.length - 1]}` : transferRefs[0];
  const dryer = uncounted.flatMap((c) => s.evidence.find((e) => e.id === c.evidenceId)?.subjects ?? []).find((x) => /^Y\d+$/.test(x));
  const hiding = objLabel(s, hidden.recoveredFrom);
  const concealedInGarment = s.objects.find((o) => o.id === hidden.recoveredFrom)?.type === "garment";

  const p1: Sentence[] = [];
  const p2: Sentence[] = [];
  const p3: Sentence[] = [];
  if (individual) {
    p1.push({ text: `The subject entered ${appliance(intake.evidenceId)} at ${t(intake.at)}.`, refs: [intake.evidenceId] });
    if (concealedInGarment && dryer)
      p1.push({ text: `The Bureau cannot establish whether the subject entered ${dryer} independently or already inside ${hidden.recoveredFrom}.`, refs: [range] });
    else if (uncounted.length) p1.push({ text: `The subject's route after ${t(intake.at)} was not observed.`, refs: transferRefs });
    p1.push({ text: `At ${t(folding.at)} the subject was absent from the folding surface.`, refs: [folding.evidenceId] });
  } else {
    const r = reconcile(s.manifest, folding);
    p1.push({ text: `${words(s.manifest.length, true)} members of ${s.subject.id} entered ${appliance(intake.evidenceId)} at ${t(intake.at)}. None was individually identified.`, refs: [intake.evidenceId] });
    if (uncounted.length) p1.push({ text: "The transfer that followed was not counted.", refs: transferRefs });
    p1.push({ text: `At ${t(folding.at)}, ${words(r.matched)} compatible socks were present on the folding surface.`, refs: [folding.evidenceId] });
    if (r.surplus > 0)
      p1.push({ text: `${words(r.surplus, true)} unregistered item${r.surplus > 1 ? "s were" : " was"} placed in the intake queue and does not count toward ${s.subject.id}.`, refs: [folding.evidenceId] });
  }
  if (discovery) p2.push({ text: `An inspection of ${shortCode(s, hidden.recoveredFrom)} located ${hidden.report.findingPhrase}.`, refs: [discovery.id] });
  if (confirmation) p2.push({ text: `${hidden.report.confirmationPhrase}.`, refs: individual ? [confirmation.id, ...(s.evidence.some((e) => e.id === "R42") ? ["R42"] : [])] : [confirmation.id] });
  p2.push({ text: `All ${words(s.manifest.length)} socks are accounted for.`, refs: [folding.evidenceId, confirmation?.id ?? ""].filter(Boolean) });
  if (individual) {
    p3.push({ text: "The exact moment of concealment remains unknown.", refs: transferRefs });
  } else {
    p3.push({ text: "Inventory reconciled. Individual identity unresolved.", refs: [confirmation?.id ?? folding.evidenceId] });
    p3.push({ text: "The Bureau does not possess sufficient evidence to identify the individual.", refs: [intake.evidenceId, folding.evidenceId] });
  }
  p3.push({ text: hidden.report.closingLine, refs: [discovery?.id ?? ""].filter(Boolean) });

  const prior = state.reports.filter((r) => r.withdrawn);
  const dissent: Sentence[] = prior.map((r) => ({
    text: `Revision ${r.revision} was withdrawn: ${r.withdrawn!.reason}.`,
    refs: [r.withdrawn!.evidenceId],
  }));

  return {
    caseId: s.caseId,
    revision,
    heading: `Bureau of Textile Recovery · ${s.caseId} · Revision ${revision}`,
    disposition: DISPOSITION_LABEL[state.disposition ?? ""] ?? "Open",
    subject: s.subject.label,
    paragraphs: [p1, p2, p3],
    recommendation: { text: hidden.report.recommendation, refs: [discovery?.id ?? ""].filter(Boolean) },
    dissent,
    unresolved: individual ? ["Moment of concealment"] : ["Identity of the individual that was missing", "Owner of the unregistered red ankle sock"].slice(0, s.checkpoints.some((c) => c.observations.some((o) => o.group === "red-ankle")) ? 2 : 1),
    stamp: hidden.stamp,
    certificate: individual,
    preliminary: false,
    investigativeActions: state.investigativeActions,
    searchSeconds: state.searchSeconds,
  };
}

/** Preliminary briefing for a case that is still open: what can responsibly be concluded so far. */
export function buildBriefing(s: Scenario, state: CaseState, knownAt: number = Infinity): Report {
  const known = (iso: string) => toSec(iso, s.date) <= knownAt;
  const cps = s.checkpoints.filter((c) => known(s.evidence.find((e) => e.id === c.evidenceId)?.recorded ?? c.at));
  const complete = cps.filter((c) => c.complete).sort((a, b) => a.at.localeCompare(b.at));
  const t = (iso: string) => fmtTime(iso, s.date);
  const p1: Sentence[] = [];
  const p2: Sentence[] = [];
  const dissent: Sentence[] = [];
  const unresolved: string[] = [];

  if (complete.length === 0) {
    p1.push({ text: "No complete count is yet on record. The Bureau declines to speculate.", refs: [] });
  } else {
    const last = complete[complete.length - 1];
    const r = reconcile(s.manifest, last);
    if (r.shortage === 0) {
      p1.push({ text: `The count at ${t(last.at)} was complete and balanced.`, refs: [last.evidenceId] });
    } else if (r.subjectKind === "individual") {
      const slot = r.definitelyMissing[0];
      const li = lossInterval(s.manifest, complete, slot);
      const lastSeenCp = complete.find((c) => c.id === li.lastSeenCheckpoint);
      if (lastSeenCp) p1.push({ text: `${r.subject} was last definitely seen at ${t(lastSeenCp.at)}.`, refs: [lastSeenCp.evidenceId] });
      p1.push({ text: `The earliest checkpoint at which the count was definitely short is ${t(li.firstMissing ?? last.at)}.`, refs: [complete.find((c) => c.at === li.firstMissing)?.evidenceId ?? last.evidenceId] });
    } else {
      const lastFull = complete.find((c) => reconcile(s.manifest, c).shortage === 0);
      if (lastFull) p1.push({ text: `${words(s.manifest.length, true)} members of ${r.subject} were counted at ${t(lastFull.at)}.`, refs: [lastFull.evidenceId] });
      p1.push({ text: `At ${t(last.at)}, ${words(r.matched)} were present: a shortage of ${words(r.shortage)} against ${r.subject}.`, refs: [last.evidenceId] });
      p1.push({ text: `${words(r.possiblyMissing.length, true)} candidates share the same alibi. The missing individual could be any one of them.`, refs: [last.evidenceId] });
      if (r.surplus) p1.push({ text: `${words(r.surplus, true)} unregistered item is held in the intake queue as a surplus.`, refs: [last.evidenceId] });
      unresolved.push("Identity of the missing individual (may never be known)");
    }
    const between = cps.filter((c) => !c.complete && c.at > complete[0].at && c.at < last.at);
    for (const c of between)
      p1.push({ text: c.observations.length === 0 ? `At ${t(c.at)} the load was transferred without a count.` : `At ${t(c.at)} a partial view showed at least ${words(c.observations.length)} socks; it cannot show absence.`, refs: [c.evidenceId] });
  }

  const misses = state.inspections.filter((i) => i.outcome === "not_found" && i.at <= knownAt);
  for (const m of misses) {
    const target = s.search.targets.find((x) => x.id === m.targetId);
    p2.push({ text: `${target?.label ?? m.targetId} was inspected at ${clock(m.at)} (${target?.methods.find((x) => x.id === m.methodId)?.label.toLowerCase()}). Nothing was found.`, refs: [m.eventId] });
  }
  if (s.search.kind === "probabilistic" && Object.keys(state.weights).length) {
    const [bestId, best] = Object.entries(state.weights).sort((a, b) => b[1] - a[1])[0];
    const target = s.search.targets.find((x) => x.id === bestId);
    if (target) p2.push({ text: `Under the stated demo assumptions, the most likely location is ${target.label.toLowerCase()} (${Math.round(best * 1000) / 10}%).`, refs: target.reasons.flatMap((r) => [...r.matchAll(/E\d\d/g)].map((m) => m[0])) });
  }
  const dryerHistory = s.applianceHistory["Y01"];
  if (dryerHistory)
    dissent.push({
      text: state.history["Y01"] === "expanded"
        ? `The dryer cannot be singled out: it was present for all ${words(dryerHistory.loads)} comparable loads, so its ${words(dryerHistory.priorLosses)} prior losses have no control group.`
        : `The dryer's record of ${words(dryerHistory.priorLosses)} prior losses has not yet been examined against a comparison group.`,
      refs: [],
    });
  unresolved.push("Current location of the subject", "Moment of loss");

  return {
    caseId: s.caseId,
    revision: null,
    heading: `Bureau of Textile Recovery · ${s.caseId} · Preliminary briefing`,
    disposition: state.status === "candidate_found" ? "Candidate awaiting identification" : "Open",
    subject: s.subject.label,
    paragraphs: [p1, p2].filter((p) => p.length),
    recommendation: null,
    dissent,
    unresolved,
    stamp: null,
    certificate: false,
    preliminary: true,
    investigativeActions: state.investigativeActions,
    searchSeconds: state.searchSeconds,
  };
}

/**
 * Guard for a future language-model polish step: reject any draft that
 * introduces a number, an object code or a time not present in the approved claims.
 */
export function validateDraft(draft: string, approved: Sentence[]): { ok: boolean; introduced: string[] } {
  const tokens = (text: string) =>
    new Set((text.match(/\b(?:[A-Z]{1,2}\d{2,4}|\d{1,2}:\d{2}|\d+(?:\.\d+)?)\b/g) ?? []).map((x) => x));
  const allowed = new Set<string>();
  for (const s of approved) for (const t of tokens(s.text + " " + s.refs.join(" "))) allowed.add(t);
  const introduced = [...tokens(draft)].filter((t) => !allowed.has(t));
  return { ok: introduced.length === 0, introduced };
}

function words(n: number, capital = false): string {
  const w = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"][n] ?? String(n);
  return capital ? w[0].toUpperCase() + w.slice(1) : w;
}
