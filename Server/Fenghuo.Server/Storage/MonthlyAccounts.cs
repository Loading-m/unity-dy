using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using Fenghuo.Server.Services;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Microsoft.Data.Sqlite;

namespace Fenghuo.Server.Storage;

public sealed partial class FenghuoRepository
{
    private readonly string _dataDir, _settingsFile;
    private string _dbPath = "", _scope = "drill";
    private string _owner = "";
    private string _partition = "drill";
    // The label is only a local routing key. It rotates every month and
    // avoids exposing the actual room number in filenames or backup lists.
    private string Partition(AccountingPeriod period, string scope, string? room)
    {
        if (scope == "drill") return scope;
        if (string.IsNullOrWhiteSpace(room)) throw new InvalidOperationException("没有直播间编号。");
        var bytes = Encoding.UTF8.GetBytes(_owner+"|"+period.Id+"|"+room);
        return "live-"+Convert.ToHexString(SHA256.HashData(bytes).AsSpan(0,12));
    }

    private AccountingPeriod _period;
    private bool _switching;
    public TimeProvider Clock { get; }
    public AccountingPeriod Period { get { lock (_dbLock) return _period; } }
    public string DataScope { get { lock (_dbLock) return _scope; } }
    private bool Current => _period.Id == AccountingPeriod.At(Clock.GetUtcNow()).Id;

