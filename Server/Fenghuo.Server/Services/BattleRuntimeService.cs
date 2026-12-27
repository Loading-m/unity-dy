using System.Text;
using System.Text.Json;
using Fenghuo.Server.DanmakuProviders;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Server.Services;

public sealed partial class BattleRuntimeService : BackgroundService
{
    private readonly FenghuoRepository _repo;
    private readonly BattleWebSocketHub _hub;
    private readonly ILogger<BattleRuntimeService> _logger;
    private readonly Dictionary<string, IDanmakuProvider> _providers;
    private readonly object _saveLock = new();
    private string _giftRevision = Guid.NewGuid().ToString("N");
    public const string GiftRulesChanged = "gift_rules_changed";
    private int _ticksSincePersist;
    private readonly RoomGiftNames _observedGifts = new();
    public string[] ObservedGifts(string roomId) => _observedGifts.ForRoom(roomId);
    private int _drillBusy;

    // Value-based auto assignment is not a runtime feature, including Debug.
    private const bool AutomaticBands = false;
    public BattleEngine Engine { get; }
    public FenghuoRepository Repository => _repo;
    public IReadOnlyCollection<IDanmakuProvider> Providers => _providers.Values;
    public string CurrentRoomId => _link.Room;
    public long CurrentConnectionEpoch => _link.Epoch;
    public bool ConnectionRequested => Engine.ConnectionRequested;
    public int? CurrentServicePort => _providers["dyhub"] is DyHubProvider provider &&
        Uri.TryCreate(provider.EndpointUrl, UriKind.Absolute, out var address) &&
        address.IsLoopback && address.Port is 18080 or 18090 ? address.Port : null;

    public BattleRuntimeService(
        FenghuoRepository repo,
        BattleWebSocketHub hub,
        ILogger<BattleRuntimeService> logger)
    {
        _repo = repo;
        _hub = hub;
        _logger = logger;
        _providers = new Dictionary<string, IDanmakuProvider>(StringComparer.OrdinalIgnoreCase)
        {
            ["dyhub"] = new DyHubProvider { ConnectionChanged = OnProviderConnectionChanged }
        };
        Engine = new BattleEngine(AutomaticBands, () =>
            _link.HasSockets || _providers["dyhub"].Health.Connected,
            copyNationSnapshots: true);
        Engine.EnableRuntimeFieldClock();
        _hub.FieldObserved = (battle, round, stage, sequence, nations) =>
        {
            bool settled = Engine.ReceiveRuntimeField(battle, round, stage, sequence, nations,
                out bool spent, out bool delivered, out bool commands);
            if (settled || spent || delivered || commands) _ = PublishFieldChangeAsync(battle, settled);
        };
        _hub.FieldLost = Engine.DisconnectRuntimeField;

        HydrateFromDatabase();
    }

    private void OnProviderConnectionChanged(AdapterHealthReport report) => Engine.UpdateAdapterHealth(report);

    // Field confirmation can end a match or advance the FIFO between ticks.
    // Publish only after leaving the engine lock, just like the timer path.
    private async Task PublishFieldChangeAsync(string battle, bool settled)
    {
        try
        {
            if (Engine.BattleId != battle || Engine.Settled != settled) return;
            if (settled) await PersistNowAsync(createBackupIfSettled: true);
            await BroadcastAsync();
        }
        catch (Exception ex) { _logger.LogError(ex, "Could not publish field change for {BattleId}", battle); }
    }

    private List<GiftRule> LoadGameRules(GameConfig config)
    {
        var rules = _repo.LoadGiftRules();
        var before = JsonSerializer.Serialize(rules);
        if (rules.Count == 0) rules = BattleEngine.DefaultGiftRules();
        else NationBuffRules.UpgradeSaved(rules, config);
        if (before != JsonSerializer.Serialize(rules)) _repo.SaveGiftRules(rules);
        return rules;
    }

    // Take the revision and the exact editable rules under the same lock.
    // A second desk may commit while this response is being serialized.
    public (string Revision, List<GiftRule> Rules) ReadGiftRules()
    {
        lock (_saveLock)
        {
            var copy = JsonSerializer.Deserialize<List<GiftRule>>(JsonSerializer.SerializeToUtf8Bytes(Engine.GiftRules))!;
            return (_giftRevision, copy);
        }
    }

