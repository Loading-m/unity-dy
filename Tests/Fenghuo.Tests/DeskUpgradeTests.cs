using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Fenghuo.Shared.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// A legacy 8-row catalog written directly in the old storage format.
// Never connect or start a hosted service. No real input files or events.
[TestFixture]
public sealed class DeskUpgradeTests
{
    [TestCase("custom")]
    [TestCase("disabled")]
    [TestCase("conflict-on")]
    [TestCase("conflict-off")]
    [TestCase("old-switches")]
    public void UpgradePreservesExistingEightAndReopensIdempotently(string mode)
    {
        var tmp = Directory.CreateTempSubdirectory("desk-qa-");
        try
        {
            var repo = new FenghuoRepository(tmp.FullName);
            Assert.That(Path.GetDirectoryName(repo.DbPath), Is.EqualTo(tmp.FullName));
            Assert.That(repo.LoadGiftRules(), Is.Empty);
            bool clash = mode is "conflict-on" or "conflict-off";
            bool off = mode is "disabled" or "conflict-off";
            var oldConfig = mode == "old-switches"
                ? """{"MatchDurationSeconds":900,"PrepDurationSeconds":75,"AttackSpeedEnabled":false,"HeavyStrikeEnabled":false,"AttackSpeedBonus":0.04,"HeavyStrikeSeconds":3}"""
                : """{"MatchDurationSeconds":900,"PrepDurationSeconds":75}""";
            string[] rows = [
                """{"Id":"g_heart","GiftName":"自定步兵","UnitType":"Infantry","InfantryPerGift":5,"MeritValue":44,"CooldownSeconds":7,"TriggerBroadcast":false}""",
                """{"Id":"g_beer","GiftName":"大啤酒","UnitType":"Infantry","DamageValue":27,"MaxHpPercentCap":0.13,"Enabled":false}""",
                """{"Id":"g_lollipop","GiftName":"自定冷箭","Tier":"Medium","UnitType":"Archer","GateDefense":"Timber","GateAttack":"Volley"}""",
                """{"Id":"g_slap","GiftName":"加油鸭","Tier":"Medium","UnitType":"Archer","GateDefense":"Standard","GateAttack":"Standard"}""",
                """{"Id":"g_parachute","GiftName":"Thuglife","Tier":"Large","UnitType":"Cavalry","DamageValue":314,"TriggerBroadcast":false}""",
                """{"Id":"g_sportscar","GiftName":"跑车","Tier":"Ultimate","UnitType":"General","CooldownSeconds":13,"DamageValue":456}""",
                """{"Id":"g_order","GiftName":"自定主将","Tier":"Ultimate","UnitType":"General","DamageValue":123,"MeritValue":321}""",
                """{"Id":"g_guard","GiftName":"自定护阵","UnitType":"ShieldGuard","Tier":"Guard","ShieldOrHealValue":226,"Enabled":false}"""
            ];
            if (clash)
            {
                rows[0] = rows[0].Replace("自定步兵", "玫瑰");
                if (off) rows[0] = rows[0].Replace("\"MeritValue\"", "\"Enabled\":false,\"MeritValue\"");
                rows[7] = rows[7].Replace("自定护阵", "比心");
            }
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource=repo.DbPath, Mode=SqliteOpenMode.ReadWrite, Pooling=false }.ToString()))
            {
                connection.Open();
                using var transaction = connection.BeginTransaction();
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "INSERT OR REPLACE INTO configs(key,value_json) VALUES('game_config',$data)";
                command.Parameters.AddWithValue("$data", oldConfig);
                command.ExecuteNonQuery();
                foreach (string json in rows)
                {
                    command.CommandText = "INSERT INTO gift_rules(id,json_data) VALUES($id,$data)";
                    command.Parameters.Clear();
                    command.Parameters.AddWithValue("$id", JsonSerializer.Deserialize<GiftRule>(json)!.Id);
                    command.Parameters.AddWithValue("$data", json);
                    command.ExecuteNonQuery();
                }
                transaction.Commit();
            }
            var originals = repo.LoadGiftRules();
            Assert.That(originals.Count, Is.EqualTo(8));
            string baseline = JsonSerializer.Serialize(originals);
            BattleRuntimeService Open() => new(new FenghuoRepository(tmp.FullName),
                new BattleWebSocketHub(), NullLogger<BattleRuntimeService>.Instance);
            void Verify(List<GiftRule> rules)
            {
                Assert.That(rules.Count, Is.EqualTo(11));
                Assert.That(JsonSerializer.Serialize(rules.Take(8)), Is.EqualTo(baseline));
                Assert.That(rules.Select(r => r.Id).Distinct().Count(), Is.EqualTo(11));
                Assert.That(rules.Select(r => r.GiftName).Distinct().Count(), Is.EqualTo(11));
                Assert.That(rules[8].UnitType, Is.EqualTo(UnitType.AttackSpeed));
                Assert.That(rules[9].UnitType, Is.EqualTo(UnitType.HeavyStrike));
                foreach (var rule in rules.Skip(8))
                {
                    Assert.That((rule.MeritValue,rule.CooldownSeconds), Is.EqualTo(rule.UnitType == UnitType.MarshalSkill ? (400,0) : (5,5)));
                    Assert.That((rule.DamageValue,rule.ShieldOrHealValue,rule.MaxHpPercentCap), Is.EqualTo((0,0,0d)));
                    Assert.That((rule.GateDefense,rule.GateAttack), Is.EqualTo(("Standard","Standard")));
                }
            }
            using (var runtime = Open())
            {
                var active = runtime.Engine.GiftRules;
                Verify(active);
                Verify(repo.LoadGiftRules());
                var config=runtime.Engine.Config;
                Assert.That((config.MatchDurationSeconds,config.PrepDurationSeconds),Is.EqualTo((900,75)));
                bool initial = !clash && mode!="old-switches";
                Assert.That((config.AttackSpeedEnabled,config.HeavyStrikeEnabled), Is.EqualTo((initial,initial)));
                Assert.That((active[8].Enabled, active[9].Enabled), Is.EqualTo((initial,initial)));
                Assert.That((config.AttackSpeedBonus,config.HeavyStrikeSeconds), Is.EqualTo(mode == "old-switches" ? (.04,3) : (.12,8)));
                if (clash)
                {
                    Assert.That(GiftRuleNames.Find(active,"玫瑰")!.Id, Is.EqualTo("g_heart"));
                    Assert.That(GiftRuleNames.Find(active,"比心")!.Id, Is.EqualTo("g_guard"));
                    Assert.That(active[8].GiftName, Is.EqualTo("玫瑰（待改名）"));
                    Assert.That(active[9].GiftName, Is.EqualTo("比心（待改名）"));
                    var invalid = repo.LoadGiftRules();
                    invalid[8].Enabled = true;
                    Assert.That(runtime.SaveGiftRules(invalid).Error, Is.Not.Null);
                    invalid[8].GiftName = "玫瑰";
                    Assert.That(runtime.SaveGiftRules(invalid).Error, Is.Not.Null);
                    Assert.That(JsonSerializer.Serialize(repo.LoadGiftRules()), Is.EqualTo(JsonSerializer.Serialize(active)));
                }
                var draft = repo.LoadGiftRules();
                draft[8].GiftName = "自定加速";
                draft[9].GiftName = "自定强击";
                draft[8].Enabled = !off;
                draft[9].Enabled = false;
                Assert.That(runtime.SaveGiftRules(draft).Error, Is.Null);
                Assert.That(runtime.SaveGiftRules(repo.LoadGiftRules().Take(8).ToList()).Error, Is.Null);
            }
            var saved = JsonSerializer.Serialize(repo.LoadGiftRules());
            for (int pass=0; pass<2; pass++)
            {
                using var again = Open();
                Verify(again.Engine.GiftRules);
                Assert.That(JsonSerializer.Serialize(again.Engine.GiftRules), Is.EqualTo(saved));
                Assert.That((again.Engine.Config.AttackSpeedEnabled,again.Engine.Config.HeavyStrikeEnabled), Is.EqualTo((!off,false)));
                Assert.That(again.Engine.GiftRules[8].GiftName, Is.EqualTo("自定加速"));
                Assert.That(again.Engine.GiftRules[9].GiftName, Is.EqualTo("自定强击"));
            }
        }
        finally { tmp.Delete(recursive:true); }
    }
}