    // Only desk preferences cross a month or a source boundary. Use typed
    // serialization so legacy rows cannot smuggle profiles or reports forward.
    private sealed record Preferences(string Owner, string LastPeriod, GameConfig Config, List<GiftRule> Rules);
    private static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource=path, Mode=mode, Cache=SqliteCacheMode.Private, Pooling=false
        }.ToString());
        c.Open();
        return c;
    }

    private static bool RegularFile(string file) => File.Exists(file) && new FileInfo(file).LinkTarget == null;

    private Preferences? ReadPreferences()
    {
        if (!File.Exists(_settingsFile)) return null;
        var saved = JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(_settingsFile));
        if (saved == null || saved.Config == null || saved.Rules == null ||
            !Guid.TryParseExact(saved.Owner,"N",out _))
            throw new InvalidDataException("偏好记录无法识别，已停止载入。");
        return saved;
    }

    private void PublishPreferences()
    {
        if (_switching) return;
        var tmp = _settingsFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        var state = new Preferences(_owner, _period.Id, LoadConfig(), LoadGiftRules());
        try
        {
            File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(state));
            File.Move(tmp,_settingsFile,true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    // Ignore obsolete effect names and all numeric gift tuning. In particular,
    // a retired custom unit enum must not prevent first launch of a new desk.
    private sealed record LegacyBinding(string? Id,string? GiftName,bool Enabled=true,JsonElement UnitType=default);

    private Preferences? ReadLegacyPreferences()
    {
        var src = Path.Combine(_dataDir,"fenghuo.db");
        if (!RegularFile(src)) return null;
        // Never attach the old schema, set pragmas on it or import its users.
        using var old = Connect(src,SqliteOpenMode.ReadOnly);
        using var c = old.CreateCommand();
        bool Has(string table)
        {
            c.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$name";
            c.Parameters.Clear();
            c.Parameters.AddWithValue("$name",table);
            return (long)c.ExecuteScalar()! != 0;
        }
        var cfg = new GameConfig();
        var rules = new List<GiftRule>();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive=true };
        if (Has("configs"))
        {
            c.Parameters.Clear();
            c.CommandText="SELECT value_json FROM configs WHERE key='game_config'";
            if (c.ExecuteScalar() is string json)
            {
                using var saved = JsonDocument.Parse(json);
                var root = saved.RootElement;
                cfg = root.Deserialize<GameConfig>(options) ?? new GameConfig();
                // The old quick and long presets had no troop multiplier.
                // Infer only when all four original values were actually saved.
                if (root.ValueKind == JsonValueKind.Object)
                {
                    var keys=root.EnumerateObject().Select(p=>p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (!keys.Contains(nameof(GameConfig.DefenderTroopMultiplier)) &&
                        keys.IsSupersetOf([nameof(GameConfig.QinglanduHp),nameof(GameConfig.YunjinguanHp),
                            nameof(GameConfig.SanyintaiEachHp),nameof(GameConfig.WangqitaiHp)]))
                        cfg.DefenderTroopMultiplier = (cfg.QinglanduHp,cfg.YunjinguanHp,
                            cfg.SanyintaiEachHp,cfg.WangqitaiHp) switch {
                                (500,500,400,1500)=>1.10, (3000,3000,2400,9000)=>1.50,
                                _=>cfg.DefenderTroopMultiplier
                            };
                }
            }
        }
        if (Has("gift_rules"))
        {
            c.Parameters.Clear();
            c.CommandText="SELECT id,json_data FROM gift_rules ORDER BY rowid";
            using var rows = c.ExecuteReader();
            var defaults=BattleEngine.DefaultGiftRules();
            while (rows.Read())
            {
                if (rows.IsDBNull(0) || rows.IsDBNull(1)) continue;
                var id=rows.GetString(0);
                var binding=JsonSerializer.Deserialize<LegacyBinding>(rows.GetString(1),options);
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(binding?.GiftName) ||
                    (binding.Id!=null && binding.Id!=id)) continue;
                var template=defaults.Find(r=>r.Id==id);
                var unit=template?.UnitType ?? UnitType.Infantry;
                bool valid = template==null || !NationBuffRules.IsReserved(template) ||
                    Enum.TryParse<UnitType>(binding.UnitType.ToString(),true,out var stored) && stored==unit;
                rules.Add(new GiftRule{ Id=id,GiftName=binding.GiftName.Trim(),Enabled=valid && binding.Enabled,UnitType=unit });
            }
            if (rules.Count>0) rules=UpgradeLegacyBindings(rules,defaults,cfg);
        }
        return new(_owner,_period.Id,DeskPresets.ActiveConfig(cfg),rules);
    }

    private static List<GiftRule> UpgradeLegacyBindings(List<GiftRule> saved,List<GiftRule> defaults,GameConfig cfg)
    {
        static bool Claims(GiftRule rule,string name) =>
            string.Equals(rule.GiftName.Normalize(),name.Normalize(),StringComparison.OrdinalIgnoreCase) ||
            string.Equals(GiftRuleNames.PreviousName(rule),name,StringComparison.OrdinalIgnoreCase) ||
            rule.Id=="g_parachute" && name=="墨镜" &&
                string.Equals(rule.GiftName,GiftRuleNames.Sunglasses,StringComparison.OrdinalIgnoreCase);

        // The old editor saved a full catalog and assigned g_<timestamp> to
        // additions. Absence from a real catalog meant deletion. Empty stores
        // and stray retired records do not establish that editing history.
        var original=defaults.Where(r=>r.Id is "g_heart" or "g_beer" or "g_lollipop" or "g_slap" or
            "g_parachute" or "g_sportscar" or "g_order" or "g_guard").ToList();
        if (saved.Any(r=>original.Exists(t=>t.Id==r.Id) ||
            r.Id.Length==15 && r.Id.StartsWith("g_",StringComparison.Ordinal) && r.Id[2..].All(char.IsAsciiDigit)))
        {
            foreach (var missing in original.Where(t=>!saved.Exists(r=>r.Id==t.Id)))
            {
                missing.Enabled=false;
                // A retained binding may own the removed rule's name or alias.
                if (saved.Exists(r=>Claims(missing,r.GiftName)))
                {
                    string label=missing.GiftName+"（待改名）";
                    missing.GiftName=label;
                    for (int n=2;saved.Exists(r=>Claims(missing,r.GiftName));n++) missing.GiftName=label+n;
                }
                saved.Add(missing);
            }
        }
        // Keep custom labels in the conflict check, never in the active set.
        NationBuffRules.UpgradeSaved(saved,cfg);
        var active=DeskPresets.ActiveRules(saved);
        foreach (var rule in active)
            if (saved.Exists(other=>other.Id!=rule.Id && Claims(rule,other.GiftName))) rule.Enabled=false;
        return active;
    }

    private bool Matches(SqliteConnection c, string period, string scope)
    {
        using var q = c.CreateCommand();
        q.CommandText="SELECT owner,period_id,source FROM monthly_account WHERE id=1";
        using var rows = q.ExecuteReader();
        return rows.Read() && rows.GetString(0)==_owner && rows.GetString(1)==period && rows.GetString(2)==scope;
    }

    private bool MatchesFile(string file, string period, string scope)
    {
        if (!RegularFile(file)) return false;
        try
        {
            using var c=Connect(file,SqliteOpenMode.ReadOnly);
            return Matches(c,period,scope);
        }
        catch (SqliteException) { return false; }
    }

    private void StampNewDatabase()
    {
        using var c=OpenConnection();
        using var q=c.CreateCommand();
        q.CommandText="""
            CREATE TABLE monthly_account(
                id INTEGER PRIMARY KEY CHECK(id=1), owner TEXT NOT NULL, period_id TEXT NOT NULL, source TEXT NOT NULL
            );
            INSERT INTO monthly_account VALUES(1,$owner,$period,$source);
            """;
        q.Parameters.AddWithValue("$owner",_owner);
        q.Parameters.AddWithValue("$period",_period.Id);
        q.Parameters.AddWithValue("$source",_partition);
        q.ExecuteNonQuery();
    }

    // Expire only files provisioned here, identified by the private store
    // identity, the internal month/scope and the machine-produced filename.
    // Untagged databases and legacy backups belong to the operator.
    private void RetirePriorMonths()
    {
        foreach (var directory in new[]{_dataDir,_backupDir})
        foreach (var file in Directory.EnumerateFiles(directory,"fenghuo-*.db"))
        {
            string stem=Path.GetFileName(file);
            var m=System.Text.RegularExpressions.Regex.Match(stem,
                @"^fenghuo-(\d{4}-\d{2})-(drill|live-[0-9A-F]{24})(?:-[a-zA-Z0-9_-]+)?\.db$");
            if (!m.Success || string.CompareOrdinal(m.Groups[1].Value,_period.Id)>=0 ||
                !MatchesFile(file,m.Groups[1].Value,m.Groups[2].Value)) continue;
            foreach (string suffix in new[]{"-wal","-shm","-journal",""})
                if (RegularFile(file+suffix)) File.Delete(file+suffix);
        }
    }

    private void OpenAccounts(AccountingPeriod next, string scope, string? room = null)
    {
        if (scope is not ("live" or "drill") || next != AccountingPeriod.At(Clock.GetUtcNow()))
            throw new InvalidOperationException("不能启用过期或未知来源的记录。");

        var saved = ReadPreferences();
        if (saved != null && string.CompareOrdinal(next.Id,saved.LastPeriod)<0)
            throw new InvalidOperationException("本机日期早于已启用的月份，请先核对系统时间。");

        _owner=saved?.Owner ?? Guid.NewGuid().ToString("N");
        string partition=Partition(next,scope,room);
        if (_period==next && _partition==partition) return;
        string target=Path.Combine(_dataDir,$"fenghuo-{next.Id}-{partition}.db");
        bool exists=File.Exists(target);
        if (exists && !MatchesFile(target,next.Id,partition))
            throw new InvalidDataException("月度记录的来源或有效期不符，原件已保留。");

        var previous=(_dbPath,_period,_scope,_partition);
        try
        {
            (_dbPath,_period,_scope,_partition)=(target,next,scope,partition);
            _switching=true;
            if (saved==null && !exists) saved=ReadLegacyPreferences();
            InitializeSchema();
            if (!exists) StampNewDatabase();
            // A local legacy desk may have saved newer preferences into this
            // very database. Keep them on an ordinary reopen unless another
            // source wrote a newer revision to the shared preferences file.
            if (saved!=null && (!exists || saved.LastPeriod!=next.Id || previous._dbPath.Length>0 ||
                File.GetLastWriteTimeUtc(_settingsFile)>File.GetLastWriteTimeUtc(target)))
            {
                saved.Config.SeasonName=next.Id;
                SaveConfig(saved.Config);
                SaveGiftRules(saved.Rules);
            }
            _switching=false;
            PublishPreferences();
            RetirePriorMonths();
        }
        catch
        {
            (_dbPath,_period,_scope,_partition)=previous;
            throw;
        }
        finally { _switching=false; }
    }

    public BattleEngine.AccountingRoster ChangeAccounts(AccountingPeriod period,string scope,string? room)
    {
        lock (_dbLock)
        {
            OpenAccounts(period,scope,room);
            return new(LoadAllPlayers(),LoadAllNations(),LoadRecentProcessedEventIds(),LoadGiftComboStates(),_partition);
        }
    }

    public string CreateBackup(string tag = "manual")
    {
        lock (_dbLock)
        {
            if (!Current) throw new InvalidOperationException("月度已切换，请刷新后再备份。");
            if (!System.Text.RegularExpressions.Regex.IsMatch(tag,@"\A[a-zA-Z0-9_-]{1,96}\z"))
                throw new ArgumentException("不支持的备份标签。",nameof(tag));
            string name=$"fenghuo-{_period.Id}-{_partition}-{tag}-{Clock.GetUtcNow():yyyyMMdd_HHmmss}-{Guid.NewGuid():N}.db";
            string path=Path.Combine(_backupDir,name);
            using var source=OpenConnection();
            using var dest=Connect(path,SqliteOpenMode.ReadWriteCreate);
            source.BackupDatabase(dest);
            return name;
        }
    }

    private bool EligibleBackup(string name) =>
        Current && !string.IsNullOrWhiteSpace(name) && Path.GetFileName(name)==name &&
        name.StartsWith($"fenghuo-{_period.Id}-{_partition}-",StringComparison.Ordinal) && name.EndsWith(".db",StringComparison.Ordinal) &&
        MatchesFile(Path.Combine(_backupDir,name),_period.Id,_partition);

    public List<string> ListBackups()
    {
        lock (_dbLock)
            return Directory.EnumerateFiles(_backupDir,"*.db").Select(Path.GetFileName)
                .OfType<string>().Where(EligibleBackup).OrderByDescending(name=>name).ToList();
    }

    public bool RestoreBackup(string fileName)
    {
        lock (_dbLock)
        {
            if (!EligibleBackup(fileName)) return false;
            using (var src=Connect(Path.Combine(_backupDir,fileName),SqliteOpenMode.ReadOnly))
            using (var dest=OpenConnection())
            {
                if (!Current || !Matches(src,_period.Id,_partition)) return false;
                src.BackupDatabase(dest);
            }
            PublishPreferences();
            return true;
        }
    }
}