    // A second page can reconnect or change rooms between showing a candidate and saving.
    // Tie the desk revision to this intake epoch as well as to the rules themselves.
    private string DeskRevision => $"{_giftRevision}.{CurrentConnectionEpoch}";
    public (string Revision, List<GiftRule> Rules) ReadDeskGiftRules()
    {
        lock (_saveLock) return (DeskRevision, ReadGiftRules().Rules);
    }

    public (string? Error, bool Changed) SaveDeskGiftRules(List<GiftRule> rules, string? expectedRevision)
    {
        lock (_saveLock)
        {
            // ReplaceLinkAsync switches the selection under the same engine lock.
            // Keep validation and persistence together, without any network calls.
            return Engine.WithinAccounting<(string?, bool)>(() =>
            {
                if (expectedRevision != DeskRevision) return (GiftRulesChanged, false);
                var renames = rules.Where(r => !Engine.GiftRules.Any(old =>
                    old.Id == r.Id && old.GiftName == r.GiftName)).ToArray();
                if (renames.Length != 0)
                {
                    string room = CurrentRoomId;
                    if (!ConnectionRequested ||
                        Engine.AdapterHealth is not { Connected: true, AdapterId: "dyhub" } health ||
                        health.RoomId != room || health.ConnectionEpoch != CurrentConnectionEpoch)
                        return ("请先确认当前直播间已连通，再选择实收礼物。", false);
                    var received = ObservedGifts(room).ToHashSet(StringComparer.Ordinal);
                    if (renames.Any(r => !received.Contains(r.GiftName)))
                        return ("只能改用本房已收到的礼物原名。请刷新后重新选择。", false);
                }
                return SaveGiftRules(rules, _giftRevision);
            });
        }
    }

    public (string? Error, bool Changed) SaveGiftRules(List<GiftRule> rules, string? expectedRevision = null)
    {
        lock (_saveLock)
        {
            // Only legacy clients omit the precondition. Reject a stale write
            // before mutating the draft, touching SQLite or refreshing effects.
            if (expectedRevision != null && expectedRevision != _giftRevision)
                return (GiftRulesChanged, false);
            var error = NationBuffRules.PrepareUpdate(rules, Engine.GiftRules);
            if (error != null) return (error, false);
            bool changed = JsonSerializer.Serialize(rules) != JsonSerializer.Serialize(Engine.GiftRules);
            // A settings request may arrive at midnight before the next
            // broadcast. Change months before writing any new preference.
            Engine.WithinAccounting(() =>
            {
                _repo.SaveGiftRules(rules);
                Engine.UpdateGiftRules(rules);
                return true;
            });
            if (changed) _giftRevision = Guid.NewGuid().ToString("N");
            return (null, changed);
        }
    }

    private void HydrateFromDatabase()
    {
        var config = _repo.LoadConfig();
        var rules = LoadGameRules(config);

        var players = _repo.LoadAllPlayers();
        var nations = _repo.LoadAllNations();
        Engine.HydratePersistentState(config, rules, players, nations);
        Engine.AttachAccounting(_repo.Clock, _repo.Period, _repo.DataScope, _repo.ChangeAccounts,
            (state, roster, history) => _repo.PersistBattleState(state, roster, history));

        Engine.Deduplicator.HydrateSeenEventIds(_repo.LoadRecentProcessedEventIds());
        foreach (var (k, v) in _repo.LoadGiftComboStates())
        {
            Engine.Deduplicator.HydrateGiftCombo(k, v);
        }

        // The standalone converter can use /ws/ingest without a second upstream connection.
        string? configured = Environment.GetEnvironmentVariable("FENGHUO_ROOM_ID")?.Trim();
        bool selected = DyHubIngestSession.IsRoom(configured);
        if (selected) _link = new(configured!, 1);
        Engine.SelectLiveSource("dyhub", CurrentConnectionEpoch, CurrentRoomId, requested:selected);
        Engine.UpdateAdapterHealth(_providers["dyhub"].Health,autoPauseOnFault:false);
        _logger.LogInformation("Fenghuo hydrated {PlayerCount} players from SQLite WAL at {DbPath}", players.Count, _repo.DbPath);
    }

