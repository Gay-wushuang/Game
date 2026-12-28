using Godot;
using System.Collections.Generic;
using System.Linq;

[GlobalClass]
public partial class TrainingContent : Resource
{
    public const int TeamSize = 4;

    [ExportCategory("训练场内容")]
    [Export] public Godot.Collections.Array<HeroDefinition> heroes { get; set; } = [];
    [Export] public Godot.Collections.Array<CardDefinition> cards { get; set; } = [];
    [Export] public Godot.Collections.Array<MonsterDefinition> monsters { get; set; } = [];

    // 备战和战场共用这份资源，避免切换场景时旧绑定被回收、同时后台线程又载入同一资源。
    private static TrainingContent? _catalog;
    public static TrainingContent Catalog() => _catalog ??= GD.Load<TrainingContent>("res://data/training_content.tres");

    // 英雄库按编号排列。旧卡组和旧战局没有编队字段，使用原有四人。
    public IEnumerable<HeroDefinition> StarterHeroes => heroes.OrderBy(hero => hero.character_number).Take(TeamSize);

    public bool IsValidTeam(ICollection<string>? ids) => ids is { Count: TeamSize } &&
        ids.Distinct().Count() == TeamSize && ids.All(id => heroes.Any(hero => hero.id.ToString() == id));

    public IEnumerable<HeroDefinition> ResolveTeam(ICollection<string>? ids) =>
        IsValidTeam(ids) ? ids!.Select(id => heroes.Single(hero => hero.id.ToString() == id)) : StarterHeroes;

    public List<string> TeamIds(ICollection<string>? ids = null) =>
        ResolveTeam(ids).Select(hero => hero.id.ToString()).ToList();
}
