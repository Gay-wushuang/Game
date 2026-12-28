using Godot;
using System.Collections.Generic;

[GlobalClass]
public partial class MonsterDefinition : ContentDefinition
{
    // 关卡预览、备战和战场在主线程共用同一份定义。不能让旧场景的托管绑定
    // 正在终结时又对同一资源调用 GD.Load。每个敌人的战斗数据仍由 UnitState 保存。
    private static readonly Dictionary<string, MonsterDefinition> Catalog = new();

    internal static MonsterDefinition ForPath(string path)
    {
        if (Engine.IsEditorHint()) return GD.Load<MonsterDefinition>(path);
        if (Catalog.TryGetValue(path, out var monster)) return monster;
        monster = GD.Load<MonsterDefinition>(path);
        if (monster != null) Catalog.Add(path, monster);
        return monster!;
    }

    [ExportCategory("怪物战斗数据")]
    [Export] public HeroDefinition.HeroType unit_type { get; set; } = HeroDefinition.HeroType.Scout;
    [Export(PropertyHint.Range, "1,99999,1")] public int max_hp { get; set; } = 10;
    [Export(PropertyHint.Range, "0,9999,1")] public int attack { get; set; } = 1;
    [Export(PropertyHint.Range, "0,5,0.05")] public float retaliation_ratio { get; set; } = 0.5f;
    [Export] public int exp_reward { get; set; }
    [Export] public StringName behavior_id { get; set; } = "stationary_dummy";
    [Export] public string[] ability_ids { get; set; } = [];
    public string TypeName() => new[] { "先锋", "刺客", "斥候", "祭司" }[(int)unit_type];
}