    public Task<EventIngestionDecision> IngestUnifiedEventAsync(UnifiedEvent ev) =>
        RecordDecisionAsync(ev, Engine.ProcessUnifiedEvent(ev));

    public async Task<EventIngestionDecision> IngestLocalDrillAsync(string? expectedBattleId, UnifiedEvent ev)
    {
        if (Interlocked.CompareExchange(ref _drillBusy, 1, 0) != 0) return new() { Reason = "drill_busy" };
        try
        {
            var decision = Engine.ProcessLocalDrillEvent(expectedBattleId, ev);
            return await RecordDecisionAsync(ev, decision);
        }
        finally { Volatile.Write(ref _drillBusy, 0); }
    }

    private async Task<EventIngestionDecision> RecordDecisionAsync(UnifiedEvent ev, EventIngestionDecision decision)
    {
        // Rejected envelopes from another room, a disconnected link or an
        // exercise never expose their sender or label to the desk.
        if (!decision.Accepted && !decision.CheerRecorded)
            return decision;
        // Unknown and switched-off gifts are useful to the desk. Observing a
        // label never mutates a rule and never replays the original receipt.
        bool discovered = _observedGifts.Observe(ev, decision, CurrentRoomId, CurrentConnectionEpoch);
        if ((decision.Accepted || decision.CheerRecorded) && ev.Type != "heartbeat")
        {
            string? comboKey = null;
            int? settledCount = null;
            if (ev.Type == "gift" && ev.Gift is not null && !string.IsNullOrWhiteSpace(ev.Gift.GroupId) && ev.User is not null)
            {
                comboKey = EventDeduplicator.BuildGiftComboKey(ev.User.Id, ev.Gift.GiftName, ev.Gift.GroupId);
                settledCount = EventDeduplicator.CumulativeGiftCount(ev);
            }
            Engine.WithinAccounting(() =>
            {
                if (!Engine.PeriodTransition)
                    _repo.RecordProcessedEvent(ev.EventId, ev.AdapterId, comboKey, settledCount,ev.RoomId);
                return true;
            });
            await BroadcastAsync();
        }

        await _hub.BroadcastEventLogAsync(new
        {
            ev.EventId,
            ev.AdapterId,
            ev.Type,
            user = ev.User?.Nickname ?? "system",
            // Never echo the raw comment into either display surface.
            content = ev.Type == "comment" ? (decision.Accepted ? "已收到互动" : "收到评论") :
                ev.Gift?.GiftName ?? (ev.LikeCount > 0 ? $"点赞×{ev.LikeCount}" : ""),
            decision.CheerRecorded,
            decision.Accepted,
            decision.Reason,
            decision.EffectiveGiftDelta,
            newRoomGift = discovered ? ev.RoomId : null,
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });

        return decision;
    }

    public Task PersistNowAsync(bool createBackupIfSettled = false)
    {
        lock (_saveLock)
        {
            Engine.WithinAccounting(() =>
            {
                var snap = Engine.GetSnapshot();
                if (snap.PeriodTransition) return false;
                bool saved = _repo.PersistBattleState(snap, Engine.GetAllPlayers(), Engine.GetAllReports());
                if (saved && snap.Settled && createBackupIfSettled) _repo.CreateBackup($"settled_{snap.BattleId}");
                return saved;
            });
        }
        return Task.CompletedTask;
    }

