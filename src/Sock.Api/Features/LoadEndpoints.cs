using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Domain;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;
using DomainObservation = Sock.Domain.Observation;
using DomainSlot = Sock.Domain.ManifestSlot;

namespace Sock.Api.Features;

public sealed record GroupQuantity(string? GroupId, int Quantity);
public sealed record OpenLoad(string? DisplayCode, string[]? Socks, GroupQuantity[]? Groups, string[]? Travelers, DateTimeOffset? OccurredAt);

public sealed record ObservationInput(string? SubjectId, string? GroupId, string? Kind, int? Quantity, string? Description);
public sealed record RecordCheckpoint(
    string? Stage, string? Scope, bool? Complete, string? LocationId, DateTimeOffset? OccurredAt,
    string? Note, string[]? SkippedStages, ObservationInput[]? Observations);

public static class LoadEndpoints
{
    const string UnknownGroup = "\u0000unknown"; // fits no slot: an unregistered or foreign sock
    const string AnyGroup = "*";                 // fits any slot: "a sock", identity not checked

    public static async Task<object> View(SockDb db, Guid loadId, string tz)
    {
        var o = await db.Objects.SingleAsync(x => x.Id == loadId);
        var l = await db.Loads.SingleAsync(x => x.Id == loadId);
        var slots = await (from s in db.ManifestSlots
                           join subj in db.Objects on s.SubjectId equals subj.Id into sj from subj in sj.DefaultIfEmpty()
                           join g in db.Objects on s.GroupId equals g.Id into gj from g in gj.DefaultIfEmpty()
                           where s.LoadId == loadId orderby s.Slot
                           select new { s.Slot, subject = subj == null ? null : subj.DisplayCode, @group = g == null ? null : g.DisplayCode }).ToListAsync();
        var travelers = await (from e in db.Edges join t in db.Objects on e.FromId equals t.Id
                               where e.ToId == loadId && e.Predicate == Predicates.ManifestedIn
                                     && (t.Type == ObjectTypes.Garment || t.Type == ObjectTypes.Container)
                               orderby t.DisplayCode select new { t.DisplayCode, t.Type }).ToListAsync();
        var checkpoints = await (from c in db.Checkpoints
                                 join loc in db.Objects on c.LocationId equals loc.Id into lj from loc in lj.DefaultIfEmpty()
                                 join ev in db.Evidence on c.EvidenceId equals ev.Id into ej from ev in ej.DefaultIfEmpty()
                                 where c.LoadId == loadId
                                 select new { c, location = loc == null ? null : loc.DisplayCode, evidence = ev == null ? null : ev.Code }).ToListAsync();
        var corrections = await db.Corrections.Where(x => checkpoints.Select(c => c.c.EventId).Contains(x.TargetEventId)).ToListAsync();
        var cases = await db.Cases.Where(c => c.LoadId == loadId).OrderBy(c => c.Number)
            .Select(c => new { c.Id, c.Number, c.Status, c.Disposition, c.SubjectKind, c.MissingQuantity, c.Version }).ToListAsync();
        var current = checkpoints.Where(x => x.c.SupersededAt == null).ToList();
        object Row(CheckpointRecord c, string? location, string? evidence)
        {
            var correction = corrections.FirstOrDefault(k => k.TargetEventId == c.EventId);
            return new
            {
                sequence = c.Sequence, revision = c.Revision, label = Labels.Checkpoint(c.Sequence), stage = c.Stage, scope = c.Scope,
                complete = c.Complete, location, evidence, eventId = c.EventId,
                occurredAt = Clock.Local(c.OccurredAt, tz), recordedAt = Clock.Local(c.RecordedAt, tz),
                minutesLate = (int)Math.Max(0, (c.RecordedAt - c.OccurredAt).TotalMinutes),
                // Entered after a count that happened later than it did.
                late = current.Any(o => o.c.Sequence < c.Sequence && o.c.OccurredAt > c.OccurredAt),
                result = Json.Read<CheckpointResult>(c.Result),
                supersededAt = c.SupersededAt is { } sAt ? Clock.Local(sAt, tz) : (DateTimeOffset?)null,
                correction = correction is null ? null : new { correction.Id, correction.Action, correction.Reason },
            };
        }
        return new
        {
            id = o.Id, displayCode = o.DisplayCode, stage = l.Stage, skippedStages = l.SkippedStages, version = l.Version,
            openedAt = Clock.Local(l.OpenedAt, tz),
            manifest = new { expected = slots.Count, slots, travelers },
            // Current counts in the order they happened; earlier revisions are kept under history.
            checkpoints = current.OrderBy(x => x.c.OccurredAt).ThenBy(x => x.c.Sequence).Select(x => Row(x.c, x.location, x.evidence)),
            history = checkpoints.Where(x => x.c.SupersededAt != null).OrderBy(x => x.c.Sequence).ThenBy(x => x.c.Revision).Select(x => Row(x.c, x.location, x.evidence)),
            cases = cases.Select(c => new { c.Id, number = Db.CaseNumber(c.Number), c.Status, c.Disposition, c.SubjectKind, c.MissingQuantity, c.Version }),
        };
    }

