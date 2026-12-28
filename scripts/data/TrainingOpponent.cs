using Godot;
using System.Collections.Generic;
using System.Linq;

// 仅保存到当前训练战局，重新进入备战时重置，不写入卡组。
public static class TrainingOpponent
{
    internal enum Lineup { Mirror, Original, New, Random }
    private static string[]? _heroIds;

    internal static void Select(TrainingContent catalog, Lineup lineup)
    {
        if (lineup == Lineup.Mirror)
        {
            _heroIds = null;
            return;
        }
        var heroes = catalog.heroes.OrderBy(hero => hero.character_number).ToArray();
        if (lineup == Lineup.Random)
            new System.Random(unchecked((int)GD.Randi())).Shuffle(heroes);
        _heroIds = heroes.Skip(lineup == Lineup.New ? TrainingContent.TeamSize : 0)
            .Take(TrainingContent.TeamSize).Select(hero => hero.id.ToString()).ToArray();
    }

    internal static List<string> Capture() => _heroIds == null ? [] : [.._heroIds];

    internal static void Restore(TrainingContent catalog, List<string>? ids) =>
        _heroIds = catalog.IsValidTeam(ids) ? ids!.ToArray() : null;

    public static IEnumerable<HeroDefinition> Resolve(TrainingContent catalog, IEnumerable<HeroDefinition> player) =>
        _heroIds == null ? player : catalog.ResolveTeam(_heroIds);
}
