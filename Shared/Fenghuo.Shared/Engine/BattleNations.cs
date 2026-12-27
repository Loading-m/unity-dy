using Fenghuo.Shared.Models;

namespace Fenghuo.Shared.Engine;

public sealed partial class BattleEngine
{
    public void UpdateNationNames(Dictionary<NationId, string> names) =>
        TrySetNationSides(null, names, out _, out _);

    public void SetNationSides(Dictionary<NationId, FactionSide> sides) =>
        TrySetNationSides(sides, null, out _, out _);

    // Validate the merged four-country roster before changing any name or side.
    // A theme-only update can re-submit the unchanged current sides mid-match.
    public bool TrySetNationSides(IReadOnlyDictionary<NationId, FactionSide>? sides,
        IReadOnlyDictionary<NationId, string>? names, out OrderReceipt? receipt, out string? error,
        string? expectedBattleId = null)
    {
        lock (_sync)
        {
            receipt = null;
            error = null;
            if (expectedBattleId != null && expectedBattleId != BattleId)
            { error = "battle_changed"; return false; }

            var next = _nations.ToDictionary(pair => pair.Key, pair => (pair.Value.Name, pair.Value.Side));
            if (names != null)
                foreach (var (id, name) in names)
                {
                    if (!next.TryGetValue(id, out var current)) { error = "invalid_nation"; return false; }
                    if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl))
                    { error = "invalid_nation_name"; return false; }
                    next[id] = (name.Trim(), current.Side);
                }
            if (sides != null)
                foreach (var (id, side) in sides)
                {
                    if (!next.TryGetValue(id, out var current)) { error = "invalid_nation"; return false; }
                    next[id] = (current.Name, side);
                }

            bool changedSides = _nations.Values.Any(n => n.Side != next[n.Id].Side);
            bool changedNames = _nations.Values.Any(n => n.Name != next[n.Id].Name);
            // The result sentence already names its winners. Keep the board,
            // standards and final report on those same labels until a new match.
            if (Settled && changedNames)
            { error = "match_settled"; return false; }
            if (changedSides)
            {
                if (!IsSiege(Mode))
                { error = "sides_mode_unsupported"; return false; }
                if (Phase != BattlePhase.Preparing || Settled)
                { error = "sides_prepare_only"; return false; }
                int attackers = next.Values.Count(n => n.Side == FactionSide.Attacker);
                int defenders = next.Values.Count(n => n.Side == FactionSide.Defender);
                if (Mode == GameModeType.DuelSiege)
                {
                    if (attackers != 1 || defenders != 1 || next.Values.Count(n => n.Side == FactionSide.Neutral) != 2)
                    { error = "sides_require_1v1"; return false; }
                    // Blocked viewers may return. Banked charges stay with
                    // the original nation even if the final donor moves.
                    if (_players.Values.Any(p => p.JoinedCurrentMatch && next[p.NationId].Side == FactionSide.Neutral)
                        || _nations.Values.Any(n => n.MarshalGranted > n.MarshalConsumed &&
                            next[n.Id].Side == FactionSide.Neutral))
                    { error = "duel_nation_occupied"; return false; }
                }
                else if (Mode == GameModeType.DualAlliance && (attackers != 2 || defenders != 2))
                { error = "sides_require_2v2"; return false; }
                else if (Mode == GameModeType.ThreeSiegeOne && (attackers != 3 || defenders != 1))
                { error = "sides_require_3v1"; return false; }
                else if (Mode == GameModeType.OneSiegeThree && (attackers != 1 || defenders != 3))
                { error = "sides_require_1v3"; return false; }
            }

            foreach (var n in _nations.Values) (n.Name, n.Side) = next[n.Id];
            if (changedSides)
            {
                ClearField();
                RefreshGarrisonFlags(reassign: true);
            }
            if (changedNames) RefreshNationLabels();
            receipt = new(BattleId, (changedNames, changedSides) switch
            {
                (true, true) => "四国名号与攻守阵营已调整",
                (false, true) => "攻守阵营已调整",
                (true, false) => "四国名号已更改",
                _ => null
            });
            return true;
        }
    }

    // Point the shared standard at an actual defending company if there is
    // one. Keep the incumbent while both countries participate. Captured
    // positions belong to the conqueror and must never be relabelled.
    private void RefreshGarrisonFlags(bool reassign = false)
    {
        if (!IsSiege(Mode)) return;
        NationState? first = null, active = null;
        foreach (var n in _nations.Values)
        {
            if (n.Side != FactionSide.Defender) continue;
            first ??= n;
            if (n.ActivePlayers > 0) active ??= n;
        }
        if (first == null) return;
        foreach (var hold in _strongholds)
        {
            if (hold.Status == StrongholdStatus.Breached) continue;
            if (!reassign && hold.OwnerNation is { } owner &&
                _nations.TryGetValue(owner, out var guard) && guard.Side == FactionSide.Defender &&
                (active == null || guard.ActivePlayers > 0)) continue;
            hold.OwnerNation = (active ?? first).Id;
        }
    }

    private static readonly (string Full, string Short)[] Kingdoms =
        [("魏国", "魏"), ("蜀国", "蜀"), ("吴国", "吴"), ("群雄", "群雄")];
    private static readonly (string Full, string Short)[] Guardians =
        [("青龙军", "青龙"), ("朱雀军", "朱雀"), ("玄武军", "玄武"), ("白虎军", "白虎")];
    private (string Full, string Short)[]? _theme;

    // Labels stay attached to their original nation, its art and its command aliases.
    // Never promote a mixture of presets or arbitrary room text into a join command.
    public static bool IsNationPreset(IReadOnlyDictionary<NationId, string>? names)
    {
        if (names == null) return false;
        var ids = Enum.GetValues<NationId>();
        if (names.Count != ids.Length || !ids.All(names.ContainsKey)) return false;
        return ids.All(id => names[id] == CommandParser.NationDisplayName(id))
            || ids.All(id => names[id] == Kingdoms[(int)id].Full)
            || ids.All(id => names[id] == Guardians[(int)id].Full);
    }

    private string NationLabel(NationId country) => _nations[country].Name;

    private void RefreshNationLabels()
    {
        // Only a complete, known preset can add commands. An arbitrary saved
        // name never turns a normal chat message into a join or a vote.
        bool Matches((string Full, string Short)[] theme) =>
            _nations.Values.All(n => n.Name == theme[(int)n.Id].Full);
        _theme = Matches(Kingdoms) ? Kingdoms : Matches(Guardians) ? Guardians : null;
        foreach (var n in _nations.Values)
            n.BannerEmblem = n.ShortName = _theme == null
                ? CommandParser.NationDisplayName(n.Id)[..1] : _theme[(int)n.Id].Short;
    }

    private ParsedCommand ParseBattleCommand(string? content)
    {
        var basic = CommandParser.Parse(content);
        if (_theme == null || basic.Type != ParsedCommandType.None || string.IsNullOrWhiteSpace(content))
            return basic;
        var word = content.Trim();
        bool vote = word.StartsWith('盟');
        if (vote) word = word[1..].TrimStart();
        else if (word.StartsWith("加入", StringComparison.Ordinal)) word = word[2..].TrimStart();
        for (int i = 0; i < _theme.Length; i++)
        {
            if (word != _theme[i].Short && word != _theme[i].Full) continue;
            return new ParsedCommand
            {
                Type = vote ? ParsedCommandType.DiplomacyVote : ParsedCommandType.JoinNation,
                TargetNation = (NationId)i, RawText = content
            };
        }
        return basic;
    }
}
