# Sock Intelligence Platform

Bureau of Textile Recovery · built from [`Sock_Intelligence_Platform.md`](Sock_Intelligence_Platform.md).

An intelligence workstation for reconstructing the disappearance of a single sock, challenging the
leading theory, directing a physical search and issuing a formal correction.

## Run it

```bash
cd apps/web
npm install
npm run dev          # http://localhost:3000  (envelope at /, workstation at /workstation/)
npm test             # core reducer, reconciliation, search model, property tests
npm run build        # static export in apps/web/out — no network needed after load
```

### Household mode (milestone 4: .NET API + PostgreSQL)

```bash
docker compose up -d                              # PostgreSQL 17 on localhost:5432 (dev credentials sock/sock)
dotnet run --project src/Sock.Api                 # http://localhost:5234, migrates on start in Development
cd apps/web && npm run dev                        # then open http://localhost:3000/household/
```

Open a household, register socks and places by hand, open a load, record a count at each stage, and the
Bureau reconciles them, opens cases, suggests where to look and issues a cited closing memorandum.
API examples: [`docs/api-examples.http`](docs/api-examples.http) · OpenAPI: `http://localhost:5234/openapi/v1.json`
· design notes: [`docs/milestone-4.md`](docs/milestone-4.md), [`docs/milestone-5.md`](docs/milestone-5.md).

Milestone 5 adds the intelligence desk to each case: **Replay** (scrub to any moment; compare before and
after late evidence), **Graph**, **Floor plan**, **Questions** and **History**, plus corrections on any
count or search. `?case=C0001&view=replay&at=…&retro=1` is shareable.

```bash
dotnet test          # domain vectors + API integration tests (Testcontainers: Docker must be running)
```

## What is built (milestones 1–5 of §14)

| Area | Where |
|---|---|
| Fixtures: Permanent Press and Blackout, visible evidence kept apart from hidden outcomes | `fixtures/permanent-press/`, `fixtures/blackout/` |
| Shared test vectors (reconciliation, search, lifecycle, containment) | `fixtures/test-vectors/` |
| Pure reducer with deterministic replay; the session stores only the action log | `apps/web/src/core/reducer.ts` |
| Bipartite reconciliation: individual vs group shortage, surplus, partial lower bounds, loss interval | `apps/web/src/core/reconcile.ts` |
| Search model: Bayesian miss update, duplicate suppression, "most likely" vs "quickest payoff" with walking time | `apps/web/src/core/search.ts` |
| Case lifecycle, reopening with reason and evidence, containment-cycle rejection | `apps/web/src/core/lifecycle.ts` |
| Two clocks: knowledge-time replay hides late records; retrospective toggle | `apps/web/src/core/knowledge.ts` |
| Template briefings, every sentence cites evidence; guard against an LLM draft adding facts | `apps/web/src/core/report.ts` |
| Counterfactual lab: injected count, alternative search order, seeded mesh-bag trial with sensitivity | `apps/web/src/core/lab.ts` |
| Workstation: watch desk, case, registry, load ledger, relationship graph, floor plan and search, evidence desk, briefing room, review board, laboratory, timeline, inspector | `apps/web/src/components/` |
| After Hours entrance: the envelope labeled **ONE ITEM ENCLOSED** | `apps/web/src/components/Envelope.tsx` |
| C# domain: reconciliation, search model, lifecycle, containment, rules-v1 recommender, run against the shared vectors | `src/Sock.Domain/`, `tests/Sock.Domain.Tests/` |
| Household API: membership and roles, manual registration, loads, checkpoint reconciliation, cases, inspections, identifications, dispositions, reports, intake queue | `src/Sock.Api/` |
| PostgreSQL: event streams, temporal edges, household-scoped composite keys, exclusion constraints, idempotent requests, transactional outbox and worker | `src/Sock.Infrastructure/` |
| API integration tests, including the §14 exit test and §13 privacy/concurrency cases | `tests/Sock.Api.Tests/` |
| Household desk in the browser, with unsent drafts kept when the API is unreachable | `apps/web/src/household/`, route `/household/` |
| Bitemporal store: revisions and superseded rows for counts, searches and edges; case version snapshots | `src/Sock.Infrastructure/Data/`, migration `IntelligenceDesk` |
| Case replay as known at any moment, retrospective mode, late evidence placed by occurrence | `src/Sock.Infrastructure/Cases/Replay.cs`, `src/Sock.Domain/Knowledge.cs` |
| Corrections (retract or amend) with recomputed cases, auto-reopen and restated memos | `src/Sock.Api/Features/CorrectionEndpoints.cs` |
| Temporal graph, the five §4 questions, floor plan with drawn zones and walking routes | `src/Sock.Infrastructure/Cases/Graph.cs`, `FloorPlan.cs`, `src/Sock.Domain/Spatial.cs` |
| Desk views: replay and compare, graph, floor plan, questions, revision history, correction forms | `apps/web/src/household/Replay.tsx`, `CaseGraph.tsx`, `FloorPlan.tsx`, `History.tsx`, `Correct.tsx` |

Selected case, view, object, replay time and retrospective mode live in the URL. Reset clears the session.
The public case file stays static and fictional: no account, camera or laundry required. Household mode is separate and private.

## Not built yet (milestones 6–7)

Photo capture, media storage and the vision pipeline, and the research-edition policy simulator
(milestone 6); the annual institutional reports (milestone 7). Household cases have no counterfactual
branches yet: the lab exists only in the public case file. Pages refetch rather than receive live updates.

## Demo assumptions

All search probabilities, detection chances and escape rates are invented scenario assumptions
(§6). They make the arithmetic reproducible and carry no claim about actual sock behavior.
