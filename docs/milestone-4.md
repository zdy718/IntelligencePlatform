# Milestone 4: the household

Exit test (§14): *audit one real load from intake to folding with photos disabled.*
Automated as `tests/Sock.Api.Tests/HouseholdAuditTests.cs` → `Audit_one_real_load_from_intake_to_folding_with_photos_disabled`,
and walked through by hand in the browser at `/household/`.

## Architecture as built

| Part | Where | Notes |
|---|---|---|
| Domain | `src/Sock.Domain/` | Reconciler, search model, lifecycle and containment shared with the TS vectors; new `Recommender` (rules-v1) and a `Close` command |
| Persistence | `src/Sock.Infrastructure/` | EF Core 10 + Npgsql, snake_case, one migration (`Migrations/`) |
| Outbox worker | `src/Sock.Infrastructure/Outbox/` | Hosted in the API process (`Outbox:RunWorker`). `FOR UPDATE SKIP LOCKED`, stable job keys, stale jobs discarded |
| API | `src/Sock.Api/` | Minimal APIs under `/api/v1`, OpenAPI at `/openapi/v1.json`, `/health` |
| Client | `apps/web/src/household/` | Static page, talks to the API with `fetch`; `NEXT_PUBLIC_SOCK_API` sets the base URL |
| Tests | `tests/Sock.Api.Tests/` | xUnit + Testcontainers (`postgres:17-alpine`) + `WebApplicationFactory`; Docker required |

## Database guarantees

- Every private table carries `household_id`; foreign keys between private rows are composite `(household_id, id)`,
  so the database refuses a cross-household reference (tested).
- EF global query filters scope every query to the authenticated household; with no household set they return nothing.
- `events (stream_id, version)` unique; `cases` one active case per `(household, load, subject)` (partial unique index);
  `inspections` partial unique index stops a repeated glance; `reports` unique per `(case, revision)` and `(case, basis_version)`;
  `outbox.job_key` unique; `requests (actor_id, request_key)` primary key.
- GiST exclusion constraints: one active designated pair per sock, one immediate `LOCATED_IN` parent at a time.
  Closed memberships and placements stay as history (half-open `[valid_from, valid_to)`).
- Check constraints: typed edge endpoints, positive quantities, individual observation quantity one, scope required,
  closed ⇔ disposition present.
- Household deletion cascades to everything, including queued jobs and stored idempotent responses.

## HTTP contract (§10)

Order of checks on a mutation: idempotency key → `If-Match` version → command validation.
Same key and body → stored response with `Idempotent-Replayed: true` (even if the version has since moved);
same key, different body → 409; stale version → 412 with `latestVersion`; missing `If-Match` on an existing
load/case/object → 428; invalid transition → 422 with `missingPrerequisite`; another household's records → 404.

## Decisions and assumptions not fixed by the spec

- **Auth** is opaque bearer tokens per member (`sip_…`, 256 bits). Only a SHA-256 hash is stored; tokens are shown once.
  `POST /households` bootstraps an owner and is rate limited per IP. No passwords, email or external identity provider.
  Member creation is deliberately *not* stored in the idempotency table, because its response carries a token.
- **Load stages** use the spec names (`planned … reconciled`); the API accepts `intake` as an alias for `planned`.
  Checkpoints only move forward; going back is a correction, which is milestone 5. A load becomes `reconciled`
  when it is at folding and has no active case.
- **Observation kinds**: `subjectId` (identified), `groupId` + quantity (anonymous), `kind: "unknown"` (matches no
  registered sock → surplus → intake queue) and `kind: "unspecified"` ("a sock", identity not checked → fits any slot).
  A registered sock the manifest only lists anonymously fills a slot of its group.
- **Case lifecycle**: a complete count that accounts for an active case's subject closes it as `count_reconciled`.
  `recovered` comes only from an accepted identification; `false_alarm` and `written_off` need a note.
  Reopening withdraws (keeps) the current memorandum; the next closure issues a new revision.
- **Recommendations** are `rules-v1` from §6 "First version": concealing garments and containers that traveled in the load,
  the last verified point, appliances after it, enclosing places on the route, then Elsewhere. No percentages are shown.
  The `estimates` table stores per-version ordering scores (normalized, non-negative) for audit, not probabilities.
- **Times** are stored as UTC instants and rendered in the household's IANA time zone.
- **Photos** are refused with 422 (`photo pipeline` prerequisite). Evidence for manual counts is created automatically.

## Not in this milestone

Temporal graph queries (`/graph?at=&knownAt=`), corrections, branches and replay (milestone 5); media storage and
the vision pipeline (milestone 6); SignalR (views refresh by refetching); history-based probabilistic search; a
separately deployable worker (the outbox processor is ready to move into `src/Sock.Worker/`); backup expiry is a
deployment concern and is not configured here.
