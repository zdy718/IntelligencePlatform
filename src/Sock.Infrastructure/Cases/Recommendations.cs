using Microsoft.EntityFrameworkCore;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record RecommendationSet(
    Guid CaseId, int CaseVersion, string Model, bool Heuristic, string Disclaimer,
    IReadOnlyList<RecommendationView> Targets, IReadOnlyList<string> Assumptions);

public sealed record RecommendationView(
    int Rank, ObjectRef? Target, string Label, string Rule, string Instruction,
    IReadOnlyList<string> Reasons, IReadOnlyList<string> Basis, IReadOnlyList<string> AlreadySearchedWith);

/// <summary>
/// The rules-v1 target list for the case as it stands now: what traveled in the load, where
/// the subject was last counted, and what the load passed through afterwards. The same
/// builder serves replays at earlier cutoffs (see <see cref="Replay"/>).
/// </summary>
public sealed class Recommendations(SockDb db)
{
    public async Task<(RecommendationSet Set, IReadOnlyList<Recommendation> Raw)> For(CaseRecord c, CancellationToken ct = default)
    {
        var state = Replay.At(await CaseFacts.Read(db, c, ct), Cutoff.Current);
        return (state.Recommendations! with { CaseVersion = c.Version }, state.Raw);
    }
}
