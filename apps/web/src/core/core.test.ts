import { describe, expect, it } from "vitest";
import reconVectors from "@fixtures/test-vectors/reconciliation.json";
import searchVectors from "@fixtures/test-vectors/search.json";
import lifecycleVectors from "@fixtures/test-vectors/lifecycle.json";
import { reconcile, lossInterval } from "./reconcile";
import { normalize, payoffRate, priors, rankOptions, updateAfterMiss, inspectionKey, type Weights } from "./search";
import { Containment, transition, TransitionError, type CaseCommand } from "./lifecycle";
import { CASES } from "./scenarios";
import { initialState, reduce, replay, targetRoom, type Action } from "./reducer";
import { buildBriefing, validateDraft } from "./report";
import { knownEvidence } from "./knowledge";
import { toSec } from "./time";
import { injectCount, meshBagTrial, simulatePolicy, rng, whatIfJustChecked } from "./lab";
import type { CaseStatus, ManifestSlot, Observation } from "./types";

const pp = CASES.C0042;
const bo = CASES.C0043;

describe("shared reconciliation vectors", () => {
  for (const v of reconVectors.cases) {
    it(v.name, () => {
      const r = reconcile(v.manifest as ManifestSlot[], v.checkpoint as { complete: boolean; observations: Observation[] });
      const e = v.expected;
      expect(r.status).toBe(e.status);
      expect(r.expectedQuantity).toBe(e.expectedQuantity);
      expect(r.observedQuantity).toBe(e.observedQuantity);
      expect(r.matched).toBe(e.matched);
      expect(r.shortage).toBe(e.shortage);
      expect(r.surplus).toBe(e.surplus);
      expect(r.lowerBound).toBe(e.lowerBound);
      expect(r.definitelyMissing).toEqual(e.definitelyMissing);
      expect(r.possiblyMissing).toEqual(e.possiblyMissing);
      expect(r.subjectKind).toBe(e.subjectKind);
      expect(r.subject).toBe(e.subject);
      expect(r.surplusObservations).toEqual(e.surplusObservations);
    });
  }
});

describe("shared search vectors", () => {
  const w0: Weights = Object.fromEntries([
    ...searchVectors.targets.map((t) => [t.id, t.prior]),
    [searchVectors.elsewhere.id, searchVectors.elsewhere.prior],
  ]);

  it("payoff rates match the spec table", () => {
    for (const t of searchVectors.targets) expect(payoffRate(t.prior, t.detection, t.seconds)).toBeCloseTo(t.rate, 10);
  });

  for (const u of searchVectors.updates) {
    it(u.name, () => {
      let w = w0;
      const seen = new Set<string>();
      for (const i of u.inspections) {
        const key = inspectionKey(i.targetId, i.method, i.coverage);
        if (seen.has(key)) continue;
        seen.add(key);
        w = updateAfterMiss(w, i.targetId, i.detection);
      }
      expect(seen.size).toBe(u.acceptedInspections);
      for (const [k, v] of Object.entries(u.posterior)) expect(w[k]).toBeCloseTo(v, 12);
    });
  }

  it("fixture priors agree with the vectors", () => {
    const w = priors(pp.scenario.search);
    for (const [k, v] of Object.entries(w0)) expect(w[k]).toBeCloseTo(v, 12);
  });

  it("the two rankings differ as the spec describes", () => {
    const s = pp.scenario;
    const st = initialState(s);
    const common = {
      config: s.search,
      weights: st.weights,
      roomOf: (t: (typeof s.search.targets)[number]) => targetRoom(s, st.locations, t),
      position: st.position,
      nav: s.navigation,
      done: new Set<string>(),
      sceneOf: () => 0,
    };
    expect(rankOptions({ ...common, mode: "likely" }).map((o) => o.target.id)).toEqual(searchVectors.ranking.mostLikely);
    expect(rankOptions({ ...common, mode: "payoff" }).map((o) => o.target.id)).toEqual(searchVectors.ranking.quickestPayoff);
  });

  it("refuses to normalize an empty distribution", () => {
    expect(() => normalize({ a: 0 })).toThrow();
  });
});

