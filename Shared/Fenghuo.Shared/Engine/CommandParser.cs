using System.Text.RegularExpressions;
using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public enum ParsedCommandType
{
    None,
    JoinNation,
    MoveLane,
    SetStance,
    DiplomacyVote
}

public sealed class ParsedCommand
{
    public ParsedCommandType Type { get; init; } = ParsedCommandType.None;
    public NationId? TargetNation { get; init; }
    public int? TargetLane { get; init; }
    public string? Stance { get; init; }
    public string RawText { get; init; } = string.Empty;
}

public static partial class CommandParser
{
    [GeneratedRegex(@"^令\s*([123])$", RegexOptions.Compiled)]
    private static partial Regex LaneRegex();

    [GeneratedRegex(@"^盟\s*([齐楚燕赵])国?$", RegexOptions.Compiled)]
    private static partial Regex AllyRegex();

    [GeneratedRegex(@"^(?:加入)?\s*([齐楚燕赵])国?$", RegexOptions.Compiled)]
    private static partial Regex JoinRegex();

    public static ParsedCommand Parse(string? rawContent)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
        {
            return new ParsedCommand { Type = ParsedCommandType.None };
        }

        var text = rawContent.Trim();

        var allyMatch = AllyRegex().Match(text);
        if (allyMatch.Success && TryParseNationChar(allyMatch.Groups[1].Value, out var allyNation))
        {
            return new ParsedCommand
            {
                Type = ParsedCommandType.DiplomacyVote,
                TargetNation = allyNation,
                RawText = text
            };
        }

        var laneMatch = LaneRegex().Match(text);
        if (laneMatch.Success && int.TryParse(laneMatch.Groups[1].Value, out var lane))
        {
            return new ParsedCommand
            {
                Type = ParsedCommandType.MoveLane,
                TargetLane = lane,
                RawText = text
            };
        }

        var joinMatch = JoinRegex().Match(text);
        if (joinMatch.Success && TryParseNationChar(joinMatch.Groups[1].Value, out var joinNation))
        {
            return new ParsedCommand
            {
                Type = ParsedCommandType.JoinNation,
                TargetNation = joinNation,
                RawText = text
            };
        }

        if (text is "冲锋" or "进攻" or "强攻" or "集火")
        {
            return new ParsedCommand
            {
                Type = ParsedCommandType.SetStance,
                Stance = "Attack",
                RawText = text
            };
        }

        if (text is "防守" or "守城" or "回防" or "布阵")
        {
            return new ParsedCommand
            {
                Type = ParsedCommandType.SetStance,
                Stance = "Defend",
                RawText = text
            };
        }

        return new ParsedCommand { Type = ParsedCommandType.None, RawText = text };
    }

    public static bool TryParseNationChar(string s, out NationId nation)
    {
        switch (s)
        {
            case "齐":
                nation = NationId.Qi;
                return true;
            case "楚":
                nation = NationId.Chu;
                return true;
            case "燕":
                nation = NationId.Yan;
                return true;
            case "赵":
                nation = NationId.Zhao;
                return true;
            default:
                nation = default;
                return false;
        }
    }

    public static string NationDisplayName(NationId nation) => nation switch
    {
        NationId.Qi => "齐国",
        NationId.Chu => "楚国",
        NationId.Yan => "燕国",
        NationId.Zhao => "赵国",
        _ => nation.ToString()
    };
}