    static async Task<string> Tz(SockDb db, Guid household) => (await db.Households.SingleAsync(h => h.Id == household)).TimeZone;

    public static async Task<SockObject> ResolveLoad(SockDb db, string idOrCode)
    {
        try { return await Objects.Resolve(db, idOrCode, "load", ObjectTypes.Load); }
        catch (ApiError) { throw ApiError.NotFound(); }
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/loads", async (HttpContext http, SockDb db) =>
        {
            var tz = await Tz(db, Actor.From(http.User).HouseholdId);
            var loads = await (from l in db.Loads join o in db.Objects on l.Id equals o.Id orderby l.OpenedAt descending
                               select new { l.Id, o.DisplayCode, l.Stage, l.Version, l.OpenedAt }).ToListAsync();
            return Results.Ok(loads.Select(l => new { l.Id, l.DisplayCode, l.Stage, l.Version, openedAt = Clock.Local(l.OpenedAt, tz) }));
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/loads/{idOrCode}", async (HttpContext http, string idOrCode, SockDb db) =>
        {
            SockObject o;
            try { o = await ResolveLoad(db, idOrCode); } catch (ApiError e) { return e.ToResult(); }
            var version = (await db.Loads.SingleAsync(l => l.Id == o.Id)).Version;
            http.Response.Headers.ETag = $"\"{version}\"";
            return Results.Ok(await View(db, o.Id, await Tz(db, o.HouseholdId)));
        }).RequireAuthorization(Policies.Viewer);

        api.MapPost("/loads", (HttpContext http, Commands commands, SockDb db) => commands.Run<OpenLoad>(http, async ctx =>
        {
            var b = ctx.Body;
            var code = Objects.NormalizeCode(b.DisplayCode);
            if (await db.Objects.AnyAsync(o => o.Type == ObjectTypes.Load && o.DisplayCode == code))
                throw ApiError.Conflict($"Load {code} is already open.");
            var at = b.OccurredAt ?? ctx.Now;
            var h = ctx.Actor.HouseholdId;
            var o = new SockObject { Id = Guid.NewGuid(), HouseholdId = h, Type = ObjectTypes.Load, DisplayCode = code, Version = 1, CreatedAt = ctx.Now };
            var load = new Load { Id = o.Id, HouseholdId = h, Stage = LoadStages.Planned, Version = 1, OpenedAt = at };
            db.Objects.Add(o);
            db.Loads.Add(load);
            var ev = EventLog.Append(db, h, o.Id, 1, "LoadPlanned", new { displayCode = code, b.Socks, b.Groups, b.Travelers }, ctx.Actor.MemberId, at, ctx.Now);

            Edge Manifest(SockObject item) => EdgeHistory.New(h, item, Predicates.ManifestedIn, o, at, ctx.Now, ev.Id);

            var slots = 0;
            foreach (var s in (b.Socks ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var sock = await Objects.Resolve(db, s, "socks", ObjectTypes.Sock);
                if (sock.RetiredAt is not null) throw ApiError.Unprocessable($"{sock.DisplayCode} is retired and cannot enter a load.");
                db.ManifestSlots.Add(new ManifestSlotRecord { Id = Guid.NewGuid(), HouseholdId = h, LoadId = o.Id, Slot = sock.DisplayCode, SubjectId = sock.Id });
                db.Edges.Add(Manifest(sock));
                slots++;
            }
            foreach (var g in b.Groups ?? [])
            {
                var group = await Objects.Resolve(db, g.GroupId, "groups.groupId", ObjectTypes.Group);
                if (g.Quantity is < 1 or > 200) throw ApiError.BadRequest("Group quantity must be between 1 and 200.");
                if (db.ManifestSlots.Local.Any(x => x.LoadId == o.Id && x.GroupId == group.Id && x.SubjectId == null))
                    throw ApiError.BadRequest($"List group {group.DisplayCode} once with its total quantity.");
                for (var i = 1; i <= g.Quantity; i++)
                    db.ManifestSlots.Add(new ManifestSlotRecord { Id = Guid.NewGuid(), HouseholdId = h, LoadId = o.Id, Slot = $"{group.DisplayCode}#{i}", GroupId = group.Id });
                db.Edges.Add(Manifest(group));
                slots += g.Quantity;
            }
            if (slots == 0) throw ApiError.BadRequest("A load needs at least one expected sock: list socks or group quantities.");
            foreach (var t in (b.Travelers ?? []).Distinct(StringComparer.OrdinalIgnoreCase))
                db.Edges.Add(Manifest(await Objects.Resolve(db, t, "travelers", ObjectTypes.Garment, ObjectTypes.Container)));

            await db.SaveChangesAsync();
            return new CommandResult(201, await View(db, o.Id, await Tz(db, h)), 1, $"/api/v1/loads/{o.Id}");
        })).RequireAuthorization(Policies.Investigator);

        api.MapPost("/loads/{idOrCode}/checkpoints", (HttpContext http, string idOrCode, Commands commands, SockDb db) =>
            commands.Run<RecordCheckpoint>(http, ctx => Checkpoint(db, idOrCode, ctx),
                async () => (await db.Objects.AsNoTracking().Where(o => o.Type == ObjectTypes.Load && (o.DisplayCode == idOrCode.ToUpper() || o.Id.ToString() == idOrCode))
                    .Join(db.Loads, o => o.Id, l => l.Id, (o, l) => (int?)l.Version).FirstOrDefaultAsync()),
                requireVersion: true)).RequireAuthorization(Policies.Investigator);

        api.MapGet("/intake", async (SockDb db) =>
        {
            var queue = await (from ob in db.Observations
                               join cp in db.Checkpoints on ob.CheckpointId equals cp.Id
                               join lo in db.Objects on cp.LoadId equals lo.Id
                               join s in db.Objects on ob.SubjectId equals s.Id into sj from s in sj.DefaultIfEmpty()
                               join g in db.Objects on ob.GroupId equals g.Id into gj from g in gj.DefaultIfEmpty()
                               where ob.Status == ObservationStatus.Unassigned
                               orderby cp.OccurredAt
                               select new
                               {
                                   ob.Id, load = lo.DisplayCode, checkpoint = cp.Sequence, ob.Kind, quantity = ob.UnassignedQuantity,
                                   subject = s == null ? null : s.DisplayCode, @group = g == null ? null : g.DisplayCode, ob.Description,
                               }).ToListAsync();
            return Results.Ok(queue);
        }).RequireAuthorization(Policies.Viewer);
    }

    /// <summary>The load's manifest as domain slots, with the group memberships needed to read observations.</summary>
    internal sealed record ManifestContext(
        List<ManifestSlotRecord> SlotRows, List<DomainSlot> Manifest, Dictionary<Guid, List<string>> GroupsOf,
        HashSet<string> AnonymousGroups, HashSet<string> IndividualCodes);

    internal static async Task<ManifestContext> ReadManifest(SockDb db, Guid loadId)
    {
        var slotRows = await db.ManifestSlots.Where(s => s.LoadId == loadId).OrderBy(s => s.Slot).ToListAsync();
        var groupEdges = await (from e in db.Edges.Current() join g in db.Objects on e.ToId equals g.Id
                                where e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group
                                select new { e.FromId, g.DisplayCode }).ToListAsync();
        var groupsOf = groupEdges.GroupBy(x => x.FromId).ToDictionary(g => g.Key, g => g.Select(x => x.DisplayCode).ToList());
        var ids = slotRows.Select(s => s.SubjectId).Concat(slotRows.Select(s => s.GroupId)).Where(x => x.HasValue).Select(x => x!.Value).ToList();
        var codes = await db.Objects.Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.DisplayCode);
        var manifest = slotRows.Select(s => s.SubjectId is { } sid
            ? new DomainSlot(s.Slot, codes[sid], groupsOf.GetValueOrDefault(sid) ?? [])
            : new DomainSlot(s.Slot, null, [codes[s.GroupId!.Value]])).ToList();
        return new(slotRows, manifest, groupsOf,
            manifest.Where(s => s.SubjectId is null).SelectMany(s => s.Groups).ToHashSet(),
            manifest.Where(s => s.SubjectId is not null).Select(s => s.SubjectId!).ToHashSet());
    }