    public (bool Ok, string Message) RestoreWhenIdle(string fileName, string? expectedBattle)
    {
        lock (_saveLock)
        {
            try
            {
                bool ok = Engine.TryRestoreWhenIdle(expectedBattle, () =>
                {
                    if (string.IsNullOrWhiteSpace(fileName) || !_repo.ListBackups().Contains(fileName)) return null;
                    string safety = _repo.CreateBackup($"before_restore_{Guid.NewGuid():N}");
                    try
                    {
                        if (!_repo.RestoreBackup(fileName)) return null;
                        var config = DeskPresets.ActiveConfig(_repo.LoadConfig());
                        config.SeasonName = _repo.Period.Id;
                        var restoredRules = DeskPresets.ActiveRules(LoadGameRules(config));
                        _repo.SaveConfig(config);
                        _repo.SaveGiftRules(restoredRules);
                        var saved = new BattleEngine.SavedGame(config, restoredRules,
                            _repo.LoadAllPlayers(), _repo.LoadAllNations());
                        // Preserve events already seen this session, including
                        // ones that arrived since the restored backup was made.
                        Engine.Deduplicator.HydrateSeenEventIds(_repo.LoadRecentProcessedEventIds());
                        foreach (var (key, value) in _repo.LoadGiftComboStates())
                            Engine.Deduplicator.HydrateGiftCombo(key, value);
                        return saved;
                    }
                    catch
                    {
                        _repo.RestoreBackup(safety);
                        throw;
                    }
                }, out var message);
                if (ok) _giftRevision = Guid.NewGuid().ToString("N");
                return (ok, message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Local save restoration failed");
                return (false, "备份无法读取，未启用这份存档。请检查本机备份。");
            }
        }
    }

    public Task BroadcastAsync() => BroadcastAsync(null, null);

    public async Task BroadcastAsync(string? summary, string? expectedMatch)
    {
        var snap = Engine.GetSnapshot();
        await _hub.BroadcastSnapshotAsync(snap);
        if (snap.BattleId == expectedMatch && !snap.Settled && !string.IsNullOrEmpty(summary))
            _hub.BroadcastNotice(snap.BattleId, summary);
    }

    public sealed record MockBurstResult(int Joined, int Gifts, int Skipped, bool BattleChanged, string? Reason);
    public sealed record MockSeat(string Uid, string Nickname, string Nation, string Lane, string? GiftName);

    // Pure roster planning, independent of connections, event ingestion and storage.
    public static MockSeat[] PlanMockBurst(int viewerCount, bool includeGifts, List<GiftRule> rules,
        BattleSnapshot? match = null)
    {
        int count = Math.Clamp(viewerCount, 0, 500);
        string[] nations = ["齐", "楚", "燕", "赵"];
        if (match?.Mode == GameModeType.DuelSiege)
        {
            nations = match.Nations.Where(n => n.Side is FactionSide.Attacker or FactionSide.Defender)
                .OrderBy(n => n.Side).Select(n => nations[(int)n.Id]).ToArray();
            if (nations.Length != 2) return [];
        }
        // Keep the marker and both characters visible even on five-character mounted nameplates.
        const string surnames = "沈顾陆林萧谢江裴苏柳秦韩宋徐傅叶姜许杜范唐章郑卫贺程方孟温崔冯夏陈梁云钟季穆白周";
        const string given = "砚远昭简寒澄照澜眠风策峥羽舟衡笙玄曜烈璋竹墨川安霖弦霁辰澈渊桐越归鸿舒彦黎琰薇棠";
        long offset = match?.Nations.Sum(n => (long)n.ActivePlayers) ?? 0;
        string[] names = !includeGifts ? [] : rules
            .Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.GiftName))
            .Select(r => r.GiftName.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => GiftRuleNames.Find(rules, name)?.Enabled == true).ToArray();
        Random.Shared.Shuffle(names);
        // Cover all active rules when there are enough seats. At most one
        // item per unique name and per viewer, with 500 seats at most.
        int firstGift = count - Math.Min(count, names.Length);
        string batch = Guid.NewGuid().ToString("N");
        var seats = new MockSeat[count];
        for (int i = 0; i < count; i++)
        {
            // Shift given names each pass over the surnames, yielding 1,600 distinct pairs.
            long slot = offset + i;
            int family = (int)(slot % surnames.Length);
            int personal = (int)((family + slot / surnames.Length) % given.Length);
            long cycle = slot / (surnames.Length * given.Length);
            string nickname = $"演练·{surnames[family]}{given[personal]}";
            if (cycle > 0) nickname += cycle + 1;
            seats[i] = new MockSeat($"mock_u_{batch}_{i}", nickname,
                nations[i % nations.Length], $"令{1 + i / nations.Length % 3}", i >= firstGift ? names[i - firstGift] : null);
        }
        return seats;
    }

    public async Task<MockBurstResult> RunMockBurstAsync(int viewerCount, bool includeGifts, bool includeDiplomacy,
        string? expectedBattleId = null)
    {
        int count = Math.Clamp(viewerCount, 0, 500);
        if (expectedBattleId == null || expectedBattleId != Engine.BattleId)
            return new(0, 0, count, true, "battle_changed");
        if (Interlocked.CompareExchange(ref _drillBusy, 1, 0) != 0)
            return new(0, 0, count, false, "drill_busy");
        try { return await RunDrillStepsAsync(count, includeGifts, includeDiplomacy, expectedBattleId); }
        finally { Volatile.Write(ref _drillBusy, 0); }
    }

    private async Task<MockBurstResult> RunDrillStepsAsync(int viewerCount, bool includeGifts,
        bool includeDiplomacy, string battleId)
    {
        var seats = PlanMockBurst(viewerCount, includeGifts, Engine.GiftRules, Engine.GetSnapshot());
        int joined = 0, gifts = 0;
        string? stopped = null;
        MockSeat? qi = null, chu = null;
        bool Apply(MockSeat seat, string? command)
        {
            var decision = Engine.ProcessLocalDrillEvent(battleId, new UnifiedEvent
            {
                AdapterId = "mock", Platform = "mock", RoomId = "local_room",
                User = new EventUser { Id = seat.Uid, Nickname = seat.Nickname, ClientDevice = "mobile" },
                Type = command == null ? "gift" : "comment", Content = command,
                Gift = command != null ? null : new GiftPayload
                {
                    GiftName = seat.GiftName!, RepeatCount = 1, ComboCount = 1,
                    GroupId = "grp_" + seat.Uid, RepeatEnd = true
                }
            }, batch: true);
            if (decision.Reason is "battle_changed" or "match_settled" or "live_match_active") stopped = decision.Reason;
            return decision.Accepted && decision.Reason != "already_joined";
        }

        foreach (var seat in seats)
        {
            if (stopped != null) break;
            if (!Apply(seat, seat.Nation)) continue;
            joined++;
            if (seat.Nation == "齐") qi ??= seat;
            if (seat.Nation == "楚") chu ??= seat;
            if (seat.Lane != "令1") Apply(seat, seat.Lane);
            if (stopped == null && seat.GiftName != null && Apply(seat, null)) gifts++;
            // Below the 40-cue visual ring capacity. No per-viewer disk writes
            // or rebroadcasts of hundreds of growing leaderboards.
            if (joined % 12 == 0 && stopped == null) await BroadcastAsync();
        }

        if (stopped == null && includeDiplomacy && Engine.Mode == GameModeType.DiplomacyWar && qi != null && chu != null)
        {
            Apply(qi, "盟楚");
            if (stopped == null) Apply(chu, "盟齐");
        }
        if (joined > 0 && stopped == null && Engine.BattleId == battleId)
            await BroadcastAsync();
        if (Engine.BattleId != battleId) stopped = "battle_changed";
        return new(joined, gifts, seats.Length - joined, stopped == "battle_changed", stopped);
    }

    // Outside the managed month we can no longer enforce erasure. Only
    // non-personal team summaries leave the desk, never raw users or reports.
    public string ExportCsvReport()
    {
        var snap = Engine.GetSnapshot();
        var sb = new StringBuilder();
        sb.AppendLine("来源,月份,截止时间（北京时间，排他）,阵营,本月总功勋,获胜场次,失利场次");
        var deadline = DateTimeOffset.FromUnixTimeMilliseconds(snap.PeriodEndsAtMs).ToOffset(TimeSpan.FromHours(8));
        foreach (var row in snap.Leaderboards.NationContributions)
            sb.AppendLine($"{snap.DataScope},{snap.PeriodId},{deadline:yyyy-MM-dd HH:mm:ss},{row.NationId},{row.TotalMerit},{row.Wins},{row.Losses}");
        return sb.ToString();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // Keep broadcasting while Unity is away. Its first fresh report
                // needs an up-to-date snapshot and must never repay missed ticks.
                var settledThisTick = Engine.TickIfFieldPresent();
                _ticksSincePersist++;

                if (settledThisTick || _ticksSincePersist >= 15)
                {
                    _ticksSincePersist = 0;
                    await PersistNowAsync(createBackupIfSettled: settledThisTick);
                }

                await BroadcastAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in battle loop tick");
            }
        }
    }
}
