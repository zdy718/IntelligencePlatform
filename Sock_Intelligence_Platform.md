# Sock Intelligence Platform

**Department of Domestic Intelligence · Bureau of Textile Recovery**  
Product and engineering specification · Revision 1.0 · Proposed build  
Distribution limited to personnel with a legitimate need to fold.

> **Incident 0042**  
> At 21:14, six socks entered the wash. At 22:31, five were accounted for. The dryer has appeared in every recorded disappearance this quarter. It has also appeared in every successful load. The Bureau regrets the omission of this second figure from its previous briefing.

## 1. The premise

Build an intelligence workstation that lets someone reconstruct the disappearance of a single sock, challenge the leading theory, direct a physical search and issue a formal correction when the sock turns up in a duvet cover.

The visitor gets the tools of a serious investigator. They can rewind a household to a particular minute, follow a chain of custody, inspect original evidence, question an identification, compare competing explanations and rerun the investigation under different assumptions. The biggest decision they will make is whether to shake a sheet.

**The central engineering problem is identity under uncertainty.** If you own six identical black socks and count five on the bed, you know something about the group. You may know absolutely nothing about which individual is gone. Every part of the system has to preserve that distinction, including the dramatic one-page briefing.

### Product rules

1. An investigator can click any factual claim and see what supports it.
2. A missed observation stays a gap. The system never quietly fills it with a sighting.
3. A useful action belongs beside every recommendation. “Inspect the inside corners of Duvet 03” beats a red dot on a floor plan.
4. Someone should be able to finish the public case in three minutes without an account, camera or actual laundry.
5. All comedy comes from the disproportionate care applied to a mundane problem. Give every appliance a fair hearing.
6. The owner can run the private edition using manual counts alone. A phone photograph, a model or a sensor can improve the record. None is required.

### Two ways to use it

| Mode | Audience | Data | Persistence |
|---|---|---|---|
| Public case file | Curious visitor to your portfolio | A fictional household, original sample evidence and scripted search outcomes | Isolated browser session with a reset button |
| Household workspace | Someone willing to inventory their laundry | Their inventory, locations, observations and optional photographs | Private database with export and deletion controls |

For After Hours, put a brown interoffice envelope on the diner counter. Its only label reads **ONE ITEM ENCLOSED**. Opening it reveals an empty envelope and a link to the investigation. Keep the full workstation at its own route so it can also stand alone.

## 2. The flagship investigation

### Operation Permanent Press

The visitor opens directly into an unresolved discrepancy. The first screen says **6 entered · 5 accounted for · 1 unresolved**. Underneath is a photograph of a black crew sock with a yellow repair at the heel. Its partner is already in protective custody, otherwise known as the top drawer.

All times below are local on the same fictional evening. Evidence IDs stay visible in the interface and in exports.

| ID | Time | Record | What it establishes |
|---|---|---|---|
| E01 | 21:10 | Packing list for load L17 | Six socks, including repaired S042 and partner S041, plus duvet cover D03 |
| E02 | 21:14 | Operator confirms the six identities at washer W01 | S042 entered the washer |
| E03 | 21:58 | Basket B02 carries the load to dryer Y01 | A transfer happened. Nobody counted the socks |
| E04 | 22:28 | Unloading photograph shows D03 rolled into a ball | D03 traveled with the load. Its interior is obscured |
| E05 | 22:31 | Complete count on the folding surface | Five identified socks, including S041. S042 is absent from the surface |
| E06 | 22:33 | D03 placed on the bed, unopened | The cover can be inspected in the bedroom |
| E07 | User action | Inspector checks both inner corners and photographs yellow stitching | A candidate matching S042 has been recovered |
| E08 | User action | Operator compares repair with intake image and confirms identity | S042 recovered inside D03. Close the case |

### The three-minute interaction