    /// <summary>One observation line, resolved: what was seen and how many.</summary>
    internal sealed record ObsLine(string Kind, Guid? SubjectId, string? SubjectCode, Guid? GroupId, string? GroupCode, int Quantity, string? Description);

    internal static async Task<List<ObsLine>> ParseObservations(SockDb db, ObservationInput[] inputs)
    {
        if (inputs.Length > 500) throw ApiError.BadRequest("At most 500 observation lines per checkpoint.");
        var lines = new List<ObsLine>();
        for (var i = 0; i < inputs.Length; i++)
        {
            var x = inputs[i];
            var qty = x.Quantity ?? 1;
            if (qty is < 1 or > 200) throw ApiError.BadRequest($"observations[{i}].quantity must be between 1 and 200.");
            var description = x.Description?.Trim() is { Length: > 0 } d ? d[..Math.Min(d.Length, 200)] : null;
            if (x.SubjectId is not null)
            {
                var sock = await Objects.Resolve(db, x.SubjectId, $"observations[{i}].subjectId", ObjectTypes.Sock);
                if (qty != 1) throw ApiError.BadRequest($"observations[{i}]: an identified sock has quantity one.");
                if (lines.Any(l => l.SubjectId == sock.Id)) throw ApiError.BadRequest($"{sock.DisplayCode} is listed twice in one checkpoint.");
                lines.Add(new("identified", sock.Id, sock.DisplayCode, null, null, 1, description));
            }
            else if (x.GroupId is not null)
            {
                var g = await Objects.Resolve(db, x.GroupId, $"observations[{i}].groupId", ObjectTypes.Group);
                lines.Add(new("group", null, null, g.Id, g.DisplayCode, qty, description));
            }
            else if (x.Kind is "unknown" or "unspecified") lines.Add(new(x.Kind, null, null, null, null, qty, description));
            else throw ApiError.BadRequest($"observations[{i}] needs a subjectId, a groupId, or kind \"unknown\" (a sock that matches nothing registered) or \"unspecified\" (counted without checking identity).");
        }
        return lines;
    }

