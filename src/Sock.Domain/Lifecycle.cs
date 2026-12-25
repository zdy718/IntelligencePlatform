namespace Sock.Domain;

public enum CaseStatus { Open, Investigating, CandidateFound, Closed }

public enum CaseCommand
{
    StartInvestigation, RecordNegativeInspection, RecordCandidate, RejectMatch, DeferMatch, ConfirmMatch, Reopen,
    /// <summary>Close without a recovery (false alarm, written off, or a later count that balanced). Needs a reason.</summary>
    Close,
}

public sealed class TransitionException(string message) : InvalidOperationException(message);

/// <summary>Case state machine. Mirrors apps/web/src/core/lifecycle.ts; Close is used only by the household API.</summary>
public static class CaseLifecycle
{
    public static CaseStatus Transition(CaseStatus from, CaseCommand command, string? reason = null, string? evidenceId = null) =>
        command switch
        {
            CaseCommand.StartInvestigation or CaseCommand.RecordNegativeInspection => from switch
            {
                CaseStatus.Closed => throw new TransitionException("Case is closed"),
                CaseStatus.Open => CaseStatus.Investigating,
                _ => from,
            },
            CaseCommand.RecordCandidate => from switch
            {
                CaseStatus.Closed => throw new TransitionException("Case is closed"),
                CaseStatus.CandidateFound => throw new TransitionException("A candidate is already awaiting identification"),
                _ => CaseStatus.CandidateFound,
            },
            CaseCommand.RejectMatch => RequireCandidate(from, CaseStatus.Investigating),
            CaseCommand.DeferMatch => RequireCandidate(from, CaseStatus.CandidateFound),
            CaseCommand.ConfirmMatch => RequireCandidate(from, CaseStatus.Closed),
            CaseCommand.Close => from == CaseStatus.Closed
                ? throw new TransitionException("Case is already closed")
                : string.IsNullOrWhiteSpace(reason) ? throw new TransitionException("Closing requires a reason") : CaseStatus.Closed,
            CaseCommand.Reopen => from != CaseStatus.Closed
                ? throw new TransitionException("Only a closed case can be reopened")
                : string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(evidenceId)
                    ? throw new TransitionException("Reopening requires a reason and an evidence reference")
                    : CaseStatus.Investigating,
            _ => throw new TransitionException($"Unknown command {command}"),
        };

    static CaseStatus RequireCandidate(CaseStatus from, CaseStatus to) =>
        from == CaseStatus.CandidateFound ? to : throw new TransitionException("No candidate awaiting identification");
}

/// <summary>LOCATED_IN graph with one immediate parent per child. Rejects containment cycles.</summary>
public sealed class Containment
{
    readonly Dictionary<string, string> _parent = new();

    public void Place(string child, string parent)
    {
        if (child == parent) throw new TransitionException($"{child} cannot be placed inside itself");
        for (var cur = parent; cur is not null; cur = _parent.GetValueOrDefault(cur))
            if (cur == child) throw new TransitionException($"Placing {child} in {parent} would create a containment cycle");
        _parent[child] = parent;
    }

    public IReadOnlyList<string> Chain(string child)
    {
        var chain = new List<string>();
        for (var cur = _parent.GetValueOrDefault(child); cur is not null; cur = _parent.GetValueOrDefault(cur)) chain.Add(cur);
        return chain;
    }
}