describe("shared lifecycle vectors", () => {
  for (const t of lifecycleVectors.transitions) {
    it(`${t.from} --${t.command}--> ${t.to ?? "error"}`, () => {
      const args = t.requires ? { reason: "late evidence", evidenceId: "E99" } : {};
      if (t.error) {
        expect(() => transition(t.from as CaseStatus, t.command as CaseCommand, args)).toThrow(t.error);
      } else {
        expect(transition(t.from as CaseStatus, t.command as CaseCommand, args)).toBe(t.to);
      }
    });
  }

  it("reopening without a reason is refused", () => {
    expect(() => transition("closed", "reopen", { reason: "", evidenceId: "E01" })).toThrow(TransitionError);
  });

  it("containment cycles are rejected", () => {
    const c = new Containment(lifecycleVectors.containment.edges as [string, string][]);
    for (const a of lifecycleVectors.containment.attempts) {
      if (a.accepted) expect(() => c.place(a.child, a.parent)).not.toThrow();
      else expect(() => c.place(a.child, a.parent)).toThrow(TransitionError);
    }
  });
});

describe("Operation Permanent Press", () => {
  const { scenario: s, hidden: h } = pp;
  const run = (actions: Action[]) => replay(s, h, actions);

  it("reconciles the fixture checkpoints honestly", () => {
    const [cp1, cp2, cp3, cp4] = s.checkpoints;
    expect(reconcile(s.manifest, cp1).status).toBe("balanced");
    expect(reconcile(s.manifest, cp2).status).toBe("partial");
    const partial = reconcile(s.manifest, cp3);
    expect(partial.shortage).toBe(0);
    expect(partial.lowerBound).toBe(4);
    const folding = reconcile(s.manifest, cp4);
    expect(folding.subjectKind).toBe("individual");
    expect(folding.subject).toBe("S042");
    expect(lossInterval(s.manifest, s.checkpoints, "S042")).toMatchObject({ lastSeenCheckpoint: "CP1", firstMissingCheckpoint: "CP4" });
  });

  it("empty basket: D03 rises to 0.50 and B02 falls to 0.0625", () => {
    const st = run([{ type: "inspect", targetId: "B02-interior", methodId: "empty_and_inspect" }]);
    expect(st.weights["D03-interior"]).toBeCloseTo(0.5, 12);
    expect(st.weights["B02-interior"]).toBeCloseTo(0.0625, 12);
    expect(st.inspections).toHaveLength(1);
    expect(st.status).toBe("investigating");
  });

  it("same negative search twice: one inspection and one probability change", () => {
    const a: Action = { type: "inspect", targetId: "B02-interior", methodId: "empty_and_inspect" };
    const once = run([a]);
    const twice = run([a, a]);
    expect(twice.inspections).toHaveLength(1);
    expect(twice.weights).toEqual(once.weights);
    expect(twice.notice?.kind).toBe("duplicate");
    expect(twice.notice?.text).toContain("continued distrust of this basket");
    expect(twice.version).toBe(once.version);
  });

  it("shaking the cover is a miss; the corners reveal E07 only after the correct search", () => {
    const shaken = run([{ type: "inspect", targetId: "D03-interior", methodId: "shake" }]);
    expect(shaken.discovered).toHaveLength(0);
    expect(shaken.weights["D03-interior"]).toBeLessThan(0.4);
    const found = run([{ type: "inspect", targetId: "D03-interior", methodId: "corners" }]);
    expect(found.discovered.map((e) => e.id)).toEqual(["E07"]);
    expect(found.status).toBe("candidate_found");
  });

  it("only a confirmed match closes the case as recovered", () => {
    const base: Action[] = [{ type: "inspect", targetId: "D03-interior", methodId: "corners" }];
    const unsure = run([...base, { type: "judge", verdict: "cannot_tell" }]);
    expect(unsure.status).toBe("candidate_found");
    expect(unsure.reports).toHaveLength(0);

    const rejected = run([...base, { type: "judge", verdict: "different" }]);
    expect(rejected.status).toBe("investigating");
    expect(rejected.intakeQueue.some((i) => i.id === "E07")).toBe(true);

    const closed = run([...base, { type: "judge", verdict: "confirm" }]);
    expect(closed.status).toBe("closed");
    expect(closed.disposition).toBe("recovered");
    expect(closed.reports).toHaveLength(1);
    expect(closed.reports[0].report.stamp).toBe("FOUND IN LINENS");
    expect(closed.discovered.map((e) => e.id)).toEqual(["E07", "E08"]);
  });

  it("memorandum sentences all cite evidence", () => {
    const closed = run([
      { type: "inspect", targetId: "D03-interior", methodId: "corners" },
      { type: "judge", verdict: "confirm" },
    ]);
    const r = closed.reports[0].report;
    const sentences = r.paragraphs.flat();
    expect(sentences.map((x) => x.text)).toContain("The subject entered W01 at 21:14.");
    expect(sentences.map((x) => x.text)).toContain("The Bureau cannot establish whether the subject entered Y01 independently or already inside D03.");
    for (const x of sentences) expect(x.refs.length).toBeGreaterThan(0);
    expect(r.certificate).toBe(true);
  });

  it("an incorrect recovery is overturned: old report retained, new revision issued", () => {
    const closed = run([
      { type: "inspect", targetId: "D03-interior", methodId: "corners" },
      { type: "judge", verdict: "confirm" },
      { type: "reopen", reason: "Stitch count disputed", evidenceId: "E08" },
    ]);
    expect(closed.status).toBe("investigating");
    expect(closed.notice?.text).toBe("Previous declaration of victory withdrawn.");
    expect(closed.reports[0].withdrawn?.reason).toBe("Stitch count disputed");
    const again = reduce(s, h, reduce(s, h, closed, { type: "reexamine" }), { type: "judge", verdict: "confirm" });
    expect(again.reports.map((r) => r.revision)).toEqual([1, 2]);
    expect(again.reports[1].report.dissent[0].text).toContain("Revision 1 was withdrawn");
  });

  it("the dryer comparison is withdrawn for lack of a control group", () => {
    const st = run([{ type: "open_history", applianceId: "Y01" }, { type: "expand_comparison", applianceId: "Y01" }]);
    expect(st.notice?.text).toContain("So was the floor.");
    expect(st.history.Y01).toBe("expanded");
  });

  it("moving the duvet to a chair moves its contents without duplicating probability", () => {
    const before = initialState(s);
    const moved = run([{ type: "move", objectId: "D03", placeId: "chair" }]);
    expect(moved.weights).toEqual(before.weights);
    expect(Object.values(moved.weights).reduce((a, b) => a + b, 0)).toBeCloseTo(1, 12);
    expect(targetRoom(s, moved.locations, s.search.targets[0])).toBe("bedroom");
  });

  it("placing B02 inside itself is rejected", () => {
    const st = run([{ type: "move", objectId: "B02", placeId: "B02" }]);
    expect(st.notice?.kind).toBe("error");
    expect(st.locations.B02).toBe("folding-surface");
  });

  it("evidence recorded after the replay cutoff is hidden in historical mode", () => {
    const at2228 = toSec("2026-12-20T22:28", s.date);
    const hidden = knownEvidence(s.evidence, at2228, s.date, false).map((e) => e.id);
    expect(hidden).not.toContain("E04"); // taken 22:28, recorded 22:29
    expect(knownEvidence(s.evidence, at2228, s.date, true).map((e) => e.id)).toContain("E04");
  });

  it("the preliminary briefing names the last sighting and the earliest short checkpoint", () => {
    const b = buildBriefing(s, initialState(s));
    const text = b.paragraphs.flat().map((x) => x.text);
    expect(text).toContain("S042 was last definitely seen at 21:14.");
    expect(text).toContain("The earliest checkpoint at which the count was definitely short is 22:31.");
  });

  it("duvet first takes 30 s and basket first 40 s on the scripted scene", () => {
    expect(simulatePolicy(s, h, ["D03-interior"]).seconds).toBe(30);
    expect(simulatePolicy(s, h, ["B02-interior", "D03-interior"]).seconds).toBe(40);
  });

  it("a hypothetical count at transfer narrows the loss interval", () => {
    const { before, after } = injectCount(s, "S042", "2026-12-20T21:58");
    expect(before.lastSeen).toBe("2026-12-20T21:14");
    expect(after.lastSeen).toBe("2026-12-20T21:58");
    expect(after.firstMissing).toBe("2026-12-20T22:31");
  });

  it("a simulated branch leaves the original investigation unchanged", () => {
    const real = run([{ type: "inspect", targetId: "B02-interior", methodId: "empty_and_inspect" }]);
    const snapshot = JSON.stringify(real);
    simulatePolicy(s, h, ["D03-interior"]);
    whatIfJustChecked(s, h, real);
    expect(JSON.stringify(real)).toBe(snapshot);
  });
});

