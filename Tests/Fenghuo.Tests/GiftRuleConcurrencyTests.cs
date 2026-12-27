using System.Text.Json;
using Fenghuo.Server.Hubs;
using Fenghuo.Server.Services;
using Fenghuo.Server.Storage;
using Fenghuo.Shared.Engine;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Exercise the two-desk check without starting any background worker or HTTP listener.
[TestFixture]
public sealed class GiftRuleConcurrencyTests
{
    private DirectoryInfo dir = null!;
    private BattleRuntimeService desk = null!;
    private BattleRuntimeService Open() => new(new FenghuoRepository(dir.FullName),
        new BattleWebSocketHub(), NullLogger<BattleRuntimeService>.Instance);

    [SetUp]
    public void Prepare()
    {
        dir = Directory.CreateTempSubdirectory("fh-rule-edit-");
        desk = Open();
    }

    [TearDown]
    public void Close()
    {
        desk.Dispose();
        dir.Delete(recursive:true);
    }

    [Test]
    public async Task TwoEditorsOfOneRevisionCanCommitOnlyOneDraft()
    {
        var a = desk.ReadGiftRules();
        var b = desk.ReadGiftRules();
        Assert.That(a.Revision, Is.EqualTo(b.Revision));
        a.Rules[0].GiftName = "甲的规则";
        b.Rules.Single(r => r.Id == NationBuffRules.SpeedId).Enabled = false;
        Assert.That(b.Rules[0].GiftName, Is.Not.EqualTo(a.Rules[0].GiftName));
        Assert.That(desk.Engine.Config.AttackSpeedEnabled, Is.True);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saves = new[] { a, b }.Select(async draft =>
        {
            await gate.Task;
            return desk.SaveGiftRules(draft.Rules, draft.Revision);
        }).ToArray();
        gate.SetResult();
        var replies = await Task.WhenAll(saves);
        Assert.That(replies.Count(x => x.Changed && x.Error == null), Is.EqualTo(1));
        Assert.That(replies.Count(x => !x.Changed && x.Error == BattleRuntimeService.GiftRulesChanged), Is.EqualTo(1));
        var winner = replies[0].Changed ? a : b;
        var final = desk.ReadGiftRules();
        Assert.That(final.Revision, Is.Not.EqualTo(a.Revision));
        Assert.That(JsonSerializer.Serialize(final.Rules), Is.EqualTo(JsonSerializer.Serialize(winner.Rules)));
        Assert.That(JsonSerializer.Serialize(desk.Repository.LoadGiftRules()), Is.EqualTo(JsonSerializer.Serialize(winner.Rules)));
        Assert.That(desk.Engine.Config.AttackSpeedEnabled, Is.EqualTo(replies[0].Changed));
        // The losing editor can explicitly reload and merge another change.
        final.Rules[1].GiftName = "再次编辑";
        Assert.That(desk.SaveGiftRules(final.Rules, final.Revision), Is.EqualTo(((string?)null, true)));
    }

    [Test]
    public void InvalidAndUnchangedSavesKeepRevisionButAnOldDeskWriteInvalidatesIt()
    {
        var original = desk.ReadGiftRules();
        Assert.That(desk.SaveGiftRules(original.Rules, original.Revision), Is.EqualTo(((string?)null,false)));
        var invalid = desk.ReadGiftRules();
        invalid.Rules[0].GiftName = invalid.Rules[1].GiftName;
        Assert.That(desk.SaveGiftRules(invalid.Rules, invalid.Revision).Error, Is.Not.Null);
        Assert.That(desk.ReadGiftRules().Revision, Is.EqualTo(original.Revision));
        var oldDesk = desk.ReadGiftRules().Rules.Take(8).ToList();
        oldDesk[1].Enabled = false;
        Assert.That(desk.SaveGiftRules(oldDesk), Is.EqualTo(((string?)null,true)));
        Assert.That(desk.SaveGiftRules(original.Rules, original.Revision).Error,
            Is.EqualTo(BattleRuntimeService.GiftRulesChanged));
        var final = desk.ReadGiftRules();
        Assert.That(final.Rules[1].Enabled, Is.False);
        Assert.That(final.Rules.Count, Is.EqualTo(11));
        Assert.That(final.Rules.Count(NationBuffRules.IsReserved), Is.EqualTo(3));
    }

    [Test]
    public void RestoreAndRestartInvalidatePendingSavesEvenWithIdenticalContent()
    {
        var first = desk.ReadGiftRules();
        var backup = desk.Repository.CreateBackup("idle");
        var result = desk.RestoreWhenIdle(backup, desk.Engine.BattleId);
        Assert.That(result.Ok, Is.True, result.Message);
        first.Rules[0].Enabled = false;
        Assert.That(desk.SaveGiftRules(first.Rules, first.Revision).Error, Is.EqualTo(BattleRuntimeService.GiftRulesChanged));
        var next = desk.ReadGiftRules();
        using var reopened = Open();
        Assert.That(reopened.SaveGiftRules(first.Rules, next.Revision).Error, Is.EqualTo(BattleRuntimeService.GiftRulesChanged));
        Assert.That(reopened.Repository.LoadGiftRules()[0].Enabled, Is.True);
    }
}