1. **Open the case.** Show E02 and E05 side by side. Let the investigator scrub through the transfer. Six individual paths become a single dashed load path at 21:58.
2. **Question the obvious suspect.** Clicking Y01 reveals three prior losses in twelve loads. Expand the comparison to see that all twelve loads used Y01. The workstation withdraws the comparison for lack of a control group.
3. **Find the overlooked passenger.** Expand L17 to reveal D03. Selecting it shows the unloading image, current location and an instruction to check the corners.
4. **Choose where to search.** Check the basket, the visible dryer drum, the route to the bed or the cover. Unsuccessful searches update the ranking. Repeating the same inspection adds no information.
5. **Verify the recovery.** Display the heel crops side by side. Offer “Confirm S042”, “Different item” and “Cannot tell”. Only a confirmed match closes the individual case as recovered.
6. **Issue the finding.** Show the report, the number of investigative actions and the elapsed time. Offer a replay from just before the visitor's first decision.

The fixture contains the discovery outcome separately from the visible evidence. Reveal E07 only after the correct search. For a static demo, assume curious visitors can inspect the fixture in developer tools. No prize or sensitive information depends on secrecy.

### A second case that tests whether the system is honest

**Operation Blackout** starts with six indistinguishable black socks. Five return. The user can trace the load and open a shortage of one against group G09. The individual identity panel must display “Any one of six”. Finding another compatible black sock restores the count if the operator accepts it into G09. The report says **Inventory reconciled. Individual identity unresolved.** This is a successful ending.

## 3. What the investigator sees

Use a desktop layout with a narrow case list on the left, a large central workspace, a right-hand evidence inspector and a timeline along the bottom. Keep the selected case, selected object and time in the URL so a refresh returns to the same question. On a phone, open on the current search task and use a bottom sheet for evidence.

| View | Main question | Interaction and output |
|---|---|---|
| Watch desk | What needs attention? | Sort open discrepancies by age, missing count or last activity. Open directly into an unfinished search |
| Registry | Which sock are we talking about? | Compare front, sole, cuff and repair photos. Show pair history and interchangeable group membership |
| Load ledger | Where did the count change? | Compare checkpoints with separate columns for expected, observed and unverified quantities |
| Relationship graph | What traveled together? | Expand one hop at a time. Filter by time, evidence type or confidence. Click an edge for its source |
| Floor plan | Where should I look? | Select a room, container or route. Open inspection instructions and record the result |
| Evidence desk | Can we trust this claim? | Compare photos, view corrections and mark a match unresolved |
| Briefing room | What can we responsibly conclude? | Preview a printable finding with sources, dissent and unresolved questions |
| Review board | How often are we wrong? | Compare model versions, show failed searches and audit cases that were reopened |

### Visual direction

Use a sober operations-room interface. Charcoal background `#10161C`, paper-white text `#E9EDE9`, cool blue `#8ABDEB` for observed movement, amber `#F2BE65` for uncertainty and muted green `#83C6A0` for recovery. Save red for a contradiction requiring action. Use a legible sans serif for prose and a monospace face for times, IDs and counts.

- Solid lines mean directly observed movement. Dashed lines mean a proposed route. A gap means the route is unknown. Include an explicit legend and a text table equivalent.
- At a past time, dim future events and hide future knowledge by default. A separate retrospective toggle reveals later corrections.
- Use slow, deliberate transitions. Honor reduced motion. Every graph operation must have a keyboard-accessible list equivalent.
- A single rubber stamp lands on the report when the case closes. The stamp reads **FOUND IN LINENS** when the evidence supports it.
- No fake terminal logs. If a progress bar takes six seconds, it should be doing six seconds of actual work.

### Copy library

| Situation | Interface text |
|---|---|
| No active cases | All known feet are provisionally supported. |
| Incomplete transfer | The basket arrived. Its passengers were not interviewed. |
| Ambiguous match | Six candidates share the same alibi. |
| Duplicate search | The Bureau acknowledges your continued distrust of this basket. |
| Missing comparison group | The dryer was present on all twelve occasions. So was the floor. |
| Case reopened | Previous declaration of victory withdrawn. |
| Unresolved after 30 days | Next of pair has been informed. |
| Export complete | A permanent record of this inconvenience has been created. |

## 4. The ontology

The platform needs a vocabulary for **objects**, **relationships**, **events**, **claims** and **actions**. Each type should determine which questions the operator can ask and which actions are valid.

### Objects

