using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    public sealed record SavedGame(GameConfig Config, List<GiftRule> Rules,
        List<PlayerProfile> Players, List<NationState> Nations);

    // Perform the same stale-dialog and idle checks under the lock that
    // processes join commands. No viewer can slip between them and the swap.
    public bool TryRestoreWhenIdle(string? expectedBattle, Func<SavedGame?> load, out string message)
    {
        lock (_sync)
        {
            ObservePeriod();
            if (expectedBattle != BattleId || _periodTransition)
            {
                message = "已换局，请重新选择备份。";
                return false;
            }
            if (!Settled && (Phase != BattlePhase.Preparing || _players.Values.Any(p => p.JoinedCurrentMatch)))
            {
                message = "有人入国或正在交战，请等战局结束后再恢复。";
                return false;
            }

            var archive = load();
            if (archive == null)
            {
                message = "未找到这份备份，请刷新列表。";
                return false;
            }
            // Preserve all four assignments. A custom 2v2 is not necessarily
            // the default pair or its mirror. Old archives contain history,
            // not a trustworthy record of the operator's current selection.
            var sides = _nations.Values.ToDictionary(n => n.Id, n => n.Side);
            _players.Clear();
            _nations.Clear();
            InitDefaultNations();
            HydratePersistentState(archive.Config,
                archive.Rules.Count == 0 ? DefaultGiftRules() : archive.Rules,
                archive.Players, archive.Nations);
            StartNewMatch(Mode);
            // A restored historical configuration can have "skip preparation"
            // selected. Only this recovery lobby waits for a viewer again.
            if (Phase != BattlePhase.Preparing)
            {
                Phase = BattlePhase.Preparing;
                RemainingSeconds = 60;
            }
            TrySetNationSides(sides, null, out _, out _);
            message = "已恢复存档并开启新一局，请观众重新入国。";
            return true;
        }
    }
}