    internal static async Task<List<ObsLine>> LinesFromRows(SockDb db, Guid checkpointId)
    {
        var rows = await db.Observations.Where(o => o.CheckpointId == checkpointId).OrderBy(o => o.Id).ToListAsync();
        var ids = rows.Select(r => r.SubjectId).Concat(rows.Select(r => r.GroupId)).Where(x => x.HasValue).Select(x => x!.Value).ToList();
        var codes = await db.Objects.Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.DisplayCode);
        return rows.Select(r => new ObsLine(r.Kind, r.SubjectId, r.SubjectId is { } s ? codes[s] : null,
            r.GroupId, r.GroupId is { } g ? codes[g] : null, r.Quantity, r.Description)).ToList();
    }

    /// <summary>Turns observation lines into rows and reconciles them against the manifest.</summary>
    internal static (ReconcileResult Result, CheckpointResult Stored, List<ObservationRecord> Rows) Reconcile(
        ManifestContext m, CheckpointRecord checkpoint, List<ObsLine> lines)
    {
        var records = new List<(ObservationRecord Row, List<string> Units)>();
        var domainObs = new List<DomainObservation>();
        for (var i = 0; i < lines.Count; i++)
        {
            var x = lines[i];
            var row = new ObservationRecord
            {
                Id = Guid.NewGuid(), HouseholdId = checkpoint.HouseholdId, CheckpointId = checkpoint.Id, Quantity = x.Quantity,
                Kind = x.Kind, SubjectId = x.SubjectId, GroupId = x.GroupId, Description = x.Description, EvidenceId = checkpoint.EvidenceId,
            };
            var group = x.Kind switch
            {
                // A registered sock that the manifest only knows anonymously fills a slot of its group.
                "identified" => m.IndividualCodes.Contains(x.SubjectCode!) ? ""
                    : m.GroupsOf.GetValueOrDefault(x.SubjectId!.Value)?.FirstOrDefault(m.AnonymousGroups.Contains) ?? UnknownGroup,
                "group" => x.GroupCode!,
                "unknown" => UnknownGroup,
                _ => AnyGroup,
            };
            var units = new List<string>();
            for (var k = 0; k < x.Quantity; k++)
            {
                var id = $"o{i}.{k}";
                units.Add(id);
                domainObs.Add(group == "" ? new DomainObservation(id, SubjectId: x.SubjectCode) : new DomainObservation(id, Group: group));
            }
            records.Add((row, units));
        }

        var result = Reconciler.Reconcile(m.Manifest, new Sock.Domain.Checkpoint(checkpoint.Complete, domainObs));
        var surplusIds = result.SurplusObservations.ToHashSet();
        foreach (var (row, units) in records)
        {
            row.UnassignedQuantity = checkpoint.Complete ? units.Count(surplusIds.Contains) : 0;
            row.Status = !checkpoint.Complete ? ObservationStatus.Partial : row.UnassignedQuantity > 0 ? ObservationStatus.Unassigned : ObservationStatus.Matched;
        }
        var summary = result.Status switch
        {
            ReconcileStatus.Partial => $"Partial count: at least {result.LowerBound} present. Absence cannot be inferred from an incomplete count.",
            ReconcileStatus.Balanced => $"All {result.ExpectedQuantity} accounted for.",
            ReconcileStatus.Surplus => $"All {result.ExpectedQuantity} accounted for, plus {result.Surplus} unassigned (intake queue).",
            _ => $"{result.Matched} of {result.ExpectedQuantity} accounted for: {result.Shortage} short"
                 + (result.SubjectKind == SubjectKind.Individual ? $" ({string.Join(", ", result.DefinitelyMissing)})." : $", identity unresolved among {result.PossiblyMissing.Count}.")
                 + (result.Surplus > 0 ? $" {result.Surplus} unassigned (intake queue)." : ""),
        };
        var stored = new CheckpointResult(result.Status.ToString().ToLowerInvariant(), result.ExpectedQuantity, result.ObservedQuantity,
            result.Matched, result.Shortage, result.Surplus, result.LowerBound, result.SubjectKind.ToString().ToLowerInvariant(),
            result.DefinitelyMissing, result.PossiblyMissing, summary);
        checkpoint.Result = Json.Write(stored);
        return (result, stored, records.Select(r => r.Row).ToList());
    }

    /// <summary>Checks that a count at this time and stage keeps the load's stages in occurrence order.</summary>
    internal static void RequireStageOrder(IEnumerable<CheckpointRecord> others, string stage, DateTimeOffset at)
    {
        var list = others.ToList();
        var before = list.Where(c => c.OccurredAt <= at).MaxBy(c => (c.OccurredAt, c.Sequence));
        var after = list.Where(c => c.OccurredAt > at).MinBy(c => (c.OccurredAt, c.Sequence));
        var i = LoadStages.IndexOf(stage);
        if ((before is not null && i < LoadStages.IndexOf(before.Stage)) || (after is not null && i > LoadStages.IndexOf(after.Stage)))
            throw ApiError.Unprocessable(
                $"A {stage} count at that time would put the load's stages out of order"
                + (before is not null ? $" (after {Labels.Checkpoint(before.Sequence)}, {before.Stage})" : "")
                + (after is not null ? $" (before {Labels.Checkpoint(after.Sequence)}, {after.Stage})" : "") + ".");
    }

    static async Task<CommandResult> Checkpoint(SockDb db, string idOrCode, CommandContext<RecordCheckpoint> ctx)
    {
        var b = ctx.Body;
        var h = ctx.Actor.HouseholdId;
        var loadObj = await ResolveLoad(db, idOrCode);
        var load = await db.Loads.SingleAsync(l => l.Id == loadObj.Id);
        if (ctx.ExpectedVersion != load.Version) throw ApiError.Stale(load.Version);

        var stage = b.Stage == "intake" ? LoadStages.Planned : b.Stage;
        if (stage is null || stage == LoadStages.Reconciled || LoadStages.IndexOf(stage) < 0)
            throw ApiError.BadRequest("stage must be intake (planned), washing, transferring, drying or folding.");
        var scope = (b.Scope ?? "").Trim();
        if (scope.Length is 0 or > 200) throw ApiError.BadRequest("scope is required even for an incomplete count, for example \"whole basket\" or \"photo of the folding surface\".");
        if (b.Complete is null) throw ApiError.BadRequest("complete is required: was every item in scope counted?");
        var at = b.OccurredAt ?? ctx.Now;
        if (at > ctx.Now.AddMinutes(5)) throw ApiError.BadRequest("A checkpoint cannot occur in the future.");
        if (at < load.OpenedAt) throw ApiError.Unprocessable("A checkpoint cannot occur before the load was opened.");

        var current = await db.Checkpoints.Where(c => c.LoadId == load.Id && c.SupersededAt == null).ToListAsync();
        var latest = current.MaxBy(c => (c.OccurredAt, c.Sequence));
        // A count that happened before the latest one is late evidence: it is placed where it
        // happened and attached to the load's cases, but the latest count still decides them.
        var late = latest is not null && at < latest.OccurredAt;
        if (load.SkippedStages.Contains(stage)) throw ApiError.Unprocessable($"The {stage} stage was recorded as skipped for this load.");
        if (late)
        {
            if (b.SkippedStages is { Length: > 0 }) throw ApiError.BadRequest("Skipped stages are recorded with the count that skips them, not with a late count.");
            RequireStageOrder(current, stage, at);
        }
        else
        {
            if (load.Stage == LoadStages.Reconciled) throw ApiError.Unprocessable($"Load {loadObj.DisplayCode} is already reconciled.");
            if (LoadStages.IndexOf(stage) < LoadStages.IndexOf(load.Stage))
                throw ApiError.Unprocessable($"A {stage} checkpoint cannot follow the {load.Stage} stage. If it happened earlier, give its real occurredAt; if a count was wrong, correct it.",
                    "occurredAt before the later checkpoint, or a correction");
            foreach (var skip in b.SkippedStages ?? [])
            {
                var i = LoadStages.IndexOf(skip);
                if (i <= LoadStages.IndexOf(load.Stage) || i >= LoadStages.IndexOf(stage))
                    throw ApiError.BadRequest($"Skipped stage '{skip}' must lie between the current stage and {stage}.");
                if (!load.SkippedStages.Contains(skip)) load.SkippedStages = [.. load.SkippedStages, skip];
            }
        }
        SockObject? location = b.LocationId is null ? null
            : await Objects.Resolve(db, b.LocationId, "locationId", ObjectTypes.Appliance, ObjectTypes.Container, ObjectTypes.Place, ObjectTypes.Garment);

        var manifest = await ReadManifest(db, load.Id);
        var lines = await ParseObservations(db, b.Observations ?? []);
        var evidence = await HouseholdEndpoints.NewEvidence(db, ctx.Actor, "manual_count",
            b.Note ?? $"{(b.Complete.Value ? "Complete" : "Partial")} {stage} count of {loadObj.DisplayCode}: {scope}.", at, ctx.Now);
        var sequence = (await db.Checkpoints.Where(c => c.LoadId == load.Id).MaxAsync(c => (int?)c.Sequence) ?? 0) + 1;
        var checkpoint = new CheckpointRecord
        {
            Id = Guid.NewGuid(), HouseholdId = h, LoadId = load.Id, Sequence = sequence, Stage = stage,
            Scope = scope, Complete = b.Complete.Value, LocationId = location?.Id, EvidenceId = evidence.Id, OccurredAt = at, RecordedAt = ctx.Now,
        };
        var (result, stored, rows) = Reconcile(manifest, checkpoint, lines);

        if (!late) load.Stage = stage;
        load.Version++;
        var ev = EventLog.Append(db, h, load.Id, load.Version, "CheckpointRecorded",
            new { sequence, stage, scope, complete = checkpoint.Complete, evidence = evidence.Code, late, result = stored },
            ctx.Actor.MemberId, at, ctx.Now);
        checkpoint.EventId = ev.Id;
        db.Checkpoints.Add(checkpoint);
        db.Observations.AddRange(rows);
        await db.SaveChangesAsync();

        var changes = new CaseChanges();
        if (late)
        {
            foreach (var c in await db.Cases.Where(c => c.LoadId == load.Id).OrderBy(c => c.Number).ToListAsync())
            {
                CaseOps.Annotate(db, c, "LateEvidenceAttached", new
                {
                    checkpoint = sequence, stage, evidence = evidence.Code, occurredAt = at,
                    minutesLate = (int)(ctx.Now - at).TotalMinutes, summary = stored.Summary,
                }, ctx.Actor, ctx.Now);
                changes.Annotated.Add(Db.CaseNumber(c.Number));
            }
        }
        else if (checkpoint.Complete)
        {
            changes = await ApplyToCases(db, load, loadObj, checkpoint, result, manifest.SlotRows, ctx.Actor, ctx.Now, closure: null);
            if (await CaseOps.MaybeReconcileLoad(db, load.Id))
            {
                load.Version++;
                EventLog.Append(db, h, load.Id, load.Version, "LoadReconciled", new { checkpoint = sequence }, ctx.Actor.MemberId, at, ctx.Now);
            }
        }
        await db.SaveChangesAsync();

        return new CommandResult(201, new
        {
            load = loadObj.DisplayCode, loadVersion = load.Version, loadStage = load.Stage, eventId = ev.Id, late,
            checkpoint = new { sequence, label = Labels.Checkpoint(sequence), stage, scope, complete = checkpoint.Complete, evidence = evidence.Code, result = stored },
            cases = changes,
            notice = late ? $"Entered late: {Labels.Checkpoint(sequence)} is placed at {Clock.Local(at, await Tz(db, h)):HH:mm}, where it happened. The latest count still decides the load's cases." : null,
        }, load.Version, $"/api/v1/loads/{load.Id}");
    }

    public sealed class CaseChanges
    {
        public List<string> Opened { get; } = [];
        public List<string> Updated { get; } = [];
        public List<string> Refined { get; } = [];
        public List<string> Closed { get; } = [];
        public List<string> Unchanged { get; } = [];
        public List<string> Annotated { get; } = [];
    }

    /// <summary>How cases that a count no longer supports are closed when a correction, not a recount, removed the shortage.</summary>
    internal sealed record CorrectionClosure(Guid CorrectionId, string EvidenceCode, string Reason);

    /// <summary>
    /// One active case per load and subject. A repeated count never opens a second case; a
    /// newly available individual ID refines an existing group case; a balanced count closes
    /// whatever it accounts for.
    /// </summary>
    internal static async Task<CaseChanges> ApplyToCases(SockDb db, Load load, SockObject loadObj, CheckpointRecord cp, ReconcileResult r,
        List<ManifestSlotRecord> slotRows, Actor actor, DateTimeOffset now, CorrectionClosure? closure)
    {
        var changes = new CaseChanges();
        var h = actor.HouseholdId;
        var active = await db.Cases.Where(c => c.LoadId == load.Id && c.Status != CaseStatuses.Closed).OrderBy(c => c.Number).ToListAsync();
        var touched = new HashSet<Guid>();
        var basis = new { checkpoint = cp.Sequence, stage = cp.Stage, expected = r.ExpectedQuantity, matched = r.Matched, shortage = r.Shortage };

        if (r.Status == ReconcileStatus.Short && r.SubjectKind == SubjectKind.Individual)
        {
            foreach (var slot in r.DefinitelyMissing)
            {
                var sockId = slotRows.Single(s => s.Slot == slot).SubjectId!.Value;
                var existing = active.FirstOrDefault(c => c.SubjectId == sockId);
                if (existing is not null) { touched.Add(existing.Id); changes.Unchanged.Add(Db.CaseNumber(existing.Number)); continue; }

                var sockGroups = await db.Edges.Where(e => e.FromId == sockId && e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group && e.ValidTo == null && e.SupersededAt == null)
                    .Select(e => e.ToId).ToListAsync();
                var groupCase = active.FirstOrDefault(c => c.SubjectKind == "group" && sockGroups.Contains(c.SubjectId) && !touched.Contains(c.Id));
                if (groupCase is not null && groupCase.MissingQuantity == 1)
                {
                    groupCase.SubjectId = sockId;
                    groupCase.SubjectKind = "individual";
                    CaseOps.Bump(db, groupCase, "CaseRefined", new { basis, subject = slot }, actor, cp.OccurredAt, now);
                    touched.Add(groupCase.Id);
                    changes.Refined.Add(Db.CaseNumber(groupCase.Number));
                    continue;
                }
                if (groupCase is not null)
                {
                    groupCase.MissingQuantity--;
                    CaseOps.Bump(db, groupCase, "ShortageUpdated", new { basis, missingQuantity = groupCase.MissingQuantity, refinedTo = slot }, actor, cp.OccurredAt, now);
                    touched.Add(groupCase.Id);
                    changes.Updated.Add(Db.CaseNumber(groupCase.Number));
                }
                var opened = await CaseOps.Open(db, h, load.Id, sockId, "individual", 1, cp, actor, now, new { basis, subject = slot });
                touched.Add(opened.Id);
                changes.Opened.Add(Db.CaseNumber(opened.Number));
            }
        }
        else if (r.Status == ReconcileStatus.Short)
        {
            var groupCode = r.Subject;
            SockObject subject = groupCode is not null && groupCode != "load"
                ? await db.Objects.SingleAsync(o => o.Type == ObjectTypes.Group && o.DisplayCode == groupCode)
                : loadObj;
            var kind = subject.Type == ObjectTypes.Group ? "group" : "load";
            var existing = active.FirstOrDefault(c => c.SubjectId == subject.Id);
            if (existing is null)
            {
                var opened = await CaseOps.Open(db, h, load.Id, subject.Id, kind, r.Shortage, cp, actor, now,
                    new { basis, subject = subject.DisplayCode, possiblyMissing = r.PossiblyMissing });
                touched.Add(opened.Id);
                changes.Opened.Add(Db.CaseNumber(opened.Number));
            }
            else
            {
                touched.Add(existing.Id);
                if (existing.MissingQuantity != r.Shortage)
                {
                    existing.MissingQuantity = r.Shortage;
                    CaseOps.Bump(db, existing, "ShortageUpdated", new { basis, missingQuantity = r.Shortage }, actor, cp.OccurredAt, now);
                    changes.Updated.Add(Db.CaseNumber(existing.Number));
                }
                else changes.Unchanged.Add(Db.CaseNumber(existing.Number));
            }
        }

        // Whatever this complete count accounts for is no longer short.
        var stillPossiblyMissing = r.PossiblyMissing.Select(slot => slotRows.Single(s => s.Slot == slot))
            .SelectMany(s => s.SubjectId is { } sid ? [sid] : new[] { s.GroupId!.Value }).ToHashSet();
        foreach (var c in active.Where(c => !touched.Contains(c.Id)))
        {
            var accounted = c.SubjectKind == "load" ? r.Shortage == 0 : !stillPossiblyMissing.Contains(c.SubjectId);
            if (!accounted) { changes.Unchanged.Add(Db.CaseNumber(c.Number)); continue; }
            if (closure is null)
                await CaseOps.Close(db, c, Dispositions.CountReconciled,
                    new { reason = Dispositions.CountReconciled, basis, evidence = (await db.Evidence.SingleAsync(e => e.Id == cp.EvidenceId)).Code },
                    actor, cp.OccurredAt, now);
            else
                await CaseOps.Close(db, c, Dispositions.FalseAlarm,
                    new { reason = Dispositions.FalseAlarm, via = "correction", correction = closure.CorrectionId, evidence = closure.EvidenceCode, note = closure.Reason, basis },
                    actor, now, now);
            changes.Closed.Add(Db.CaseNumber(c.Number));
        }
        return changes;
    }
}