| Type | Important properties | Example |
|---|---|---|
| Sock | ID, pattern, color family, size, cuff, distinctive features, lifecycle | S042, black crew, yellow heel repair |
| Pair | ID, two time-bounded member links, pairing reason | P21, S041 and S042 |
| Interchangeable group | ID, compatibility rule, baseline quantity | G09, six visually identical crew socks |
| Garment | ID, category, concealment features | D03, duvet cover, two inner corners |
| Container | ID, kind, portable flag | B02, blue basket |
| Appliance | ID, type, room, service history | Y01, dryer |
| Place | ID, parent, normalized floor-plan geometry | Bedroom, bed, folding surface |
| Load | ID, planned contents, checkpoints, status | L17, mixed bedding |
| Operator | Household-scoped pseudonym and role | Operator A |
| Case | Subject, discrepancy, status, opening evidence, disposition | C0042 |
| Evidence | Source, capture time, record time, attachment reference | E04, unloading image |
| Hypothesis | Subject, proposed location, model version, supporting and opposing evidence | H1, inside D03 |
| Inspection | Target, method, coverage, result, investigator | Both inner corners checked |

“Left” and “right” are optional manufacturer markings. Most socks have no permanent foot assignment. Pair membership can end when a survivor is reassigned. Historical pairings must remain queryable.

### Relationships and constraints

| Relationship | Meaning | Constraint |
|---|---|---|
| MEMBER_OF | Sock belongs to a pair or compatible group | At most one active designated pair per sock |
| MANIFESTED_IN | Item expected in a load | Expectation alone cannot establish a sighting |
| OBSERVED_IN | Item seen inside a container, appliance or place | Requires evidence and time |
| CARRIED_BY | Container moved by an operator | No inference of responsibility for a loss |
| LOCATED_IN | Container or place sits inside another place | Reject containment cycles |
| CO_TRAVELED_WITH | Two items shared a recorded load | Derived from records with the same load ID |
| SUPPORTS / CHALLENGES | Evidence bears on a claim | Preserve direction and rationale |
| SUPERSEDES | New assertion corrects an earlier assertion | Keep both records and their timestamps |
| RECOVERED_FROM | Confirmed recovery links subject to location | Requires a positive inspection and accepted identification |

**Nested containment matters.** A sock inside a duvet on a bed has one immediate container and several enclosing places. Do not add independent probability for both “duvet” and “bed including duvet”. Model “exposed bed surface” and “inside duvet” as distinct search targets.

### State and time

- **Sock lifecycle** runs from registered to active to retired. Track missing status separately through cases. A missing sock still belongs to the inventory.
- **Load** moves through planned, washing, transferring, drying, folding and reconciled. Record explicit skipped stages for line drying or hand washing.
- **Case** moves through open, investigating, candidate found and closed. A rejected match returns to investigating. A closure has a reason such as recovered, count reconciled, false alarm or written off. A write-off preserves the unresolved loss in analytics.
- **Reopening** requires a reason and an evidence reference. Preserve the old briefing and issue a new revision.
- **Two clocks** apply to every assertion. Occurrence time says when the event happened. Record time says when the Bureau learned about it. A photo taken at 21:58 and entered at 23:05 cannot appear in a replay of what the investigator knew at 22:31.

### Questions the graph must answer

1. Which bedding shared a load with S042 after its last confirmed sighting?
2. Which inspection targets were moved after the shortage was recorded?
3. What was the earliest checkpoint where the count was definitely short?
4. Which claims depend on a photograph the investigator has since corrected?
5. Have two apparently separate investigations counted the same shortage twice?

## 5. Reconciliation and chain of custody

At each checkpoint record the scope, whether coverage was complete, the observed IDs, anonymous counts by group, rejected matches and the evidence source. A partial photo showing five socks proves at least five were visible. It cannot prove the sixth was absent.

For a complete checkpoint, derive the expected inventory by applying confirmed additions, removals and transfers to the last verified baseline. Match distinct confirmed IDs first. Then match anonymous observations to remaining compatible slots. Never let one observation satisfy two slots.

```text
expected = verified baseline + confirmed additions − confirmed removals
shortage = max(0, expected quantity − matched quantity)
surplus  = observed quantity − matched quantity
```

