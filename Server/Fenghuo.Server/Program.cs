using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fenghuo.Server.DanmakuProviders;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

var port = Environment.GetEnvironmentVariable("FENGHUO_PORT") ?? "17888";
builder.WebHost.UseUrls($"http://127.0.0.1:{port}");

builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton<FenghuoRepository>();
builder.Services.AddSingleton<BattleWebSocketHub>();
builder.Services.AddSingleton<BattleRuntimeService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<BattleRuntimeService>());

var app = builder.Build();
// The desk is served from this process. Browser control is same-origin
// only. Native Unity and the offline converter do not send an Origin header.
app.Use(async (context,next) =>
{
    var request=context.Request;
    bool Loopback(string host) => host is "localhost" or "127.0.0.1" or "[::1]";
    if (!Loopback(request.Host.Host.ToLowerInvariant()) || request.Host.Port!=context.Connection.LocalPort)
    { context.Response.StatusCode = 400; return; }
    if (request.Headers.TryGetValue("Origin",out var origins) &&
        (origins.Count!=1 || !string.Equals(origins[0],$"http://{request.Host}",StringComparison.OrdinalIgnoreCase)))
    { context.Response.StatusCode = 403; return; }
    if (request.Path.StartsWithSegments("/api")) context.Response.Headers.CacheControl="no-store";
    await next(context);
});
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });

// Publish the built desk only. Source artwork and continuation files stay private.
// A shipped app can itself live under the source tree. Its signed desk and
// service must stay together even when the developer has another dist/ locally.
var bundledDesk = Path.Combine(AppContext.BaseDirectory, "Dashboard", "dist");
var dashboardDist = File.Exists(Path.Combine(bundledDesk, "index.html"))
    ? bundledDesk : Path.Combine(FindRepoRoot(), "Dashboard", "dist");
if (Directory.Exists(dashboardDist))
{
    var adminProvider = new PhysicalFileProvider(dashboardDist);
    app.UseDefaultFiles(new DefaultFilesOptions
    {
        FileProvider = adminProvider,
        RequestPath = "/admin"
    });
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = adminProvider,
        RequestPath = "/admin",
        OnPrepareResponse = context =>
        {
            // UseDefaultFiles rewrites /admin/ to this same entry point.
            if (string.Equals(context.Context.Request.Path.Value, "/admin/index.html", StringComparison.OrdinalIgnoreCase))
                context.Context.Response.Headers.CacheControl = "no-store, must-revalidate";
        }
    });
    app.MapGet("/admin", () => Results.Redirect("/admin/index.html"));
}

app.MapGet("/", () => Results.Redirect("/admin/index.html"));

const string FaviconSvg = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
  <rect width="64" height="64" rx="14" fill="#8b1e16"/>
  <rect x="6" y="6" width="52" height="52" rx="10" fill="none" stroke="#f4c44e" stroke-width="3"/>
  <text x="32" y="43" font-size="30" font-weight="bold" text-anchor="middle" fill="#f9d976" font-family="serif">烽</text>
