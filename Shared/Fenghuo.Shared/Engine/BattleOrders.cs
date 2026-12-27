using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    public sealed record OrderReceipt(string BattleId, string? Summary);
    public sealed record RoundReceipt(string BattleId, RoundSettlementResult Round);

    // Called under _sync, including eligibility and the operation itself.
    // Old clients may omit both fields. Round zero is a valid first round.
    private string? CheckDeskMatch(string? expectedBattleId, int? expectedRoundNumber = null)
    {
        if (expectedBattleId != null && expectedBattleId != BattleId) return "battle_changed";
        if (expectedRoundNumber.HasValue && expectedRoundNumber.Value != RoundNumber) return "round_changed";
        return null;
    }

    public string? StartFromDesk(string? expectedBattleId, GameModeType mode, bool skipPrep = false,
        NationId? threeSiegeDefender = null, bool rotateSides = false, NationId? duelAttacker = null,
        NationId? duelDefender = null, NationId? oneSiegeAttacker = null)
    {
        lock (_sync)
        {
            if (CheckDeskMatch(expectedBattleId) != null || !CanReplaceRound) return null;
            StartNewMatch(mode, skipPrep, threeSiegeDefender, rotateSides, duelAttacker, duelDefender, oneSiegeAttacker);
            // A zero-length muster is still a lobby until a real participant
            // chooses a side. Scripted exercises have a separate entry point.
            if (_selectedRoomId != null && Phase == BattlePhase.Fighting)
            {
                Phase = BattlePhase.Preparing;
                RemainingSeconds = 0;
            }
            return BattleId;
        }
    }

    public RoundReceipt? ScoreFromDesk(string? expectedBattleId, int? expectedRoundNumber, out string? error)
    {
        lock (_sync)
        {
            error = CheckDeskMatch(expectedBattleId, expectedRoundNumber);
            if (error != null) return null;
            if (Settled) { error = "match_settled"; return null; }
            if (!IsSealContest || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle))
            { error = "round_unavailable"; return null; }
            // A desk score replaces the approaching scheduled score. Otherwise
            // a click at 00:01 credits the very same formation twice in a second.
            var round = SettleCombatRound();
            SecondsUntilNextRound = Config.RoundIntervalSeconds;
            return new(BattleId, round);
        }
    }

    public bool TryAdjudicateFromDesk(string? expectedBattleId, int? expectedRoundNumber, string? summary,
        NationId[]? winningNations, out string? error)
    {
        lock (_sync)
        {
            error = CheckDeskMatch(expectedBattleId, expectedRoundNumber);
            if (error != null) return false;
            if (Settled) { error = "match_settled"; return false; }
            if (winningNations is not { Length: > 0 } || winningNations.Any(id => !Enum.IsDefined(id)))
            { error = "winner_required"; return false; }
            var winners = winningNations.Distinct().ToArray();
            if (winners.Any(id => !Participating(id) ||
                (_nations[id].Side != FactionSide.Independent && _nations[id].ActivePlayers <= 0)))
            { error = "nation_inactive"; return false; }
            var result = string.IsNullOrWhiteSpace(summary)
                ? $"主播裁定【{string.Join("、", winners.Select(id => _nations[id].Name))}】获胜！"
                : summary.Trim();
            if (CompleteMatch(result, winners)) return true;
            error = "match_settled";
            return false;
        }
    }

    // A click may arrive after a hit, a breakthrough or an automatic change of
    // match. Apply the delta to current health, with the very same lock as Tick.
    public OrderReceipt? AdjustLiveObjective(string? expectedMatch, string id, int health, int? maximum,
        int? shield, int? shieldDelta)
    {
        lock (_sync)
        {
            if (expectedMatch != null && expectedMatch != BattleId || !FieldSiege || Settled ||
                Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle)) return null;
            var h = _strongholds.FirstOrDefault(x => x.Id == id);
            if (h == null || h.Status != StrongholdStatus.Active || h.AwaitingMarch || h.AwaitingClearance)
                return null;
            int hp = h.CurrentHp, limit = h.MaxHp, guard = h.Shield;
            if (shieldDelta.HasValue)
            {
                if (shieldDelta.Value != 200 || shield != null || maximum != null || guard > 999800) return null;
                AdjustStrongholdHp(id, hp, null, guard + shieldDelta.Value);
            }
            else
            {
                if (health <= 0 || maximum is <= 0 or > 1000000 || shield is < 0 or > 1000000) return null;
                AdjustStrongholdHp(id, health, maximum, shield);
            }
            int delta = h.Shield - guard;
            string guardText = Math.Abs(delta) == 1000000 ? (delta > 0 ? "+100万" : "-100万") : delta.ToString("+0;-0");
            string? summary = h.CurrentHp != hp || h.MaxHp != limit
                ? $"{h.Name}耐久调至{Math.Max(1, Math.Round(h.CurrentHp * 100.0 / Math.Max(1,h.MaxHp)))}%"
                : h.Shield != guard ? $"{h.Name}援防{guardText}" : null;
            if (summary != null) AddReport("objective_adjusted", null,null,null,h.CurrentHp,summary);
            return new(BattleId, summary);
        }
    }

    // Avoid duplicate bulletins when two control desks press the same button.
    public enum DeskOrder { Pause, Resume, Start }
    public OrderReceipt ChangePhaseFromDesk(DeskOrder requested, string? reason = null) =>
        ChangePhaseFromDesk(requested, reason, null, out _)!;

    public OrderReceipt? ChangePhaseFromDesk(DeskOrder requested, string? reason, string? expectedBattleId,
        out string? error)
    {
        lock (_sync)
        {
            error = CheckDeskMatch(expectedBattleId);
            if (error != null) return null;
            var phase = Phase;
            if (requested == DeskOrder.Pause) PauseMatch(reason ?? "主播手动暂停");
            else if (requested == DeskOrder.Resume) ResumeMatch();
            else if (requested == DeskOrder.Start)
            {
                if (_selectedRoomId != null && Phase == BattlePhase.Preparing &&
                    !_nations.Values.Any(n => n.ActivePlayers > 0))
                { error = "lobby_empty"; return null; }
                ForceStartFighting();
            }
            var text = Phase == phase ? null : Phase == BattlePhase.Paused ? "主播暂停战局" :
                phase == BattlePhase.Paused ? (Phase == BattlePhase.Preparing ? "继续备战" : "战局恢复 · 继续交锋") : "擂鼓开战";
            return new(BattleId, text);
        }
    }

    public OrderReceipt? StartLiveBallot(int seconds) => StartLiveBallot(seconds, null, out _);

    public OrderReceipt? StartLiveBallot(int seconds, string? expectedBattleId, out string? error)
    {
        lock (_sync)
        {
            error = CheckDeskMatch(expectedBattleId);
            if (error != null) return null;
            if (Mode != GameModeType.DiplomacyWar || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle)
                || Settled || seconds is < 1 or > 600 || GetSnapshot().Diplomacy.VotingOpen)
            { error = "voting_unavailable"; return null; }
            OpenDiplomacyVoting(seconds);
            return new(BattleId, $"合纵投票开启 · {seconds}秒");
        }
    }
}
