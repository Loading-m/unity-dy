namespace Fenghuo.Shared.Models;

// A match owns a value copy, even when the dashboard changes the next match's
// configuration during preparation. Custom rehearsal clocks keep their own HP.
internal readonly record struct MatchPace(
    int Seconds, float TroopHealthScale, float MarshalHealthScale, float HorseHealthScale,
    int DurabilitySeconds)
{
    private const int Baseline = 1500;

    public static MatchPace For(int seconds) => seconds switch
    {
        600  => new(seconds, .86f, .80f, .875f, seconds),
        900  => new(seconds, .93f, .90f, .95f, seconds),
        2700 => new(seconds, 1.10f, 1.12f, 1.0833333f, seconds),
        5400 => new(seconds, 1.18f, 1.25f, 1.1666667f, seconds),
        _    => new(seconds, 1f, 1f, 1f, Baseline)
    };

    public int StartHp(int baseHp)
    {
        if (DurabilitySeconds == Baseline) return baseHp;
        // Keep the configured preset intact. Round once and never let a short
        // match turn a small positive objective into an already breached one.
        var hp = ((long)baseHp * DurabilitySeconds + Baseline / 2) / Baseline;
        return (int)Math.Clamp(hp, 1, int.MaxValue);
    }
}
