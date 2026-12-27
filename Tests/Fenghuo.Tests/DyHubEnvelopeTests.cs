using Fenghuo.Server.DanmakuProviders;
using NUnit.Framework;

namespace Fenghuo.Tests;

// Envelope metadata only. No viewer payloads, transports, runtime or battle engine.
[TestFixture]
public sealed class DyHubEnvelopeTests
{
    [TestCase("42", "42")]
    [TestCase("9007199254740991", "9007199254740991")]
    [TestCase("\"7681626144000791846\"", "7681626144000791846")]
    [TestCase("\"a-002\"", "a-002")]
    public void NativeIdIsStableAcrossReads(string id, string expected)
    {
        var json = $$"""{"type":"chat","roomId":17,"id":{{id}}}""";
        var first = DyHubProvider.TranslateDyHubJson(json, "17", 1);
        var next = DyHubProvider.TranslateDyHubJson(json, "17", 2);
        Assert.That(first?.EventId, Is.EqualTo(expected));
        Assert.That(next?.EventId, Is.EqualTo(expected));
        Assert.That(first?.RoomId, Is.EqualTo("17"));
    }

    [TestCase("1.5")]
    [TestCase("-1")]
    [TestCase("9007199254740992")]
    [TestCase("true")]
    public void InvalidNativeIdCannotBecomeANewEvent(string id)
    {
        var json = $$"""{"type":"like","roomId":"17","id":{{id}}}""";
        Assert.That(DyHubProvider.TranslateDyHubJson(json, "17", 1), Is.Null);
    }

    [TestCase("""{"type":"chat"}""")]
    [TestCase("""{"type":"like","roomId":18}""")]
    [TestCase("""{"type":"member"}""")]
    [TestCase("""{"type":"follow","roomId":"18"}""")]
    [TestCase("""{"schemaVersion":"1.0","type":"comment"}""")]
    [TestCase("""{"schemaVersion":"1.0","type":"like","roomId":"18"}""")]
    public void SelectedRoomRequiresMatchingProvenance(string json)
    {
        Assert.That(DyHubProvider.TranslateDyHubJson(json, "17", 1), Is.Null);
    }

    [Test]
    public void ExplicitRoomAndLocalAliasRemainSupported()
    {
        const string labelled = """{"schemaVersion":"1.0","type":"comment","roomId":"17","eventId":"v1"}""";
        Assert.That(DyHubProvider.TranslateDyHubJson(labelled, "17", 1)?.EventId, Is.EqualTo("v1"));
        Assert.That(DyHubProvider.TranslateDyHubJson("""{"type":"chat"}""", "local_room", 1)?.RoomId,
            Is.EqualTo("local_room"));
    }
}