Assess shortages and surpluses by compatibility group. Six expected black socks and five black socks plus one red sock represent both a shortage and a surplus. Keep an unknown red sock in an intake queue while the black-sock case remains open.

For overlapping compatibility groups, construct a bipartite graph of observations and expected slots. Remove impossible edges, maximize the number of plausible matches and use similarity to break ties. Preserve alternative solutions that change the identity of the missing item. If every optimal solution leaves one different black sock unmatched, report a group shortage.

A complete reconciliation creates or updates one active case per load and subject. Repeating a checkpoint must never create a second investigation for the same missing unit. If an individual ID later becomes available, refine the existing group case and reduce the remaining group shortage accordingly.

**Handling a late discovery.** Suppose a photograph later proves S042 was left on the washer lid before the cycle. Supersede E02, rebuild the manifest and flag any dependent claim for review. If the sock is still physically absent, transfer the investigation to the pre-wash interval. Correcting one fact should never make a physical shortage disappear by accident.

## 6. Search intelligence

### First version

Use an explicit rule list. Suggest containers that traveled with the item, the last verified transfer point, the route to the folding surface and an open category for other locations. Show the evidence behind each suggestion. For a new household, label the ordering as a heuristic and leave percentages off.

### Probabilistic version

Give each mutually exclusive location a weight. Keep an “elsewhere” category so the model can be surprised. With household history, use counts of comparable resolved cases, smoothed with a small prior. Group cases by relevant context such as bedding present or absent. Display the sample size and show unresolved cases separately because easy recoveries can distort the available history.

For the demo, use the following **invented scenario assumptions**. They make the arithmetic reproducible and carry no claim about actual sock behavior.

| Target | Initial probability | Detection chance if present | Search seconds | Expected finds per minute of search effort |
|---|---:|---:|---:|---:|
| Inside D03 | 0.40 | 0.90 | 30 | 0.720 |
| Basket B02 | 0.25 | 0.80 | 10 | 1.200 |
| Visible dryer drum | 0.20 | 0.95 | 20 | 0.570 |
| Exposed transfer route | 0.10 | 0.60 | 60 | 0.060 |
| Elsewhere | 0.05 | Unknown | Unknown | Unranked |

The last column is a rate, not a probability. A rate above one simply means the inspection is quick. Calculate it as `60 × probability × detection chance / seconds`.

The interface has two sort choices. **Most likely** puts the duvet first. **Quickest expected payoff** puts the basket first. Show why they differ. Include walking time when switching rooms. This greedy ranking is a practical next step and may be suboptimal across an entire route.

### Updating after a failed inspection

Suppose the user checks B02 and finds nothing. Under the demo assumptions, a sock actually in B02 would be missed 20% of the time. Multiply the basket weight by 0.20 and normalize all weights by their new sum of 0.80.

| Target | Before | After empty basket inspection |
|---|---:|---:|
| Inside D03 | 40% | 50% |
| Basket B02 | 25% | 6.25% |
| Visible dryer drum | 20% | 25% |
| Exposed transfer route | 10% | 12.5% |
| Elsewhere | 5% | 6.25% |

A clear basket shifts attention to the duvet. It does not prove the dryer innocent. Store the original probabilities, inspection method, coverage assumption, evidence references and model version alongside the result.

Do not treat a repeated glance as independent evidence. Deduplicate the same method, target and coverage in the same scene. A second inspection may add evidence if the inspector turns the basket upside down or removes the liner. If the target has moved or the entire scene changed, update the transition model before reusing old search results.

### The completely unnecessary research edition

Build a simulator that hides a virtual sock in a room and gives the investigator only noisy observations. A state contains the sock's immediate container, container positions, current time and inspection history. Actions include move, inspect, shake, unfold and request a better image. Each has a cost and a distribution of possible outcomes.

Compare fixed order, highest probability, expected finds per minute and a short-horizon planner. For a small number of locations, enumerate the possible positive and negative results recursively. For larger rooms, sample possible worlds and score plans by average seconds to recovery plus a penalty for unresolved outcomes. Give every policy the same seeded scenes and the same action budget.

The objective is to establish whether a sophisticated planner can outperform a person who shakes the duvet first.

