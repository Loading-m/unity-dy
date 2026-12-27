using System.Globalization;
using System.Text;
using Fenghuo.Shared.Models;
using Fenghuo.Shared.Protocol;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    // All reads/writes share _sync with the match. Keep cheers independent
    // of battle cues, objectives, votes, progression and player registration.
    private long _cheerSequence, _cheerLikes, _cheerComments, _cheerGifts;
    private readonly List<CheerReceipt> _cheers = new(16);

    private void ClearCheers()
    {
        _cheerSequence = _cheerLikes = _cheerComments = _cheerGifts = 0;
        _cheers.Clear();
    }

    private static bool Invisible(Rune c) =>
        Rune.IsWhiteSpace(c) || c == Rune.ReplacementChar ||
        c.Value is 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0 ||
        Rune.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format or
            UnicodeCategory.OtherNotAssigned or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;

    private static bool VisibleLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        bool visible = false;
        foreach (var c in value.EnumerateRunes())
        {
            if (Rune.IsControl(c) || c.Value is 0x2028 or 0x2029) return false;
            if (!Invisible(c)) visible = true;
        }
        return visible;
    }

    private static string CheerName(string? value)
    {
        var clean = new StringBuilder(16);
        foreach (var c in (value ?? "").EnumerateRunes())
        {
            if (Invisible(c) || c.Value is '<' or '>' or '&') continue;
            if (clean.Length + c.Utf16SequenceLength > 16) break;
            clean.Append(c.ToString());
        }
        return clean.Length > 0 ? clean.ToString() : "观众";
    }

    // Validate before a room is bound or a combo watermark is moved. The
    // original comment is used only for command parsing, never for a receipt.
    private static string? InvalidCheer(UnifiedEvent ev, string kind)
    {
        if (!VisibleLine(ev.EventId)) return "wrong_live_source";
        if (!VisibleLine(ev.User?.Id)) return "missing_user";
        return kind switch
        {
            "comment" when !VisibleLine(ev.Content) => "invalid_comment",
            "like" when ev.LikeCount <= 0 => "invalid_like",
            "gift" when ev.Gift is not { RepeatCount: > 0, DiamondValue: >= 0 } gift ||
                !VisibleLine(gift.GiftName) => "invalid_gift",
            _ => null
        };
    }

    private EventIngestionDecision RecordCheer(UnifiedEvent ev, string kind, int giftDelta,
        EventIngestionDecision result, string reason)
    {
        int units = kind switch { "gift" => giftDelta, "like" => ev.LikeCount, _ => 1 };
        if (units <= 0) return result;

        if (kind == "gift") _cheerGifts += units;
        else if (kind == "like") _cheerLikes += units;
        else _cheerComments += units;

        // Preserve the last eight of either class under a flood of the other.
        // Remaining slots are shared. Cumulative totals survive every eviction.
        if (_cheers.Count == 16)
        {
            int gifts = 0;
            foreach (var entry in _cheers) if (entry.Kind == "gift") gifts++;
            bool dropGift = gifts > 8 || gifts == 8 && kind == "gift";
            int oldest = 0;
            while ((_cheers[oldest].Kind == "gift") != dropGift) oldest++;
            _cheers.RemoveAt(oldest);
        }
        _cheers.Add(new(++_cheerSequence, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), kind,
            CheerName(ev.User?.Nickname), units, reason));
        return new()
        {
            Accepted = result.Accepted, Reason = result.Reason,
            EffectiveGiftDelta = result.EffectiveGiftDelta, CheerRecorded = true
        };
    }
}
