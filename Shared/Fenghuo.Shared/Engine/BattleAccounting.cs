using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    public sealed record AccountingRoster(List<PlayerProfile> Players, List<NationState> Nations,
        List<string> EventIds, Dictionary<string, int> GiftCombos, string Partition);

    private AccountingPeriod _period = AccountingPeriod.At(DateTimeOffset.UtcNow);
    private string _dataScope = "drill", _dataPartition = "drill";
    private string? _accountRoom;
    private bool _periodTransition, _changingAccounts;
    public bool PeriodTransition { get { lock (_sync) return _periodTransition; } }
    private TimeProvider _accountsClock = TimeProvider.System;
    private Func<AccountingPeriod,string,string?,AccountingRoster>? _openAccounts;
    private Action<BattleSnapshot,IReadOnlyList<PlayerProfile>,IReadOnlyList<BattleReportEntry>>? _closeAccounts;

    // All callers enter the engine before the storage lock. The callbacks
    // must never acquire a runtime save lock, wait on IO over a socket or call the hub.
    public void AttachAccounting(TimeProvider clock, AccountingPeriod period, string scope,
        Func<AccountingPeriod,string,string?,AccountingRoster> open,
        Action<BattleSnapshot,IReadOnlyList<PlayerProfile>,IReadOnlyList<BattleReportEntry>> flush)
    {
        lock (_sync)
        {
            _accountsClock = clock;
            _period = period;
            _dataScope = scope;
            _openAccounts = open;
            _closeAccounts = flush;
            Config.SeasonName = period.Id;
            ObservePeriod();
        }
    }

    public T WithinAccounting<T>(Func<T> operation)
    {
        lock (_sync)
        {
            ObservePeriod();
            return operation();
        }
    }

    // The source may be selected while the lobby has no participants.
    // Once it does, only an explicit new battle may change the ledger.
    public void EnsureDataScope(bool drill)
    {
        lock (_sync)
        {
            ObservePeriod();
            if (_openAccounts == null || _changingAccounts || _periodTransition || Settled ||
                (drill ? LiveLocked || LiveServiceConnected : DrillLocked) ||
                _players.Values.Any(p => p.JoinedCurrentMatch)) return;
            MoveAccounts(_period, drill ? "drill" : "live", false);
        }
    }

    private void ObservePeriod(bool opening = false)
    {
        if (_openAccounts == null || _changingAccounts) return;
        var now = AccountingPeriod.At(_accountsClock.GetUtcNow());
        if (string.CompareOrdinal(now.Id, _period.Id) < 0)
            throw new InvalidOperationException("本机日期早于已启用的月份，请先核对系统时间。");
        var scope = opening ? (LiveServiceConnected ? "live" : "drill") : _dataScope;
        if (!opening && !Settled && !_periodTransition && !DrillLocked && LiveServiceConnected &&
            _dataScope == "drill" && !_players.Values.Any(p => p.JoinedCurrentMatch))
            scope = "live";
        MoveAccounts(now, scope, opening);
    }

    private void MoveAccounts(AccountingPeriod now, string scope, bool opening)
    {
        if (_openAccounts == null || _changingAccounts) return;
        bool expired = _period.Id != now.Id;
        string? room = scope != "live" ? null : !opening && LiveLocked ? _boundRoom ?? _accountRoom ?? _selectedRoomId : _selectedRoomId;
        if (!expired && scope == _dataScope && room == _accountRoom && !(opening && _periodTransition)) return;
        bool finishing = expired && !opening && !Settled && _players.Values.Any(p => p.JoinedCurrentMatch);
        _changingAccounts = true;
        try
        {
            if (!expired && !_periodTransition)
                _closeAccounts!(GetSnapshot(),_players.Values.ToList(),_reports);
            var ledger = _openAccounts(now, scope, room);
            _accountRoom = room;
            _dataPartition = ledger.Partition;
            _period = now;
            _dataScope = scope;
            Config.SeasonName = now.Id;
            _periodTransition = finishing;
            if (expired || opening) _reports.Clear();
            else _reports.RemoveAll(r => r.UserUid != null || r.Nickname != null ||
                r.EventType is not ("pause" or "resume" or "phase_change"));
            _visualEvents.Clear();
            _cheers.Clear();
            foreach (var n in _nations.Values)
            {
                n.HistoricalWins = n.HistoricalLosses = 0;
                n.HistoricalMerit = 0;
            }

            if (finishing)
            {
                // Keep just the in-flight teams and tactical choices in RAM.
                // No previous-month names, offices, rank, contribution or
                // individual history may enter the current-month data store.
                foreach (var uid in _players.Where(p=>!p.Value.JoinedCurrentMatch).Select(p=>p.Key).ToArray())
                    _players.Remove(uid);
                foreach (var p in _players.Values)
                {
                    p.Nickname = "本局将士";
                    p.Avatar = p.SecUid = p.OfficeTitle = null;
                    p.OfficePermanent = false;
                    p.SeasonMerit = p.PermanentMerit = p.MatchMerit = 0;
                    p.MatchesPlayed = p.Wins = p.Losses = 0;
                    p.NationHistoricalMerit.Clear();
                    p.RankTitle = GrowthAndRankEngine.ResolveRankTitle(0, Config.RankThresholds);
                }
                foreach (var n in _nations.Values)
                {
                    foreach (var e in n.PendingSorties.Concat(n.PendingCommands)) ClearSender(e);
                    if (n.MarshalNext != null) ClearSender(n.MarshalNext);
                }
                // Unacknowledged deployments and orders can extend beyond
                // the six visible items. Scrub every page before it is offered.
                foreach (var queue in _sorties)
                    foreach (var e in queue) ClearSender(e);
                foreach (var queue in _commands)
                    foreach (var order in queue) ClearSender(order.Cue);
                foreach (var batch in _marshalBatches)
                    foreach (var e in batch) ClearSender(e);
                return;
            }

            _players.Clear();
            _playerGiftCooldownUntilMs.Clear();
            _orderedThisRound.Clear();
            _drummedThisRound.Clear();
            foreach (var p in ledger.Players)
            {
                if (!p.OfficePermanent) p.OfficeTitle = null;
                if (p.OfficeTitle == null) p.OfficePermanent = false;
                p.JoinedCurrentMatch = false;
                p.MatchMerit = p.MatchDefense = p.MatchDamage = 0;
                p.CurrentLane = 1;
                p.RankTitle = GrowthAndRankEngine.ResolveRankTitle(p.SeasonMerit, Config.RankThresholds);
                _players[p.Uid] = p;
            }
            foreach (var n in ledger.Nations)
                if (_nations.TryGetValue(n.Id,out var team))
                {
                    team.HistoricalWins = n.HistoricalWins;
                    team.HistoricalLosses = n.HistoricalLosses;
                    team.HistoricalMerit = n.HistoricalMerit;
                }
            Deduplicator.ClearAccountingScope();
            Deduplicator.HydrateSeenEventIds(ledger.EventIds);
            foreach (var (key,count) in ledger.GiftCombos)
                Deduplicator.HydrateGiftCombo(key,count);
        }
        finally { _changingAccounts = false; }
    }

    private static void ClearSender(VisualActionEvent cue)
    {
        cue.UserUid = null;
        cue.Nickname = "本局将士";
        cue.OfficeTitle = null;
        cue.OfficePermanent = false;
        cue.BannerText = null;
    }

    private T WithPeriod<T>(T model) where T: AccountingSnapshot
    {
        model.PeriodId = _period.Id;
        model.PeriodEndsAtMs = _period.EndsAtMs;
        model.PeriodLabel = _period.Label;
        model.DataScope = _dataScope;
        model.DataPartition = _dataPartition;
        model.PeriodTransition = _periodTransition;
        return model;
    }
}
