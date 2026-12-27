using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Shared.Engine;

/// <summary>
/// Pure deterministic C# battle engine for 《四境烽火》.
/// Supports all 5 modes, 4-stage strongholds (青岚渡/云津关/三印台x3/王旗台),
/// 20s periodic settlement + immediate visual actions, free-player tactical lane shifting,
/// gift summons with configurable cap, dynamic diplomacy, and 5 leaderboards.
/// </summary>
public sealed partial class BattleEngine
{
    private readonly object _sync = new();
    private readonly Dictionary<NationId, NationState> _nations = new();
    private readonly Dictionary<string, PlayerProfile> _players = new(StringComparer.Ordinal);
    private readonly HashSet<string> _orderedThisRound = new(StringComparer.Ordinal);
    private readonly HashSet<string> _drummedThisRound = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _playerGiftCooldownUntilMs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long WindowSecond, int DamageAcc)> _strongholdSecondGiftBurst = new(StringComparer.Ordinal);
    private readonly List<StrongholdState> _strongholds = new();
    private readonly List<BattleReportEntry> _reports = new();
    private readonly Queue<VisualActionEvent> _visualEvents = new();
    private readonly DiplomacySystem _diplomacy = new();

    public EventDeduplicator Deduplicator { get; } = new();
    private string? _selectedRoomId;
    // The direct provider updates a shared report in place. Preserve the
    // last connected identity separately from the report's mutable flags.
    private (string Adapter, string Room, long Epoch)? _connectedSource;
    private string? _liveParticipationBattleId;
    private readonly Func<bool>? _liveTransportConnected;
    private readonly bool _copyNationSnapshots;
    private bool LiveServiceConnected =>
        AdapterHealth is { Connected: true, AdapterId: not "mock" } || _liveTransportConnected?.Invoke() == true;
    private readonly GiftBands? _giftBands;
    public bool GiftBandsEnabled => _giftBands != null;
    public GameConfig Config { get; private set; } = new();
    public List<GiftRule> GiftRules { get; private set; } = DefaultGiftRules();
    public CameraControlState Camera { get; } = new();
    public AdapterHealthReport AdapterHealth { get; private set; } = new()
    {
        AdapterId = "mock",
        Connected = true,
        LoggedIn = true,
        CommentChannelOk = true,
        LikeChannelOk = true,
        GiftChannelOk = true,
        Message = "离线模拟就绪"
    };

    public string BattleId { get; private set; } = string.Empty;
    public GameModeType Mode { get; private set; } = GameModeType.DuelSiege;
    public BattlePhase Phase { get; private set; } = BattlePhase.Preparing;
    public int RemainingSeconds { get; private set; }
    public int RoundNumber { get; private set; }
    public int SecondsUntilNextRound { get; private set; }
    public string? WinnerSummary { get; private set; }
    public bool Settled { get; private set; }
    public RoundSettlementResult? LastRound { get; private set; }

    private BattlePhase _phaseBeforePause = BattlePhase.Fighting;
    private MatchPace _matchPace;
    private double _defenderTroopMultiplier;
    private int _matchElapsedSeconds;

    public BattleEngine() : this(false) { }

    public BattleEngine(bool enableGiftBands, Func<bool>? liveTransportConnected = null,
        bool copyNationSnapshots = false, bool scriptedExercise = false)
    {
        _liveTransportConnected = liveTransportConnected;
        _copyNationSnapshots = copyNationSnapshots;
        _marshalLedger = !scriptedExercise;
        if (enableGiftBands) _giftBands = new GiftBands();
        InitDefaultNations();
        StartNewMatch(GameModeType.DuelSiege, skipPrep: false);
    }

    public static List<GiftRule> DefaultGiftRules() =>
    [
        new() { Id = "g_heart", GiftName = "小心心", Tier = GiftTier.Small, UnitType = UnitType.Infantry, DamageValue = 2, MeritValue = 5, MaxHpPercentCap = 0.05, TriggerBroadcast = true },
        new() { Id = "g_beer", GiftName = GiftRuleNames.Beer, Tier = GiftTier.Small, UnitType = UnitType.Infantry, DamageValue = 8, MeritValue = 12, MaxHpPercentCap = 0.05, TriggerBroadcast = true },
        new() { Id = "g_lollipop", GiftName = "棒棒糖", Tier = GiftTier.Medium, UnitType = UnitType.Archer, DamageValue = 20, MeritValue = 25, MaxHpPercentCap = 0.10, TriggerBroadcast = true },
        new() { Id = "g_slap", GiftName = GiftRuleNames.Duck, Tier = GiftTier.Medium, UnitType = UnitType.Archer, DamageValue = 50, MeritValue = 60, MaxHpPercentCap = 0.10, TriggerBroadcast = true },
        new() { Id = "g_parachute", GiftName = GiftRuleNames.Sunglasses, Tier = GiftTier.Large, UnitType = UnitType.Cavalry, DamageValue = 120, MeritValue = 150, MaxHpPercentCap = 0.15, CooldownSeconds = 5, TriggerBroadcast = true },
        new() { Id = "g_sportscar", GiftName = "跑车", Tier = GiftTier.Ultimate, UnitType = UnitType.General, DamageValue = 500, MeritValue = 400, MaxHpPercentCap = 0.15, InstantClearOption = false, CooldownSeconds = 15, TriggerBroadcast = true },
        new() { Id = "g_order", GiftName = GiftRuleNames.Balloon, Tier = GiftTier.Ultimate, UnitType = UnitType.General, DamageValue = 450, MeritValue = 380, MaxHpPercentCap = 0.15, InstantClearOption = false, CooldownSeconds = 12, TriggerBroadcast = true },
        new() { Id = "g_guard", GiftName = GiftRuleNames.Confetti, Tier = GiftTier.Guard, UnitType = UnitType.ShieldGuard, DamageValue = 0, ShieldOrHealValue = 120, MeritValue = 140, MaxHpPercentCap = 0.15, CooldownSeconds = 5, TriggerBroadcast = true },
        .. NationBuffRules.Defaults()
    ];

    private void InitDefaultNations()
    {
        _nations[NationId.Qi] = new NationState { Id = NationId.Qi, Name = "齐国", ShortName = "齐", PrimaryColor = "#16A394", SecondaryColor = "#E8D28B", BannerEmblem = "齐" };
        _nations[NationId.Chu] = new NationState { Id = NationId.Chu, Name = "楚国", ShortName = "楚", PrimaryColor = "#C83228", SecondaryColor = "#F4C44E", BannerEmblem = "楚" };
        _nations[NationId.Yan] = new NationState { Id = NationId.Yan, Name = "燕国", ShortName = "燕", PrimaryColor = "#2B6CB0", SecondaryColor = "#CBE6FF", BannerEmblem = "燕" };
        _nations[NationId.Zhao] = new NationState { Id = NationId.Zhao, Name = "赵国", ShortName = "赵", PrimaryColor = "#D97706", SecondaryColor = "#2D231C", BannerEmblem = "赵" };
    }

    public void HydratePersistentState(
        GameConfig config,
        List<GiftRule> giftRules,
        IEnumerable<PlayerProfile> savedPlayers,
        IEnumerable<NationState> savedNations)
    {
        lock (_sync)
        {
            Config = config;
            // Construction precedes SQLite hydration. Apply the saved limits
            // to the initial countdown and objectives as well as later games.
            if (Phase == BattlePhase.Preparing && !_players.Values.Any(p => p.JoinedCurrentMatch))
            {
                RemainingSeconds = Config.PrepDurationSeconds;
                SecondsUntilNextRound = Config.RoundIntervalSeconds;
                BuildStrongholdsForMode(Mode);
            }
            if (giftRules.Count > 0)
            {
                NationBuffRules.UpgradeSaved(giftRules, Config);
                UpdateGiftRules(giftRules);
            }
            else ReconcileNationBuffs();

            foreach (var n in savedNations)
            {
                if (_nations.TryGetValue(n.Id, out var existing))
                {
                    existing.Name = string.IsNullOrWhiteSpace(n.Name) ? existing.Name : n.Name;
                    existing.HistoricalMerit = n.HistoricalMerit;
                    existing.HistoricalWins = n.HistoricalWins;
                    existing.HistoricalLosses = n.HistoricalLosses;
                }
            }

            RefreshNationLabels();
            foreach (var p in savedPlayers)
            {
                // Startup creates a new match. A one-match appointment must expire here too.
                if (!p.OfficePermanent) p.OfficeTitle = null;
                if (string.IsNullOrWhiteSpace(p.OfficeTitle)) p.OfficePermanent = false;
                p.MatchMerit = 0;
                p.MatchDamage = 0;
                p.MatchDefense = 0;
                p.JoinedCurrentMatch = false;
                p.RankTitle = GrowthAndRankEngine.ResolveRankTitle(p.PermanentMerit, Config.RankThresholds);
                _players[p.Uid] = p;
            }
        }
    }

    public void UpdateConfig(GameConfig newConfig)
    {
        lock (_sync)
        {
            ObservePeriod();
            Config = newConfig;
            if (_openAccounts != null) Config.SeasonName = _period.Id;
            RefreshCampDefense();
            ReconcileNationBuffs();
            foreach (var p in _players.Values)
            {
                p.RankTitle = GrowthAndRankEngine.ResolveRankTitle(p.PermanentMerit, Config.RankThresholds);
            }
        }
    }

    public void UpdateGiftRules(List<GiftRule> rules)
    {
        lock (_sync)
        {
            GiftRuleNames.UpgradeDefaults(rules);
            GiftRules = rules;
            ReconcileNationBuffs();
        }
    }

    public static bool IsSiege(GameModeType mode) =>
        mode is GameModeType.DuelSiege or GameModeType.DualAlliance or
            GameModeType.ThreeSiegeOne or GameModeType.OneSiegeThree;

    public static bool IsPlayable(GameModeType mode) =>
        IsSiege(mode) || mode is GameModeType.FourSeals or GameModeType.DiplomacyWar;

    public static bool ValidDuelPair(NationId? attacker, NationId? defender) =>
        Enum.IsDefined(attacker ?? NationId.Qi) && Enum.IsDefined(defender ?? NationId.Zhao) &&
        (attacker ?? NationId.Qi) != (defender ?? NationId.Zhao);

    public void StartNewMatch(
        GameModeType mode,
        bool skipPrep = false,
        NationId? threeSiegeDefender = null,
        bool rotateDualAllianceSides = false,
        NationId? duelAttacker = null,
        NationId? duelDefender = null,
        NationId? oneSiegeAttacker = null)
    {
        if (!IsPlayable(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (mode == GameModeType.OneSiegeThree && oneSiegeAttacker is { } attacker && !Enum.IsDefined(attacker))
            throw new ArgumentOutOfRangeException(nameof(oneSiegeAttacker));
        if (mode == GameModeType.DuelSiege && !ValidDuelPair(duelAttacker, duelDefender))
            throw new ArgumentException("duel_invalid_pair");
        if (mode == GameModeType.ThreeSiegeOne && threeSiegeDefender is { } chosen && !Enum.IsDefined(chosen))
            throw new ArgumentOutOfRangeException(nameof(threeSiegeDefender));
        lock (_sync)
        {
            ObservePeriod(opening:true);
            BattleId = $"fh_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
            Mode = mode;
            Settled = false;
            WinnerSummary = null;
            RoundNumber = 0;
            LastRound = null;
            _matchElapsedSeconds = 0;
            _royalDefenders = 0;
            _engagedCourt = null;
            _ferryContact = false;
            _reports.Clear();
            _visualEvents.Clear();
            ClearCheers();
            ResetMarshalLedger();
            ClearSorties();
            ClearCommands();
            _orderedThisRound.Clear();
            _drummedThisRound.Clear();
            _playerGiftCooldownUntilMs.Clear();
            _strongholdSecondGiftBurst.Clear();
            _sealSupport.Clear();
            ClearField(resetSequence: true);

            foreach (var p in _players.Values)
            {
                p.MatchMerit = 0;
                p.MatchDamage = 0;
                p.MatchDefense = 0;
                p.CurrentLane = 1;
                p.JoinedCurrentMatch = false;
                if (!p.OfficePermanent) p.OfficeTitle = null;
            }

            foreach (var n in _nations.Values)
            {
                n.ActivePlayers = 0;
                n.Lane1Players = 0;
                n.Lane2Players = 0;
                n.Lane3Players = 0;
                n.MatchDamage = 0;
                n.MatchDefense = 0;
                n.MatchKills = 0;
                n.WarDrumEnergy = 0;
                n.Morale = 0;
                n.MoraleHoldRemaining = 0;
                n.GuardSeconds = 0;
                n.GuardReduction = 0;
                ClearNationBuffs(n);
                n.SealScore = 0;
                n.ConvoyProgress = 0;
            }

            _lastSortie=0;
            ConfigureFactionsForMode(mode, threeSiegeDefender, rotateDualAllianceSides,
                duelAttacker ?? NationId.Qi, duelDefender ?? NationId.Zhao, oneSiegeAttacker ?? NationId.Qi);
            BuildStrongholdsForMode(mode);
            _diplomacy.Reset(Config, openImmediately: mode == GameModeType.DiplomacyWar);

            if (skipPrep || Config.PrepDurationSeconds <= 0)
            {
                Phase = BattlePhase.Fighting;
                RemainingSeconds = _matchPace.Seconds;
                SecondsUntilNextRound = Config.RoundIntervalSeconds;
            }
            else
            {
                Phase = BattlePhase.Preparing;
                RemainingSeconds = Config.PrepDurationSeconds;
                SecondsUntilNextRound = Config.RoundIntervalSeconds;
            }

            AddReport("match_start", null, null, null, 0, $"新战局开启：{ModeDisplayName(mode)}（战局号 {BattleId}）");
        }
    }

    private void ConfigureFactionsForMode(GameModeType mode, NationId? defender, bool rotate,
        NationId duelAttacker, NationId duelDefender, NationId oneSiegeAttacker)
    {
        switch (mode)
        {
            case GameModeType.DuelSiege:
                foreach (var n in _nations.Values)
                    n.Side = n.Id == duelAttacker ? FactionSide.Attacker :
                        n.Id == duelDefender ? FactionSide.Defender : FactionSide.Neutral;
                break;

            case GameModeType.DualAlliance:
                _nations[NationId.Qi].Side = rotate ? FactionSide.Defender : FactionSide.Attacker;
                _nations[NationId.Chu].Side = rotate ? FactionSide.Defender : FactionSide.Attacker;
                _nations[NationId.Yan].Side = rotate ? FactionSide.Attacker : FactionSide.Defender;
                _nations[NationId.Zhao].Side = rotate ? FactionSide.Attacker : FactionSide.Defender;
                break;

            case GameModeType.OneSiegeThree:
                foreach (var n in _nations.Values)
                    n.Side = n.Id == oneSiegeAttacker ? FactionSide.Attacker : FactionSide.Defender;
                break;

            case GameModeType.ThreeSiegeOne:
                var defNation = defender ?? NationId.Zhao;
                foreach (var n in _nations.Values)
                {
                    n.Side = n.Id == defNation ? FactionSide.Defender : FactionSide.Attacker;
                }
                break;

            case GameModeType.FourSeals:
            case GameModeType.DiplomacyWar:
                foreach (var n in _nations.Values)
                {
                    n.Side = FactionSide.Independent;
                }
                break;
        }
    }

    private static string CampName(int lane) => lane switch
    {
        1 => "中军大营", 2 => "左营", 3 => "右营", _ => "三印台"
    };

    private void BuildStrongholdsForMode(GameModeType mode)
    {
        // Only called when creating a new match, including the initial hydrated
        // lobby. Do not re-read the next match's clock when combat starts.
        _matchPace = Config.Pace;
        _defenderTroopMultiplier = _nations.Values.Any(n => n.Side == FactionSide.Defender)
            ? Config.DefenderTroopMultiplier : 1;
        _strongholds.Clear();
        if (IsSiege(mode))
        {
            int ferry = _matchPace.StartHp(Config.QinglanduHp);
            int gate = _matchPace.StartHp(Config.YunjinguanHp);
            int camp = _matchPace.StartHp(Config.SanyintaiEachHp);
            int royal = _matchPace.StartHp(Config.WangqitaiHp);
            var defOwner = _nations.Values.FirstOrDefault(n => n.Side == FactionSide.Defender)?.Id ?? NationId.Yan;
            _strongholds.Add(new StrongholdState
            {
                Id = "qinglandu", Name = "青岚渡", StageOrder = 1,
                MaxHp = ferry, CurrentHp = ferry,
                Status = StrongholdStatus.Active, OwnerNation = defOwner, LaneIndex = 1
            });
            _strongholds.Add(new StrongholdState
            {
                Id = "yunjinguan", Name = "云津关", StageOrder = 2,
                MaxHp = gate, CurrentHp = gate,
                Status = StrongholdStatus.Locked, OwnerNation = defOwner, LaneIndex = 1
            });
            for (var i = 1; i <= 3; i++)
            {
                _strongholds.Add(new StrongholdState
                {
                    Id = $"sanyintai_{i}", Name = CampName(i), StageOrder = 3,
                    MaxHp = camp, CurrentHp = camp,
                    Status = StrongholdStatus.Locked, OwnerNation = defOwner, LaneIndex = i
                });
            }
            _strongholds.Add(new StrongholdState
            {
                Id = "wangqitai", Name = "王旗台", StageOrder = 4,
                MaxHp = royal, CurrentHp = royal,
                Status = StrongholdStatus.Locked, OwnerNation = defOwner, LaneIndex = 1,
                // The offline exercise keeps its original preview. A live
                // siege uses the current camp garrisons and never a locked flag.
                DefenseReduction = FieldSiege ? 0 : Config.UnbrokenSealDamageReduction
            });
        }
        else if (mode is GameModeType.FourSeals or GameModeType.DiplomacyWar)
        {
            for (var i = 1; i <= 3; i++)
            {
                _strongholds.Add(new StrongholdState
                {
                    Id = $"seal_{i}", Name = CampName(i), StageOrder = 1,
                    MaxHp = Config.SanyintaiEachHp, CurrentHp = Config.SanyintaiEachHp,
                    Status = StrongholdStatus.Active, OwnerNation = null, LaneIndex = i
                });
            }
        }
    }

    public void ForceStartFighting()
    {
        lock (_sync)
        {
            if (Phase == BattlePhase.Preparing)
            {
                Phase = BattlePhase.Fighting;
                RemainingSeconds = _matchPace.Seconds;
                SecondsUntilNextRound = Config.RoundIntervalSeconds;
                AddReport("phase_change", null, null, null, 0, "战鼓擂响！正式开战！");
            }
        }
    }

    public void PauseMatch(string reason = "主播暂停")
    {
        lock (_sync)
        {
            if (Phase != BattlePhase.Paused && Phase != BattlePhase.Settlement)
            {
                _phaseBeforePause = Phase;
                FreezeMarshalAcknowledgements();
                Phase = BattlePhase.Paused;
                ClearField();
                AddReport("pause", null, null, null, 0, $"战局已暂停：{reason}");
            }
        }
    }

    public void ResumeMatch()
    {
        lock (_sync)
        {
            if (Phase == BattlePhase.Paused)
            {
                Phase = _phaseBeforePause;
                if (_runtimeFieldClock)
                    _marshalResumedAt = _fieldClock!.GetUtcNow().ToUnixTimeMilliseconds();
                AddReport("resume", null, null, null, 0, "战局已恢复继续交战！");
            }
        }
    }

    // Unity observes the vanguard reaching the next physical landmark. Its
    // acknowledgement is scoped to one battle and one destination, never a timer.
    public bool ConfirmMarchArrival(string battleId, int stage)
    {
        lock (_sync)
        {
            if (BattleId != battleId || Settled || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle)
                || !IsSiege(Mode)) return false;
            var destination = _strongholds.Where(h => h.StageOrder == stage && h.Status == StrongholdStatus.Active && h.AwaitingMarch).ToList();
            if (destination.Count == 0 || stage is < 2 or > 4) return false;
            if (_strongholds.Any(h => h.StageOrder < stage && h.Status != StrongholdStatus.Breached)) return false;
            foreach (var h in destination) h.AwaitingMarch = false;
            RevealCommands();
            ClearField();
            if (stage == 4) Phase = BattlePhase.FinalBattle;
            AddReport("arrived", null, null, null, stage, stage switch {
                2 => "前锋抵达云津关，肃清城外守军！",
                3 => "先锋抵达三印台，分兵争夺中军大营、左营和右营！",
                _ => "大军已抵王旗台，夺旗决胜！"
            });
            return true;
        }
    }

    // Only the local battlefield knows which individual fighters are still standing.
    // Reject stale acknowledgements including one racing a newly gifted sortie.
    public bool ConfirmOuterClear(string battleId, long observedSequence)
    {
        lock (_sync)
        {
            if (BattleId != battleId || Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle)) return false;
            var gate = _strongholds.FirstOrDefault(h => h.Id == "yunjinguan" && h.Status == StrongholdStatus.Active);
            if (gate is null || gate.AwaitingMarch || !gate.AwaitingClearance || observedSequence < _lastSortie) return false;
            if (AwaitingSorties(FactionSide.Defender)) return false;
            if (FieldSiege && (!FreshField() || !_nations.Values.Any(n => n.Side == FactionSide.Attacker && HasFieldArmy(n))))
                return false;
            gate.AwaitingClearance = false;
            _lastRamTick = _matchElapsedSeconds;
            AddReport("outer_clear", null, null, null, 0, "关外守军已清，抬撞木攻城！");
            return true;
        }
    }

    private long _lastSortie;
    private int _lastRamTick;

    // The same impact can be seen by two local windows. Consume it once, on
    // the active gate only. Time spent paused does not advance the ram clock.
    public bool ConfirmRamImpact(string battleId, int ordinal)
    {
        lock (_sync)
        {
            if (BattleId != battleId || Phase != BattlePhase.Fighting || _matchElapsedSeconds - _lastRamTick < 2)
                return false;
            var gate = _strongholds.FirstOrDefault(h => h.Id == "yunjinguan" && h.Status == StrongholdStatus.Active);
            if (gate is null || gate.AwaitingMarch || gate.AwaitingClearance || ordinal != gate.RamHits + 1) return false;
            if (FieldSiege && !FreshField()) return false;
            var lead = _nations.Values.Where(n => n.Side == FactionSide.Attacker && (!FieldSiege || HasFieldArmy(n)))
                .OrderByDescending(n => n.MatchDamage).ThenByDescending(n => n.ActivePlayers).FirstOrDefault();
            if (lead is null) return false;
            _lastRamTick = _matchElapsedSeconds;
            gate.RamHits = ordinal;
            int impact = (int)Math.Ceiling(gate.MaxHp * .25);
            ApplyDamageToStronghold(gate, impact, lead.Id, null, ram: true);
            AddReport("ram", null, null, null, ordinal, $"撞木第 {ordinal} 击，城门耐久 {gate.CurrentHp}，护盾 {gate.Shield}");
            CheckStageProgression();
            return true;
        }
    }

    public void AdjustStrongholdHp(string strongholdId, int currentHp, int? maxHp = null, int? shield = null)
    {
        lock (_sync)
        {
            var sh = _strongholds.FirstOrDefault(s => s.Id == strongholdId);
            // An open contest is scored by control. Its marker can never be destroyed.
            if (sh is null || IsSealContest) return;
            // Validate both values before committing either. A smaller maximum
            // would otherwise deal damage even if currentHp stayed unchanged.
            int nextMax = maxHp is > 0 ? maxHp.Value : sh.MaxHp;
            int nextHp = Math.Clamp(currentHp, 0, nextMax);
            if (sh.Status == StrongholdStatus.Locked && nextHp == 0) return;
            if (IsSiege(Mode))
            {
                if (Settled || sh.Status == StrongholdStatus.Breached || sh.AwaitingMarch && nextHp < sh.CurrentHp) return;
                if (FieldSiege && nextHp == 0) return;
                if (sh.Id == "yunjinguan" && (nextHp == 0 || sh.AwaitingClearance && nextHp < sh.CurrentHp)) return;
            }
            sh.MaxHp = nextMax;
            sh.CurrentHp = nextHp;
            if (shield.HasValue) sh.Shield = Math.Max(0, shield.Value);
            if (sh.CurrentHp == 0)
            {
                sh.Status = StrongholdStatus.Breached;
                sh.BreachedAtMs ??= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            else if (sh.Status == StrongholdStatus.Breached)
            {
                sh.Status = StrongholdStatus.Active;
                sh.BreachedAtMs = null;
            }
            CheckStageProgression();
        }
    }

    public void OpenDiplomacyVoting(int windowSeconds = 60)
    {
        lock (_sync)
        {
            _diplomacy.OpenVotingWindow(windowSeconds);
            var commands = string.Join("/", _nations.Values.Select(n => "盟" + n.ShortName));
            AddReport("diplomacy_open", null, null, null, 0, $"外交窗口开启！发送 {commands} 投票结盟！");
        }
    }

    public sealed record OfficeChange(string Uid, string? OfficeTitle, bool Permanent, bool Changed);

    public List<PlayerProfile> OfficeCandidates(NationId nation)
    {
        lock (_sync)
        {
            ObservePeriod();
            return !_periodTransition && Participating(nation) ? GrowthAndRankEngine.RecommendOfficeCandidates(_players.Values, nation) : [];
        }
    }

    public bool AppointOffice(string uid, string? officeTitle, bool permanent) =>
        ChangeOffice(uid, officeTitle, permanent) != null;

    public OfficeChange? ChangeOffice(string uid, string? officeTitle, bool permanent, NationId? expectedNation = null) =>
        ChangeOffice(uid, officeTitle, permanent, expectedNation, out _);

    public OfficeChange? ChangeOffice(string uid, string? officeTitle, bool permanent, NationId? expectedNation,
        out string? error, string? expectedTitle = null, bool? expectedPermanent = null, string? expectedBattleId = null)
    {
        lock (_sync)
        {
            error = null;
            ObservePeriod();
            if (_periodTransition || expectedBattleId != null && expectedBattleId != BattleId) { error = "office_changed"; return null; }
            if (string.IsNullOrWhiteSpace(uid) || !_players.TryGetValue(uid, out var p))
            { error = "office_target_missing"; return null; }
            if (expectedNation.HasValue && p.NationId != expectedNation)
            { error = "office_nation_changed"; return null; }
            // null is a legacy request. An explicit empty title expects a vacancy.
            if (expectedTitle != null && (OfficeTitles.Normalize(expectedTitle) != p.OfficeTitle ||
                expectedPermanent.HasValue && expectedPermanent.Value != p.OfficePermanent))
            { error = "office_changed"; return null; }
            string? title = OfficeTitles.Normalize(officeTitle);
            if (title != null && p.IsBlocked) { error = "office_blocked"; return null; }
            if (title != null && !Participating(p.NationId)) { error = "nation_inactive"; return null; }
            if (title is not (null or OfficeTitles.Governor or "元帅" or "大将军" or "先锋校尉"))
            { error = "office_invalid"; return null; }
            // Grandfather duplicate legacy incumbents, including those offline.
            // They may renew or resign. Nobody can take a seat until it is vacant.
            if (title is OfficeTitles.Governor or "元帅" && p.OfficeTitle != title &&
                _players.Values.Any(other => other.NationId == p.NationId && other.OfficeTitle == title))
            { error = "office_occupied"; return null; }
            permanent = title != null && permanent;
            if (p.OfficeTitle == title && p.OfficePermanent == permanent)
                return new(uid, title, permanent, false);

            string? old = p.OfficeTitle;
            p.OfficeTitle = title;
            p.OfficePermanent = permanent;
            string nation = _nations[p.NationId].Name;
            string message = title == null
                ? $"【卸任】{nation} {p.Nickname} 卸任【{old}】"
                : $"【封官授爵】{nation}任命 {p.Nickname} 为【{title}】（{(permanent ? "跨局保留" : "仅本局")}）";
            AddReport("office", p.NationId, p.Uid, p.Nickname, 0, message);
            // Office changes must never be treated as a mounted sortie or a morale boost.
            PushVisual(new VisualActionEvent
            {
                ActionType = title == null ? "OfficeDismissed" : "OfficeAppointed",
                NationId = p.NationId, UserUid = p.Uid, Nickname = p.Nickname,
                OfficeTitle = title ?? old, OfficePermanent = permanent, BannerText = message
            });
            return new(uid, title, permanent, true);
        }
    }

    public bool ChangePlayerNation(string uid, NationId newNation) => ChangePlayerNation(uid, newNation, out _);

    public bool ChangePlayerNation(string uid, NationId newNation, out string? error)
    {
        lock (_sync)
        {
            ObservePeriod();
            error = null;
            if (_periodTransition || string.IsNullOrWhiteSpace(uid) || !_players.TryGetValue(uid, out var p))
            { error = "office_target_missing"; return false; }
            if (!Enum.IsDefined(newNation)) { error = "invalid_nation"; return false; }
            if (!Participating(newNation)) { error = "nation_inactive"; return false; }
            if (p.NationId == newNation) return true;
            if (p.OfficeTitle != null) { error = "office_transfer_requires_release"; return false; }
            _diplomacy.WithdrawPendingVotes(uid);
            p.NationId = newNation;
            RecountNationPopulations();
            return true;
        }
    }

    public bool SetPlayerBlocked(string uid, bool blocked, bool resetMerit = false)
    {
        lock (_sync)
        {
            ObservePeriod();
            if (_periodTransition || !_players.TryGetValue(uid, out var p)) return false;
            if (blocked) _diplomacy.WithdrawPendingVotes(uid);
            p.IsBlocked = blocked;
            RecountNationPopulations();
            if (resetMerit)
            {
                p.MatchMerit = 0;
                p.SeasonMerit = 0;
                p.PermanentMerit = 0;
                p.NationHistoricalMerit.Clear();
            }
            return true;
        }
    }

    public void SelectLiveSource(string adapterId, long epoch, string roomId, bool? requested = null)
    {
        lock (_sync)
        {
            Deduplicator.SwitchActiveAdapter(adapterId, epoch);
            // A local lobby without a selected room is not a wildcard.
            _selectedRoomId = roomId?.Trim() ?? "";
            _requestLive = requested;
            if (_connectedSource != (adapterId, _selectedRoomId, epoch)) _connectedSource = null;
        }
    }

    public void UpdateAdapterHealth(AdapterHealthReport report, bool autoPauseOnFault = true)
    {
        lock (_sync)
        {
            if (autoPauseOnFault && (DrillLocked || _requestLive == false)) return;
            if (autoPauseOnFault && _selectedRoomId != null &&
                (report.AdapterId != "dyhub" || report.RoomId != _selectedRoomId ||
                 report.ConnectionEpoch != Deduplicator.ActiveConnectionEpoch)) return;
            var source = (report.AdapterId, report.RoomId, report.ConnectionEpoch);
            bool lost = !report.Connected && _connectedSource == source;
            _connectedSource = report.Connected ? source : null;
            AdapterHealth = report;
            if (autoPauseOnFault && lost &&
                string.Equals(report.AdapterId, Deduplicator.ActiveAdapterId, StringComparison.OrdinalIgnoreCase) &&
                Phase is BattlePhase.Fighting or BattlePhase.FinalBattle)
            {
                PauseMatch("弹幕服务已断开，请核对连接后恢复战局");
            }
        }
    }

    public void ReleaseConverterHealth(string roomId, long epoch)
    {
        lock (_sync)
        {
            if (_selectedRoomId != roomId || Deduplicator.ActiveConnectionEpoch != epoch ||
                _liveTransportConnected?.Invoke() == true || AdapterHealth is not { AdapterId: "dyhub", Connected: true } ||
                AdapterHealth.RoomId != roomId || AdapterHealth.ConnectionEpoch != epoch) return;
            UpdateAdapterHealth(new AdapterHealthReport
            {
                AdapterId = "dyhub", RoomId = roomId, ConnectionEpoch = epoch,
                Message = "转换器已断开，等待重新连接"
            });
        }
    }

    private static bool IsBatchViewer(string uid) => System.Text.RegularExpressions.Regex.IsMatch(uid,
        @"\Amock_u_[0-9a-fA-F]{32}_(?:0|[1-9][0-9]?|[1-4][0-9]{2})\z");

    // All local requests, including each batch step, validate the original
    // match and source under the entry lock. Only a planned batch creates new
    // batch seats or explicitly opens a sample diplomacy window.
    public EventIngestionDecision ProcessLocalDrillEvent(string? battleId, UnifiedEvent ev, bool batch = false)
    {
        lock (_sync)
        {
            if (ev.AdapterId != "mock" || ev.Platform != "mock" || ev.RoomId != "local_room" ||
                ev.Type is not ("comment" or "gift" or "like")) return new() { Reason = "invalid_drill_source" };
            if (battleId != BattleId) return new() { Reason = "battle_changed" };
            if (Settled) return new() { Reason = "match_settled" };
            if (LiveLocked || LiveServiceConnected || ConnectionRequested)
                return new() { Reason = "live_match_active" };
            string uid = ev.User?.Id ?? "";
            bool preset = uid is "uid_888" or "uid_889" or "uid_890" or "uid_891" or
                "uid_892" or "uid_893" or "uid_894" or "uid_895";
            if (batch ? !IsBatchViewer(uid) : !preset && (!IsBatchViewer(uid) || !_players.ContainsKey(uid)))
                return new() { Reason = "local_viewer_required" };
            if (ev.Type == "like" && ev.LikeCount <= 0) return new() { Reason = "invalid_like" };
            if (ev.Type == "gift" && (ev.Gift == null || ev.Gift.RepeatCount < 1))
                return new() { Reason = "invalid_gift" };
            if (ev.Type == "gift" && (ev.Gift == null || GiftRuleNames.Find(GiftRules, ev.Gift.GiftName)?.Enabled != true))
                return new() { Reason = "gift_unavailable" };
            if (_sourceChange) return new() { Reason = "source_changing" };
            if (batch && ev.Type == "comment" && ev.Content is "盟齐" or "盟楚" &&
                Mode == GameModeType.DiplomacyWar && !_diplomacy.VotingOpen)
                OpenDiplomacyVoting();
            return ProcessUnifiedEvent(ev, bypassAdapterCheck: true);
        }
    }

    public EventIngestionDecision ProcessUnifiedEvent(UnifiedEvent ev, bool bypassAdapterCheck = false)
    {
        lock (_sync)
        {
            var offline = bypassAdapterCheck && ev.AdapterId == "mock" && ev.Platform == "mock";
            // Both direct and converted inputs must match the selected room
            // before any health change, replay accounting, recruitment or award.
            if (!offline && _selectedRoomId != null &&
                (Deduplicator.ActiveAdapterId != "dyhub" ||
                 !DyHubIngestSession.Matches(ev, _selectedRoomId, Deduplicator.ActiveConnectionEpoch)))
                return new EventIngestionDecision { Reason = "wrong_live_source" };

            // A paused stream, a room change or a practice match rejects even
            // heartbeats. No channel may flip health or pause the drill.
            if (!offline && _selectedRoomId != null)
            {
                if (DrillLocked) return new() { Reason = "drill_match_active" };
                if (_sourceChange) return new() { Reason = "source_changing" };
                if (_requestLive == false) return new() { Reason = "source_disconnected" };
            }
            if (ev.Type == "heartbeat" && ev.Health is not null)
            {
                UpdateAdapterHealth(ev.Health);
                return new EventIngestionDecision { Accepted = true, Reason = "heartbeat" };
            }

            var interaction = ev.Type?.ToLowerInvariant();
            if (!offline && ev.AdapterId == "dyhub" && interaction is ("comment" or "like" or "gift"))
            {
                if (ev.Platform != "douyin" || string.IsNullOrWhiteSpace(ev.EventId))
                    return new EventIngestionDecision { Reason = "wrong_live_source" };
                if (interaction == "gift" && (ev.Gift == null || string.IsNullOrWhiteSpace(ev.Gift.GiftName) ||
                    ev.Gift.GiftName.Trim().Any(char.IsControl) ||
                    ev.Gift.RepeatCount < 1 || ev.Gift.DiamondValue < 0))
                    return new EventIngestionDecision { Reason = "invalid_gift" };
            }

            // Explicit opt-in applies to the room and to the desk's isolated
            // practice session. Scripted exercises have their own fixed roster.
            bool audience = _marshalLedger && (_selectedRoomId != null || offline) &&
                interaction is "comment" or "gift" or "like";
            if (audience && InvalidCheer(ev, interaction!) is { } invalid)
                return new() { Reason = invalid };

            // Bind one room OR one drill to the entire round before looking
            // up a player, an award or an idempotency key in that scope.
            if (_selectedRoomId is not null && interaction is ("comment" or "gift" or "like") &&
                !string.IsNullOrWhiteSpace(ev.User?.Id) && !string.IsNullOrWhiteSpace(ev.EventId))
            {
                if (EnterSource(offline, ev) is { } blocked) return new() { Reason = blocked };
            }
            if (interaction == "gift" && _marshalEventIds.Contains(ev.EventId))
                return new EventIngestionDecision { Reason = "duplicate_event_id" };
            var decision = Deduplicator.Evaluate(ev, bypassAdapterCheck);
            if (!decision.Accepted)
            {
                return decision;
            }

            if (ev.User is null || string.IsNullOrWhiteSpace(ev.User.Id))
            {
                return new EventIngestionDecision { Accepted = false, Reason = "missing_user" };
            }

            if (_players.TryGetValue(ev.User.Id, out var existing) && existing.IsBlocked)
            {
                return new EventIngestionDecision { Accepted = false, Reason = "user_blocked" };
            }

            int delta = decision.EffectiveGiftDelta;
            string feedback = "ok";
            if (Settled)
            {
                // Keep the finished result immutable. Normal chat still reaches
                // the room log, and acknowledgement never runs a tactical cue.
                feedback = "match_settled";
                if (interaction is "like" or "gift" ||
                    interaction == "comment" && ParseBattleCommand(ev.Content).Type != ParsedCommandType.None)
                    decision = new() { Reason = feedback };
            }
            else switch (interaction)
            {
                case "comment":
                    if (audience && existing?.JoinedCurrentMatch != true &&
                        ParseBattleCommand(ev.Content).Type is ParsedCommandType.MoveLane or ParsedCommandType.SetStance)
                        decision = new() { Reason = "nation_required" };
                    else decision = HandleComment(ev) ?? decision;
                    break;
                case "like":
                    if (InactiveOfficer(existing)) decision = new() { Reason = "nation_inactive" };
                    else if (audience && existing?.JoinedCurrentMatch != true)
                        decision = new() { Reason = "nation_required" };
                    else
                    {
                        if (existing != null && ev.LikeCount > Math.Min(50, 100 - _nations[existing.NationId].WarDrumEnergy))
                            feedback = "capped";
                        HandleLike(ev);
                    }
                    break;
                case "gift":
                    decision = DispatchGift(ev, existing, delta, audience, out feedback) ?? decision;
                    break;
            }

            if (audience)
            {
                if (!decision.Accepted) feedback = decision.Reason switch
                {
                    "nation_required" => "gift_requires_nation",
                    "gift_disabled" or "gift_unmapped" or "gift_requires_nation" or "nation_inactive" or
                        "match_settled" => decision.Reason,
                    _ => "unavailable"
                };
                decision = RecordCheer(ev, interaction!, delta, decision, feedback);
            }

            if (decision.Accepted && ev.AdapterId == "dyhub" && ev.Platform == "douyin" && interaction is ("comment" or "gift" or "like")
                && _players.TryGetValue(ev.User.Id, out var live) && live.JoinedCurrentMatch)
                _liveParticipationBattleId = BattleId;
            return decision;
        }
    }

    private bool Participating(NationId id) =>
        _nations.TryGetValue(id, out var n) && n.Side != FactionSide.Neutral;

    private bool InactiveOfficer(PlayerProfile? p) =>
        p?.OfficeTitle != null && !Participating(p.NationId);

    private PlayerProfile EnsurePlayer(EventUser user, NationId? requestedNation)
    {
        if (_players.TryGetValue(user.Id, out var p))
        {
            var newlyJoinedMatch = !p.JoinedCurrentMatch;
            // A historic profile does not reserve a slot in the next match.
            // Officers are rejected at the command boundary until released.
            if (newlyJoinedMatch && requestedNation == null && !Participating(p.NationId))
                requestedNation = PickLeastPopulatedNation();
            p.JoinedCurrentMatch = true;
            p.Nickname = string.IsNullOrWhiteSpace(user.Nickname) ? p.Nickname : user.Nickname;
            if (!string.IsNullOrWhiteSpace(user.Avatar)) p.Avatar = user.Avatar;
            if (!string.IsNullOrWhiteSpace(user.SecUid)) p.SecUid = user.SecUid;
            p.LastActiveAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (p.OfficeTitle == null && requestedNation.HasValue && requestedNation.Value != p.NationId &&
                (newlyJoinedMatch || Config.AllowMidMatchNationSwitch || Phase == BattlePhase.Preparing))
            {
                _diplomacy.WithdrawPendingVotes(p.Uid);
                p.NationId = requestedNation.Value;
            }
            if (newlyJoinedMatch || requestedNation.HasValue)
            {
                RecountNationPopulations();
            }
            return p;
        }

        var assignedNation = requestedNation ?? PickLeastPopulatedNation();
        var created = new PlayerProfile
        {
            Uid = user.Id,
            SecUid = user.SecUid,
            Nickname = string.IsNullOrWhiteSpace(user.Nickname) ? $"侠客_{user.Id[..Math.Min(4, user.Id.Length)]}" : user.Nickname,
            Avatar = user.Avatar,
            NationId = assignedNation,
            CurrentLane = 1,
            JoinedCurrentMatch = true,
            RankTitle = "新兵",
            RegisteredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            LastActiveAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        _players[user.Id] = created;
        RecountNationPopulations();
        return created;
    }

    private NationId PickLeastPopulatedNation()
    {
        return _nations.Values.Where(n => n.Side != FactionSide.Neutral)
            .OrderBy(n => n.ActivePlayers).ThenBy(n => n.Side).First().Id;
    }

    private EventIngestionDecision? HandleComment(UnifiedEvent ev)
    {
        var cmd = ParseBattleCommand(ev.Content);
        if (cmd.Type == ParsedCommandType.None) return null;
        if (cmd.Type is ParsedCommandType.MoveLane or ParsedCommandType.SetStance &&
            _players.TryGetValue(ev.User!.Id, out var officer) && InactiveOfficer(officer))
            return new() { Reason = "nation_inactive" };

        var nowMs = ev.Timestamp > 0 ? ev.Timestamp : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        switch (cmd.Type)
        {
            case ParsedCommandType.JoinNation when cmd.TargetNation.HasValue:
            {
                if (!Participating(cmd.TargetNation.Value)) return new() { Reason = "nation_inactive" };
                bool switching = _players.TryGetValue(ev.User!.Id, out var previous) && previous.JoinedCurrentMatch;
                if (previous?.OfficeTitle != null && previous.NationId != cmd.TargetNation.Value)
                    return new EventIngestionDecision { Reason = "office_transfer_requires_release" };
                if (switching)
                {
                    if (previous!.NationId == cmd.TargetNation.Value)
                        return new EventIngestionDecision { Accepted = true, Reason = "already_joined" };
                    if (!Config.AllowMidMatchNationSwitch && Phase != BattlePhase.Preparing)
                        return new EventIngestionDecision { Reason = "nation_switch_locked" };
                }
                var player = EnsurePlayer(ev.User!, cmd.TargetNation.Value);
                if (Phase == BattlePhase.Preparing && RemainingSeconds <= 0 &&
                    _selectedRoomId != null && player.JoinedCurrentMatch) ForceStartFighting();
                if (!switching) AwardMatchMerit(player, 10);
                string destination = NationLabel(player.NationId);
                AddReport(switching ? "nation_switch" : "join", player.NationId, player.Uid, player.Nickname,
                    switching ? 0 : 10, switching ? $"{player.Nickname} 转入【{destination}】" :
                    $"{player.Nickname} 响应号召加入【{destination}】，军营集结出征！");
                PushVisual(new VisualActionEvent
                {
                    ActionType = "SpawnTroop",
                    NationId = player.NationId,
                    UserUid = player.Uid,
                    Nickname = player.Nickname,
                    OfficeTitle = player.OfficeTitle,
                    UnitType = UnitType.Infantry,
                    Lane = player.CurrentLane,
                    Amount = 1,
                    BannerText = $"{player.Nickname} {(switching ? "转入" : "加入")}{destination}"
                });
                break;
            }

            case ParsedCommandType.MoveLane when cmd.TargetLane.HasValue:
            {
                var player = EnsurePlayer(ev.User!, null);
                player.CurrentLane = Math.Clamp(cmd.TargetLane.Value, 1, 3);
                RecountNationPopulations();
                if (_orderedThisRound.Add(player.Uid)) AwardMatchMerit(player, 4);
                var atSeals = Mode is GameModeType.FourSeals or GameModeType.DiplomacyWar ||
                    _strongholds.Any(h => h.StageOrder == 3 && h.Status == StrongholdStatus.Active);
                var order = atSeals ? CampName(player.CurrentLane)
                    : player.CurrentLane switch { 1 => "正面", 2 => "左翼", _ => "右翼" };
                var laneName = $"{order}(令{player.CurrentLane})";
                AddReport("move_lane", player.NationId, player.Uid, player.Nickname, player.CurrentLane,
                    $"{player.Nickname} 挥旗调兵转往【{laneName}】！");
                PushVisual(new VisualActionEvent
                {
                    ActionType = "MoveLane",
                    NationId = player.NationId,
                    UserUid = player.Uid,
                    Nickname = player.Nickname,
                    Lane = player.CurrentLane,
                    UnitType = UnitType.Infantry,
                    BannerText = $"{player.Nickname} → {laneName}"
                });
                break;
            }

            case ParsedCommandType.SetStance when cmd.Stance is not null:
            {
                var player = EnsurePlayer(ev.User!, null);
                player.Stance = cmd.Stance;
                if (_drummedThisRound.Add(player.Uid))
                {
                    AwardMatchMerit(player, 3);
                    AddDrumEnergy(player, 4, announceBeat: true);
                }
                break;
            }

            case ParsedCommandType.DiplomacyVote when cmd.TargetNation.HasValue:
            {
                if (Mode != GameModeType.DiplomacyWar) return new EventIngestionDecision { Reason = "diplomacy_unavailable" };
                if (!_players.TryGetValue(ev.User!.Id, out var member) || !member.JoinedCurrentMatch)
                    return new EventIngestionDecision { Reason = "diplomacy_join_first" };
                var (formed, alliance, reason) = _diplomacy.CastVote(member.Uid, member.NationId, cmd.TargetNation.Value, Config, nowMs);
                if (!formed && reason != "vote_recorded")
                    return new EventIngestionDecision { Reason = reason ?? "diplomacy_unavailable" };
                var player = EnsurePlayer(ev.User, null);
                AwardMatchMerit(player, 5);
                if (formed && alliance is not null)
                {
                    var text = $"【合纵结盟】{NationLabel(alliance.NationA)}与{NationLabel(alliance.NationB)}结盟 {Config.DiplomacyDurationSeconds} 秒，共享三印台各营得分！";
                    AddReport("diplomacy_formed", player.NationId, player.Uid, player.Nickname, Config.DiplomacyDurationSeconds, text);
                    PushVisual(new VisualActionEvent
                    {
                        ActionType = "DiplomacyFormed",
                        NationId = alliance.NationA,
                        BannerText = text,
                        Amount = Config.DiplomacyDurationSeconds
                    });
                }
                else
                {
                    AddReport("diplomacy_vote", player.NationId, player.Uid, player.Nickname, 1,
                        $"{player.Nickname} 倡议与{NationLabel(cmd.TargetNation.Value)}结盟（发 盟{_nations[player.NationId].ShortName} 响应）");
                }
                break;
            }
        }
        return null;
    }

    private void HandleLike(UnifiedEvent ev)
    {
        var player = EnsurePlayer(ev.User!, null);
        var count = Math.Clamp(ev.LikeCount <= 0 ? 1 : ev.LikeCount, 1, 50);
        AwardMatchMerit(player, Math.Max(1, count / 5));
        AddDrumEnergy(player, count, announceBeat: false);
    }

    private void AddDrumEnergy(PlayerProfile player, int requested, bool announceBeat)
    {
        var nation = _nations[player.NationId];
        int gain = Math.Min(requested, 100 - nation.WarDrumEnergy);
        if (gain <= 0) return;
        nation.WarDrumEnergy += gain;
        bool full = nation.WarDrumEnergy == 100;
        if (!full && !announceBeat) return;
        PushVisual(new VisualActionEvent
        {
            ActionType = full ? "WarDrumBurst" : "DrumBeat",
            NationId = player.NationId, UserUid = player.Uid, Nickname = player.Nickname,
            Lane = player.CurrentLane, Amount = gain,
            BannerText = full ? $"{nation.Name} 战鼓已满 · 100/100" : $"{nation.Name} 战鼓 +{gain} · {nation.WarDrumEnergy}/100"
        });
    }

    private EventIngestionDecision? DispatchGift(UnifiedEvent ev, PlayerProfile? existing, int delta,
        bool audience, out string feedback)
    {
        feedback = "ok";
        if (string.IsNullOrWhiteSpace(ev.Gift?.GiftName) || delta <= 0) return new() { Reason = "invalid_gift" };

        // Price-based test tables never select a tactic for a live room, even
        // in a Debug build. Accept only a named, enabled mapping or its alias.
        GiftRule? rule;
        bool automatic = false;
        string? battleName = null;
        if (!audience && _giftBands != null)
        {
            (rule, automatic) = _giftBands.Resolve(GiftRules, ev.Gift.GiftName, ev.Gift.DiamondValue);
            if (rule == null) return new() { Reason = "gift_disabled" };
        }
        else
        {
            rule = GiftRuleNames.FindConfigured(GiftRules, ev.Gift.GiftName, out battleName);
            if (rule == null) return new() { Reason = "gift_unmapped" };
            if (!rule.Enabled) return new() { Reason = "gift_disabled" };
        }
        if (BuffRejection(rule, automatic, existing) is { } rejection) return new() { Reason = rejection };
        if (InactiveOfficer(existing)) return new() { Reason = "nation_inactive" };
        if (audience && existing?.JoinedCurrentMatch != true) return new() { Reason = "gift_requires_nation" };
        feedback = HandleGift(ev, delta, rule, automatic, battleName);
        return null;
    }

    private string HandleGift(UnifiedEvent ev, int deltaCount, GiftRule rule, bool automatic, string? battleName)
    {
        if (ev.Gift is null || deltaCount <= 0) return "unavailable";
        var player = EnsurePlayer(ev.User!, null);
        battleName ??= ev.Gift.GiftName;
        // Unity uses the cue to select the animation and a separate label for viewers.
        string Cue(string action) => GiftRuleNames.ForBattleCue(rule,
            GiftBandsEnabled && automatic ? rule.GiftName : battleName, action);
        string Label(string? action = null) => GiftRuleNames.ForAudience(rule, battleName, action);

        // A hidden banner is still a complete gameplay and camera event.
        // Apply the switch in one place, including salutes and throttled gifts.
        void SendCue(VisualActionEvent cue)
        {
            cue.SuppressGiftBanner = !rule.TriggerBroadcast;
            if (cue.SuppressGiftBanner) cue.BannerText = null;
            PushVisual(cue);
        }

        void Salute() => SendCue(new VisualActionEvent
        {
            GiftName = battleName, GiftDisplayName = Label(), GiftCount = deltaCount, ActionType = "GiftSalute",
            NationId = player.NationId, UserUid = player.Uid, Nickname = player.Nickname,
            UnitType = rule.UnitType, Lane = player.CurrentLane
        });

        var nowMs = ev.Timestamp > 0 ? ev.Timestamp : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long meritGain = (long)rule.MeritValue * deltaCount;
        // A courtesy salute before combat (or during a pause) must not consume
        // the first real deployment when fighting starts or resumes.
        if (rule.UnitType != UnitType.MarshalSkill && rule.CooldownSeconds > 0 &&
            Phase is BattlePhase.Fighting or BattlePhase.FinalBattle)
        {
            var cdKey = $"{player.Uid}|{rule.Id}";
            if (_playerGiftCooldownUntilMs.TryGetValue(cdKey, out var untilMs) && nowMs < untilMs)
            {
                // Still award merit & visual feedback, but throttle burst impact
                AwardMatchMerit(player, meritGain);
                Salute();
                AddReport("gift_cooldown", player.NationId, player.Uid, player.Nickname, meritGain,
                    $"{player.Nickname} 送出 {Label()}×{deltaCount}，本次助威已计入，尚未到再次出动时间，功勋 +{meritGain}");
                return "cooldown";
            }
            _playerGiftCooldownUntilMs[cdKey] = nowMs + rule.CooldownSeconds * 1000L;
        }

        var nation = _nations[player.NationId];
        if (rule.UnitType == UnitType.MarshalSkill)
        {
            // A charge represents one actual item, independent of the combo
            // multiplier, reinforcement cap, donor cooldown and current phase.
            const string action = "MarshalSkill";
            AwardMatchMerit(player, meritGain);
            string message = $"{player.Nickname} 为{nation.Name}送出 {Label(action)}×{deltaCount}，存入{deltaCount}招，待主将接战施放";
            var cue = new VisualActionEvent
            {
                GiftName = battleName, GiftDisplayName = Label(action), GiftCount = deltaCount,
                ActionType = action, UnitType = rule.UnitType, NationId = player.NationId,
                UserUid = player.Uid, Nickname = player.Nickname, Lane = player.CurrentLane,
                Amount = deltaCount, BannerText = message
            };
            AddReport("marshal_skill", player.NationId, player.Uid, player.Nickname, deltaCount, message);
            SendCue(cue);
            GrantMarshalBatch(nation, cue, ev.EventId);
            return "stored";
        }

        var scaledCount = (int)Math.Clamp(Math.Round(deltaCount * Config.ComboMultiplier), 1d, int.MaxValue);
        AwardMatchMerit(player, meritGain);

        if (Phase is BattlePhase.Preparing or BattlePhase.Paused or BattlePhase.Settlement)
        {
            Salute();
            AddReport("gift_prep", player.NationId, player.Uid, player.Nickname, meritGain,
                $"{player.Nickname} {(Phase == BattlePhase.Paused ? "暂停期间" : "备战时")}送出 {Label()}×{deltaCount}，功勋 +{meritGain}");
            return Phase == BattlePhase.Paused ? "paused" : "preparing";
        }

        // An army-wide order is complete before per-mode support or deployment.
        if (NationBuffRules.IsReserved(rule))
        {
            string action = rule.UnitType.ToString();
            var cue = new VisualActionEvent
            {
                GiftName = battleName, GiftDisplayName = Label(action), GiftCount = deltaCount,
                ActionType = action, UnitType = rule.UnitType, NationId = player.NationId,
                UserUid = player.Uid, Nickname = player.Nickname, Lane = player.CurrentLane
            };
            ApplyNationBuff(rule, cue);
            SendCue(cue);
            return "buff";
        }

        if (rule.Tier == GiftTier.Guard || rule.UnitType == UnitType.ShieldGuard)
        {
            var guard = GrantGuard(player, nation, rule, scaledCount);
            if (guard is null) { Salute(); return "no_target"; }
            var (targetId, amount, message) = guard.Value;
            AddReport("gift_guard", player.NationId, player.Uid, player.Nickname, amount, message);
            SendCue(new VisualActionEvent
            {
                GiftName = battleName, GiftDisplayName = Label(), GiftCount = deltaCount,
                ActionType = "ShieldDome",
                NationId = player.NationId, UserUid = player.Uid, Nickname = player.Nickname,
                UnitType = UnitType.ShieldGuard, Lane = player.CurrentLane,
                Amount = amount, TargetStrongholdId = targetId, BannerText = message
            });
            return amount > 0 ? "guard" : "capped";
        }

        // One physical squad per accepted event. A combo increases its size without
        // multiplying server damage a second time. Salutes and joins never pass here.
        int infantryCount = rule.UnitType == UnitType.Infantry
            ? (int)Math.Min(12L, (long)rule.InfantryPerGift * deltaCount) : 0;
        var target = FindAttackTarget(player.NationId, player.CurrentLane);
        if (target is null) { Salute(); return "no_target"; }

        // Only explicit mappings can issue wall orders, regardless of gift price.
        string combatAction = automatic ? GiftActionType(rule) : CombatGiftAction(rule, nation.Side, target);
        string cueName = Cue(combatAction);
        string displayName = Label(combatAction);
        string maneuver = combatAction switch
        {
            "GateStone" => "城头投石", "GateTimber" => "城头滚木",
            "GateAim" => "点射投手", "GateVolley" => "齐射城头",
            _ => UnitDisplayName(rule.UnitType)
        };
        long rawDamage = (long)rule.DamageValue * scaledCount;
        int cappedDamage;
        if (rule.Tier == GiftTier.Ultimate && rule.InstantClearOption)
        {
            cappedDamage = target.CurrentHp + target.Shield;
        }
        else
        {
            var cap = Math.Max(1, (int)Math.Round(target.MaxHp * rule.MaxHpPercentCap));
            cappedDamage = (int)Math.Clamp(rawDamage, 0, cap);
        }

        if (nation.Side != FactionSide.Defender && target.DefenseReduction > 0 && cappedDamage > 0)
        {
            cappedDamage = target.DefenseReduction >= 1 ? 0 :
                (int)Math.Max(1, Math.Round(cappedDamage * (1.0 - target.DefenseReduction)));
        }

        // Summons still deploy on the road or without a field report. They
        // cannot spend the final point or announce a fictional advance.
        if (FieldSiege && nation.Side != FactionSide.Defender)
            cappedDamage = FieldSupport(target, cappedDamage);

        // Per-stronghold 1-second burst throttle (max 35% of MaxHp per second across simultaneous gifts unless InstantClearOption)
        if (!IsSealContest && !(rule.Tier == GiftTier.Ultimate && rule.InstantClearOption))
        {
            var secBucket = nowMs / 1000L;
            var maxPerSec = Math.Max(50, (int)Math.Round(target.MaxHp * 0.35));
            _strongholdSecondGiftBurst.TryGetValue(target.Id, out var burst);
            var usedThisSec = burst.WindowSecond == secBucket ? burst.DamageAcc : 0;
            var allowed = Math.Max(0, maxPerSec - usedThisSec);
            cappedDamage = Math.Min(cappedDamage, allowed);
            _strongholdSecondGiftBurst[target.Id] = (secBucket, usedThisSec + cappedDamage);
        }

        string order = $"{player.Nickname} 下令【{maneuver}】 · {Label()}×{deltaCount}";
        // A sortie protects the current gate. Never debit its HP for the defenders' gifts.
        if (nation.Side == FactionSide.Defender && IsSiege(Mode))
        {
            int cover = Math.Min(cappedDamage, Math.Max(0, target.MaxHp - target.Shield));
            target.Shield += cover;
            player.MatchDefense += cover;
            nation.MatchDefense += cover;
            AddReport("gift_defense", player.NationId, player.Uid, player.Nickname, cover,
                cover > 0 ? $"{order}，{target.Name}援防 +{cover}" : order);
            SendCue(new VisualActionEvent
            {
                GiftName=cueName, GiftDisplayName=displayName, GiftCount=deltaCount, ActionType=combatAction,
                InfantryCount=infantryCount,
                NationId=player.NationId, UserUid=player.Uid, Nickname=player.Nickname,
                UnitType=rule.UnitType, OfficeTitle=player.OfficeTitle, Lane=player.CurrentLane,
                TargetStrongholdId=target.Id, Amount=cover
            });
            return "order";
        }
        if(target.Id=="yunjinguan")cappedDamage=Math.Min(cappedDamage,Math.Max(0,target.CurrentHp-1+target.Shield));
        int coverSpent = 0, durabilityLost = 0;
        string banner;
        if (IsSealContest)
        {
            // Seal support uses a per-nation, per-lane budget. A large burst must never
            // lock an opponent out of the same seal or turn the marker into a ruin.
            cappedDamage = AddSealSupport(target, player.NationId, cappedDamage);
            banner = cappedDamage > 0
                ? $"{player.Nickname} 支援【{target.Name}】，争夺助力 +{cappedDamage}"
                : $"{player.Nickname} 支援【{target.Name}】，本国当前助力已满";
            AddReport("seal_support", player.NationId, player.Uid, player.Nickname, cappedDamage, banner);
        }
        else
        {
            // A deployment order is independent of damage. Use the actual
            // before/after deltas even on the road or behind a full shield.
            int shield = target.Shield, hp = target.CurrentHp;
            int hit = (int)Math.Min(cappedDamage, (long)shield + hp);
            ApplyDamageToStronghold(target, hit, player.NationId, player);
            coverSpent = Math.Max(0, shield - target.Shield);
            durabilityLost = Math.Max(0, hp - target.CurrentHp);
            cappedDamage = coverSpent + durabilityLost;
            banner = cappedDamage == 0 ? order : $"{order}，{target.Name}" +
                (coverSpent > 0 ? $"抵消援防 {coverSpent}" : "") +
                (coverSpent > 0 && durabilityLost > 0 ? "，" : "") +
                (durabilityLost > 0 ? $"耐久 −{durabilityLost}" : "");
            AddReport("gift_attack", player.NationId, player.Uid, player.Nickname, cappedDamage,
                banner, true, coverSpent, durabilityLost);
        }

        SendCue(new VisualActionEvent
        {
            GiftName = cueName, GiftDisplayName = displayName, GiftCount = deltaCount,
            ActionType = combatAction,
            InfantryCount = infantryCount,
            NationId = player.NationId,
            UserUid = player.Uid,
            Nickname = player.Nickname,
            OfficeTitle = player.OfficeTitle,
            UnitType = rule.UnitType,
            Lane = player.CurrentLane,
            Amount = cappedDamage,
            SupportBreakdown = !IsSealContest,
            CoverSpent = coverSpent,
            DurabilityLost = durabilityLost,
            TargetStrongholdId = target.Id,
            BannerText = banner
        });

        CheckStageProgression();
        return "order";
    }

    /// <summary>
    /// Advances simulation by 1 second (called by Server hosted timer or unit tests).
    /// </summary>
    public bool TickOneSecond(long? nowMsOverride = null)
    {
        lock (_sync)
        {
            var nowMs = nowMsOverride ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (Phase == BattlePhase.Paused) return false;
            // A new lobby waits for this battle's first enlisted viewer. Persisted
            // profiles, office appointments and idle connections do not start it.
            if (Phase == BattlePhase.Preparing && !_nations.Values.Any(n => n.ActivePlayers > 0)) return false;

            RemainingSeconds = Math.Max(0, RemainingSeconds - 1);

            if (Phase == BattlePhase.Preparing)
            {
                if (RemainingSeconds <= 0)
                {
                    Phase = BattlePhase.Fighting;
                    RemainingSeconds = _matchPace.Seconds;
                    SecondsUntilNextRound = Config.RoundIntervalSeconds;
                    AddReport("phase_change", null, null, null, 0, "备战结束，四境烽火正式燃起！");
                }
                return false;
            }

            if (Phase == BattlePhase.Settlement)
            {
                return false;
            }

            _matchElapsedSeconds++;
            TickCommands();
            // Advance on the match clock only. Pause, preparation and settlement do not consume the buff.
            foreach (var n in _nations.Values)
            {
                if (n.GuardSeconds > 0 && --n.GuardSeconds == 0) n.GuardReduction = 0;
                TickNationBuffs(n);
                if (n.MoraleHoldRemaining > 0) n.MoraleHoldRemaining--;
                else n.Morale = Math.Max(0, n.Morale - Math.Clamp(Config.MoraleDecayPerSecond, 0, 100));
            }

            if (Mode == GameModeType.DiplomacyWar)
            {
                var expired = _diplomacy.Tick(1, Config, nowMs);
                foreach (var a in expired)
                {
                    AddReport("diplomacy_expired", null, null, null, 0,
                        $"【盟约期满】{NationLabel(a.NationA)} 与 {NationLabel(a.NationB)} 临时同盟解除，恢复独立角逐！");
                }
            }

            if (FieldSiege)
            {
                AdvanceFieldOccupation();
                if (Settled) return true;
            }

            SecondsUntilNextRound--;
            if (SecondsUntilNextRound <= 0)
            {
                SecondsUntilNextRound = Config.RoundIntervalSeconds;
                SettleCombatRound(nowMs);
            }

            if (RemainingSeconds <= 0 && Phase is BattlePhase.Fighting or BattlePhase.FinalBattle)
            {
                FinalizeMatchOnTimeout();
                return true;
            }

            return Phase == BattlePhase.Settlement;
        }
    }

    /// <summary>
    /// Core 20-second periodic tactical settlement.
    /// Publicly callable for deterministic testing and interactive sandbox verification.
    /// </summary>
    public RoundSettlementResult SettleCombatRound(long? nowMsOverride = null)
    {
        lock (_sync)
        {
            if (Phase is not (BattlePhase.Fighting or BattlePhase.FinalBattle))
                return new RoundSettlementResult { RoundNumber = RoundNumber, Summary = "当前不在交战阶段" };
            var nowMs = nowMsOverride ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool activeField = !FieldSiege || CanSpendFieldDrums();
            RoundNumber++;
            _orderedThisRound.Clear();
            _drummedThisRound.Clear();
            // Check the starting objective. A successful push may immediately
            // activate the next landmark and put the column back on the road.
            bool useDrums = activeField && _nations.Values.Any(n => n.ActivePlayers > 0) &&
                (IsSealContest ||
                 _strongholds.Any(s => s.Status == StrongholdStatus.Active && !s.AwaitingMarch && !s.AwaitingClearance));

            RoundSettlementResult result = Mode switch
            {
                GameModeType.FourSeals or GameModeType.DiplomacyWar => SettleSealCompetitionRound(nowMs),
                _ => SettleSiegeRound()
            };

            if (useDrums)
                foreach (var n in _nations.Values) n.WarDrumEnergy = Math.Max(0, n.WarDrumEnergy - 15);

            LastRound = result;
            AddReport("round_settlement", null, null, null, result.PushAmount, result.Summary);
            PushVisual(new VisualActionEvent
            {
                ActionType = "RoundSettlement",
                TargetStrongholdId = result.TargetStrongholdId,
                Amount = result.PushAmount,
                BannerText = result.Summary
            });

            // Keep victory as the final cue, after reporting the decisive round.
            CheckStageProgression();
            return result;
        }
    }

    /// <summary>
    /// Pure tactical push calculation matching exact verified conversation benchmarks:
    /// - 4v4 front + 2v2 flank => 115 push
    /// - 3v4 front + 3v2 flank => 123 push (+8 flank breakthrough)
    /// - 3v3 front + 3v3 flank => 115 push
    /// </summary>
    public static int CalculateLanePush(
        int frontAttackers,
        int frontDefenders,
        int flankAttackers,
        int flankDefenders,
        double defenderBonus = 0.0,
        double warDrumBonus = 0.0,
        double defenderDrumBonus = 0.0)
    {
        var totalAtk = frontAttackers + flankAttackers;
        var totalDef = frontDefenders + flankDefenders;
        if (totalAtk <= 0) return 0;

        double basePush = 115.0 * (0.5 + 0.5 * totalAtk / 6.0) / (0.5 + 0.5 * totalDef / 6.0);
        int frontDelta = Math.Max(0, frontAttackers - frontDefenders) * 5
                         - Math.Max(0, frontDefenders - frontAttackers) * 2;
        int flankDelta = Math.Max(0, flankAttackers - flankDefenders) * 10
                         - Math.Max(0, flankDefenders - flankAttackers) * 2;

        double raw = Math.Max(10.0, basePush + frontDelta + flankDelta);
        raw *= (1.0 + Math.Clamp(warDrumBonus, 0.0, 0.25)) /
               (1.0 + Math.Clamp(defenderDrumBonus, 0.0, 0.25));
        if (defenderBonus > 0)
        {
            raw /= (1.0 + defenderBonus);
        }

        return (int)Math.Round(raw, MidpointRounding.AwayFromZero);
    }

    private static double DrumBonus(NationState n) =>
        n.ActivePlayers > 0 ? Math.Clamp(n.WarDrumEnergy, 0, 100) / 1000.0 : 0;

    private double MoraleBonus(NationId id) =>
        _nations[id].Morale / 100 * Math.Clamp(Config.MaxMoraleBonus, 0, 0.25);

    // Each nation buffs only the players it contributes to this particular engagement.
    private int ApplyMorale(int push, List<PlayerProfile> attackers, List<PlayerProfile> defenders, int? lane = null)
    {
        if (push == 0) return 0;
        double Bonus(List<PlayerProfile> group) => group
            .Where(p => lane == null || p.CurrentLane == lane)
            .Select(p => MoraleBonus(p.NationId)).DefaultIfEmpty(0).Average();
        return (int)Math.Round(push * (1 + Bonus(attackers)) / (1 + Bonus(defenders)), MidpointRounding.AwayFromZero);
    }

    private RoundSettlementResult SettleSiegeRound()
    {
        var activeStrongholds = _strongholds.Where(s => s.Status == StrongholdStatus.Active).ToList();
        var target = activeStrongholds.FirstOrDefault();
        if (target is null)
        {
            return new RoundSettlementResult { RoundNumber = RoundNumber, Summary = "当前无可攻据点" };
        }

        var attackers = _players.Values.Where(p => !p.IsBlocked && p.JoinedCurrentMatch && _nations[p.NationId].Side == FactionSide.Attacker).ToList();
        var defenders = _players.Values.Where(p => !p.IsBlocked && p.JoinedCurrentMatch && _nations[p.NationId].Side == FactionSide.Defender).ToList();
        if (target.AwaitingMarch || target.AwaitingClearance)
        {
            AwardRoundParticipationMerit(attackers, defenders);
            return new RoundSettlementResult { RoundNumber=RoundNumber, TargetStrongholdId=target.Id,
                RemainingHp=target.CurrentHp, PushAmount=0, Summary=target.AwaitingMarch?"向下一据点行军，抵达后开战":"关外激战，肃清守军后进撞木" };
        }

        if (FieldSiege)
        {
            AwardRoundParticipationMerit(attackers, defenders);
            return FieldReport(activeStrongholds);
        }

        int frontAtk = attackers.Count(p => p.CurrentLane == 1);
        int frontDef = defenders.Count(p => p.CurrentLane == 1);
        int flankAtk = attackers.Count(p => p.CurrentLane >= 2);
        int flankDef = defenders.Count(p => p.CurrentLane >= 2);

        // Only the offline exercise estimates troop strength from viewers.
        // The live path above already receives the scaled roster from Unity.
        int Defence(int companies) =>
            (int)Math.Round(companies * _defenderTroopMultiplier, MidpointRounding.AwayFromZero);
        double defenderBonus = Mode == GameModeType.ThreeSiegeOne ? Config.ThreeSiegeOneDefenderBonus : 0.0;
        double atkDrum = _nations.Values.Where(n => n.Side == FactionSide.Attacker).Sum(DrumBonus);
        double defDrum = _nations.Values.Where(n => n.Side == FactionSide.Defender).Sum(DrumBonus);

        // In Stage 3 (三印台), distribute push across active seals by lane or focus primary
        if (activeStrongholds.Count > 1)
        {
            int totalPush = 0;
            // Keep the viewer's original order. If its seal has already fallen,
            // fight at the first open seal just as FindAttackTarget does.
            var open = activeStrongholds.Select(s => s.LaneIndex).ToHashSet();
            int EffectiveLane(PlayerProfile p) => open.Contains(p.CurrentLane) ? p.CurrentLane : target.LaneIndex;
            foreach (var sh in activeStrongholds)
            {
                var assault = attackers.Where(p => EffectiveLane(p) == sh.LaneIndex).ToList();
                var defence = defenders.Where(p => EffectiveLane(p) == sh.LaneIndex).ToList();
                int laneAtk = assault.Count;
                int laneDef = defence.Count;
                int lanePush = laneAtk > 0 ? CalculateLanePush(laneAtk, Defence(laneDef), 0, 0, defenderBonus, atkDrum, defDrum) : 0;
                lanePush = ApplyMorale(lanePush, assault, defence);
                if (lanePush > 0)
                {
                    ApplyDamageToStronghold(sh, lanePush, assault[0].NationId, null);
                    totalPush += lanePush;
                }
            }
            AwardRoundParticipationMerit(attackers, defenders);
            return new RoundSettlementResult
            {
                RoundNumber = RoundNumber,
                TargetStrongholdId = target.Id,
                TargetStrongholdName = "三印台",
                FrontAttackers = frontAtk,
                FrontDefenders = frontDef,
                FlankAttackers = flankAtk,
                FlankDefenders = flankDef,
                PushAmount = totalPush,
                RemainingHp = activeStrongholds.Sum(s => s.CurrentHp),
                Summary = $"三印台交锋 · 推进 {totalPush} · " + string.Join(" / ",
                    activeStrongholds.Select(h => h.Name + (h.CurrentHp > 0 ? $"余 {h.CurrentHp}" : "已夺")))
            };
        }

        int push = CalculateLanePush(frontAtk, Defence(frontDef), flankAtk, Defence(flankDef), defenderBonus, atkDrum, defDrum);
        push = ApplyMorale(push, attackers, defenders);
        if (target.DefenseReduction > 0 && push > 0)
            push = (int)Math.Max(1, Math.Round(push * (1.0 - target.DefenseReduction)));

        if (target.Id == "yunjinguan") push = Math.Min(push,Math.Max(0,target.CurrentHp-1+target.Shield));
        if (push > 0)
        {
            var leadNation = attackers.FirstOrDefault()?.NationId ?? NationId.Qi;
            ApplyDamageToStronghold(target, push, leadNation, null);
        }

        AwardRoundParticipationMerit(attackers, defenders);

        return new RoundSettlementResult
        {
            RoundNumber = RoundNumber,
            TargetStrongholdId = target.Id,
            TargetStrongholdName = target.Name,
            FrontAttackers = frontAtk,
            FrontDefenders = frontDef,
            FlankAttackers = flankAtk,
            FlankDefenders = flankDef,
            PushAmount = push,
            RemainingHp = target.CurrentHp,
            Summary = $"【{target.Name}】正面 {frontAtk} 对 {frontDef}，侧翼 {flankAtk} 对 {flankDef} · 推进 {push}，耐久余 {target.CurrentHp}"
        };
    }

    private RoundSettlementResult SettleSealCompetitionRound(long nowMs)
    {
        var summaryParts = new List<string>();
        int totalPoints = 0;

        foreach (var seal in _strongholds)
        {
            var rawForces = new Dictionary<NationId, int>();
            foreach (var nid in Enum.GetValues<NationId>())
            {
                rawForces[nid] = _players.Values.Count(p => !p.IsBlocked && p.JoinedCurrentMatch && p.NationId == nid && p.CurrentLane == seal.LaneIndex);
            }

            // Compute effective bloc force (in DiplomacyWar, allied nations pool forces!)
            var evaluatedBlocs = new List<(List<NationId> Members, int Force, double Strength)>();
            var visited = new HashSet<NationId>();
            foreach (var nid in Enum.GetValues<NationId>())
            {
                if (visited.Contains(nid) || _nations[nid].ActivePlayers == 0) continue;
                var bloc = Mode == GameModeType.DiplomacyWar
                    ? _diplomacy.GetAllies(nid, nowMs).Where(m => _nations[m].ActivePlayers > 0).ToList()
                    : new List<NationId> { nid };
                foreach (var m in bloc) visited.Add(m);
                int force = bloc.Sum(m => rawForces[m]);
                if (force > 0)
                {
                    var strength = bloc.Sum(m => rawForces[m] == 0 ? 0 :
                        rawForces[m] * (1 + MoraleBonus(m) + DrumBonus(_nations[m])) + SealSupport(seal, m));
                    evaluatedBlocs.Add((bloc, force, Math.Round(strength, 6)));
                }
            }

            var top = evaluatedBlocs.OrderByDescending(b => b.Strength).ToList();
            if (top.Count > 0 && (top.Count == 1 || top[0].Strength > top[1].Strength))
            {
                var winnerBloc = top[0];
                // Allies share the score. The flag belongs to a nation actually on this lane.
                seal.OwnerNation = winnerBloc.Members.OrderByDescending(m => rawForces[m]).First();
                int pts = 25;
                totalPoints += pts;
                foreach (var member in winnerBloc.Members)
                {
                    _nations[member].SealScore += pts;
                }

                var blocLabel = string.Join("+", winnerBloc.Members.Select(NationLabel));
                summaryParts.Add($"{seal.Name}归{blocLabel}（{winnerBloc.Force}队，+{pts}分）");
            }
            else
            {
                seal.OwnerNation = null;
                summaryParts.Add(top.Count > 0 ? $"{seal.Name}僵持" : $"{seal.Name}无主");
            }
        }

        _sealSupport.Clear();
        foreach (var p in _players.Values.Where(p => !p.IsBlocked && p.JoinedCurrentMatch))
        {
            AwardMatchMerit(p, 8);
        }

        return new RoundSettlementResult
        {
            RoundNumber = RoundNumber,
            TargetStrongholdId = "seals",
            TargetStrongholdName = "三印台",
            PushAmount = totalPoints,
            RemainingHp = 0,
            Summary = $"三印台战报 · {string.Join(" / ", summaryParts)}"
        };
    }

    private void ApplyDamageToStronghold(StrongholdState target, int damage, NationId attackerNation,
        PlayerProfile? sourcePlayer, bool ram = false, ReadOnlySpan<double> contribution = default)
    {
        if (damage <= 0 || target.AwaitingMarch || target.AwaitingClearance || target.Status != StrongholdStatus.Active) return;
        // The door can splinter only on a physical ram strike. Support still
        // weakens the timbers and shield, including between two strikes.
        if (!ram && target.Id == "yunjinguan") damage = Math.Min(damage,Math.Max(0,target.CurrentHp-1+target.Shield));
        // All damage paths, including future gifts, leave the actual flag to
        // the physical hold. Only RecordBreach(... raisedFlag: true) can take it.
        if (FieldSiege && target.StageOrder == 4)
            damage = (int)Math.Min(damage, Math.Max(0L, (long)target.CurrentHp + target.Shield - 1));

        int remaining = damage;
        if (target.Shield > 0)
        {
            int absorbed = Math.Min(target.Shield, remaining);
            target.Shield -= absorbed;
            remaining -= absorbed;
        }

        if (remaining > 0)
        {
            target.CurrentHp = Math.Max(0, target.CurrentHp - remaining);
        }

        if (!contribution.IsEmpty) CreditFieldDamage(target, damage, contribution);
        else if (!ram) _nations[attackerNation].MatchDamage += damage;
        if (sourcePlayer is not null)
        {
            sourcePlayer.MatchDamage += damage;
        }

        if (target.CurrentHp == 0) RecordBreach(target, attackerNation, sourcePlayer, ram);
    }

    private void RecordBreach(StrongholdState target, NationId attackerNation, PlayerProfile? sourcePlayer,
        bool ram, bool raisedFlag = false)
    {
        target.Status = StrongholdStatus.Breached;
        target.OwnerNation = attackerNation;
        target.BreachedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!ram && !raisedFlag) _nations[attackerNation].MatchKills += 1;

        var msg = target.StageOrder switch {
            1 => "青岚渡已破，大军沿桥直逼云津关！",
            2 => "云津关城门告破，向三印台进军！",
            3 => $"{NationLabel(attackerNation)}夺下{target.Name}！",
            4 when raisedFlag => $"攻军连续固守{FlagSeconds}秒，王旗易主！",
            _ => "王旗台已破，攻城告捷！"
        };
        AddReport("stronghold_breached", attackerNation, sourcePlayer?.Uid, sourcePlayer?.Nickname,
            raisedFlag ? 0 : target.MaxHp, msg);
        PushVisual(new VisualActionEvent
        {
            ActionType = "StrongholdBreached",
            NationId = attackerNation,
            UserUid = sourcePlayer?.Uid,
            Nickname = sourcePlayer?.Nickname,
            TargetStrongholdId = target.Id,
            BannerText = msg
        });
    }

    private void CheckStageProgression()
    {
        if (!IsSiege(Mode)) return;
        if (Phase == BattlePhase.Settlement) return;

        var s1 = _strongholds.FirstOrDefault(s => s.StageOrder == 1);
        var s2 = _strongholds.FirstOrDefault(s => s.StageOrder == 2);
        var s3 = _strongholds.Where(s => s.StageOrder == 3).ToList();
        var s4 = _strongholds.FirstOrDefault(s => s.StageOrder == 4);

        if (s1?.Status == StrongholdStatus.Breached && s2?.Status == StrongholdStatus.Locked)
        {
            s2.Status = StrongholdStatus.Active;
            s2.AwaitingMarch = s2.AwaitingClearance = true;
            RetireCommands("青岚渡已破");
            ClearField();
            AddReport("stage_unlock", null, null, null, 2, "青岚渡已夺，全军沿桥向云津关推进！");
        }

        if (s2?.Status == StrongholdStatus.Breached && s3.Any(s => s.Status == StrongholdStatus.Locked))
        {
            foreach (var seal in s3) { seal.Status = StrongholdStatus.Active; seal.AwaitingMarch = true; }
            RetireCommands("城门已破");
            ClearField();
            AddReport("stage_unlock", null, null, null, 3, "云津关已破，先锋穿过城门向三印台进军！");
        }

        if (s3.Count > 0 && s3.All(s => s.Status == StrongholdStatus.Breached) && s4 is not null)
        {
            s4.DefenseReduction = 0.0;
            if (s4.Status == StrongholdStatus.Locked)
            {
                s4.Status = StrongholdStatus.Active;
                s4.AwaitingMarch = true;
                RetireCommands("三营已破");
                // Final reserves can already be moving while the attackers
                // approach. A roster edit before the first sample must not
                // turn that force (including its commander) into an empty fort.
                if (FieldSiege)
                    foreach (var guard in _nations.Values)
                        if (guard.Side == FactionSide.Defender && guard.ActivePlayers > 0)
                            _royalDefenders |= 1 << (int)guard.Id;
                ClearField();
                AddReport("stage_unlock", null, null, null, 4, "三营尽取，大军沿御道向王旗台推进！");
            }
        }

        if (s4?.Status == StrongholdStatus.Breached && _strongholds.All(s=>s.Status==StrongholdStatus.Breached))
        {
            var winners = _nations.Values.Where(n => n.Side == FactionSide.Attacker && n.ActivePlayers > 0)
                .Select(n => n.Id).ToArray();
            var label = string.Join("、", winners.Select(NationLabel));
            CompleteMatch(winners.Length == 0 ? "王旗台失守，本局无参战攻国。" :
                $"进攻方【{label}】攻破王旗台，大获全胜！", winners);
        }
    }

    private void FinalizeMatchOnTimeout()
    {
        switch (Mode)
        {
            case GameModeType.DuelSiege:
            case GameModeType.DualAlliance:
            case GameModeType.OneSiegeThree:
            case GameModeType.ThreeSiegeOne:
            {
                var defenders = _nations.Values.Where(n => n.Side == FactionSide.Defender && n.ActivePlayers > 0)
                    .Select(n => n.Id).ToArray();
                var label = string.Join("、", defenders.Select(NationLabel));
                CompleteMatch(defenders.Length == 0 ? "倒计时结束，王旗台未被攻破，本局无参战守国。" :
                    $"倒计时结束，王旗台屹立不倒！防守方【{label}】守土告捷！", defenders);
                break;
            }
            case GameModeType.FourSeals:
            case GameModeType.DiplomacyWar:
                FinishOpenCompetition();
                break;
        }
    }

    /// <summary>
    /// Idempotently settles the match into permanent & seasonal merit pools.
    /// Calling twice for the same BattleId will NOT double-credit players!
    /// </summary>
    public bool CompleteMatch(string winnerSummary, IEnumerable<NationId> winningNations)
    {
        lock (_sync)
        {
            ObservePeriod();
            if (Settled) return false;
            var winSet = winningNations.ToHashSet();
            if (winSet.Any(id => !Participating(id))) return false;

            Settled = true;
            Phase = BattlePhase.Settlement;
            ResetMarshalLedger();
            ClearSorties();
            ClearCommands();
            ClearField();
            RemainingSeconds = Config.SettlementDurationSeconds;
            WinnerSummary = winnerSummary;

            foreach (var n in _nations.Values)
            {
                n.GuardSeconds = 0;
                n.GuardReduction = 0;
                ClearNationBuffs(n);
                if (_periodTransition || n.Side == FactionSide.Neutral || winSet.Count == 0 || n.ActivePlayers == 0) continue;
                if (winSet.Contains(n.Id)) n.HistoricalWins++;
                else n.HistoricalLosses++;
            }

            // No extra points, title or personal broadcast based on placement.
            foreach (var p in _players.Values)
            {
                if (_periodTransition || p.IsBlocked || p.MatchMerit <= 0) continue;

                p.MatchesPlayed++;
                if (winSet.Contains(p.NationId)) p.Wins++;
                else if (winSet.Count != 0) p.Losses++;

                p.PermanentMerit += p.MatchMerit;
                p.SeasonMerit += p.MatchMerit;
                p.NationHistoricalMerit[p.NationId] = p.NationHistoricalMerit.GetValueOrDefault(p.NationId, 0) + p.MatchMerit;
                p.RankTitle = GrowthAndRankEngine.ResolveRankTitle(p.PermanentMerit, Config.RankThresholds);
                _nations[p.NationId].HistoricalMerit += p.MatchMerit;
            }

            AddReport("settlement", null, null, null, 0, $"【战局结算】{winnerSummary}");

            bool sharedPodium = winSet.Count > 1 && IsSealContest;
            PushVisual(new VisualActionEvent
            {
                ActionType = "VictoryCelebration",
                NationId = winSet.Count == 0 || sharedPodium ? null : winSet.First(),
                BannerText = winnerSummary
            });

            return true;
        }
    }

    private void AwardMatchMerit(PlayerProfile p, long amount)
    {
        if (amount <= 0 || p.IsBlocked) return;
        p.MatchMerit += amount;
        // Preview rank title dynamically based on permanent + in-progress merit
        p.RankTitle = GrowthAndRankEngine.ResolveRankTitle(p.PermanentMerit + p.MatchMerit, Config.RankThresholds);
    }

    private void AwardRoundParticipationMerit(List<PlayerProfile> attackers, List<PlayerProfile> defenders)
    {
        foreach (var p in attackers) AwardMatchMerit(p, 8);
        foreach (var p in defenders) AwardMatchMerit(p, 8);
    }

    private StrongholdState? FindAttackTarget(NationId nationId, int lane)
    {
        var active = _strongholds.Where(s => s.Status == StrongholdStatus.Active).ToList();
        if (active.Count == 0) return null;
        return active.FirstOrDefault(s => s.LaneIndex == lane) ?? active[0];
    }

    private void RecountNationPopulations()
    {
        Span<int> previous = stackalloc int[4];
        foreach (var n in _nations.Values)
        {
            previous[(int)n.Id] = n.ActivePlayers;
            n.ActivePlayers = 0;
            n.Lane1Players = 0;
            n.Lane2Players = 0;
            n.Lane3Players = 0;
        }

        foreach (var p in _players.Values)
        {
            if (p.IsBlocked || !p.JoinedCurrentMatch) continue;
            var n = _nations[p.NationId];
            if (n.Side == FactionSide.Neutral) continue;
            n.ActivePlayers++;
            if (p.CurrentLane == 1) n.Lane1Players++;
            else if (p.CurrentLane == 2) n.Lane2Players++;
            else n.Lane3Players++;
        }
        foreach (var n in _nations.Values)
        {
            if (n.ActivePlayers == 0) ClearNationBuffs(n);
            else if (n.ActivePlayers > previous[(int)n.Id])
            {
                if (n.Side == FactionSide.Defender && FieldSiege &&
                    _strongholds.Any(h => h.StageOrder == 4 && h.Status == StrongholdStatus.Active))
                    _royalDefenders |= 1 << (int)n.Id;
                ReinforcementOrdered(n.Side);
            }
        }
        RefreshGarrisonFlags();
        // A last participant leaving a country invalidates its previous force.
        if (_field != null)
            foreach (var n in _nations.Values)
            {
                // An unrepresented palace guard is legitimate. A roster
                // refresh must not erase his position or restart the hold.
                if (n.ActivePlayers != 0 || previous[(int)n.Id] == 0) continue;
                var f = _field[(int)n.Id];
                if (f.Alive > 0 || f.Pending > 0 || (Mode == GameModeType.DuelSiege && n.Side != FactionSide.Neutral))
                { ClearField(); break; }
            }
    }

    private void AddReport(string eventType, NationId? nationId, string? uid, string? nickname, long value, string message,
        bool supportBreakdown = false, int coverSpent = 0, int durabilityLost = 0)
    {
        _reports.Add(new BattleReportEntry
        {
            BattleId = BattleId,
            EventType = eventType,
            NationId = nationId,
            UserUid = uid,
            Nickname = nickname,
            Value = value,
            SupportBreakdown = supportBreakdown,
            CoverSpent = coverSpent,
            DurabilityLost = durabilityLost,
            Message = message
        });
        if (_reports.Count > 200)
        {
            _reports.RemoveRange(0, _reports.Count - 200);
        }
    }

    private long _visualSequence;
    private void PushVisual(VisualActionEvent ev)
    {
        ev.Sequence = ++_visualSequence;
        // All accepted sorties converge here, including defensive reinforcements during gate clearance.
        // Appointments and cooldown salutes do not field a general. One sortie, not one buff per combo item.
        if (ev.ActionType == "GeneralEntrance" && ev.GiftCount > 0 && ev.NationId is { } id
            && Phase is BattlePhase.Fighting or BattlePhase.FinalBattle && Config.GeneralMoraleGain > 0)
        {
            var nation = _nations[id];
            double before = nation.Morale;
            nation.Morale = Math.Min(100, before + Config.GeneralMoraleGain);
            nation.MoraleHoldRemaining = Math.Max(0, Config.MoraleHoldSeconds);
            ev.MoraleGain = nation.Morale - before;
        }
        if (ev.NationId is { } sender && ev.GiftCount > 0 &&
            (ev.ActionType == "SpawnTroop" && ev.InfantryCount > 0 ||
             ev.ActionType is "CavalryCharge" or "GeneralEntrance"))
        {
            QueueSortie(_nations[sender], ev);
            var side = _nations[sender].Side;
            if (side == FactionSide.Defender) _lastSortie = ev.Sequence;
            ReinforcementOrdered(side);
        }
        if (ev.GiftCount > 0 && ev.NationId is { } issuer && ev.UnitType == UnitType.Archer &&
            ev.ActionType is "ArrowRain" or "GateStone" or "GateTimber" or "GateAim" or "GateVolley")
            QueueCommand(_nations[issuer], ev);
        _visualEvents.Enqueue(ev);
        while (_visualEvents.Count > 40)
        {
            _visualEvents.Dequeue();
        }
    }

    public BattleSnapshot GetSnapshot()
    {
        lock (_sync)
        {
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            ObservePeriod();
            MarkSortiesOffered();
            MarkCommandsOffered();
            return WithPeriod(new BattleSnapshot
            {
                MarshalLedger = _marshalLedger,
                DeliveryLedger = DeliveryLedger,
                CommandLedger = CommandLedger,
                WaitingForField = WaitingForField(),
                FieldReady = FieldSiege && FreshField(),
                CounterattackSeconds = _counterattackSeconds,
                LiveParticipation = _liveParticipationBattleId == BattleId,
                LiveLocked = LiveLocked,
                DrillLocked = DrillLocked,
                LiveServiceConnected = LiveServiceConnected,
                ConnectionRequested = ConnectionRequested,
                MatchDurationSeconds = _matchPace.Seconds,
                DefenderTroopMultiplier = _defenderTroopMultiplier,
                TroopHealthScale = _matchPace.TroopHealthScale,
                MarshalHealthScale = _matchPace.MarshalHealthScale,
                HorseHealthScale = _matchPace.HorseHealthScale,
                BattleId = BattleId,
                Mode = Mode,
                Phase = Phase,
                RemainingSeconds = RemainingSeconds,
                RoundNumber = RoundNumber,
                SecondsUntilNextRound = SecondsUntilNextRound,
                WinnerSummary = WinnerSummary,
                Settled = Settled,
                // Serializing a server snapshot happens after leaving the engine
                // lock. Preserve the health, strength and timers from the same tick.
                Nations = _copyNationSnapshots ? _nations.Values.Select(n => n.Snapshot()).ToList() : _nations.Values.ToList(),
                Strongholds = FieldSiege ? _strongholds.Select(h => h.Snapshot()).ToList() : _strongholds.ToList(),
                Diplomacy = _diplomacy.GetSnapshot(nowMs),
                LastRound = LastRound,
                RecentReports = _periodTransition ? [] : _reports.TakeLast(25).Reverse().ToList(),
                RecentVisualEvents = _visualEvents.ToList(),
                CheerLikes = _cheerLikes, CheerComments = _cheerComments, CheerGifts = _cheerGifts,
                CheerTotal = _cheerLikes + _cheerComments + _cheerGifts,
                RecentCheers = _cheers.ToArray(),
                Leaderboards = WithPeriod(GrowthAndRankEngine.BuildLeaderboards(
                    _periodTransition ? Array.Empty<PlayerProfile>() : _players.Values, _nations.Values, _period.Id, 10)),
                Camera = Camera,
                ActiveAdapterId = Deduplicator.ActiveAdapterId,
                AdapterHealth = AdapterHealth
            });
        }
    }

    public IReadOnlyList<PlayerProfile> GetAllPlayers()
    {
        lock (_sync) { ObservePeriod(); return _periodTransition ? [] : _players.Values.ToList(); }
    }

    public IReadOnlyList<BattleReportEntry> GetAllReports()
    {
        lock (_sync) { ObservePeriod(); return _periodTransition ? [] : _reports.ToList(); }
    }

    private string CombatGiftAction(GiftRule rule, FactionSide side, StrongholdState target)
    {
        // Called only for a confirmed gift delta, after deduplication, preparation,
        // salute and cooldown checks. The two sides have independent mappings.
        if (rule.UnitType != UnitType.Archer || target.Id != "yunjinguan" ||
            target.Status != StrongholdStatus.Active ||
            !IsSiege(Mode))
            return GiftActionType(rule);
        return side switch
        {
            FactionSide.Defender when rule.GateDefense == "Stone" => "GateStone",
            FactionSide.Defender when rule.GateDefense == "Timber" => "GateTimber",
            FactionSide.Attacker when rule.GateAttack == "Aim" => "GateAim",
            FactionSide.Attacker when rule.GateAttack == "Volley" => "GateVolley",
            _ => GiftActionType(rule)
        };
    }

    private static string GiftActionType(GiftRule rule) => rule.UnitType switch
    {
        UnitType.Archer => "ArrowRain",
        UnitType.Cavalry => "CavalryCharge",
        UnitType.General => "GeneralEntrance",
        UnitType.ShieldGuard => "ShieldDome",
        _ => "SpawnTroop"
    };

    private static string UnitDisplayName(UnitType u) => u switch
    {
        UnitType.Infantry => "步兵援军",
        UnitType.Archer => "弓箭部队",
        UnitType.Cavalry => "精锐骑兵",
        UnitType.General => "主将军令",
        UnitType.ShieldGuard => "盾阵援防",
        _ => "军团"
    };

    public static string ModeDisplayName(GameModeType mode) => mode switch
    {
        GameModeType.DuelSiege => "两国攻城",
        GameModeType.DualAlliance => "双盟攻关 (2V2)",
        GameModeType.ThreeSiegeOne => "三国围城 (3V1)",
        GameModeType.FourSeals => "四国夺印 (1V1V1V1)",
        GameModeType.DiplomacyWar => "合纵连横 (动态结盟)",
        GameModeType.OneSiegeThree => "三国联防 (1V3)",
        _ => mode.ToString()
    };
}