## 7. Computer vision and identity resolution

Start with a phone capture station. Photograph one sock at a time on a plain surface, then add an optional close-up of a repair, label or worn heel. Give every image a view type and let the operator crop it before saving.

1. **Quality check.** Flag blur, harsh shadows, clipped cuffs and overlapping items. Offer manual entry immediately.
2. **Segmentation.** Extract a foreground mask. Start with background contrast and connected components. Mark merged outlines for review.
3. **Features.** Measure approximate shape, dominant colors, stripe spacing, cuff texture and distinctive landmarks. Retain original photos only if the owner chooses to.
4. **Retrieval.** Filter impossible candidates using known attributes and retrieve visually similar registered items. A later version can add locally computed image embeddings.
5. **Assignment.** Match the entire checkpoint together so the same registered sock cannot occupy two detections. Include an unmatched option.
6. **Review.** Show the top candidates, conflicting attributes and source images. A generic black sock with no distinguishing feature must remain ambiguous.
7. **Feedback.** Record accepted, rejected and undecided comparisons separately. Recompute downstream claims after corrections.

Evaluate on different laundry days, lighting and orientations. Keep burst photos together in a single split. Measure count error, top-three retrieval, false individual identifications and how often the system abstains. For the identical-sock challenge, an unsupported confident ID is a failure even if it happens to guess correctly.

**Optional hardware.** Compare manual counts against a fixed downward-facing camera or a scale under the basket. A weight change may flag a discrepancy but wet laundry makes mass an unreliable identity signal. Treat appliance cycle completion as a timing signal only. Keep inspections to normal accessible areas. No automated appliance control or disassembly is needed.

## 8. Spatial intelligence and alternate histories

Draw a room as polygons with coordinates between zero and one. Store movable containers separately from fixed search zones. A bed can have an exposed surface, a gap against the wall and a space underneath. The duvet can move from the bed to a chair without changing its identity.

Build a small navigation graph connecting doors, work surfaces and inspection points. Use shortest-path distance for travel cost. Render a heat map by summing the probability of disjoint targets in a zone. Offer a sortable list with the same information. Never imply centimeter accuracy when the evidence only identifies a room.

### Counterfactual laboratory

The investigator selects a moment, forks the case and changes one assumption. Examples include counting at transfer, using a mesh laundry bag or separating the bedding.

- **Replay with added information.** Inject a hypothetical count of six at dryer intake. The possible loss interval becomes narrower under that assumption.
- **Replay with a different decision.** Compare checking the duvet first against the basket first on the same hidden scene. If D03 contains the sock and the prescribed searches succeed as scripted, the routes take 30 and 40 seconds respectively.
- **Simulate a prevention policy.** Run paired synthetic loads with and without a mesh bag. Expose the assumed escape rates, seed and number of trials. Report how much the result changes when those assumptions vary.

A branch has its own ID and an obvious **SIMULATED** banner. It cannot close the real case or train the household model. A replay can show the consequences of assumptions. It cannot establish that the dryer caused a historical loss.

## 9. Engineering architecture

Use a C# modular monolith with a Next.js client and PostgreSQL. This fits your existing stack and lets you build a real temporal graph without operating a separate graph database. The public case can ship first using a static fixture and a TypeScript reducer. Keep shared test vectors so the private C# implementation produces the same decisions.

| Component | Suggested implementation | Responsibility |
|---|---|---|
| Web client | Next.js, React, TypeScript | Workstation, timeline, local demo and camera capture |
| Visualization | Cytoscape.js, SVG, D3 scales | Relationship graph, room map and time axis |
| API | ASP.NET Core, OpenAPI, EF Core | Commands, authorization, queries and validation |
| Domain | C# class library | Reconciliation, case transitions and evidence rules |
| Persistence | PostgreSQL | Events, temporal edges, current projections and read models |
| Media | Private local storage or private object storage | Crops, original attachments and short-lived access |
| Background work | .NET hosted service and transactional outbox | Image jobs, refreshed rankings and reports |
| Vision extension | Python and OpenCV, optional ONNX inference | Segmentation, features and candidate retrieval |
| Tests | xUnit, Testcontainers, Playwright | Domain invariants, integration tests and complete investigations |

