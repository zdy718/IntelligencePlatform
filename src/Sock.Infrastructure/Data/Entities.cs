namespace Sock.Infrastructure.Data;

// Every private row carries HouseholdId. Foreign keys between private rows are composite
// (household_id, id) so the database itself refuses a cross-household reference.

public interface IHouseholdOwned { Guid HouseholdId { get; } }

public sealed class Household
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string TimeZone { get; set; } = "UTC";
    public int NextCaseNumber { get; set; } = 1;
    public int NextEvidenceNumber { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public static class Roles
{
    public const string Owner = "owner";
    public const string Investigator = "investigator";
    public const string Viewer = "viewer";
    public static readonly string[] All = [Owner, Investigator, Viewer];
}

public sealed class Member : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public string Pseudonym { get; set; } = "";
    public string Role { get; set; } = Roles.Viewer;
    public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public static class ObjectTypes
{
    public const string Sock = "sock", Pair = "pair", Group = "group", Garment = "garment",
        Container = "container", Appliance = "appliance", Place = "place", Load = "load";
    public static readonly string[] Registrable = [Sock, Pair, Group, Garment, Container, Appliance, Place];
}

public sealed class SockObject : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public string Type { get; set; } = "";
    public string DisplayCode { get; set; } = "";
    public string Attributes { get; set; } = "{}"; // jsonb
    public int Version { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
}

public static class Predicates
{
    public const string MemberOf = "MEMBER_OF", ManifestedIn = "MANIFESTED_IN", LocatedIn = "LOCATED_IN", RecoveredFrom = "RECOVERED_FROM",
        Connects = "CONNECTS";
}

public sealed class Edge : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid FromId { get; set; }
    public string FromType { get; set; } = "";
    public string Predicate { get; set; } = "";
    public Guid ToId { get; set; }
    public string ToType { get; set; } = "";
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; } // half-open [from, to), occurrence time
    public Guid? SourceEventId { get; set; }
    // Record time. Ending or correcting an edge never edits it: the row is superseded and a
    // closed copy is added, so "what did we believe at 22:40" stays answerable.
    public DateTimeOffset RecordedAt { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public double? Weight { get; set; } // CONNECTS: walking time in seconds
}

public sealed class EventRecord : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid StreamId { get; set; }
    public int Version { get; set; }
    public string Kind { get; set; } = "";
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? ActorId { get; set; }
    public string Payload { get; set; } = "{}"; // jsonb
    public int SchemaVersion { get; set; } = 1;
}

public static class LoadStages
{
    public const string Planned = "planned", Washing = "washing", Transferring = "transferring",
        Drying = "drying", Folding = "folding", Reconciled = "reconciled";
    public static readonly string[] Order = [Planned, Washing, Transferring, Drying, Folding, Reconciled];
    public static int IndexOf(string stage) => Array.IndexOf(Order, stage);
}

public sealed class Load : IHouseholdOwned
{
    public Guid Id { get; set; } // same id as the load's row in objects
    public Guid HouseholdId { get; set; }
    public string Stage { get; set; } = LoadStages.Planned;
    public List<string> SkippedStages { get; set; } = [];
    public int Version { get; set; }
    public DateTimeOffset OpenedAt { get; set; }
}

public sealed class ManifestSlotRecord : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid LoadId { get; set; }
    public string Slot { get; set; } = "";
    public Guid? SubjectId { get; set; }
    public Guid? GroupId { get; set; }
}

public sealed class Evidence : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public string Code { get; set; } = ""; // E1, E2… per household
    public string SourceType { get; set; } = "manual_count";
    public string? Note { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid? RecordedBy { get; set; }
    public string? MediaKey { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}

public sealed class CheckpointRecord : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid LoadId { get; set; }
    public int Sequence { get; set; }
    public string Stage { get; set; } = "";
    public string Scope { get; set; } = "";
    public bool Complete { get; set; }
    public Guid? LocationId { get; set; }
    public Guid EventId { get; set; }
    public Guid? EvidenceId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public string Result { get; set; } = "{}"; // jsonb reconciliation summary
    public DateTimeOffset RecordedAt { get; set; }
    public int Revision { get; set; } = 1;     // CP3 rev 2 replaces CP3 rev 1; the label stays CP3
    public DateTimeOffset? SupersededAt { get; set; }
    public Guid? SupersededBy { get; set; }    // correction id
    public Guid? SupersedesId { get; set; }    // previous revision's row
}

public static class ObservationStatus
{
    public const string Matched = "matched", Unassigned = "unassigned", Partial = "lower_bound";
}

