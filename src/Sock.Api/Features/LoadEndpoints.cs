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
                                 where c.LoadId == loadId orderby c.Sequence
                                 select new { c, location = loc == null ? null : loc.DisplayCode, evidence = ev == null ? null : ev.Code }).ToListAsync();
        var cases = await db.Cases.Where(c => c.LoadId == loadId).OrderBy(c => c.Number)
            .Select(c => new { c.Id, c.Number, c.Status, c.Disposition, c.SubjectKind, c.MissingQuantity, c.Version }).ToListAsync();
        return new
        {
            id = o.Id, displayCode = o.DisplayCode, stage = l.Stage, skippedStages = l.SkippedStages, version = l.Version,
            openedAt = Clock.Local(l.OpenedAt, tz),
            manifest = new { expected = slots.Count, slots, travelers },
            checkpoints = checkpoints.Select(x => new
            {
                sequence = x.c.Sequence, label = Labels.Checkpoint(x.c.Sequence), stage = x.c.Stage, scope = x.c.Scope,
                complete = x.c.Complete, location = x.location, evidence = x.evidence,
                occurredAt = Clock.Local(x.c.OccurredAt, tz), result = Json.Read<CheckpointResult>(x.c.Result),
            }),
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

            Edge Manifest(SockObject item) => new()
            {
                Id = Guid.NewGuid(), HouseholdId = h, FromId = item.Id, FromType = item.Type, Predicate = Predicates.ManifestedIn,
                ToId = o.Id, ToType = ObjectTypes.Load, ValidFrom = at, SourceEventId = ev.Id,
            };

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

    static async Task<CommandResult> Checkpoint(SockDb db, string idOrCode, CommandContext<RecordCheckpoint> ctx)
    {
        var b = ctx.Body;
        var h = ctx.Actor.HouseholdId;
        var loadObj = await ResolveLoad(db, idOrCode);
        var load = await db.Loads.SingleAsync(l => l.Id == loadObj.Id);
        if (ctx.ExpectedVersion != load.Version) throw ApiError.Stale(load.Version);

        // Stage rules: forward only, explicit skips, nothing after reconciliation.
        var stage = b.Stage == "intake" ? LoadStages.Planned : b.Stage;
        if (stage is null || stage == LoadStages.Reconciled || LoadStages.IndexOf(stage) < 0)
            throw ApiError.BadRequest("stage must be intake (planned), washing, transferring, drying or folding.");
        if (load.Stage == LoadStages.Reconciled) throw ApiError.Unprocessable($"Load {loadObj.DisplayCode} is already reconciled.");
        if (LoadStages.IndexOf(stage) < LoadStages.IndexOf(load.Stage))
            throw ApiError.Unprocessable($"A {stage} checkpoint cannot follow the {load.Stage} stage. Record a correction instead.", "correction (milestone 5)");
        if (load.SkippedStages.Contains(stage)) throw ApiError.Unprocessable($"The {stage} stage was recorded as skipped for this load.");
        foreach (var skip in b.SkippedStages ?? [])
        {
            var i = LoadStages.IndexOf(skip);
            if (i <= LoadStages.IndexOf(load.Stage) || i >= LoadStages.IndexOf(stage))
                throw ApiError.BadRequest($"Skipped stage '{skip}' must lie between the current stage and {stage}.");
            if (!load.SkippedStages.Contains(skip)) load.SkippedStages = [.. load.SkippedStages, skip];
        }
        var scope = (b.Scope ?? "").Trim();
        if (scope.Length is 0 or > 200) throw ApiError.BadRequest("scope is required even for an incomplete count, for example \"whole basket\" or \"photo of the folding surface\".");
        if (b.Complete is null) throw ApiError.BadRequest("complete is required: was every item in scope counted?");
        var at = b.OccurredAt ?? ctx.Now;
        if (at > ctx.Now.AddMinutes(5)) throw ApiError.BadRequest("A checkpoint cannot occur in the future.");
        var previous = await db.Checkpoints.Where(c => c.LoadId == load.Id).OrderByDescending(c => c.Sequence).FirstOrDefaultAsync();
        if (previous is not null && at < previous.OccurredAt)
            throw ApiError.Unprocessable("Checkpoints are recorded in order. This one occurred before the previous checkpoint.", "correction (milestone 5)");
        SockObject? location = b.LocationId is null ? null
            : await Objects.Resolve(db, b.LocationId, "locationId", ObjectTypes.Appliance, ObjectTypes.Container, ObjectTypes.Place, ObjectTypes.Garment);

        // The manifest as domain slots.
        var slotRows = await db.ManifestSlots.Where(s => s.LoadId == load.Id).OrderBy(s => s.Slot).ToListAsync();
        var groupEdges = await (from e in db.Edges join g in db.Objects on e.ToId equals g.Id
                                where e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group && e.ValidTo == null
                                select new { e.FromId, g.Id, g.DisplayCode }).ToListAsync();
        var groupsOf = groupEdges.GroupBy(x => x.FromId).ToDictionary(g => g.Key, g => g.Select(x => x.DisplayCode).ToList());
        var codes = await db.Objects.Where(o => slotRows.Select(s => s.SubjectId).Contains(o.Id) || slotRows.Select(s => s.GroupId).Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.DisplayCode);
        var manifest = slotRows.Select(s => s.SubjectId is { } sid
            ? new DomainSlot(s.Slot, codes[sid], groupsOf.GetValueOrDefault(sid) ?? [])
            : new DomainSlot(s.Slot, null, [codes[s.GroupId!.Value]])).ToList();
        var anonymousGroups = manifest.Where(s => s.SubjectId is null).SelectMany(s => s.Groups).ToHashSet();
        var individualCodes = manifest.Where(s => s.SubjectId is not null).Select(s => s.SubjectId!).ToHashSet();

        // Observations: one domain observation per counted unit.
        var evidence = await HouseholdEndpoints.NewEvidence(db, ctx.Actor, "manual_count",
            b.Note ?? $"{(b.Complete.Value ? "Complete" : "Partial")} {stage} count of {loadObj.DisplayCode}: {scope}.", at, ctx.Now);
        var checkpoint = new CheckpointRecord
        {
            Id = Guid.NewGuid(), HouseholdId = h, LoadId = load.Id, Sequence = (previous?.Sequence ?? 0) + 1, Stage = stage,
            Scope = scope, Complete = b.Complete.Value, LocationId = location?.Id, EvidenceId = evidence.Id, OccurredAt = at,
        };
        var records = new List<(ObservationRecord Row, List<string> UnitIds)>();
        var domainObs = new List<DomainObservation>();
        var inputs = b.Observations ?? [];
        if (inputs.Length > 500) throw ApiError.BadRequest("At most 500 observation lines per checkpoint.");
        for (var i = 0; i < inputs.Length; i++)
        {
            var x = inputs[i];
            var qty = x.Quantity ?? 1;
            if (qty is < 1 or > 200) throw ApiError.BadRequest($"observations[{i}].quantity must be between 1 and 200.");
            var row = new ObservationRecord
            {
                Id = Guid.NewGuid(), HouseholdId = h, CheckpointId = checkpoint.Id, Quantity = qty,
                Description = x.Description?.Trim() is { Length: > 0 } d ? d[..Math.Min(d.Length, 200)] : null, EvidenceId = evidence.Id,
            };
            string group;
            string? subjectCode = null;
            if (x.SubjectId is not null)
            {
                var sock = await Objects.Resolve(db, x.SubjectId, $"observations[{i}].subjectId", ObjectTypes.Sock);
                if (qty != 1) throw ApiError.BadRequest($"observations[{i}]: an identified sock has quantity one.");
                if (records.Any(r => r.Row.SubjectId == sock.Id)) throw ApiError.BadRequest($"{sock.DisplayCode} is listed twice in one checkpoint.");
                row.Kind = "identified"; row.SubjectId = sock.Id; subjectCode = sock.DisplayCode;
                // A registered sock that the manifest only knows anonymously fills a slot of its group.
                group = individualCodes.Contains(sock.DisplayCode) ? ""
                    : groupsOf.GetValueOrDefault(sock.Id)?.FirstOrDefault(anonymousGroups.Contains) ?? UnknownGroup;
            }
            else if (x.GroupId is not null)
            {
                var g = await Objects.Resolve(db, x.GroupId, $"observations[{i}].groupId", ObjectTypes.Group);
                row.Kind = "group"; row.GroupId = g.Id; group = g.DisplayCode;
            }
            else if (x.Kind is "unknown")
            {
                row.Kind = "unknown"; group = UnknownGroup;
            }
            else if (x.Kind is "unspecified")
            {
                row.Kind = "unspecified"; group = AnyGroup;
            }
            else throw ApiError.BadRequest($"observations[{i}] needs a subjectId, a groupId, or kind \"unknown\" (a sock that matches nothing registered) or \"unspecified\" (counted without checking identity).");

            var units = new List<string>();
            for (var k = 0; k < qty; k++)
            {
                var id = $"o{i}.{k}";
                units.Add(id);
                domainObs.Add(group == "" ? new DomainObservation(id, SubjectId: subjectCode) : new DomainObservation(id, Group: group));
            }
            records.Add((row, units));
        }

        var result = Reconciler.Reconcile(manifest, new Sock.Domain.Checkpoint(checkpoint.Complete, domainObs));
        var surplusIds = result.SurplusObservations.ToHashSet();
        foreach (var (row, units) in records)
        {
            row.UnassignedQuantity = checkpoint.Complete ? units.Count(surplusIds.Contains) : 0;
            row.Status = !checkpoint.Complete ? ObservationStatus.Partial : row.UnassignedQuantity > 0 ? ObservationStatus.Unassigned : ObservationStatus.Matched;
            db.Observations.Add(row);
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

        load.Stage = stage;
        load.Version++;
        var ev = EventLog.Append(db, h, load.Id, load.Version, "CheckpointRecorded",
            new { sequence = checkpoint.Sequence, stage, scope, complete = checkpoint.Complete, evidence = evidence.Code, result = stored },
            ctx.Actor.MemberId, at, ctx.Now);
        checkpoint.EventId = ev.Id;
        db.Checkpoints.Add(checkpoint);
        await db.SaveChangesAsync();

        var changes = checkpoint.Complete ? await ApplyToCases(db, load, loadObj, checkpoint, result, manifest, slotRows, ctx) : new CaseChanges();
        if (checkpoint.Complete && await CaseOps.MaybeReconcileLoad(db, load.Id))
        {
            load.Version++;
            EventLog.Append(db, h, load.Id, load.Version, "LoadReconciled", new { checkpoint = checkpoint.Sequence }, ctx.Actor.MemberId, at, ctx.Now);
        }
        await db.SaveChangesAsync();

        return new CommandResult(201, new
        {
            load = loadObj.DisplayCode, loadVersion = load.Version, loadStage = load.Stage, eventId = ev.Id,
            checkpoint = new { sequence = checkpoint.Sequence, label = Labels.Checkpoint(checkpoint.Sequence), stage, scope, complete = checkpoint.Complete, evidence = evidence.Code, result = stored },
            cases = changes,
        }, load.Version, $"/api/v1/loads/{load.Id}");
    }

    public sealed class CaseChanges
    {
        public List<string> Opened { get; } = [];
        public List<string> Updated { get; } = [];
        public List<string> Refined { get; } = [];
        public List<string> Closed { get; } = [];
        public List<string> Unchanged { get; } = [];
    }

    /// <summary>
    /// One active case per load and subject. A repeated count never opens a second case; a
    /// newly available individual ID refines an existing group case; a balanced count closes
    /// whatever it accounts for.
    /// </summary>
    static async Task<CaseChanges> ApplyToCases(SockDb db, Load load, SockObject loadObj, CheckpointRecord cp, ReconcileResult r,
        List<DomainSlot> manifest, List<ManifestSlotRecord> slotRows, CommandContext<RecordCheckpoint> ctx)
    {
        var changes = new CaseChanges();
        var h = ctx.Actor.HouseholdId;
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

                var sockGroups = await db.Edges.Where(e => e.FromId == sockId && e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group && e.ValidTo == null)
                    .Select(e => e.ToId).ToListAsync();
                var groupCase = active.FirstOrDefault(c => c.SubjectKind == "group" && sockGroups.Contains(c.SubjectId) && !touched.Contains(c.Id));
                if (groupCase is not null && groupCase.MissingQuantity == 1)
                {
                    groupCase.SubjectId = sockId;
                    groupCase.SubjectKind = "individual";
                    CaseOps.Bump(db, groupCase, "CaseRefined", new { basis, subject = slot }, ctx.Actor, cp.OccurredAt, ctx.Now);
                    touched.Add(groupCase.Id);
                    changes.Refined.Add(Db.CaseNumber(groupCase.Number));
                    continue;
                }
                if (groupCase is not null)
                {
                    groupCase.MissingQuantity--;
                    CaseOps.Bump(db, groupCase, "ShortageUpdated", new { basis, missingQuantity = groupCase.MissingQuantity, refinedTo = slot }, ctx.Actor, cp.OccurredAt, ctx.Now);
                    touched.Add(groupCase.Id);
                    changes.Updated.Add(Db.CaseNumber(groupCase.Number));
                }
                var opened = await CaseOps.Open(db, h, load.Id, sockId, "individual", 1, cp, ctx.Actor, ctx.Now, new { basis, subject = slot });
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
                var opened = await CaseOps.Open(db, h, load.Id, subject.Id, kind, r.Shortage, cp, ctx.Actor, ctx.Now,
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
                    CaseOps.Bump(db, existing, "ShortageUpdated", new { basis, missingQuantity = r.Shortage }, ctx.Actor, cp.OccurredAt, ctx.Now);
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
            await CaseOps.Close(db, c, Dispositions.CountReconciled,
                new { reason = Dispositions.CountReconciled, basis, evidence = (await db.Evidence.SingleAsync(e => e.Id == cp.EvidenceId)).Code },
                ctx.Actor, cp.OccurredAt, ctx.Now);
            changes.Closed.Add(Db.CaseNumber(c.Number));
        }
        return changes;
    }
}