### Write path

1. Authenticate the household member. Resolve membership on the server.
2. Validate the command against the current case or load version.
3. In one transaction, append the event, update the immediate read model and insert any background job into the outbox.
4. Return the accepted version, event ID and changed summary.
5. A worker processes jobs using a stable job key. If a newer case version supersedes the job, discard the stale output.
6. Poll the case or use SignalR to refresh open views. Reconnect by fetching the latest version.

### Suggested repository

| Path | Contents |
|---|---|
| `apps/web/` | Routes, graph, floor plan, demo reducer, print stylesheet |
| `src/Sock.Api/` | Endpoints, authentication and request contracts |
| `src/Sock.Domain/` | Objects, commands, events, state transitions and matching |
| `src/Sock.Infrastructure/` | Database migrations, repositories, attachments and outbox |
| `src/Sock.Worker/` | Optional separately deployable job runner |
| `services/vision/` | Offline experiments and optional image worker |
| `fixtures/permanent-press/` | Scenario events, hidden outcomes and expected reports |
| `fixtures/blackout/` | Anonymous inventory and ambiguous matches |
| `tests/` | Unit, replay, database and browser suites |
| `docs/` | Ontology, assumptions, API examples and design decisions |

## 10. Persistence and contracts

Use opaque internal IDs and separate human-readable case numbers. Carry household identity through every private foreign key, including relationships and job records. Use timezone-aware timestamps and render them in the household's selected time zone.

| Table | Essential columns beyond household ID | Important constraint |
|---|---|---|
| objects | id, type, display_code, attributes, retired_at | Unique display code per household and type |
| edges | id, from_id, predicate, to_id, valid_from, valid_to, source_event_id | Valid half-open interval, typed endpoints |
| events | id, stream_id, version, kind, occurred_at, recorded_at, actor_id, payload, schema_version | Unique stream and version |
| checkpoints | id, load_id, stage, scope, complete, event_id | Scope required even for incomplete counts |
| observations | id, checkpoint_id, subject_id, group_id, quantity, evidence_id, status | Positive quantity, individual observation has quantity one |
| cases | id, load_id, subject_id, missing_quantity, status, disposition, version | One active case per load and subject |
| evidence | id, source_type, captured_at, media_key, deleted_at | Media optional, deletion leaves a redaction marker |
| inspections | id, case_id, target_id, method, coverage, outcome, event_id | Stable request key prevents duplicate processing |
| estimates | case_id, case_version, model_version, target_id, weight, reasons | Nonnegative weights normalized per snapshot |
| reports | id, case_id, revision, basis_version, body, issued_at | Unique revision per case |
| outbox | id, job_key, payload, attempts, available_at, completed_at | Unique job key |
| requests | actor_id, request_key, body_digest, response | Same key and body return the prior result |

Use object IDs for both individual and group case subjects. Index events by stream and version, sightings by subject and time, relationships in both directions, active cases by status and jobs by availability. Use a transaction or exclusion constraint to prevent overlapping active pair memberships. Preserve historical edge versions or rebuild them from events for knowledge-time queries.

### HTTP interface

All private routes share the prefix `/api/v1`. Mutating requests carry an idempotency key. Existing streams require an expected version, sent through `If-Match`. Return a conflict when a stale investigator attempts to change a case. Check idempotent retries before rejecting a stale version.

| Method and path | Purpose |
|---|---|
| POST /objects | Register a sock, group, appliance, container or place |
| POST /loads | Open a load and record the expected manifest |
| POST /loads/{id}/checkpoints | Record observations and reconcile if complete |
| GET /cases/{id} | Fetch discrepancy, available actions and latest version |
| GET /cases/{id}/graph?at=…&knownAt=… | Reconstruct event-time and knowledge-time state |
| GET /cases/{id}/recommendations | Return ranked targets, reasons and assumptions |
| POST /cases/{id}/inspections | Record a search outcome or candidate |
| POST /cases/{id}/identifications | Accept, reject or defer a proposed match |
| POST /events/{id}/corrections | Append a correction and invalidate dependent conclusions |
| POST /cases/{id}/branches | Start an isolated hypothetical replay |
| POST /cases/{id}/dispositions | Close or reopen with reason and evidence |
| GET /cases/{id}/reports/{revision} | Retrieve the corresponding dated briefing |