public sealed class ObservationRecord : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid CheckpointId { get; set; }
    public Guid? SubjectId { get; set; }
    public Guid? GroupId { get; set; }
    public string Kind { get; set; } = "identified"; // identified | group | unknown | unspecified
    public int Quantity { get; set; } = 1;
    public int UnassignedQuantity { get; set; }
    public string? Description { get; set; }
    public Guid? EvidenceId { get; set; }
    public string Status { get; set; } = ObservationStatus.Matched;
}

public static class CaseStatuses
{
    public const string Open = "open", Investigating = "investigating", CandidateFound = "candidate_found", Closed = "closed";
}

public static class Dispositions
{
    public const string Recovered = "recovered", CountReconciled = "count_reconciled", FalseAlarm = "false_alarm", WrittenOff = "written_off";
    public static readonly string[] All = [Recovered, CountReconciled, FalseAlarm, WrittenOff];
}

public sealed class CaseRecord : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public int Number { get; set; }
    public Guid LoadId { get; set; }
    public Guid SubjectId { get; set; }
    public string SubjectKind { get; set; } = "individual"; // individual | group | load
    public int MissingQuantity { get; set; }
    public string Status { get; set; } = CaseStatuses.Open;
    public string? Disposition { get; set; }
    public int Version { get; set; }
    public Guid OpenedCheckpointId { get; set; }
    public string? Candidate { get; set; } // jsonb: pending candidate awaiting identification
    public DateTimeOffset OpenedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public sealed class InspectionRecord : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid CaseId { get; set; }
    public Guid TargetId { get; set; }
    public string Method { get; set; } = "";
    public string Coverage { get; set; } = "";
    public int Scene { get; set; }
    public string Outcome { get; set; } = "not_found"; // not_found | candidate_found
    public Guid EventId { get; set; }
    public Guid ActorId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset? SupersededAt { get; set; }
    public Guid? SupersededBy { get; set; }
    public Guid? SupersedesId { get; set; }
}

public sealed class Estimate : IHouseholdOwned
{
    public Guid HouseholdId { get; set; }
    public Guid CaseId { get; set; }
    public int CaseVersion { get; set; }
    public string ModelVersion { get; set; } = "";
    public Guid? TargetId { get; set; }
    public string TargetKey { get; set; } = ""; // target id or "elsewhere"
    public int Rank { get; set; }
    public double Weight { get; set; }
    public string Reasons { get; set; } = "[]"; // jsonb
    public DateTimeOffset ComputedAt { get; set; }
}

public sealed class Report : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid CaseId { get; set; }
    public int Revision { get; set; }
    public int BasisVersion { get; set; }
    public string Body { get; set; } = "{}"; // jsonb
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }   // the declaration was withdrawn (case reopened)
    public DateTimeOffset? SupersededAt { get; set; }  // a newer revision restated it with more or corrected evidence
    public string? Note { get; set; }
}

/// <summary>The case as it stood after each version: the basis for replay and revision history.</summary>
public sealed class CaseVersion : IHouseholdOwned
{
    public Guid HouseholdId { get; set; }
    public Guid CaseId { get; set; }
    public int Version { get; set; }
    public string Kind { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Disposition { get; set; }
    public Guid SubjectId { get; set; }
    public string SubjectKind { get; set; } = "";
    public int MissingQuantity { get; set; }
    public string? Candidate { get; set; } // jsonb
    public Guid EventId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

public static class CorrectionActions
{
    public const string Retract = "retract", Amend = "amend";
}

/// <summary>A SUPERSEDES assertion: the corrected record and its replacement are both kept.</summary>
public sealed class Correction : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public Guid TargetEventId { get; set; }
    public Guid CorrectionEventId { get; set; }
    public string TargetKind { get; set; } = ""; // checkpoint | inspection | placement
    public string Action { get; set; } = CorrectionActions.Amend;
    public string Reason { get; set; } = "";
    public Guid EvidenceId { get; set; }
    public Guid ActorId { get; set; }
    public string Changes { get; set; } = "{}"; // jsonb
    public DateTimeOffset RecordedAt { get; set; }
}

public sealed class OutboxJob : IHouseholdOwned
{
    public Guid Id { get; set; }
    public Guid HouseholdId { get; set; }
    public string JobKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Payload { get; set; } = "{}"; // jsonb
    public int Attempts { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class IdempotentRequest : IHouseholdOwned
{
    public Guid HouseholdId { get; set; }
    public Guid ActorId { get; set; }
    public string RequestKey { get; set; } = "";
    public string BodyDigest { get; set; } = "";
    public int StatusCode { get; set; }
    public string Response { get; set; } = "{}"; // jsonb
    public DateTimeOffset CreatedAt { get; set; }
}
