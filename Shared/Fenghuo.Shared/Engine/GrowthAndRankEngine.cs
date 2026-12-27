using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public static class GrowthAndRankEngine
{
    public static string ResolveRankTitle(long permanentMerit, IReadOnlyList<RankThreshold> thresholds)
    {
        string best = "新兵";
        long bestMin = long.MinValue;
        foreach (var t in thresholds)
        {
            if (permanentMerit >= t.MinMerit && t.MinMerit >= bestMin)
            {
                best = t.Title;
                bestMin = t.MinMerit;
            }
        }
        return best;
    }

    // The live crown and the settlement award must use exactly one order,
    // even when SQLite returns tied profiles in a different order on reload.
    internal static IOrderedEnumerable<PlayerProfile> MatchRanking(IEnumerable<PlayerProfile> players) =>
        players.Where(p => !p.IsBlocked && p.MatchMerit > 0)
            .OrderByDescending(p => p.MatchMerit)
            .ThenByDescending(p => p.PermanentMerit)
            .ThenBy(p => p.Uid, StringComparer.Ordinal);

    public static AllLeaderboardsSnapshot BuildLeaderboards(
        IEnumerable<PlayerProfile> players,
        IEnumerable<NationState> nations,
        string seasonName,
        int topCount = 10)
    {
        var eligible = players.Where(p => !p.IsBlocked).ToList();

        var matchTop = MatchRanking(eligible)
            .Take(topCount)
            .Select((p, idx) => ToEntry(p, idx + 1, p.MatchMerit))
            .ToList();

        var seasonTop = eligible
            .Where(p => p.SeasonMerit > 0)
            .OrderByDescending(p => p.SeasonMerit)
            .ThenBy(p => p.Uid, StringComparer.Ordinal)
            .Take(topCount)
            .Select((p, idx) => ToEntry(p, idx + 1, p.SeasonMerit))
            .ToList();

        var permanentTop = eligible
            .Where(p => p.PermanentMerit > 0)
            .OrderByDescending(p => p.PermanentMerit)
            .ThenBy(p => p.Uid, StringComparer.Ordinal)
            .Take(topCount)
            .Select((p, idx) => ToEntry(p, idx + 1, p.PermanentMerit))
            .ToList();

        var nationHistorical = new Dictionary<NationId, List<LeaderboardEntry>>();
        foreach (var nationId in Enum.GetValues<NationId>())
        {
            var entries = eligible
                .Select(p => (Player: p, Merit: p.NationHistoricalMerit.GetValueOrDefault(nationId, 0)))
                .Where(x => x.Merit > 0)
                .OrderByDescending(x => x.Merit)
                .ThenBy(x => x.Player.Uid, StringComparer.Ordinal)
                .Take(topCount)
                .Select((x, idx) => new LeaderboardEntry
                {
                    Rank = idx + 1,
                    Uid = x.Player.Uid,
                    Nickname = x.Player.Nickname,
                    Avatar = x.Player.Avatar,
                    NationId = nationId,
                    Merit = x.Merit,
                    RankTitle = x.Player.RankTitle,
                    OfficeTitle = x.Player.OfficeTitle,
                    HasCrown = false
                })
                .ToList();
            nationHistorical[nationId] = entries;
        }

        var nationContributions = nations
            .OrderByDescending(n => n.HistoricalMerit)
            .Select((n, idx) => new NationContributionEntry
            {
                Rank = idx + 1,
                NationId = n.Id,
                NationName = n.Name,
                TotalMerit = n.HistoricalMerit,
                Wins = n.HistoricalWins,
                Losses = n.HistoricalLosses,
                ActivePlayers = n.ActivePlayers
            })
            .ToList();

        return new AllLeaderboardsSnapshot
        {
            SeasonName = seasonName,
            CurrentMatchTop = matchTop,
            SeasonTop = seasonTop,
            PermanentTop = permanentTop,
            NationHistoricalTop = nationHistorical,
            NationContributions = nationContributions
        };
    }

    public static List<PlayerProfile> RecommendOfficeCandidates(
        IEnumerable<PlayerProfile> players,
        NationId nationId,
        int limit = 5)
    {
        return players
            .Where(p => !p.IsBlocked && p.NationId == nationId)
            .OrderByDescending(p => p.MatchMerit * 2 + p.PermanentMerit)
            .Take(limit)
            .ToList();
    }

    private static LeaderboardEntry ToEntry(PlayerProfile p, int rank, long merit) => new()
    {
        Rank = rank,
        Uid = p.Uid,
        Nickname = p.Nickname,
        Avatar = p.Avatar,
        NationId = p.NationId,
        Merit = merit,
        RankTitle = p.RankTitle,
        OfficeTitle = p.OfficeTitle,
        HasCrown = false
    };
}