**Example inspection request** using display codes for readability.

```http
POST /api/v1/cases/C0042/inspections HTTP/1.1
Content-Type: application/json
Idempotency-Key: inspection-0042-basket-01
If-Match: "7"

{
  "targetId": "B02",
  "method": "empty_and_inspect",
  "coverage": "interior_and_rim",
  "outcome": "not_found",
  "occurredAt": "2026-12-20T22:35:00-06:00"
}
```

**Example response** with the scenario model applied on the server.

```json
{
  "caseId": "C0042",
  "version": 8,
  "eventId": "EV108",
  "status": "investigating",
  "model": "demo-v1",
  "nextAction": {
    "targetId": "D03",
    "instruction": "Unfold the cover and check both inside corners.",
    "probability": 0.5,
    "basis": ["E01", "E04", "E06", "EV108"]
  }
}
```

A reused request key with a changed body returns 409. A stale version returns 412 with the latest authorized version. An invalid transition returns 422 with the missing prerequisite. An inaccessible case returns 404 without revealing another household's inventory.

## 11. Intelligence products

Generate the first version from deterministic templates. Give each sentence a list of supporting event IDs. A later language model can polish the prose using only the approved claims. Reject any draft that introduces a new number, appliance, person or unsupported conclusion. Fall back to the template.

### Sample closing memorandum

> **Bureau of Textile Recovery · C0042 · Revision 1**  
> **Disposition — Recovered**  
> **Subject — S042, black crew, yellow heel repair**
>
> The subject entered W01 at 21:14 [E02]. The Bureau cannot establish whether the subject entered Y01 independently or already inside D03 [E03–E04]. At 22:31 the subject was absent from the folding surface [E05].
>
> An inspection of D03 located a sock with matching yellow stitching [E07]. The operator confirmed the repair against the intake photograph [E08]. All six socks are accounted for.
>
> The exact moment of concealment remains unknown. The Bureau withdraws its request to interview the dryer.
>
> **Recommendation**  
> Unfold bedding before opening a second investigation.

### Additional reports

- **Weekly situation report** covers active shortages, recoveries, median time to recovery and oldest unresolved pair.
- **Appliance review** shows incidents per 100 comparable loads, sample sizes, unresolved cases and whether an alternative appliance was ever observed.
- **Annual accountability report** compares estimated replacement value recovered against time spent, infrastructure costs and the cost of printing the report. State assumptions for hourly rates.
- **Certificate of reunification** prints the two sock portraits, separation duration and the operator's signature. Suppress this certificate for unresolved group identities.

## 12. Privacy and failure handling

Keep the public case entirely fictional. For private mode, collect the minimum information needed to track objects. A household member may use a pseudonym. Never infer guilt, score residents or publish a floor plan.

- Offer manual registration, local cropping and removal of image metadata. Keep raw photos out of logs and public assets.
- Restrict media to authorized household members. Validate file type and dimensions, reject oversized uploads and use private storage keys.
- Owners manage membership and deletion. Investigators record inspections. Viewers can read cases. Grant report export separately if reports contain images.
- Keep media outside the event stream so it can be deleted. Remove thumbnails, features and stored exports derived from deleted media. Replace links with a visible redaction marker.
- Support full household deletion, including queued jobs and a documented backup expiration period. A rebuild must respect deletion markers.
- If the photo worker fails, preserve the manual count and show the image as pending review. If the database is unavailable, keep unsent drafts clearly marked and avoid claiming that an inspection was saved.
- An offline retry must not count as another search. If two people close the same case simultaneously, one update wins and the other viewer sees the new disposition.

## 13. Verification plan