describe("Operation Blackout", () => {
  const { scenario: s, hidden: h } = bo;

  it("opens a group shortage and an unassigned surplus without inventing an ID", () => {
    const folding = s.checkpoints[s.checkpoints.length - 1];
    const r = reconcile(s.manifest, folding);
    expect(r.subjectKind).toBe("group");
    expect(r.subject).toBe("G09");
    expect(r.possiblyMissing).toHaveLength(6);
    expect(r.surplus).toBe(1);
    expect(initialState(s).intakeQueue).toHaveLength(1);
  });

  it("heuristic ranking shows no percentages", () => {
    const st = initialState(s);
    const opts = rankOptions({
      config: s.search, weights: st.weights, mode: "rule",
      roomOf: (t) => targetRoom(s, st.locations, t), position: st.position, nav: s.navigation, done: new Set(), sceneOf: () => 0,
    });
    expect(opts.every((o) => o.probability === null && o.rate === null)).toBe(true);
  });

  it("accepting a compatible sock reconciles inventory and leaves identity unresolved", () => {
    const st = replay(s, h, [
      { type: "inspect", targetId: "B02-interior", methodId: "empty_and_inspect" },
      { type: "inspect", targetId: "W01-drum", methodId: "seal_fold" },
      { type: "judge", verdict: "confirm" },
    ]);
    expect(st.status).toBe("closed");
    expect(st.disposition).toBe("count_reconciled");
    const r = st.reports[0].report;
    expect(r.paragraphs.flat().map((x) => x.text)).toContain("Inventory reconciled. Individual identity unresolved.");
    expect(r.certificate).toBe(false);
    expect(JSON.stringify(r)).not.toMatch(/S10[1-6]/);
  });
});

