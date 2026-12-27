using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Shared.Engine;

// Scope is decided by a validated source, never by a nickname, selected tab,
// connection callback, or the presence of a matching numeric id in another DB.
public sealed partial class BattleEngine
{
    private string? _drillBattleId, _boundRoom, _boundBattleId;
    private bool _sourceChange;
    // Explicit true covers both accepted converter handshakes and an upstream
    // retry loop. Null preserves the standalone rule engine's inert test source.
    private bool? _requestLive;
    public bool ConnectionRequested { get { lock (_sync) return _requestLive == true; } }
    public bool CanAcceptConverter(string room, long epoch)
    {
        lock (_sync)
            return !_sourceChange && !DrillLocked && ConnectionRequested &&
                DyHubIngestSession.IsRoom(room) && room == _selectedRoomId &&
                Deduplicator.ActiveAdapterId == "dyhub" && epoch == Deduplicator.ActiveConnectionEpoch;
    }
    public bool DrillLocked { get { lock (_sync) return _drillBattleId == BattleId; } }
    public bool LiveLocked { get { lock (_sync) return _boundBattleId == BattleId || _liveParticipationBattleId == BattleId; } }
    private bool BusyLive => LiveLocked && !Settled && (_nations.Values.Any(n => n.ActivePlayers > 0) ||
        Phase is BattlePhase.Fighting or BattlePhase.FinalBattle or BattlePhase.Paused);
    public bool CanReplaceRound { get { lock (_sync) return !BusyLive && !_sourceChange; } }

    public string? BeginRoomChange(string room, string? expectedBattleId = null, long? expectedEpoch = null)
    {
        lock (_sync)
        {
            if (expectedBattleId != null && expectedBattleId != BattleId ||
                expectedEpoch.HasValue && expectedEpoch != Deduplicator.ActiveConnectionEpoch)
                return "战局或弹幕连接已变化，请刷新后再操作。";
            if (_sourceChange) return "弹幕服务正在切换，请稍候。";
            if (DrillLocked) return "本局已用于本机演练。请另开新局，再连接直播间。";
            if (LiveLocked && room != (_boundRoom ?? _selectedRoomId))
                return "本局已收到另一个房间的互动。请在新局切换房间。";
            _sourceChange = true;
            return null;
        }
    }

    public void EndRoomChange() { lock (_sync) _sourceChange = false; }

    // Caller holds _sync. DTO validation and source checks precede this call.
    private string? EnterSource(bool drill, UnifiedEvent ev)
    {
        if (_sourceChange) return "source_changing";
        if (drill)
        {
            if (LiveLocked || LiveServiceConnected || ConnectionRequested) return "live_match_active";
            EnsureDataScope(true);
            _drillBattleId = BattleId;
        }
        else
        {
            if (DrillLocked) return "drill_match_active";
            if (_boundBattleId == BattleId && ev.RoomId != _boundRoom) return "wrong_live_source";
            EnsureDataScope(false);
            _boundBattleId = BattleId;
            _boundRoom = ev.RoomId;
        }
        return null;
    }

    public bool ClosePractice(string? expectedBattleId, out string reason)
    {
        lock (_sync)
        {
            if (string.IsNullOrEmpty(expectedBattleId) || expectedBattleId != BattleId)
            { reason = "battle_changed"; return false; }
            if (!DrillLocked || LiveLocked || LiveServiceConnected || _sourceChange)
            { reason = "practice_only"; return false; }
            if (Settled) { reason = "match_settled"; return false; }
            reason = "ok";
            return CompleteMatch("本机演练已提前结束，本局不判胜负。", Array.Empty<NationId>());
        }
    }
}
