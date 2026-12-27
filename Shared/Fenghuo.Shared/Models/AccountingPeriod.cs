using System.Globalization;

namespace Fenghuo.Shared.Models;

/// The published deadline is the exclusive beginning of the next calendar
/// month in China. It is independent of local timezone and individual activity.
public readonly record struct AccountingPeriod(string Id, long EndsAtMs, string Label)
{
    public static AccountingPeriod At(DateTimeOffset utc)
    {
        var china = utc.ToOffset(TimeSpan.FromHours(8));
        var end = new DateTimeOffset(china.Year, china.Month, 1, 0, 0, 0, china.Offset).AddMonths(1);
        return new(china.ToString("yyyy-MM", CultureInfo.InvariantCulture), end.ToUnixTimeMilliseconds(),
            FormattableString.Invariant($"{china.Year}年{china.Month}月 · 有效至{china.Month}月{end.AddDays(-1).Day}日24时（北京时间）"));
    }
}

// The wire names for legacy totals survive solely for client compatibility.
// Both refer to this same month and must not extend a participant's lifetime.
public abstract class AccountingSnapshot
{
    public string PeriodId { get; set; } = "";
    public long PeriodEndsAtMs { get; set; }
    public string PeriodLabel { get; set; } = "";
    public string DataScope { get; set; } = "drill";
    public string DataPartition { get; set; } = "drill";
    public bool PeriodTransition { get; set; }
}
