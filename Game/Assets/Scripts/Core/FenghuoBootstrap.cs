using UnityEngine;
using Fenghuo.Game.Network;
using Fenghuo.Game.Battle;
using Fenghuo.Game.CameraRig;
using Fenghuo.Game.SceneBuilder;

namespace Fenghuo.Game.Core
{
    /// <summary>
    /// Single-click entry point for 《四境烽火》.
    /// Automatically initializes bundled .NET 10 local server, connects WebSocket battle stream,
    /// constructs the stylized 3D siege scene, and optionally opens the Vue 3 streamer dashboard.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class FenghuoBootstrap : MonoBehaviour
    {
        public BattleSettings settings;
        [Header("Local Service Settings")]
        [SerializeField] private int serverPort = 17888;
        [SerializeField] private bool autoStartLocalServer = true;
        [SerializeField] private bool autoStartDyHubAdapter = false;
        [SerializeField] private bool openAdminDashboardOnLaunch = false;

        [Header("Scene Systems")]
        [SerializeField] private BattleWebSocketClient wsClient;
        [SerializeField] private StylizedBattlefieldBuilder sceneBuilder;
        [SerializeField] private LegionFormationSystem legionSystem;
        [SerializeField] private PortraitCameraRig portraitRig;
        [SerializeField] private StrongholdVisualController strongholdVisuals;

        private Presentation.SiegeDirector show;
        private BattlefieldScenes fields;
        private BattleOverlay overlay;
        private Presentation.ExercisePlayer exercise;
        private PlatformProcessManager _processManager;

        [System.Serializable] private struct Strength
        {
            public long marshalConsumed,sortieThrough,commandThrough;
            public int alive,pending;
            public float attackPercent, morale;
            public int hits;
            public int[] camps;
        }

        [System.Serializable] private struct FieldRoster { public Strength Qi, Chu, Yan, Zhao; }
        [System.Serializable] private struct FieldData
        {
            public string battleId;
            public int roundNumber, stage;
            public long sequence;
            public FieldRoster nations;
        }

        [System.Serializable] private sealed class FieldPacket
        {
            public string kind = "field_report";
            public long timestamp;
            public FieldData payload;
        }

        private readonly FieldPacket report = new();
        private double nextReport;
        private long lastSnapshotAt;
        private bool offlineReel;

        private void Awake()
        {
            if(!settings)settings=Resources.Load<BattleSettings>("BattleSettings");
            BattleSettings.Current=settings;
            Application.targetFrameRate=settings.fps;
            Application.runInBackground = true; // Crucial when OBS captures unfocused game window!

            var args = System.Environment.GetCommandLineArgs();
            offlineReel = System.Array.IndexOf(args, "-exercise") >= 0 || System.Array.IndexOf(args, "-siege-reel") >= 0;
            if (System.Array.IndexOf(args,"-siege-test")>=0)
            {
                serverPort=17983;
                autoStartLocalServer=false;
                autoStartDyHubAdapter=false;
            }
            _processManager = new PlatformProcessManager(serverPort);
            if (autoStartLocalServer)
            {
                _processManager.StartBundledLocalServer(serverPort);
            }
            if (autoStartDyHubAdapter)
            {
                _processManager.StartBundledAdapter("DyHub");
            }
        }

        private void Start()
        {
            var doors = GameObject.Find("Doors");
            if (doors) fields = gameObject.AddComponent<BattlefieldScenes>();
            if (!doors)
            {
                if (sceneBuilder == null) sceneBuilder = gameObject.AddComponent<StylizedBattlefieldBuilder>();
                sceneBuilder.BuildIfEmpty();
            }

            if (portraitRig == null) portraitRig = GetComponent<PortraitCameraRig>() ?? gameObject.AddComponent<PortraitCameraRig>();
            show = GetComponent<Presentation.SiegeDirector>() ?? gameObject.AddComponent<Presentation.SiegeDirector>();
            if (legionSystem == null) legionSystem = GetComponent<LegionFormationSystem>() ?? gameObject.AddComponent<LegionFormationSystem>();
            if (strongholdVisuals == null) strongholdVisuals = GetComponent<StrongholdVisualController>() ?? gameObject.AddComponent<StrongholdVisualController>();
            if (doors) strongholdVisuals.RegisterStrongholdNode("yunjinguan", doors);
            if (wsClient == null) wsClient = GetComponent<BattleWebSocketClient>() ?? gameObject.AddComponent<BattleWebSocketClient>();

            overlay = GetComponent<BattleOverlay>() ?? gameObject.AddComponent<BattleOverlay>();
            overlay.client = wsClient; overlay.show = show;
            overlay.OpenDesk = _processManager.OpenAdminDashboardInBrowser;
            exercise = GetComponent<Presentation.ExercisePlayer>() ?? gameObject.AddComponent<Presentation.ExercisePlayer>();
            exercise.endpoint=_processManager.ServerHttpBaseUrl;
            exercise.Apply=Apply;
            wsClient.OnSnapshotJsonReceived += HandleSnapshotJson;
            wsClient.Connect(_processManager.ServerWsBattleUrl);

            if (openAdminDashboardOnLaunch)
            {
                _processManager.OpenAdminDashboardInBrowser();
            }
        }

        private void HandleSnapshotJson(string json)
        {
            var snap = JsonUtility.FromJson<UnitySnapshotEnvelope>(json);
            if (snap?.kind == "control_notice")
            {
                var note = snap.notice;
                long age = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - snap.timestamp;
                if (!offlineReel && !exercise.Playing && overlay.state != null && note != null &&
                    age >= -1000 && age <= 4000 && note.battleId == overlay.state.battleId)
                    overlay.EnqueueControlNotice(note.sequence, note.summary);
                return;
            }
            if (snap?.payload == null || snap.kind != "snapshot") return;
            lastSnapshotAt = snap.timestamp;
            exercise.latest=snap.payload;
            if(!exercise.ReturnForLiveSnapshot()&&!exercise.Playing)Apply(snap.payload);
        }

        private void Apply(UnityBattleSnapshot snapshot)
        {
            overlay.state=snapshot;
            show.LinkStalled=!snapshot.exercise&&snapshot.waitingForField;
            if(fields)fields.Apply(snapshot);
            show.Sync(snapshot);
            portraitRig.ApplyCameraControl(snapshot.camera,snapshot.strongholds,snapshot.mode,show.Area);
            strongholdVisuals.ApplySnapshot(snapshot);
            legionSystem.SyncFromSnapshot(snapshot);
            // Apply events only after resolving the roster, newly opened objectives and gate side.
            show.Dispatch(snapshot,legionSystem);
        }

        void Update(){
            if(Application.targetFrameRate!=settings.fps)Application.targetFrameRate=settings.fps;
            if(offlineReel||!show||exercise.Playing||show.Showing||overlay.state==null||overlay.state.exercise||
               overlay.state.settled||show.Waiting)return;
            if(!wsClient.IsConnected||lastSnapshotAt+2500<System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                show.LinkStalled=true;
        }

        private Strength ReadStrength(string nation, int[] camps)
        {
            camps ??= new int[3];
            legionSystem.GetArmyStatus(nation, out int alive, out float morale, out float percent);
            int hits = legionSystem.ReadFieldPresence(nation,camps);
            int reserve=legionSystem.PendingStrength(nation)+show.PendingLeaders(nation);
            return new Strength { marshalConsumed=show.ArtUsed(nation), sortieThrough=show.Delivered(nation), commandThrough=show.Commanded(nation), alive = alive, pending = reserve, attackPercent = percent, morale = morale, hits=hits, camps=camps };
        }

        // Read the same per-frame values as the HUD after simulation updates.
        // No participant information or game commands travel back on this socket.
        private void LateUpdate()
        {
            double clock = Time.unscaledTimeAsDouble;
            if (offlineReel || (clock < nextReport && !show.ArtReceiptPending && !show.DeliveryReceiptPending) || !wsClient || !wsClient.IsConnected) return;
            var snapshot = overlay.state;
            if (exercise.Playing || show.Showing || snapshot == null || snapshot.exercise ||
                snapshot != exercise.latest || string.IsNullOrEmpty(snapshot.battleId) ||
                snapshot.nations == null || snapshot.nations.Length != 4) return;

            long now = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (lastSnapshotAt < now - 2500 || lastSnapshotAt > now + 500) return;
            nextReport = clock + .5;
            report.timestamp = now;
            report.payload.battleId = snapshot.battleId;
            report.payload.roundNumber = snapshot.roundNumber;
            report.payload.stage = show.Area;
            report.payload.sequence = now;
            var last=report.payload.nations;
            report.payload.nations = new FieldRoster {
                Qi = ReadStrength("Qi",last.Qi.camps), Chu = ReadStrength("Chu",last.Chu.camps),
                Yan = ReadStrength("Yan",last.Yan.camps), Zhao = ReadStrength("Zhao",last.Zhao.camps)
            };
            if(wsClient.SendField(JsonUtility.ToJson(report))){
                show.ArtReceiptPending=show.DeliveryReceiptPending=false;
            }
        }

        private void OnDestroy()
        {
            if (wsClient != null)
            {
                wsClient.OnSnapshotJsonReceived -= HandleSnapshotJson;
            }
            _processManager?.Dispose();
        }
    }
}