| Test | Expected result |
|---|---|
| Six enter, five fully identified at folding | One active individual case for S042 |
| Partial image shows five | Lower bound of five, no automatic shortage |
| Six anonymous black socks become five | One group shortage, no invented missing ID |
| Five black socks and a foreign red sock | One shortage and one unassigned surplus |
| Same negative search submitted twice | One inspection and one probability change |
| Empty basket with demo assumptions | D03 rises to 0.50 and B02 falls to 0.0625 |
| Candidate has a similar cuff but no visible repair | Review remains open until identity is confirmed |
| Evidence recorded after the replay cutoff | Hidden in historical knowledge mode |
| Duvet moves to a chair | Its contents move with it without duplicating probability |
| Operator attempts to place B02 inside itself | Rejected as a containment cycle |
| Incorrect recovery is overturned | Prior report retained, new revision and reopened case |
| Simulated branch finds the subject | Original investigation unchanged |
| Another household guesses a case ID | No case or attachment data returned |
| Worker restarts during report generation | One report revision for the requested basis version |

Property-based tests should generate transfers, late observations and corrections. Assert conservation of inventory except for explicit additions and removals, no duplicate assignment, no negative probabilities, normalized nonempty distributions and deterministic replay for a fixed event sequence and model version.

**Evaluation targets for the demo** are a complete keyboard-only investigation, no network dependency after initial load, a three-minute walkthrough and a visible source for every factual sentence. Profile graph expansion with 10,000 synthetic events. Start with a one-hop view bounded to 50 visible nodes and let the operator expand further. These are proposed acceptance targets, not measured results.

## 14. Build sequence

| Milestone | Build | Exit test |
|---|---|---|
| 1. The envelope | Static fixture, case header, timeline, evidence inspector and reset | A visitor can explain exactly where the evidence stops |
| 2. The investigation | Four search actions, probability reducer, comparison screen and printable disposition | Complete Permanent Press in multiple orders and reproduce the basket calculation |
| 3. The identity problem | Group counts, anonymous observations and Blackout | Resolve the count without naming a sock |
| 4. The household | .NET API, PostgreSQL, membership, manual registration and checkpoint reconciliation | Audit one real load from intake to folding with photos disabled |
| 5. The intelligence desk | Temporal graph, room map, corrections, case replay and revision history | Replay the same case before and after late evidence |
| 6. The laboratory | Optional camera pipeline, annotated examples and policy simulator | Compare against manual counts and a duvet-first search baseline |
| 7. The institution | Annual reports, fictional oversight hearings and After Hours entrance | Issue a defensible report on whether the Bureau should continue to exist |

### First coding session

1. Create a fixture with six sock IDs, D03, B02, W01, Y01, two rooms and E01–E06.
2. Implement a pure reducer with actions for selecting a time, inspecting a target, judging a candidate and resetting the case.
3. Write the empty-basket arithmetic test before drawing a graph.
4. Render a single case page with the discrepancy, a timeline and four inspection buttons. Use simple evidence cards until the photos exist.
5. Add the E07 discovery and E08 confirmation. Render the memorandum from accepted evidence.
6. Have someone else play it. Ask where the sock was last definitely seen, why the duvet was recommended and whether the dryer was responsible. If they cannot distinguish those answers, revise the evidence display.

### Further escalation, once the core works

- **Parliamentary inquiry.** Generate a hearing transcript where every answer is a query against the event log. Allow an investigator to subpoena a basket's complete movement history.
- **International cooperation.** Two consenting fictional households exchange anonymized descriptions of unmatched socks after a shared laundry-room incident. Require both parties to approve a proposed match.
- **Historical atlas.** Animate a year of household migrations, censored observations and periods of prolonged drawer residency.
- **Budget committee.** Let the operator defund individual subsystems and rerun the benchmark to discover which ones ever helped find a sock.
- **External audit.** Put a single button on the review board labeled “What if we had just checked the duvet?” Compute the minutes, searches and infrastructure expense that could have been avoided on the scripted cases.

## 15. The public demonstration

Open the envelope. Show the missing sock. Let the visitor blame the dryer. Open its history and reveal the missing comparison group. Rewind to the uncounted transfer. Expand the load, follow the duvet to the bedroom and inspect both corners. Confirm the yellow repair. Issue the correction.

Then open Blackout. Six identical socks, five remaining. Ask the system which one is missing.

> **The Bureau does not possess sufficient evidence to identify the individual.**
>
> **The Bureau has nevertheless prepared a report.**
