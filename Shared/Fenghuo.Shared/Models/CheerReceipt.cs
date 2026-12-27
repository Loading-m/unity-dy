namespace Fenghuo.Shared.Models;

// One bounded, display-only summary per positive delta. No UID, raw comment,
// spend, military title, gift price or transaction identifier is sent here.
public sealed record CheerReceipt(
    long Sequence, long TimestampMs, string Kind, string Nickname, int Units, string Reason);
