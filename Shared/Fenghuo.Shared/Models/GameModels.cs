using System.Text.Json.Serialization;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Shared.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NationId
{
    Qi,
    Chu,
    Yan,
    Zhao
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameModeType
{
    DualAlliance,
    ThreeSiegeOne,
    FourSeals,
    DiplomacyWar,
    DragonEscort, // History only. Preserve serialized values of older matches.
    DuelSiege,
    OneSiegeThree
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BattlePhase
{
    Preparing,
    Fighting,
    FinalBattle,
    Settlement,
    Paused
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StrongholdStatus
{
    Locked,
    Active,
    Breached
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FactionSide
{
    Attacker,
    Defender,
    Independent,
    Neutral
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GiftTier
{
    Small,
    Medium,
    Large,
    Ultimate,
    Guard
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UnitType
{
    Infantry,
    Archer,
    Cavalry,
    General,
    ShieldGuard,
    AttackSpeed,
    HeavyStrike,
    MarshalSkill
}

public sealed class NationState
{
    public NationId Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ShortName { get; set; } = string.Empty;
    public string PrimaryColor { get; set; } = "#16A394";
    public string SecondaryColor { get; set; } = "#E8D28B";
    public string BannerEmblem { get; set; } = "齐";
    public FactionSide Side { get; set; } = FactionSide.Attacker;
    public int ActivePlayers { get; set; }
    public int Lane1Players { get; set; }
    public int Lane2Players { get; set; }
    public int Lane3Players { get; set; }
    public long MatchDamage { get; set; }
    public long MatchDefense { get; set; }
    public int MatchKills { get; set; }
    public int WarDrumEnergy { get; set; }
    public double Morale { get; set; }
    internal int MoraleHoldRemaining { get; set; }
    // Short-lived ward on this army only. Keep these separate from city shields.
    public int GuardSeconds { get; set; }
    public double GuardReduction { get; set; }
    // Remaining simulation seconds. Never derive these from a client clock.
    public double AttackSpeedBonus { get; set; }
    public int AttackSpeedSeconds { get; set; }
    public double HeavyStrikeBonus { get; set; }
    public int HeavyStrikeSeconds { get; set; }
    // Cumulative, per battle and nation. MarshalNext is the first unspent
    // batch, even if its announcement has left the short visual history.
    public long MarshalGranted { get; set; }
    public long MarshalConsumed { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VisualActionEvent? MarshalNext { get; set; }
    public long SortieThrough { get; set; }
    public VisualActionEvent[] PendingSorties { get; set; } = [];
    public long CommandThrough { get; set; }
    public VisualActionEvent[] PendingCommands { get; set; } = [];
    internal NationState Snapshot() => (NationState)MemberwiseClone();
    public int SealScore { get; set; }
    public double ConvoyProgress { get; set; }
    public long HistoricalMerit { get; set; }
    public int HistoricalWins { get; set; }
    public int HistoricalLosses { get; set; }
}

// Hits is cumulative for this battle. Only deployed, living units occupy
// the three disjoint zones (centre, left, right); single objectives use [0].
// Pending is assigned but not yet combat-ready, never occupation strength.
// A missing field identifies a legacy client that cannot prove a rout.
public sealed record FieldStrength(int Alive, int Hits, int[] Camps, int? Pending = null,
    long? MarshalConsumed = null, long? SortieThrough = null, long? CommandThrough = null);

public sealed class StrongholdState
{
    // Active identifies the army's next destination. Damage starts on arrival.
    public bool AwaitingMarch { get; set; }
    public bool AwaitingClearance { get; set; }
    public bool WaitingForContact { get; set; }
    public int RamHits { get; set; }
    public int AttackersPresent { get; set; }
    public int DefendersPresent { get; set; }
    public int OccupationSeconds { get; set; }
    internal StrongholdState Snapshot() => (StrongholdState)MemberwiseClone();
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int StageOrder { get; set; }
    public int MaxHp { get; set; }
    public int CurrentHp { get; set; }
    public int Shield { get; set; }
    public StrongholdStatus Status { get; set; } = StrongholdStatus.Locked;
    public NationId? OwnerNation { get; set; }
    public int LaneIndex { get; set; } = 1;
    public double DefenseReduction { get; set; }
    public long? BreachedAtMs { get; set; }
}

internal static class OfficeTitles
{
    public const string Governor = "大都督";
    public static string? Normalize(string? value) =>
        value?.Trim() switch { null or "" => null, "国王" => Governor, var title => title };
}

public sealed class PlayerProfile
{
    public string Uid { get; set; } = string.Empty;
    public string? SecUid { get; set; }
    public string Nickname { get; set; } = string.Empty;
    public string? Avatar { get; set; }
    public NationId NationId { get; set; }
    public long MatchMerit { get; set; }
    public long MatchDamage { get; set; }
    public long MatchDefense { get; set; }
    public long SeasonMerit { get; set; }
    public long PermanentMerit { get; set; }
    // Merit ranks are not offices. Normalise old database values when read,
    // without running a destructive migration or vacating an existing seat.
    public string RankTitle { get; set => field = OfficeTitles.Normalize(value) ?? "新兵"; } = "新兵";
    public string? OfficeTitle { get; set => field = OfficeTitles.Normalize(value); }
    public bool OfficePermanent { get; set; }
    public int CurrentLane { get; set; } = 1;
    public string Stance { get; set; } = "Attack";
    public bool JoinedCurrentMatch { get; set; }
    public int MatchesPlayed { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public bool IsBlocked { get; set; }
    public long RegisteredAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long LastActiveAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public Dictionary<NationId, long> NationHistoricalMerit { get; set; } = new();
}

public sealed class GiftRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string GiftName { get; set; } = string.Empty;
    public GiftTier Tier { get; set; } = GiftTier.Small;
    public UnitType UnitType { get; set; } = UnitType.Infantry;
    // Stored rules predate the wall orders. Resolve defaults by the existing
    // rule ID, not by a substring of a donor nickname or a received payload.
    private string? _gateDefense, _gateAttack;
    public string GateDefense
    {
        get => _gateDefense ?? (Id switch { "g_lollipop" => "Stone", "g_slap" => "Timber", _ => "Standard" });
        set => _gateDefense = value is "Stone" or "Timber" ? value : "Standard";
    }
    public string GateAttack
    {
        get => _gateAttack ?? (Id switch { "g_lollipop" => "Aim", "g_slap" => "Volley", _ => "Standard" });
        set => _gateAttack = value is "Aim" or "Volley" ? value : "Standard";
    }
    // Older SQLite rows have no headcount. Resolve them without changing the saved damage.
    private int? _infantryPerGift;
    public int InfantryPerGift
    {
        get => _infantryPerGift ?? (GiftName == "啤酒" || (Id == "g_beer" && GiftName == GiftRuleNames.Beer) ? 3 : 1);
        set => _infantryPerGift = Math.Clamp(value, 1, 6);
    }
    public int DamageValue { get; set; }
    public int ShieldOrHealValue { get; set; }
    public int MeritValue { get; set; }
    public double MaxHpPercentCap { get; set; } = 0.15;
    public bool InstantClearOption { get; set; }
    public int CooldownSeconds { get; set; }
    public bool TriggerBroadcast { get; set; } = true;
    public bool Enabled { get; set; } = true;
}

public sealed class RankThreshold
{
    public string Title { get; set => field = OfficeTitles.Normalize(value) ?? string.Empty; } = string.Empty;
    public long MinMerit { get; set; }
}

public sealed class GameConfig
{
    public int MatchDurationSeconds { get; set; } = 1500; // 25 min standard; 5400 for 90 min long match
    public int PrepDurationSeconds { get; set; } = 60;
    public int SettlementDurationSeconds { get; set; } = 25;
    public int RoundIntervalSeconds { get; set; } = 20;
    public bool AllowMidMatchNationSwitch { get; set; } = false;
    public double UnbrokenSealDamageReduction { get; set; } = 0.50;
    public double ThreeSiegeOneDefenderBonus { get; set; } = 0.45;
    // Ordinary defender roster size, applied once by the battle client.
    public double DefenderTroopMultiplier
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 1, 2) : 1.25;
    } = 1.25;
    public int DiplomacyIntervalSeconds { get; set; } = 300;
    public int DiplomacyDurationSeconds { get; set; } = 60;
    public int DiplomacyMinVotesPerSide { get; set; } = 1;
    public double ComboMultiplier { get; set; } = 1.0;
    public double GeneralMoraleGain { get; set; } = 30;
    public int MoraleHoldSeconds { get; set; } = 12;
    public double MoraleDecayPerSecond { get; set; } = 2;
    public double MaxMoraleBonus { get; set; } = 0.10;
    public const double MaxAttackSpeedBonus = .12, MaxHeavyStrikeBonus = .08;
    public const int MaxAttackSpeedSeconds = 10, MaxHeavyStrikeSeconds = 8;
    // Compatibility mirrors of the two rule switches, not separate controls.
    public bool AttackSpeedEnabled { get; set; } = true;
    public double AttackSpeedBonus
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, MaxAttackSpeedBonus) : 0;
    } = MaxAttackSpeedBonus;
    public int AttackSpeedSeconds { get; set => field = Math.Clamp(value, 0, MaxAttackSpeedSeconds); } = MaxAttackSpeedSeconds;
    public bool HeavyStrikeEnabled { get; set; } = true;
    public double HeavyStrikeBonus
    {
        get;
        set => field = double.IsFinite(value) ? Math.Clamp(value, 0, MaxHeavyStrikeBonus) : 0;
    } = MaxHeavyStrikeBonus;
    public int HeavyStrikeSeconds { get; set => field = Math.Clamp(value, 0, MaxHeavyStrikeSeconds); } = MaxHeavyStrikeSeconds;
    public int QinglanduHp { get; set; } = 1000;
    public int YunjinguanHp { get; set; } = 1000;
    public int SanyintaiEachHp { get; set; } = 800;
    public int WangqitaiHp { get; set; } = 3000;

    // Read-only preview. Persisting or PUTing the response cannot re-apply the
    // multiplier or override the preset with a stale client calculation.
    internal MatchPace Pace => MatchPace.For(MatchDurationSeconds);
    public float TroopHealthScale => Pace.TroopHealthScale;
    public float MarshalHealthScale => Pace.MarshalHealthScale;
    public float HorseHealthScale => Pace.HorseHealthScale;
    public int QinglanduStartHp => Pace.StartHp(QinglanduHp);
    public int YunjinguanStartHp => Pace.StartHp(YunjinguanHp);
    public int SanyintaiEachStartHp => Pace.StartHp(SanyintaiEachHp);
    public int WangqitaiStartHp => Pace.StartHp(WangqitaiHp);

    public string SeasonName { get; set; } = AccountingPeriod.At(DateTimeOffset.UtcNow).Id;
    public List<RankThreshold> RankThresholds { get; set; } = new()
    {
        new() { Title = "新兵", MinMerit = 0 },
        new() { Title = "旗手", MinMerit = 100 },
        new() { Title = "校尉", MinMerit = 500 },
        new() { Title = "将军", MinMerit = 2000 },
        new() { Title = "统领", MinMerit = 8000 },
        new() { Title = "元帅", MinMerit = 20000 },
        new() { Title = OfficeTitles.Governor, MinMerit = 50000 }
    };
}

public sealed class DiplomacyAlliance
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public NationId NationA { get; set; }
    public NationId NationB { get; set; }
    public long FormedAtMs { get; set; }
    public long ExpiresAtMs { get; set; }
    public bool Active { get; set; } = true;
}

public sealed class DiplomacyState
{
    public bool VotingOpen { get; set; }
    public int SecondsUntilNextWindow { get; set; }
    public List<DiplomacyAlliance> ActiveAlliances { get; set; } = new();
    /// <summary>
    /// Key: "Qi->Chu", Value: count of distinct player votes
    /// </summary>
    public Dictionary<string, int> PendingVotes { get; set; } = new();
}

public sealed class BattleReportEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string BattleId { get; set; } = string.Empty;
    public long TimestampMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public string EventType { get; set; } = "info";
    public NationId? NationId { get; set; }
    public string? UserUid { get; set; }
    public string? Nickname { get; set; }
    public long Value { get; set; }
    public string Message { get; set; } = string.Empty;
    public int CoverSpent { get; set; }
    public int DurabilityLost { get; set; }
    public bool SupportBreakdown { get; set; }
}

public sealed class VisualActionEvent
{
    // Stable across snapshots, even if several actions arrive in one millisecond.
    public long Sequence { get; set; }
    public string? GiftName { get; set; }
    // Keep the public label independent of the animation alias for old clients.
    public string? GiftDisplayName { get; set; }
    public int GiftCount { get; set; }
    // Active visual battlefield (1–4). Both free contests use the third field.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CommandStage { get; set; }
    // Inclusive last ticket of this nation’s batch. Zero on legacy replays.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long MarshalGranted { get; set; }
    // Missing on earlier clients/recordings means the usual visible banner.
    public bool SuppressGiftBanner { get; set; }
    // Physical soldiers requested, independent of stronghold damage, shields or distance.
    public int InfantryCount { get; set; }
    // Only true for attacks on a campaign stronghold, including zero HP support.
    public bool SupportBreakdown { get; set; }
    public int CoverSpent { get; set; }
    public int DurabilityLost { get; set; }
    public double MoraleGain { get; set; }
    // Only the effect granted by this event. The live timer is on NationState.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double AttackSpeedBonus { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int AttackSpeedSeconds { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double HeavyStrikeBonus { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int HeavyStrikeSeconds { get; set; }
    public string ActionType { get; set; } = string.Empty; // SpawnTroop | MoveLane | ArrowRain | CavalryCharge | ShieldDome | GeneralEntrance | StrongholdBreached | DiplomacyFormed | WarDrumBurst | RoundSettlement | VictoryCelebration
    public NationId? NationId { get; set; }
    public string? UserUid { get; set; }
    public string? Nickname { get; set; }
    public string? OfficeTitle { get; set => field = OfficeTitles.Normalize(value); }
    public bool OfficePermanent { get; set; }
    public UnitType UnitType { get; set; } = UnitType.Infantry;
    public int Lane { get; set; } = 1;
    public int Amount { get; set; }
    public string? TargetStrongholdId { get; set; }
    public string? BannerText { get; set; }
    public long TimestampMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class LeaderboardEntry
{
    public int Rank { get; set; }
    public string Uid { get; set; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public string? Avatar { get; set; }
    public NationId NationId { get; set; }
    public long Merit { get; set; }
    public string RankTitle { get; set => field = OfficeTitles.Normalize(value) ?? "新兵"; } = "新兵";
    public string? OfficeTitle { get; set => field = OfficeTitles.Normalize(value); }
    public bool HasCrown { get; set; }
}

public sealed class NationContributionEntry
{
    public int Rank { get; set; }
    public NationId NationId { get; set; }
    public string NationName { get; set; } = string.Empty;
    public long TotalMerit { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int ActivePlayers { get; set; }
}

public sealed class AllLeaderboardsSnapshot : AccountingSnapshot
{
    public string SeasonName { get; set; } = string.Empty;
    public List<LeaderboardEntry> CurrentMatchTop { get; set; } = new();
    public List<LeaderboardEntry> SeasonTop { get; set; } = new();
    public List<LeaderboardEntry> PermanentTop { get; set; } = new();
    public Dictionary<NationId, List<LeaderboardEntry>> NationHistoricalTop { get; set; } = new();
    public List<NationContributionEntry> NationContributions { get; set; } = new();
}

public sealed class RoundSettlementResult
{
    public int RoundNumber { get; set; }
    public string TargetStrongholdId { get; set; } = string.Empty;
    public string TargetStrongholdName { get; set; } = string.Empty;
    public int FrontAttackers { get; set; }
    public int FrontDefenders { get; set; }
    public int FlankAttackers { get; set; }
    public int FlankDefenders { get; set; }
    public int PushAmount { get; set; }
    public int RemainingHp { get; set; }
    public string Summary { get; set; } = string.Empty;
}

public sealed class BattleSnapshot : AccountingSnapshot
{
    public long CheerTotal { get; set; }
    public long CheerLikes { get; set; }
    public long CheerComments { get; set; }
    public long CheerGifts { get; set; }
    public CheerReceipt[] RecentCheers { get; set; } = [];
    public bool MarshalLedger { get; set; }
    public bool DeliveryLedger { get; set; }
    public bool CommandLedger { get; set; }
    public bool FieldReady { get; set; }
    public bool WaitingForField { get; set; }
    public int CounterattackSeconds { get; set; }
    public bool LiveParticipation { get; set; }
    // Even a viewer who has not selected a country can bind a source.
    // Unlike the connection indicator, these reset only with a new battle.
    public bool LiveLocked { get; set; }
    public bool DrillLocked { get; set; }
    public bool LiveServiceConnected { get; set; }
    public bool ConnectionRequested { get; set; }
    public double DefenderTroopMultiplier { get; set; } = 1.25;
    public int MatchDurationSeconds { get; set; } = 1500;
    public float TroopHealthScale { get; set; } = 1f;
    public float MarshalHealthScale { get; set; } = 1f;
    public float HorseHealthScale { get; set; } = 1f;
    public string BattleId { get; set; } = string.Empty;
    public GameModeType Mode { get; set; } = GameModeType.DuelSiege;
    public BattlePhase Phase { get; set; } = BattlePhase.Preparing;
    public int RemainingSeconds { get; set; }
    public int RoundNumber { get; set; }
    public int SecondsUntilNextRound { get; set; }
    public string? WinnerSummary { get; set; }
    public bool Settled { get; set; }
    public List<NationState> Nations { get; set; } = new();
    public List<StrongholdState> Strongholds { get; set; } = new();
    public DiplomacyState Diplomacy { get; set; } = new();
    public RoundSettlementResult? LastRound { get; set; }
    public List<BattleReportEntry> RecentReports { get; set; } = new();
    public List<VisualActionEvent> RecentVisualEvents { get; set; } = new();
    public AllLeaderboardsSnapshot Leaderboards { get; set; } = new();
    public CameraControlState Camera { get; set; } = new();
    public string ActiveAdapterId { get; set; } = "mock";
    public AdapterHealthReport? AdapterHealth { get; set; }
}
