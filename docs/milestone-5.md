# Milestone 5 — The intelligence desk

Spec §14: *Temporal graph, room map, corrections, case replay and revision history.*
Exit test: *Replay the same case before and after late evidence.*
It is covered by `IntelligenceDeskTests.Exit_test_replays_the_same_case_before_and_after_late_evidence`
and by the browser walkthrough below.

## The two clocks

Every fact carries **occurred** time (when it happened in the laundry) and **recorded** time (when the
Bureau learned of it). A replay cutoff has both: `At` limits occurrence and `KnownAt` limits knowledge.

| Mode | At | KnownAt | Shows |
|---|---|---|---|
| Live | now | now | everything |
| As known then (default when scrubbing) | t | t | what the Bureau could have known at t |
| Retrospective | t | now | what was *true* at t, including records entered later |

`src/Sock.Domain/Knowledge.cs` holds the pure rules (`Cutoff`, `Bitemporal.Known/Visible/LearnedLater`,
`EvidenceInterval`). A property test checks over 300 seeds that knowledge only grows as `KnownAt` advances.

## Storage

- Counts (`checkpoints`) and searches (`inspections`) have `revision`, `recorded_at`, `superseded_at`,
  `superseded_by` and `supersedes_id`. A correction never edits a row. It closes the current revision and
  adds a new one. Uniqueness and "no repeated glance" constraints apply only to current rows.
- Edges are bitemporal as well. Ending an edge supersedes the open row and inserts a closed copy, so a
  replay from before the move still sees the open edge. Exclusion constraints apply only where
  `superseded_at IS NULL`.
- `case_versions` stores a snapshot on every case change (status, disposition, subject, candidate).
  Replay uses it for status, and History for diffs.
- `corrections` stores one row per corrected event: action, reason, actor, changes, and an evidence row of
  source `correction` that memos can cite.
- Reports are `current`, `superseded` (restated by a later revision) or `withdrawn` (case reopened), and
  keep a note explaining why.

Migration `20261226010316_IntelligenceDesk` backfills `recorded_at` from events and rebuilds both
exclusion constraints.

## Replay is one projection

`Replay.At(facts, cutoff)` in `src/Sock.Infrastructure/Cases/Replay.cs` is the only place that turns facts into
a case view. The live case, the recommendations and the closing memo all call it with `Cutoff.Current`.
The past and the present therefore can't disagree about the same facts.

## Late evidence

A count is **late** when its `occurredAt` is earlier than the latest current count on that load. It is:

- placed by occurrence time, and its stage order is checked against its neighbours (a late "drying" count
  after "folding" is refused);
- attached to every case on the load (`LateEvidenceAttached`), and a closed case gets a restated memo;
- **not** allowed to move the load's stage, or to open or close cases: the latest count still decides those.
  This keeps an old paper tally from silently reopening or closing an investigation.

The UI only calls something late when it is out of order: entered after a record of something that happened
later. Ordinary minutes-late is shown as plain text ("entered 2 h after it happened").

## Corrections

`POST /events/{id or EV:prefix}/corrections` with `If-Match` set to the load version (counts) or the case
version (searches).

- **Counts:** `retract`, or `amend` any of `occurredAt`, `complete`, `scope`, `locationId`,
  `observations`. The stage is recomputed and the deciding count is re-applied to the cases. If no short
  count remains, the case closes as `false_alarm` via correction. The other cases are annotated.
- **Searches:** `retract`, or `amend` target, method, coverage or outcome. Withdrawing a search puts its
  target back on the list as unsearched. Correcting the search behind a recovery reopens the case and ends
  the `RECOVERED_FROM` edge.
- **Refused (422):** correcting a superseded revision (the response names the current one); changing a
  closed case's search without reopening it; event kinds that are not counts or searches.

Question 4 ("Which claims depend on a record since corrected?") and the memo's `dependsOnCorrected`
flag read the same correction table.

## Graph, questions, floor plan

- `GET /cases/{id}/graph`: a breadth-first search from a focus, with hop and node limits. Edges come in three kinds:
  - **observed**: stored edges held at the cutoff;
  - **derived**: seen in, traveled with, searched;
  - **proposed**: the top three "possibly in" targets, drawn dashed amber.

  10,000 synthetic events build in about 70 ms.
- `GET /cases/{id}/questions`: the five questions from §4, each with references. A target counts as
  "moved" only if it had an earlier location: the first placement at registration is not a move.
- `GET /map`: polygons are normalized to 0–1, and only places and appliances may be drawn. Baskets and
  bedding are placed in the nearest drawn zone that contains them, marked "somewhere in zone". Zone shading
  shows the rules-v1 **rank**, which is not a probability. `CONNECTS` edges carry walking seconds, and routes
  use Dijkstra. Routes start where the shortage was counted unless `from` is given.

## Decisions the spec left open

- Times in a query string without an offset are read in the household's time zone.
- Removing a walking link ends its edge rather than deleting it, so older replays still route through it.
- A memo is never edited. A correction that changes a closed case issues a new revision and marks the old one
  superseded.
- Corrections are allowed on counts and searches only. Moves, registrations and dispositions have their own
  forward actions (move again, retire, reopen).

## Browser walkthrough (done)

Seeded Permanent Press: intake, washing, a short folding count, and a B02 search. Then the dryer tally was
entered **late** (it happened at 17:21 and was entered 2 h later).

1. The ledger placed CP4 between washing and folding, with an *entered late* badge.
2. Replay › Compare: *before* says the evidence stops between CP2 and CP3 and suggests W01. *After* says
   between CP4 and CP3, and suggests Y01. The before side notes "1 later record hidden".
3. Graph, Floor plan (amber tiers on BED and Y01, routes from FOLDING), Questions and History all rendered.
4. Withdrew the B02 search from the case page: B02 returned to the list as unsearched, and the case moved to v4.
5. Amended CP3 to six socks: the case closed as `false_alarm` via correction, and the memo cites the
   correction (E6). The ledger keeps CP3 rev 1 under "superseded revisions".

Bugs found and fixed during the walkthrough:

- The `?tab=` value was overwritten on first load.
- Duplicate React keys appeared when a search and its case version shared an event id.
- Question 2 counted registration placements as moves.