</svg>
""";
app.MapGet("/favicon.ico", () => Results.Content(FaviconSvg, "image/svg+xml"));
app.MapGet("/favicon.svg", () => Results.Content(FaviconSvg, "image/svg+xml"));

// ---------------- WebSockets ----------------
app.Map("/ws/battle", async (HttpContext ctx, BattleWebSocketHub hub, BattleRuntimeService runtime) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    await hub.HandleBattleClientAsync(ws, () => runtime.Engine.GetSnapshot(), ctx.RequestAborted);
});

app.Map("/ws/admin", async (HttpContext ctx, BattleWebSocketHub hub, BattleRuntimeService runtime) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    await hub.HandleAdminClientAsync(ws, () => runtime.Engine.GetSnapshot(), ctx.RequestAborted);
});

app.Map("/ws/ingest", async (HttpContext ctx, BattleRuntimeService runtime) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    var advertisedRoom = ctx.Request.Headers.TryGetValue("X-Fenghuo-Room", out var room) ? room.ToString() : null;
    if (!await runtime.AcceptIngestSocketAsync(()=>ctx.WebSockets.AcceptWebSocketAsync(),ctx.RequestAborted,advertisedRoom))
        ctx.Response.StatusCode = StatusCodes.Status409Conflict;
});

// ---------------- Health & State ----------------
app.MapGet("/api/health", (BattleRuntimeService runtime, BattleWebSocketHub hub) =>
{
    var info = runtime.Engine.WithinAccounting(() =>
        (State: runtime.Engine.GetSnapshot(), Path: runtime.Repository.DbPath));
    var state = info.State;
    return Results.Ok(new {
        status = "ok",
        platform = OperatingSystem.IsMacOS() ? "osx-arm64" : OperatingSystem.IsWindows() ? "win-x64" : "other",
        dbPath = info.Path, state.BattleId, state.PeriodId, state.PeriodLabel, state.PeriodEndsAtMs,
        state.DataScope, state.DataPartition, state.PeriodTransition,
        activeAdapter = state.ActiveAdapterId,
        battleClients = hub.BattleClientCount, adminClients = hub.AdminClientCount
    });
});

app.MapGet("/api/state", (BattleRuntimeService runtime) => Results.Ok(runtime.Engine.GetSnapshot()));

app.MapGet("/api/exercise", (int? seed, GameModeType? mode, bool? full, BattleRuntimeService runtime) =>
{
    var chosen = mode ?? GameModeType.DuelSiege;
    if (!BattleEngine.IsPlayable(chosen))
        return Results.BadRequest(new { reason = "mode_retired", message = "请选择当前支持的玩法演练。" });
    var lobby = runtime.Engine.GetSnapshot();
    if (lobby.ConnectionRequested || lobby.LiveLocked || lobby.LiveServiceConnected || lobby.LiveParticipation || lobby.DrillLocked ||
        lobby.Settled || lobby.Phase != BattlePhase.Preparing || lobby.Nations.Any(n => n.ActivePlayers>0))
        return Results.Conflict(new { reason="preview_unavailable", message="完整演武仅在未连接直播间、还没有收到互动的新局中可用。" });
    return Results.Ok(BattleExercise.Create(seed ?? Random.Shared.Next(), chosen, full == true, lobby));
});

app.MapPost("/api/match/arrive", async (string battleId, int stage, BattleRuntimeService runtime, HttpContext ctx) =>
{
    if (ctx.Connection.RemoteIpAddress is not { } address || !System.Net.IPAddress.IsLoopback(address))
        return Results.StatusCode(403);
    if (!runtime.Engine.ConfirmMarchArrival(battleId,stage)) return Results.Conflict();
    await runtime.BroadcastAsync();
    return Results.Ok();
});

app.MapPost("/api/match/outer-clear", async (string battleId,long sequence,BattleRuntimeService runtime,HttpContext ctx) =>
{
    if (ctx.Connection.RemoteIpAddress is not { } address || !System.Net.IPAddress.IsLoopback(address))
        return Results.StatusCode(403);
    if (!runtime.Engine.ConfirmOuterClear(battleId,sequence))return Results.Conflict();
    await runtime.BroadcastAsync();
    return Results.Ok();
});

app.MapPost("/api/match/ram-impact", async (string battleId, int ordinal, BattleRuntimeService runtime, HttpContext ctx) =>
{
    if (ctx.Connection.RemoteIpAddress is not { } address || !System.Net.IPAddress.IsLoopback(address))
        return Results.StatusCode(403);
    if (!runtime.Engine.ConfirmRamImpact(battleId, ordinal)) return Results.Conflict();
    await runtime.BroadcastAsync();
    return Results.Ok();
});

// ---------------- Match Management ----------------
app.MapPost("/api/match/start", async (StartMatchRequest req, BattleRuntimeService runtime) =>
{
    if (req.Mode == GameModeType.DragonEscort)
        return Results.BadRequest(new { reason = "mode_retired", message = "此玩法已下线，请重新选择。" });
    if (!BattleEngine.IsPlayable(req.Mode) ||
        req.OneSiegeAttacker is { } attacker && !Enum.IsDefined(attacker) ||
        req.ThreeSiegeDefender is { } defender && !Enum.IsDefined(defender))
        return Results.BadRequest(new { reason = "invalid_mode", message = "请重新选择玩法和参战国家。" });
    if (req.Mode == GameModeType.DuelSiege && !BattleEngine.ValidDuelPair(req.DuelAttacker, req.DuelDefender))
        return Results.BadRequest(new { reason = "duel_invalid_pair", message = "请选择两个不同的国家参加攻城。" });
    if (!runtime.Engine.CanReplaceRound)
        return Results.Conflict(new { reason="live_round_busy", message="本场正在接收直播互动，请在结算后另开新局。" });
    var match = runtime.Engine.StartFromDesk(req.ExpectedBattleId, req.Mode, req.SkipPrep, req.ThreeSiegeDefender,
        req.RotateSides, req.DuelAttacker, req.DuelDefender, req.OneSiegeAttacker);
    if (match == null) return MatchGuardRequest.Refused("battle_changed");
    var mode = req.Mode switch {
        GameModeType.DuelSiege => "两国攻城",
        GameModeType.DualAlliance => "双盟攻关", GameModeType.ThreeSiegeOne => "三国围城",
        GameModeType.OneSiegeThree => "三国联防", GameModeType.DiplomacyWar => "合纵连横", _ => "四国夺印"
    };
    await runtime.PersistNowAsync();
    await runtime.BroadcastAsync(mode + " · 等待观众入国",match);
    return Results.Ok(runtime.Engine.GetSnapshot());
});

app.MapPost("/api/match/force-fight", async (MatchGuardRequest? req, BattleRuntimeService runtime) =>
{
    var receipt = runtime.Engine.ChangePhaseFromDesk(BattleEngine.DeskOrder.Start, null, req?.ExpectedBattleId, out var reason);
    if (receipt == null) return MatchGuardRequest.Refused(reason);
    await runtime.BroadcastAsync(receipt.Summary,receipt.BattleId);
    return Results.Ok(runtime.Engine.GetSnapshot());
});

app.MapPost("/api/match/pause", async (PauseRequest? req, BattleRuntimeService runtime) =>
{
    var pauseLabel = req?.Reason is "主播战术解说暂停" or "外交拉票中场暂停" or "直播间活动暂停"
        ? req.Reason : "主播暂停";
    var receipt = runtime.Engine.ChangePhaseFromDesk(BattleEngine.DeskOrder.Pause, pauseLabel, req?.ExpectedBattleId, out var reason);
    if (receipt == null) return MatchGuardRequest.Refused(reason);
    await runtime.BroadcastAsync(receipt.Summary,receipt.BattleId);
    return Results.Ok(runtime.Engine.GetSnapshot());
});

app.MapPost("/api/match/resume", async (MatchGuardRequest? req, BattleRuntimeService runtime) =>
{
    var receipt = runtime.Engine.ChangePhaseFromDesk(BattleEngine.DeskOrder.Resume, null, req?.ExpectedBattleId, out var reason);
    if (receipt == null) return MatchGuardRequest.Refused(reason);
    await runtime.BroadcastAsync(receipt.Summary,receipt.BattleId);
    return Results.Ok(runtime.Engine.GetSnapshot());
});

// Neither an older desk nor a hand-crafted form may override points,
 // declare a winner, force a rank, transfer a participant or repair a fort.
app.MapPost("/api/match/settle", async (PracticeEnd? req, BattleRuntimeService runtime) =>
{
    if (!runtime.Engine.ClosePractice(req?.ExpectedBattleId, out var reason))
        return Results.Conflict(new { reason, message="只可提前结束刚才确认过的本机演练。实况按战场结果自动结算。" });
    await runtime.PersistNowAsync(createBackupIfSettled: true);
    await runtime.BroadcastAsync();
    return Results.Ok(new { settled = true, snapshot = runtime.Engine.GetSnapshot() });
});

app.MapPost("/api/diplomacy/open-voting", async (DiplomacyWindowRequest? req, BattleRuntimeService runtime) =>
{
    var receipt = runtime.Engine.StartLiveBallot(60, req?.ExpectedBattleId, out var reason);
    if (receipt == null) return MatchGuardRequest.Refused(reason);
    await runtime.BroadcastAsync(receipt.Summary, receipt.BattleId);
    return Results.Ok(runtime.Engine.GetSnapshot());
});

// ---------------- Config, Nations, Gift Rules ----------------
app.MapGet("/api/config", (BattleRuntimeService runtime) => Results.Ok(runtime.Engine.Config));

app.MapPut("/api/config", async (JsonElement data, BattleRuntimeService runtime) =>
{
    var choice=DeskPresets.Read<DifficultySelection>(data);
    var config=choice==null ? null : DeskPresets.Select(choice);
    if (config==null) return Results.BadRequest(new { message="请重新选择一种完整难度及对应的时长。" });
    config.SeasonName=runtime.Engine.Config.SeasonName;
    config.AttackSpeedEnabled=runtime.Engine.Config.AttackSpeedEnabled;
    config.HeavyStrikeEnabled=runtime.Engine.Config.HeavyStrikeEnabled;
    var previous = runtime.Engine.Config;
    var match = runtime.Engine.BattleId;
    runtime.Engine.UpdateConfig(config);
    var changed = JsonSerializer.Serialize(config) != JsonSerializer.Serialize(previous);
    runtime.Repository.SaveConfig(config);
    string? text = !changed ? null :
        previous.RoundIntervalSeconds != config.RoundIntervalSeconds ? $"战况统计调整为{config.RoundIntervalSeconds}秒" :
        previous.PrepDurationSeconds != config.PrepDurationSeconds ? "下局备战时长已调整" :
        previous.MatchDurationSeconds != config.MatchDurationSeconds ? "下局时长已调整" :
        previous.DefenderTroopMultiplier != config.DefenderTroopMultiplier ? $"下局守军兵力 ×{config.DefenderTroopMultiplier:0.##}" :
        previous.QinglanduHp != config.QinglanduHp || previous.YunjinguanHp != config.YunjinguanHp ||
        previous.SanyintaiEachHp != config.SanyintaiEachHp || previous.WangqitaiHp != config.WangqitaiHp
            ? "下局据点耐久已调整" : "战局规则已调整";
    await runtime.BroadcastAsync(text,match);
    return Results.Ok(config);
});

app.MapPut("/api/nations", async (UpdateNationsRequest req, BattleRuntimeService runtime) =>
{
    if (string.IsNullOrWhiteSpace(req.ExpectedBattleId))
        return Results.Conflict(new { reason="battle_changed", message="请刷新后再确认本局阵营。" });
    if (req.Names != null && !BattleEngine.IsNationPreset(req.Names))
        return Results.BadRequest(new { message="请选择一整套预设国号，不能混用或自行改名。" });
    if (!runtime.Engine.TrySetNationSides(req.Sides, req.Names, out var receipt, out var reason, req.ExpectedBattleId))
    {
        string message = reason switch
        {
            "battle_changed" => "战局已更换，请重新确认阵营。",
            "match_settled" => "本局结果已确定，请开启新局后再切换国号。",
            "sides_mode_unsupported" => "本玩法各国独立，不分攻守。",
            "sides_prepare_only" => "请在备战时确认攻守方。",
            "sides_require_1v1" => "两国攻城需要一国进攻、一国防守，其余两国不出战。",
            "duel_nation_occupied" => "已有人入国或仍有存招的国家不能退出本局，可对调攻守。",
            "sides_require_2v2" => "双盟攻关需要两国进攻、两国防守。",
            "sides_require_3v1" => "三国围城需要三国进攻、一国防守。",
            "sides_require_1v3" => "三国联防需要一国进攻、三国防守。",
            "invalid_nation_name" => "国号不能为空或包含换行。",
            _ => "请选择有效的国家及攻守阵营。"
        };
        return Results.Conflict(new { reason, message });
    }
    if (receipt?.Summary is not null)
    {
        await runtime.PersistNowAsync();
        await runtime.BroadcastAsync(receipt.Summary, receipt.BattleId);
    }
    return Results.Ok(runtime.Engine.GetSnapshot().Nations);
});

app.MapGet("/api/gift-rules", (BattleRuntimeService runtime, bool? versioned) =>
{
    var (revision, rules) = runtime.ReadDeskGiftRules();
    return versioned == true ? Results.Ok(new { revision, rules }) : Results.Ok(rules);
});

app.MapPut("/api/gift-rules", async (JsonElement data, BattleRuntimeService runtime, string? expectedRevision) =>
{
    var choices=DeskPresets.Read<List<GiftBinding>>(data);
    if (choices==null) return Results.BadRequest(new { message="每项礼物须保留编号、原名和启用开关。" });
    var (seen,active)=runtime.ReadDeskGiftRules();
    if (string.IsNullOrWhiteSpace(expectedRevision) || seen!=expectedRevision)
        return Results.Conflict(new { reason=BattleRuntimeService.GiftRulesChanged, message="礼物规则有更新，请刷新后再保存。" });
    if (DeskPresets.Bind(choices,active,out var rules) is { } problem) return Results.BadRequest(new { message=problem });
    var match = runtime.Engine.BattleId;
    var (error, changed) = runtime.SaveDeskGiftRules(rules, expectedRevision);
    if (error == BattleRuntimeService.GiftRulesChanged)
        return Results.Conflict(new { reason = error, message = "房间连接或礼物规则有更新，草稿没有覆盖当前设置。请刷新后再核对。" });
    if (error != null) return Results.BadRequest(new { message = error });
    await runtime.BroadcastAsync(changed ? "礼物规则已更新" : null, match);
    return Results.Ok(rules);
});

// ---------------- Players & Offices ----------------
app.MapGet("/api/players", (BattleRuntimeService runtime) => Results.Ok(runtime.Engine.GetAllPlayers().OrderByDescending(p => p.PermanentMerit)));

app.MapGet("/api/players/recommendations/{nationId}", (NationId nationId, BattleRuntimeService runtime) =>
    Results.Ok(runtime.Engine.OfficeCandidates(nationId)));

app.MapPost("/api/players/{uid}/office", async (string uid, AppointOfficeRequest req, BattleRuntimeService runtime) =>
{
    var result = runtime.Engine.ChangeOffice(uid, req.OfficeTitle, req.Permanent, req.ExpectedNation, out var error,
        req.ExpectedTitle, req.ExpectedPermanent, req.ExpectedBattleId);
    if (result == null) return Results.Conflict(new { reason = error, message = error switch {
        "office_occupied" => "该职已有现任，请先卸任原官员。",
        "office_changed" => "任职或战局已更新，请从名册重新打开。",
        "office_target_missing" => "找不到这名观众，请刷新名册。",
        "office_nation_changed" => "所属国已变动，请从名册重新选择。",
        "office_blocked" => "该观众已屏蔽，仅可卸任。",
        "nation_inactive" => "所属国本局未出战，仅可卸任。",
        _ => "请选择有效官职。"
    }});
    if (result.Changed)
    {
        await runtime.PersistNowAsync();
        await runtime.BroadcastAsync();
    }
    return Results.Ok(new { ok = true, result.Uid, result.OfficeTitle, result.Permanent, result.Changed });
});

app.MapPost("/api/players/{uid}/block", async (string uid, BlockPlayerRequest req, BattleRuntimeService runtime) =>
{
    if (req.ResetMerit) return Results.BadRequest(new { message="管理参与资格不会抹去已获得的功勋。" });
    var ok = runtime.Engine.SetPlayerBlocked(uid, req.Blocked, false);
    if (!ok) return Results.NotFound();
    await runtime.PersistNowAsync();
    await runtime.BroadcastAsync();
    return Results.Ok(new { ok = true });
});

// ---------------- Leaderboards & Seasons ----------------
app.MapGet("/api/leaderboards", (BattleRuntimeService runtime) => Results.Ok(runtime.Engine.GetSnapshot().Leaderboards));

// Old clients must not be able to reset or extend a month by hand.
app.MapPost("/api/season/close", () => Results.Conflict(new {message="每月按北京时间自动更新，不能手动切换。"}));
app.MapGet("/api/season/records", () => Results.Ok(Array.Empty<object>()));

// ---------------- Adapters & Callbacks ----------------
app.MapGet("/api/adapters", (BattleRuntimeService runtime) =>
{
    var room = runtime.CurrentRoomId;
    return Results.Ok(new
    {
        activeAdapterId = runtime.Engine.Deduplicator.ActiveAdapterId,
        roomId = room,
        receivedGifts = runtime.ObservedGifts(room),
        connectionRequested = runtime.ConnectionRequested,
        drillLocked = runtime.Engine.DrillLocked,
        liveLocked = runtime.Engine.LiveLocked,
        port = runtime.CurrentServicePort,
        giftBands = runtime.Engine.GiftBandsEnabled ? GiftBands.All : null,
        connectionEpoch = runtime.CurrentConnectionEpoch,
        providers = runtime.Providers.Select(p => new
        {
            p.AdapterId,
            p.DisplayName,
            p.Description,
            p.Health
        })
    });
});

app.MapPost("/api/adapters/switch", async (SwitchAdapterRequest req, BattleRuntimeService runtime, CancellationToken ct) =>
{
    var (ok, message) = await runtime.SwitchAdapterAsync(req.AdapterId, req.RoomId, req.EndpointUrl, ct,
        req.ExpectedBattleId,req.ExpectedConnectionEpoch);
    return ok ? Results.Ok(new { ok, message }) : Results.BadRequest(new { ok, message });
});

app.MapPost("/api/adapters/disconnect", async (DisconnectAdapterRequest req, BattleRuntimeService runtime) =>
{
    var (ok, message) = await runtime.DisconnectAdapterAsync(req.ExpectedBattleId,req.ExpectedConnectionEpoch,req.RoomId);
    return ok ? Results.Ok(new { ok, message }) : Results.Conflict(new { ok, reason="source_changed", message });
});

app.MapPost("/api/callback/event", async (UnifiedEvent ev, BattleRuntimeService runtime) =>
{
    var decision = await runtime.IngestUnifiedEventAsync(ev);
    return Results.Ok(decision);
});

app.MapPost("/api/callback/dyhub", async (HttpRequest httpReq, BattleRuntimeService runtime) =>
{
    using var reader = new StreamReader(httpReq.Body, Encoding.UTF8);
    var body = await reader.ReadToEndAsync();
    var ev = DyHubProvider.TranslateDyHubJson(body, runtime.CurrentRoomId, runtime.CurrentConnectionEpoch);
    if (ev is null) return Results.BadRequest(new { error = "invalid_dyhub_payload" });
    var decision = await runtime.IngestUnifiedEventAsync(ev);
    return Results.Ok(decision);
});

// ---------------- Camera & Dual-Viewport Controls ----------------
app.MapGet("/api/camera", (BattleRuntimeService runtime) => Results.Ok(runtime.Engine.Camera));

app.MapPut("/api/camera", async (CameraControlState cam, BattleRuntimeService runtime, bool? recall) =>
{
    if (cam.CameraPreset is not ("overview" or "stronghold" or "closeup" or "follow") ||
        (cam.OverviewZoom != 0 && (cam.OverviewZoom < .9f || cam.OverviewZoom > 1.45f)))
        return Results.BadRequest(new { message = "机位或缩放超出可用范围。" });
    var current = runtime.Engine.Camera;
    if (recall == true || current.CameraPreset != cam.CameraPreset ||
        current.FocusStrongholdId != cam.FocusStrongholdId || current.OverviewZoom != cam.OverviewZoom)
        current.ViewRevision++;
    current.OverviewZoom = cam.OverviewZoom;
    runtime.Engine.Camera.CameraPreset = cam.CameraPreset;
    runtime.Engine.Camera.FocusStrongholdId = cam.FocusStrongholdId;
    runtime.Engine.Camera.FocusPlayerUid = cam.FocusPlayerUid;
    runtime.Engine.Camera.QualityLevel = cam.QualityLevel;
    runtime.Engine.Camera.VfxLevel = cam.VfxLevel;
    runtime.Engine.Camera.ShowSafeZones = cam.ShowSafeZones;
    await runtime.BroadcastAsync();
    return Results.Ok(runtime.Engine.Camera);
});

// ---------------- Offline Simulation & Testing ----------------
app.MapPost("/api/mock/comment", async (MockCommentRequest req, BattleRuntimeService runtime) =>
{
    var decision = await runtime.IngestLocalDrillAsync(req.ExpectedBattleId, new UnifiedEvent
    {
        AdapterId = "mock",
        ConnectionEpoch = runtime.CurrentConnectionEpoch,
        Platform = "mock",
        RoomId = "local_room",
        Type = "comment",
        User = new EventUser { Id = req.UserId, Nickname = req.Nickname, ClientDevice = req.ClientDevice ?? "mobile" },
        Content = req.Content
    });
    return Results.Ok(decision);
});

app.MapPost("/api/mock/gift", async (MockGiftRequest req, BattleRuntimeService runtime) =>
{
    var decision = await runtime.IngestLocalDrillAsync(req.ExpectedBattleId, new UnifiedEvent
    {
        AdapterId = "mock",
        ConnectionEpoch = runtime.CurrentConnectionEpoch,
        Platform = "mock",
        RoomId = "local_room",
        Type = "gift",
        User = new EventUser { Id = req.UserId, Nickname = req.Nickname },
        Gift = new GiftPayload
        {
            GiftName = req.GiftName,
            RepeatCount = req.Count,
            ComboCount = req.ComboCount ?? req.Count,
            GroupId = req.GroupId ?? Guid.NewGuid().ToString("N")[..8],
            RepeatEnd = true
        }
    });
    return Results.Ok(decision);
});

app.MapPost("/api/mock/like", async (MockLikeRequest req, BattleRuntimeService runtime) =>
{
    var decision = await runtime.IngestLocalDrillAsync(req.ExpectedBattleId, new UnifiedEvent
    {
        AdapterId = "mock",
        ConnectionEpoch = runtime.CurrentConnectionEpoch,
        Platform = "mock",
        RoomId = "local_room",
        Type = "like",
        User = new EventUser { Id = req.UserId, Nickname = req.Nickname },
        LikeCount = req.Count
    });
    return Results.Ok(decision);
});

app.MapPost("/api/mock/burst", async (MockBurstRequest req, BattleRuntimeService runtime) =>
{
    var report = await runtime.RunMockBurstAsync(Math.Clamp(req.ViewerCount, 1, 500), req.IncludeGifts,
        req.IncludeDiplomacy, req.ExpectedBattleId);
    return Results.Ok(report);
});

// ---------------- Data Export, Backup & Restore ----------------
app.MapGet("/api/data/export/csv", (BattleRuntimeService runtime) =>
{
    var csv = runtime.ExportCsvReport();
    return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(),
        "text/csv; charset=utf-8", $"fenghuo_report_{DateTime.UtcNow:yyyyMMdd_HHmm}.csv");
});

app.MapGet("/api/data/export/json", (BattleRuntimeService runtime) =>
{
    var state = runtime.Engine.GetSnapshot();
    return Results.Ok(new { exportedAt=DateTimeOffset.UtcNow, state.PeriodId, state.PeriodLabel,
        state.PeriodEndsAtMs, state.DataScope, state.DataPartition, state.PeriodTransition,
        nations=state.Leaderboards.NationContributions.Select(n=>new {n.NationId,n.TotalMerit,n.Wins,n.Losses}) });
});

app.MapPost("/api/data/backup", (BattleRuntimeService runtime) =>
    runtime.Engine.WithinAccounting<IResult>(() =>
    {
        var snap=runtime.Engine.GetSnapshot();
        if(snap.PeriodTransition) return Results.Conflict(new {message="跨月收尾中，请另开新局再备份。"});
        runtime.Repository.PersistBattleState(snap,runtime.Engine.GetAllPlayers(),runtime.Engine.GetAllReports());
        var file=runtime.Repository.CreateBackup("manual");
        return Results.Ok(new {ok=true,file,backups=runtime.Repository.ListBackups()});
    }));
app.MapGet("/api/data/backups", (BattleRuntimeService runtime) =>
    Results.Ok(runtime.Engine.WithinAccounting(()=>runtime.Engine.PeriodTransition ? new List<string>() : runtime.Repository.ListBackups())));

app.MapPost("/api/data/restore", async (RestoreBackupRequest req, BattleRuntimeService runtime) =>
{
    var (ok, message) = runtime.RestoreWhenIdle(req.FileName, req.ExpectedBattleId);
    if (!ok) return Results.Conflict(new { ok, message });
    await runtime.BroadcastAsync("存档已恢复 · 请重新入国", runtime.Engine.BattleId);
    return Results.Ok(new { ok, message });
});

app.Run();

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Fenghuo.sln"))) return dir.FullName;
        dir = dir.Parent;
    }
    return Directory.GetCurrentDirectory();
}

public sealed record StartMatchRequest(GameModeType Mode = GameModeType.DuelSiege, bool SkipPrep = false,
    NationId? ThreeSiegeDefender = null, bool RotateSides = false,
    NationId? DuelAttacker = null, NationId? DuelDefender = null, NationId? OneSiegeAttacker = null,
    string? ExpectedBattleId = null);
public sealed record PauseRequest(string? Reason, string? ExpectedBattleId = null);
public sealed record MatchGuardRequest(string? ExpectedBattleId = null, int? ExpectedRoundNumber = null)
{
    public static IResult Refused(string? reason)
    {
        var message = reason switch
        {
            "battle_changed" => "战局已切换，刚才的操作未执行。请核对当前对局。",
            "round_changed" => "本轮已经计分，刚才的操作未执行。请核对最新战况。",
            "round_unavailable" => "仅四国夺印和合纵连横交战时可提前计分。",
            "lobby_empty" => "还没有观众入国，请先等待有人选国。",
            "voting_unavailable" => "请在合纵连横交战期间、已有投票结束后开启。",
            "match_settled" => "本局已结算，请等待下一局。",
            "winner_required" => "请明确选择获胜国家后再结算。",
            "nation_inactive" => "只能裁定本局出战的国家获胜。",
            _ => "当前战局不允许此操作。"
        };
        return reason is "winner_required" or "nation_inactive"
            ? Results.BadRequest(new { reason, message }) : Results.Conflict(new { reason, message });
    }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PracticeEnd(string? ExpectedBattleId);

public sealed record SettleMatchRequest(string? Summary, NationId[]? WinningNations,
    string? ExpectedBattleId = null, int? ExpectedRoundNumber = null)
{
    // Manual adjudication always needs an explicit choice. Only the simulation
    // can resolve a scoreless draw without naming a winning country.
    public static IResult? Apply(BattleEngine engine, SettleMatchRequest? request) =>
        engine.TryAdjudicateFromDesk(request?.ExpectedBattleId, request?.ExpectedRoundNumber, request?.Summary,
            request?.WinningNations, out var reason) ? null : MatchGuardRequest.Refused(reason);
}
public sealed record AdjustStrongholdRequest(string StrongholdId, int CurrentHp, int? MaxHp, int? Shield, int? ShieldDelta = null, string? ExpectedBattleId = null);
public sealed record DiplomacyWindowRequest(int WindowSeconds = 60, string? ExpectedBattleId = null);
public sealed record UpdateNationsRequest(Dictionary<NationId, string>? Names, Dictionary<NationId, FactionSide>? Sides, string? ExpectedBattleId = null);
public sealed record AppointOfficeRequest(string? OfficeTitle, bool Permanent = false, NationId? ExpectedNation = null,
    string? ExpectedTitle = null, bool? ExpectedPermanent = null, string? ExpectedBattleId = null);
public sealed record ChangeNationRequest(NationId NationId);
public sealed record BlockPlayerRequest(bool Blocked, bool ResetMerit = false);
public sealed record SwitchAdapterRequest(string AdapterId, string? RoomId, string? EndpointUrl,
    string? ExpectedBattleId=null, long? ExpectedConnectionEpoch=null);
public sealed record DisconnectAdapterRequest(string? ExpectedBattleId,long? ExpectedConnectionEpoch,string? RoomId);
public sealed record MockCommentRequest(string UserId, string Nickname, string Content, string? ClientDevice = "mobile", string? ExpectedBattleId = null);
public sealed record MockGiftRequest(string UserId, string Nickname, string GiftName, int Count = 1, int? ComboCount = null, string? GroupId = null, string? ExpectedBattleId = null);
public sealed record MockLikeRequest(string UserId, string Nickname, int Count = 10, string? ExpectedBattleId = null);
public sealed record MockBurstRequest(int ViewerCount = 40, bool IncludeGifts = true, bool IncludeDiplomacy = false, string? ExpectedBattleId = null);
public sealed record RestoreBackupRequest(string FileName, string? ExpectedBattleId = null);
