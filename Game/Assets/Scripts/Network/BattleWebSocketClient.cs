using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Fenghuo.Game.Network
{
    [Serializable]
    public class UnitySnapshotEnvelope
    {
        public string kind;
        public long timestamp;
        public UnityBattleSnapshot payload;
        public DeskNotice notice;
    }

    [Serializable] public sealed class DeskNotice
    {
        public string battleId, summary;
        public long sequence;
    }

    [Serializable] public class Drill { public int seed,gifts; public UnityBattleSnapshot[] frames; }
    [Serializable] public class Leader { public string nickname,nationId; public long merit; }
    [Serializable] public class Pact { public string nationA,nationB; public bool active; }
    [Serializable] public class Diplomacy { public bool votingOpen; public Pact[] activeAlliances; }
    [Serializable]
    public class UnityCheerReceipt
    {
        public long sequence,timestampMs;
        public int units;
        public string kind,nickname,reason;
    }
    [Serializable]
    public class UnityBattleSnapshot
    {
        public string battleId;
        public long cheerTotal,cheerLikes,cheerComments,cheerGifts;
        public UnityCheerReceipt[] recentCheers;
        public string periodId,periodLabel,dataScope,dataPartition;
        public long periodEndsAtMs;
        public bool periodTransition;
        public string mode;
        public string phase;
        public int remainingSeconds;
        public int matchDurationSeconds;
        public float troopHealthScale,marshalHealthScale,horseHealthScale;
        public float defenderTroopMultiplier=1.25f;
        public int counterattackSeconds;
        public int ExtraGuardPercent=>Campaign?Mathf.RoundToInt(Mathf.Clamp01(defenderTroopMultiplier-1f)*100):0;
        public static bool IsCampaign(string kind)=>kind is "DuelSiege" or "DualAlliance" or "ThreeSiegeOne" or "OneSiegeThree";
        public bool Duel=>mode=="DuelSiege";
        public bool Campaign=>IsCampaign(mode);
        public int ActiveSides=>Duel?2:4;
        // Keep all four stable nation slots on the wire, and derive a compact
        // viewing order so any custom attacking pair still has the same colours.
        public int NationAt(int position){
            if(nations==null||position<0||position>=ActiveSides)return -1;
            if(!Duel)return position<nations.Length?position:-1;
            string side=position==0?"Attacker":"Defender";
            for(int i=0;i<nations.Length;i++)if(nations[i]?.side==side)return i;
            return -1;
        }
        public bool Playing(int i)=>nations!=null&&i>=0&&i<nations.Length&&nations[i]!=null&&
            (!Duel||nations[i].side is "Attacker" or "Defender");
        // Replays and old servers omit scales. Never derive health from the
        // countdown. The server freezes the three values at match creation.
        public static float Health(float basis,float scale){
            if(!float.IsFinite(scale)||scale<=0)scale=1;
            return Mathf.Round(basis*Mathf.Clamp(scale,.5f,2f)*10)*.1f;
        }
        public int roundNumber;
        public int secondsUntilNextRound;
        public string winnerSummary;
        public Leader[] leaders;
        [Serializable] public class Rankings { public Leader[] currentMatchTop; }
        public Rankings leaderboards;
        public Diplomacy diplomacy;
        public bool settled,fieldReady,liveServiceConnected,liveParticipation,liveLocked,drillLocked,connectionRequested,waitingForField,marshalLedger,deliveryLedger,commandLedger;
        public bool AllowsPreview=>phase=="Preparing"&&!settled&&!connectionRequested&&!liveServiceConnected&&!liveParticipation&&!liveLocked&&!drillLocked&&
            nations!=null&&!Array.Exists(nations,n=>n!=null&&n.activePlayers>0);
        [NonSerialized] public bool exercise;
        public UnityNationState[] nations;
        public UnityStrongholdState[] strongholds;
        public UnityVisualActionEvent[] recentVisualEvents;
        public UnityCameraControlState camera;
    }

    [Serializable]
    public class UnityNationState
    {
        public string id;
        public string name;
        public string shortName;
        public string primaryColor;
        public string side;
        public long marshalGranted,marshalConsumed,sortieThrough,commandThrough;
        public UnityVisualActionEvent[] pendingSorties,pendingCommands;
        public UnityVisualActionEvent marshalNext;
        public int activePlayers;
        public int lane1Players;
        public int lane2Players;
        public int lane3Players;
        public int warDrumEnergy;
        public float morale;
        // Optional on older snapshots. Only a timed field ward uses these.
        public int guardSeconds;
        public int attackSpeedSeconds,heavyStrikeSeconds;
        public float attackSpeedBonus,heavyStrikeBonus;
        public float guardReduction;
        public int sealScore;
        public float convoyProgress;
    }

    [Serializable]
    public class UnityStrongholdState
    {
        public bool waitingForContact;
        public string id;
        public string name;
        public string ownerNation;
        public bool awaitingMarch;
        public bool awaitingClearance;
        public int ramHits,attackersPresent,defendersPresent,occupationSeconds;
        public int stageOrder;
        public int maxHp;
        public int currentHp;
        public int shield;
        public string status;
        public int laneIndex;
    }

    [Serializable]
    public class UnityVisualActionEvent
    {
        public long sequence;
        public long timestampMs;
        public string giftName;
        public string giftDisplayName;
        public long marshalGranted;
        public int giftCount;
        public bool suppressGiftBanner;
        public int infantryCount;
        public bool supportBreakdown;
        public int coverSpent,durabilityLost,commandStage;
        public int attackSpeedSeconds,heavyStrikeSeconds;
        public float attackSpeedBonus,heavyStrikeBonus;
        public string officeTitle;
        public bool officePermanent;
        public string actionType;
        public string nationId;
        public string nickname;
        public string unitType;
        public int lane;
        public int amount;
        public float moraleGain;
        public string targetStrongholdId;
        public string bannerText;
    }

    [Serializable]
    public class UnityCameraControlState
    {
        public string viewportMode;
        public string cameraPreset;
        public float overviewZoom;
        public int viewRevision;
        public string focusStrongholdId;
        public string qualityLevel;
        public string vfxLevel;
        public bool showSafeZones;
    }

    public sealed class BattleWebSocketClient : MonoBehaviour
    {
        public event Action<string> OnSnapshotJsonReceived;

        private readonly ConcurrentQueue<(ClientWebSocket socket, string json)> _incoming = new();
        private readonly object _lifecycle = new();
        private volatile ClientWebSocket _socket;
        private ClientWebSocket _delivered;
        private CancellationTokenSource _cts;
        private readonly byte[] _fieldFrame = new byte[2048];
        private Task _sending = Task.CompletedTask;

        public bool IsConnected => _socket != null;

        public void Connect(string wsUrl)
        {
            Disconnect();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _ = Task.Run(() => ReceiveLoopAsync(wsUrl, token));
        }

        private async Task ReceiveLoopAsync(string wsUrl, CancellationToken ct)
        {
            var buffer = new byte[128 * 1024];
            while (!ct.IsCancellationRequested)
            {
                using var ws = new ClientWebSocket();
                try
                {
                    await ws.ConnectAsync(new Uri(wsUrl), ct);
                    lock (_lifecycle)
                    {
                        if (ct.IsCancellationRequested) return;
                        _socket = ws;
                    }
                    Debug.Log($"[BattleWS] Connected to {wsUrl}");
                    using var ms = new MemoryStream();
                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        ms.SetLength(0);
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                            if (result.MessageType == WebSocketMessageType.Close) break;
                            ms.Write(buffer, 0, result.Count);
                        } while (!result.EndOfMessage);

                        if (result.MessageType == WebSocketMessageType.Close) break;
                        if (ms.Length > 0 && result.MessageType == WebSocketMessageType.Text)
                            _incoming.Enqueue((ws, Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length)));
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[BattleWS] Reconnecting in 2s ({ex.Message})");
                }
                finally
                {
                    lock (_lifecycle) if (_socket == ws) _socket = null;
                }
                try { await Task.Delay(2000, ct); }
                catch (OperationCanceledException) { break; }
            }
        }

        private void Update()
        {
            int processed = 0;
            while (processed < 8 && _incoming.TryDequeue(out var frame))
            {
                if (frame.socket != _socket) continue;
                _delivered = frame.socket;
                OnSnapshotJsonReceived?.Invoke(frame.json);
                processed++;
            }
        }

        // Main thread only. Skip a sample instead of queueing stale numbers.
        internal bool SendField(string json)
        {
            var socket = _socket;
            if (socket == null || socket != _delivered || !_sending.IsCompleted || _cts == null ||
                Encoding.UTF8.GetByteCount(json) > _fieldFrame.Length) return false;
            int size = Encoding.UTF8.GetBytes(json, 0, json.Length, _fieldFrame, 0);
            _sending = WriteFieldAsync(socket, new ArraySegment<byte>(_fieldFrame, 0, size), _cts.Token);
            return true;
        }

        private static async Task WriteFieldAsync(ClientWebSocket socket, ArraySegment<byte> frame, CancellationToken ct)
        {
            try { await socket.SendAsync(frame, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
            catch (InvalidOperationException) { } // Includes disposal during reconnect.
        }

        public void Disconnect()
        {
            _cts?.Cancel();
            lock (_lifecycle) _socket = null;
            _delivered = null;
            _cts?.Dispose();
            _cts = null;
        }

        private void OnDestroy() => Disconnect();
    }
}
