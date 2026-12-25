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

```bash
dotnet test          # C# domain library against the same shared test vectors
```

## What is built (milestones 1–3 of §14, plus the C# domain core)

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
| C# domain: reconciliation, search model, lifecycle, containment, run against the shared vectors | `src/Sock.Domain/`, `tests/Sock.Domain.Tests/` |

Selected case, view, object, replay time and retrospective mode live in the URL. Reset clears the session.
Static, fictional, no account, camera or laundry required.

## Not built yet (milestones 4–7)

ASP.NET Core API, PostgreSQL persistence and event store, household membership and auth, photo
capture and the vision pipeline, the research-edition policy simulator, and the annual institutional
reports. The domain library is the starting point for milestone 4.

## Demo assumptions

All search probabilities, detection chances and escape rates are invented scenario assumptions
(§6). They make the arithmetic reproducible and carry no claim about actual sock behavior.
