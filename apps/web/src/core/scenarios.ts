import type { HiddenOutcome, Scenario } from "./types";
import ppScenario from "@fixtures/permanent-press/scenario.json";
import ppHidden from "@fixtures/permanent-press/hidden.json";
import boScenario from "@fixtures/blackout/scenario.json";
import boHidden from "@fixtures/blackout/hidden.json";

export interface CaseBundle {
  scenario: Scenario;
  hidden: HiddenOutcome;
}

export const CASES: Record<string, CaseBundle> = {
  C0042: { scenario: ppScenario as unknown as Scenario, hidden: ppHidden as unknown as HiddenOutcome },
  C0043: { scenario: boScenario as unknown as Scenario, hidden: boHidden as unknown as HiddenOutcome },
};

export const CASE_IDS = Object.keys(CASES);