describe("report guard", () => {
  it("rejects a draft that introduces a new number or appliance", () => {
    const approved = [{ text: "The subject entered W01 at 21:14.", refs: ["E02"] }];
    expect(validateDraft("At 21:14 the subject entered W01.", approved).ok).toBe(true);
    const bad = validateDraft("At 21:14 the subject entered W01 and Y01 three times, 3 in total.", approved);
    expect(bad.ok).toBe(false);
    expect(bad.introduced).toEqual(["Y01", "3"]);
  });
});

describe("property tests", () => {
  const actionPool = (s: typeof pp.scenario): Action[] => [
    ...s.search.targets.flatMap((t) => t.methods.map((m) => ({ type: "inspect" as const, targetId: t.id, methodId: m.id }))),
    { type: "judge", verdict: "confirm" },
    { type: "judge", verdict: "different" },
    { type: "judge", verdict: "cannot_tell" },
    { type: "reexamine" },
    { type: "move", objectId: "D03", placeId: "chair" },
    { type: "move", objectId: "D03", placeId: "bed" },
    { type: "move", objectId: "B02", placeId: "B02" },
    { type: "reopen", reason: "audit", evidenceId: "E05" },
    { type: "open_history", applianceId: "Y01" },
    { type: "expand_comparison", applianceId: "Y01" },
  ];

  for (const bundle of [pp, bo]) {
    it(`${bundle.scenario.caseId}: random sequences keep invariants and replay deterministically`, () => {
      const rand = rng(42);
      const pool = actionPool(bundle.scenario);
      for (let trial = 0; trial < 300; trial++) {
        const actions: Action[] = Array.from({ length: 1 + Math.floor(rand() * 12) }, () => pool[Math.floor(rand() * pool.length)]);
        const a = replay(bundle.scenario, bundle.hidden, actions);
        const b = replay(bundle.scenario, bundle.hidden, actions);
        expect(JSON.stringify(a)).toBe(JSON.stringify(b));
        if (bundle.scenario.search.kind === "probabilistic") {
          const values = Object.values(a.weights);
          expect(values.length).toBeGreaterThan(0);
          for (const v of values) expect(v).toBeGreaterThanOrEqual(0);
          expect(values.reduce((x, y) => x + y, 0)).toBeCloseTo(1, 9);
        }
        const keys = a.inspections.map((i) => i.key);
        expect(new Set(keys).size).toBe(keys.length);
        expect(a.discovered.filter((e) => e.id === bundle.hidden.discovery.id).length).toBeLessThanOrEqual(1);
        if (a.status === "closed") expect(a.candidate?.status).toBe("confirmed");
        const versions = a.log.map((e) => e.version);
        expect(versions).toEqual([...versions].sort((x, y) => x - y));
      }
    });
  }

  it("mesh bag trial is reproducible for a fixed seed", () => {
    const args = { seed: 7, trials: 2000, socksPerLoad: 6, escapeWithoutBag: 0.01, escapeWithBag: 0.002 };
    expect(meshBagTrial(args)).toEqual(meshBagTrial(args));
    expect(meshBagTrial(args).lossesPer100With).toBeLessThanOrEqual(meshBagTrial(args).lossesPer100Without);
  });
});
