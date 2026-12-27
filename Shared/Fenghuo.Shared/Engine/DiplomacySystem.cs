using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

/// <summary>
/// Manages dynamic diplomacy ("合纵连横"):
/// - Opens voting window every DiplomacyIntervalSeconds (default 5 min, configurable)
/// - Requires mutual votes (e.g. Qi sends 盟楚 and Chu sends 盟齐)
/// - Forms temporary alliance for DiplomacyDurationSeconds (default 60s)
/// - Shares seal capture points & combines combat force, then auto-dissolves
/// </summary>
public sealed class DiplomacySystem
{
    private readonly Dictionary<(NationId From, NationId To), HashSet<string>> _voterSets = new();
    private readonly List<DiplomacyAlliance> _alliances = new();

    public bool VotingOpen { get; private set; }
    public int SecondsUntilNextWindow { get; private set; }
    private int _votingWindowRemainingSeconds;

    public void Reset(GameConfig config, bool openImmediately = false)
    {
        _voterSets.Clear();
        _alliances.Clear();
        VotingOpen = openImmediately;
        _votingWindowRemainingSeconds = openImmediately ? 60 : 0;
        SecondsUntilNextWindow = openImmediately ? 0 : config.DiplomacyIntervalSeconds;
    }

    public void OpenVotingWindow(int windowSeconds = 60)
    {
        VotingOpen = true;
        _votingWindowRemainingSeconds = windowSeconds;
        SecondsUntilNextWindow = 0;
        _voterSets.Clear();
    }

    public (bool Formed, DiplomacyAlliance? Alliance, string? Reason) CastVote(
        string playerUid,
        NationId voterNation,
        NationId targetNation,
        GameConfig config,
        long nowMs)
    {
        if (voterNation == targetNation)
        {
            return (false, null, "cannot_ally_self");
        }

        if (!VotingOpen)
        {
            return (false, null, "voting_closed");
        }

        if (AreAllied(voterNation, targetNation, nowMs))
        {
            return (false, null, "already_allied");
        }

        // Combat recognises only direct allies. Keep the scoring blocs disjoint
        // so no country's soldiers can contribute to two opposing alliances.
        bool InPair(NationId n) => n == voterNation || n == targetNation;
        if (_alliances.Any(a => a.Active && nowMs < a.ExpiresAtMs && (InPair(a.NationA) || InPair(a.NationB))))
            return (false, null, "alliance_occupied");

        var forwardKey = (voterNation, targetNation);
        var reverseKey = (targetNation, voterNation);

        if (!_voterSets.TryGetValue(forwardKey, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            _voterSets[forwardKey] = set;
        }
        if (!set.Add(playerUid)) return (false, null, "duplicate_vote");

        var forwardCount = set.Count;
        var reverseCount = _voterSets.TryGetValue(reverseKey, out var revSet) ? revSet.Count : 0;

        if (forwardCount >= config.DiplomacyMinVotesPerSide && reverseCount >= config.DiplomacyMinVotesPerSide)
        {
            var alliance = new DiplomacyAlliance
            {
                NationA = voterNation,
                NationB = targetNation,
                FormedAtMs = nowMs,
                ExpiresAtMs = nowMs + config.DiplomacyDurationSeconds * 1000L,
                Active = true
            };
            _alliances.Add(alliance);
            // Invalidate both inbound and outbound proposals involving these
            // countries, preserving all votes between the two other countries.
            foreach (var key in _voterSets.Keys.ToArray())
                if (InPair(key.From) || InPair(key.To)) _voterSets.Remove(key);
            return (true, alliance, "alliance_formed");
        }

        return (false, null, "vote_recorded");
    }

    // A pending vote belongs to the player's current side. Existing alliances
    // are unaffected by an individual switching sides or being blocked.
    public void WithdrawPendingVotes(string playerUid)
    {
        foreach (var (key, voters) in _voterSets.ToArray())
            if (voters.Remove(playerUid) && voters.Count == 0) _voterSets.Remove(key);
    }

    public List<DiplomacyAlliance> Tick(int elapsedSeconds, GameConfig config, long nowMs)
    {
        var expired = new List<DiplomacyAlliance>();
        foreach (var a in _alliances)
        {
            if (a.Active && nowMs >= a.ExpiresAtMs)
            {
                a.Active = false;
                expired.Add(a);
            }
        }

        if (VotingOpen)
        {
            _votingWindowRemainingSeconds -= elapsedSeconds;
            if (_votingWindowRemainingSeconds <= 0)
            {
                VotingOpen = false;
                SecondsUntilNextWindow = config.DiplomacyIntervalSeconds;
                _voterSets.Clear();
            }
        }
        else
        {
            SecondsUntilNextWindow -= elapsedSeconds;
            if (SecondsUntilNextWindow <= 0)
            {
                OpenVotingWindow(60);
            }
        }

        return expired;
    }

    public bool AreAllied(NationId a, NationId b, long nowMs)
    {
        if (a == b) return true;
        return _alliances.Any(x =>
            x.Active &&
            nowMs < x.ExpiresAtMs &&
            ((x.NationA == a && x.NationB == b) || (x.NationA == b && x.NationB == a)));
    }

    public IReadOnlyList<NationId> GetAllies(NationId nation, long nowMs)
    {
        var result = new List<NationId> { nation };
        foreach (var a in _alliances)
        {
            if (!a.Active || nowMs >= a.ExpiresAtMs) continue;
            if (a.NationA == nation && !result.Contains(a.NationB)) result.Add(a.NationB);
            if (a.NationB == nation && !result.Contains(a.NationA)) result.Add(a.NationA);
        }
        return result;
    }

    public DiplomacyState GetSnapshot(long nowMs)
    {
        return new DiplomacyState
        {
            VotingOpen = VotingOpen,
            SecondsUntilNextWindow = SecondsUntilNextWindow,
            ActiveAlliances = _alliances.Where(a => a.Active && nowMs < a.ExpiresAtMs).ToList(),
            PendingVotes = _voterSets.ToDictionary(kv => $"{kv.Key.From}->{kv.Key.To}", kv => kv.Value.Count)
        };
    }
}
