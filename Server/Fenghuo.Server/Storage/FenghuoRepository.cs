using System.Text.Json;
using Fenghuo.Shared.Models;
using Microsoft.Data.Sqlite;

namespace Fenghuo.Server.Storage;

public sealed partial class FenghuoRepository
{
    private readonly string _backupDir;
    private readonly object _dbLock = new();

    public string DbPath { get { lock (_dbLock) return _dbPath; } }
    public string BackupDir => _backupDir;

    public FenghuoRepository(string? customDataDir = null, TimeProvider? clock = null)
    {
        Clock = clock ?? TimeProvider.System;
        _dataDir = ResolveAppDataDirectory(customDataDir);
        _backupDir = Path.Combine(_dataDir, "backups");
        _settingsFile = Path.Combine(_dataDir, "fenghuo-preferences.json");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_backupDir);
        OpenAccounts(AccountingPeriod.At(Clock.GetUtcNow()),"drill");
    }

    public static string ResolveAppDataDirectory(string? customDataDir = null)
    {
        if (!string.IsNullOrWhiteSpace(customDataDir)) return customDataDir;
        var env = Environment.GetEnvironmentVariable("FENGHUO_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(AppContext.BaseDirectory, "data")
            : Path.Combine(appData, "Fenghuo");
    }

    private SqliteConnection OpenConnection()
    {
        if (!_switching && !Current) throw new InvalidOperationException("月份已切换，请刷新记录。");
        var conn = Connect(_dbPath,_switching ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite);
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void InitializeSchema()
    {
        lock (_dbLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS users (
                    uid TEXT PRIMARY KEY,
                    sec_uid TEXT,
                    nickname TEXT NOT NULL,
                    avatar TEXT,
                    nation_id TEXT NOT NULL,
                    match_merit INTEGER NOT NULL DEFAULT 0,
                    season_merit INTEGER NOT NULL DEFAULT 0,
                    permanent_merit INTEGER NOT NULL DEFAULT 0,
                    rank_title TEXT NOT NULL DEFAULT '新兵',
                    office_title TEXT,
                    office_permanent INTEGER NOT NULL DEFAULT 0,
                    matches_played INTEGER NOT NULL DEFAULT 0,
                    wins INTEGER NOT NULL DEFAULT 0,
                    losses INTEGER NOT NULL DEFAULT 0,
                    is_blocked INTEGER NOT NULL DEFAULT 0,
                    registered_at_ms INTEGER NOT NULL,
                    last_active_at_ms INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS user_nation_merits (
                    uid TEXT NOT NULL,
                    nation_id TEXT NOT NULL,
                    merit INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (uid, nation_id)
                );

                CREATE TABLE IF NOT EXISTS nations (
                    nation_id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    historical_merit INTEGER NOT NULL DEFAULT 0,
                    historical_wins INTEGER NOT NULL DEFAULT 0,
                    historical_losses INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS battles (
                    battle_id TEXT PRIMARY KEY,
                    mode TEXT NOT NULL,
                    started_at_ms INTEGER NOT NULL,
                    ended_at_ms INTEGER,
                    winner_summary TEXT,
                    settled INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS battle_points (
                    battle_id TEXT NOT NULL,
                    stronghold_id TEXT NOT NULL,
                    name TEXT NOT NULL,
                    current_hp INTEGER NOT NULL,
                    max_hp INTEGER NOT NULL,
                    status TEXT NOT NULL,
                    PRIMARY KEY (battle_id, stronghold_id)
                );

                CREATE TABLE IF NOT EXISTS battle_reports (
                    id TEXT PRIMARY KEY,
                    battle_id TEXT NOT NULL,
                    timestamp_ms INTEGER NOT NULL,
                    event_type TEXT NOT NULL,
                    nation_id TEXT,
                    user_uid TEXT,
                    nickname TEXT,
                    value INTEGER NOT NULL DEFAULT 0,
                    message TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS gift_rules (
                    id TEXT PRIMARY KEY,
                    json_data TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS configs (
                    key TEXT PRIMARY KEY,
                    value_json TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS processed_events (
                    event_id TEXT PRIMARY KEY,
                    adapter_id TEXT NOT NULL,
                    received_at_ms INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS gift_combo_state (
                    combo_key TEXT PRIMARY KEY,
                    settled_count INTEGER NOT NULL,
                    updated_at_ms INTEGER NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_reports_battle ON battle_reports(battle_id, timestamp_ms);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    public GameConfig LoadConfig()
    {
        lock (_dbLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value_json FROM configs WHERE key = 'game_config'";
            var raw = cmd.ExecuteScalar() as string;
            var cfg = string.IsNullOrWhiteSpace(raw) ? new GameConfig() :
                JsonSerializer.Deserialize<GameConfig>(raw) ?? new GameConfig();
            cfg.SeasonName = _period.Id;
            return cfg;
        }
    }

    public void SaveConfig(GameConfig config)
    {
        lock (_dbLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO configs(key, value_json) VALUES('game_config', $v) ON CONFLICT(key) DO UPDATE SET value_json = excluded.value_json";
            cmd.Parameters.AddWithValue("$v", JsonSerializer.Serialize(config));
            cmd.ExecuteNonQuery();
            PublishPreferences();
        }
    }

    public List<GiftRule> LoadGiftRules()
    {
        lock (_dbLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT json_data FROM gift_rules";
            var list = new List<GiftRule>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var item = JsonSerializer.Deserialize<GiftRule>(r.GetString(0));
                if (item is not null) list.Add(item);
            }
            return list;
        }
    }

    public void SaveGiftRules(List<GiftRule> rules)
    {
        lock (_dbLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM gift_rules";
                del.ExecuteNonQuery();
            }
            foreach (var rule in rules)
            {
                using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO gift_rules(id, json_data) VALUES($id, $json)";
                ins.Parameters.AddWithValue("$id", rule.Id);
                ins.Parameters.AddWithValue("$json", JsonSerializer.Serialize(rule));
                ins.ExecuteNonQuery();
            }
            tx.Commit();
            PublishPreferences();
        }
    }

    public List<PlayerProfile> LoadAllPlayers()
    {
        lock (_dbLock)
        {
            if (!Current) return [];
            using var conn = OpenConnection();
            var map = new Dictionary<string, PlayerProfile>(StringComparer.Ordinal);
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT uid, sec_uid, nickname, avatar, nation_id, match_merit, season_merit, permanent_merit, rank_title, office_title, office_permanent, matches_played, wins, losses, is_blocked, registered_at_ms, last_active_at_ms FROM users";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var p = new PlayerProfile
                    {
                        Uid = r.GetString(0),
                        SecUid = r.IsDBNull(1) ? null : r.GetString(1),
                        Nickname = r.GetString(2),
                        Avatar = r.IsDBNull(3) ? null : r.GetString(3),
                        NationId = Enum.TryParse<NationId>(r.GetString(4), out var nid) ? nid : NationId.Qi,
                        MatchMerit = r.GetInt64(5),
                        SeasonMerit = r.GetInt64(6),
                        PermanentMerit = r.GetInt64(7),
                        RankTitle = r.GetString(8),
                        OfficeTitle = r.IsDBNull(9) ? null : r.GetString(9),
                        OfficePermanent = r.GetInt32(10) != 0,
                        MatchesPlayed = r.GetInt32(11),
                        Wins = r.GetInt32(12),
                        Losses = r.GetInt32(13),
                        IsBlocked = r.GetInt32(14) != 0,
                        RegisteredAtMs = r.GetInt64(15),
                        LastActiveAtMs = r.GetInt64(16)
                    };
                    map[p.Uid] = p;
                }
            }

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT uid, nation_id, merit FROM user_nation_merits";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var uid = r.GetString(0);
                    if (map.TryGetValue(uid, out var p) && Enum.TryParse<NationId>(r.GetString(1), out var nid))
                    {
                        p.NationHistoricalMerit[nid] = r.GetInt64(2);
                    }
                }
            }

            return map.Values.ToList();
        }
    }

    public List<NationState> LoadAllNations()
    {
        lock (_dbLock)
        {
            if (!Current) return [];
            using var conn = OpenConnection();
            var list = new List<NationState>();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT nation_id, name, historical_merit, historical_wins, historical_losses FROM nations";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (Enum.TryParse<NationId>(r.GetString(0), out var nid))
                {
                    list.Add(new NationState
                    {
                        Id = nid,
                        Name = r.GetString(1),
                        HistoricalMerit = r.GetInt64(2),
                        HistoricalWins = r.GetInt32(3),
                        HistoricalLosses = r.GetInt32(4)
                    });
                }
            }
            return list;
        }
    }

    public List<string> LoadRecentProcessedEventIds(int limit = 50000)
    {
        lock (_dbLock)
        {
            if (!Current) return [];
            using var conn = OpenConnection();
            var ids = new List<string>();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT event_id FROM processed_events ORDER BY received_at_ms DESC LIMIT $lim";
            cmd.Parameters.AddWithValue("$lim", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read()) ids.Add(r.GetString(0));
            return ids;
        }
    }

    public Dictionary<string, int> LoadGiftComboStates()
    {
        lock (_dbLock)
        {
            if (!Current) return [];
            using var conn = OpenConnection();
            var dict = new Dictionary<string, int>(StringComparer.Ordinal);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT combo_key, settled_count FROM gift_combo_state";
            using var r = cmd.ExecuteReader();
            while (r.Read()) dict[r.GetString(0)] = r.GetInt32(1);
            return dict;
        }
    }

    public void RecordProcessedEvent(string eventId, string adapterId, string? comboKey = null, int? settledCount = null, string? roomId = null)
    {
        lock (_dbLock)
        {
            if (!Current || (adapterId=="mock" ? "drill" : "live")!=_scope ||
                _scope=="live" && (string.IsNullOrWhiteSpace(roomId) || Partition(_period,_scope,roomId)!=_partition)) return;
            var nowMs = Clock.GetUtcNow().ToUnixTimeMilliseconds();
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            if (!string.IsNullOrWhiteSpace(eventId))
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR IGNORE INTO processed_events(event_id, adapter_id, received_at_ms) VALUES($id, $ad, $ts)";
                cmd.Parameters.AddWithValue("$id", eventId);
                cmd.Parameters.AddWithValue("$ad", adapterId);
                cmd.Parameters.AddWithValue("$ts", nowMs);
                cmd.ExecuteNonQuery();
            }

            if (!string.IsNullOrWhiteSpace(comboKey) && settledCount.HasValue)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO gift_combo_state(combo_key, settled_count, updated_at_ms)
                    VALUES($k, $c, $ts)
                    ON CONFLICT(combo_key) DO UPDATE SET
                        settled_count = MAX(gift_combo_state.settled_count, excluded.settled_count),
                        updated_at_ms = excluded.updated_at_ms
                    """;
                cmd.Parameters.AddWithValue("$k", comboKey);
                cmd.Parameters.AddWithValue("$c", settledCount.Value);
                cmd.Parameters.AddWithValue("$ts", nowMs);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    /// <summary>
    /// Atomically persists players, nations, strongholds, reports, and battle settlement status.
    /// Idempotent per battleId when settled == true.
    /// </summary>
    public bool PersistBattleState(
        BattleSnapshot snapshot,
        IReadOnlyList<PlayerProfile> players,
        IReadOnlyList<BattleReportEntry> reports)
    {
        lock (_dbLock)
        {
            if (!Current || snapshot.PeriodTransition || snapshot.PeriodId != _period.Id || snapshot.DataScope != _scope || snapshot.DataPartition != _partition) return false;
            var nowMs = Clock.GetUtcNow().ToUnixTimeMilliseconds();
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            if (snapshot.Settled)
            {
                using var check = conn.CreateCommand();
                check.Transaction = tx;
                check.CommandText = "SELECT settled FROM battles WHERE battle_id = $bid";
                check.Parameters.AddWithValue("$bid", snapshot.BattleId);
                var existing = check.ExecuteScalar();
                if (existing is long l && l == 1)
                {
                    tx.Commit();
                    return false; // Already settled in SQLite — prevent double persistence!
                }
            }

            using (var bcmd = conn.CreateCommand())
            {
                bcmd.Transaction = tx;
                bcmd.CommandText = """
                    INSERT INTO battles(battle_id, mode, started_at_ms, ended_at_ms, winner_summary, settled)
                    VALUES($bid, $mode, $start, $end, $win, $settled)
                    ON CONFLICT(battle_id) DO UPDATE SET
                        ended_at_ms = excluded.ended_at_ms,
                        winner_summary = excluded.winner_summary,
                        settled = excluded.settled
                    """;
                bcmd.Parameters.AddWithValue("$bid", snapshot.BattleId);
                bcmd.Parameters.AddWithValue("$mode", snapshot.Mode.ToString());
                bcmd.Parameters.AddWithValue("$start", nowMs);
                bcmd.Parameters.AddWithValue("$end", snapshot.Settled ? nowMs : (object)DBNull.Value);
                bcmd.Parameters.AddWithValue("$win", (object?)snapshot.WinnerSummary ?? DBNull.Value);
                bcmd.Parameters.AddWithValue("$settled", snapshot.Settled ? 1 : 0);
                bcmd.ExecuteNonQuery();
            }

            foreach (var n in snapshot.Nations)
            {
                using var ncmd = conn.CreateCommand();
                ncmd.Transaction = tx;
                ncmd.CommandText = """
                    INSERT INTO nations(nation_id, name, historical_merit, historical_wins, historical_losses)
                    VALUES($id, $name, $merit, $wins, $losses)
                    ON CONFLICT(nation_id) DO UPDATE SET
                        name = excluded.name,
                        historical_merit = excluded.historical_merit,
                        historical_wins = excluded.historical_wins,
                        historical_losses = excluded.historical_losses
                    """;
                ncmd.Parameters.AddWithValue("$id", n.Id.ToString());
                ncmd.Parameters.AddWithValue("$name", n.Name);
                ncmd.Parameters.AddWithValue("$merit", n.HistoricalMerit);
                ncmd.Parameters.AddWithValue("$wins", n.HistoricalWins);
                ncmd.Parameters.AddWithValue("$losses", n.HistoricalLosses);
                ncmd.ExecuteNonQuery();
            }

            foreach (var sh in snapshot.Strongholds)
            {
                using var scmd = conn.CreateCommand();
                scmd.Transaction = tx;
                scmd.CommandText = """
                    INSERT INTO battle_points(battle_id, stronghold_id, name, current_hp, max_hp, status)
                    VALUES($bid, $sid, $name, $hp, $max, $st)
                    ON CONFLICT(battle_id, stronghold_id) DO UPDATE SET
                        current_hp = excluded.current_hp,
                        max_hp = excluded.max_hp,
                        status = excluded.status
                    """;
                scmd.Parameters.AddWithValue("$bid", snapshot.BattleId);
                scmd.Parameters.AddWithValue("$sid", sh.Id);
                scmd.Parameters.AddWithValue("$name", sh.Name);
                scmd.Parameters.AddWithValue("$hp", sh.CurrentHp);
                scmd.Parameters.AddWithValue("$max", sh.MaxHp);
                scmd.Parameters.AddWithValue("$st", sh.Status.ToString());
                scmd.ExecuteNonQuery();
            }

            foreach (var p in players)
            {
                using var pcmd = conn.CreateCommand();
                pcmd.Transaction = tx;
                pcmd.CommandText = """
                    INSERT INTO users(uid, sec_uid, nickname, avatar, nation_id, match_merit, season_merit, permanent_merit, rank_title, office_title, office_permanent, matches_played, wins, losses, is_blocked, registered_at_ms, last_active_at_ms)
                    VALUES($uid, $sec, $nick, $av, $nat, $mm, $sm, $pm, $rank, $off, $offp, $mp, $w, $l, $blk, $reg, $act)
                    ON CONFLICT(uid) DO UPDATE SET
                        sec_uid = excluded.sec_uid,
                        nickname = excluded.nickname,
                        avatar = excluded.avatar,
                        nation_id = excluded.nation_id,
                        match_merit = excluded.match_merit,
                        season_merit = excluded.season_merit,
                        permanent_merit = excluded.permanent_merit,
                        rank_title = excluded.rank_title,
                        office_title = excluded.office_title,
                        office_permanent = excluded.office_permanent,
                        matches_played = excluded.matches_played,
                        wins = excluded.wins,
                        losses = excluded.losses,
                        is_blocked = excluded.is_blocked,
                        last_active_at_ms = excluded.last_active_at_ms
                    """;
                pcmd.Parameters.AddWithValue("$uid", p.Uid);
                pcmd.Parameters.AddWithValue("$sec", DBNull.Value);
                pcmd.Parameters.AddWithValue("$nick", p.Nickname);
                pcmd.Parameters.AddWithValue("$av", DBNull.Value);
                pcmd.Parameters.AddWithValue("$nat", p.NationId.ToString());
                pcmd.Parameters.AddWithValue("$mm", p.MatchMerit);
                pcmd.Parameters.AddWithValue("$sm", p.SeasonMerit);
                pcmd.Parameters.AddWithValue("$pm", p.PermanentMerit);
                pcmd.Parameters.AddWithValue("$rank", p.RankTitle);
                pcmd.Parameters.AddWithValue("$off", (object?)p.OfficeTitle ?? DBNull.Value);
                pcmd.Parameters.AddWithValue("$offp", p.OfficePermanent ? 1 : 0);
                pcmd.Parameters.AddWithValue("$mp", p.MatchesPlayed);
                pcmd.Parameters.AddWithValue("$w", p.Wins);
                pcmd.Parameters.AddWithValue("$l", p.Losses);
                pcmd.Parameters.AddWithValue("$blk", p.IsBlocked ? 1 : 0);
                pcmd.Parameters.AddWithValue("$reg", p.RegisteredAtMs);
                pcmd.Parameters.AddWithValue("$act", p.LastActiveAtMs);
                pcmd.ExecuteNonQuery();

                foreach (var (nid, merit) in p.NationHistoricalMerit)
                {
                    using var nmcmd = conn.CreateCommand();
                    nmcmd.Transaction = tx;
                    nmcmd.CommandText = """
                        INSERT INTO user_nation_merits(uid, nation_id, merit)
                        VALUES($uid, $nid, $m)
                        ON CONFLICT(uid, nation_id) DO UPDATE SET merit = excluded.merit
                        """;
                    nmcmd.Parameters.AddWithValue("$uid", p.Uid);
                    nmcmd.Parameters.AddWithValue("$nid", nid.ToString());
                    nmcmd.Parameters.AddWithValue("$m", merit);
                    nmcmd.ExecuteNonQuery();
                }
            }

            foreach (var r in reports)
            {
                using var rcmd = conn.CreateCommand();
                rcmd.Transaction = tx;
                rcmd.CommandText = """
                    INSERT OR IGNORE INTO battle_reports(id, battle_id, timestamp_ms, event_type, nation_id, user_uid, nickname, value, message)
                    VALUES($id, $bid, $ts, $et, $nat, $uid, $nick, $val, $msg)
                    """;
                rcmd.Parameters.AddWithValue("$id", r.Id);
                rcmd.Parameters.AddWithValue("$bid", r.BattleId);
                rcmd.Parameters.AddWithValue("$ts", r.TimestampMs);
                rcmd.Parameters.AddWithValue("$et", r.EventType);
                rcmd.Parameters.AddWithValue("$nat", r.NationId?.ToString() ?? (object)DBNull.Value);
                rcmd.Parameters.AddWithValue("$uid", (object?)r.UserUid ?? DBNull.Value);
                rcmd.Parameters.AddWithValue("$nick", (object?)r.Nickname ?? DBNull.Value);
                rcmd.Parameters.AddWithValue("$val", r.Value);
                rcmd.Parameters.AddWithValue("$msg", r.Message);
                rcmd.ExecuteNonQuery();
            }

            tx.Commit();
            return true;
        }
    }
}
