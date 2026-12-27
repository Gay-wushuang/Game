using Godot;

[GlobalClass]
public partial class HeroDefinition : ContentDefinition
{
    public enum HeroType { Vanguard, Assassin, Scout, Lawknoer }
    [ExportCategory("英雄战斗表现")]
    [Export] public Texture2D? battle_portrait { get; set; }
    // 半身图的面部横向中心，按原图宽度归一化。顶部有牵线等延伸物时让它接到画框边缘。
    [Export(PropertyHint.Range, "0,1,0.001")] public float portrait_center_x { get; set; } = .5f;
    [Export(PropertyHint.Range, "0,1,0.001")] public float portrait_eye_y { get; set; } = .222f;
    [Export(PropertyHint.Range, "0.5,1.5,0.01")] public float portrait_zoom { get; set; } = 1f;
    [Export] public bool portrait_bleed_top { get; set; }
    [Export] public Texture2D? idle_artwork { get; set; }
    [Export] public Texture2D? attack_artwork { get; set; }
    [Export] public Texture2D? skill_artwork { get; set; }
    [Export] public Texture2D? hit_artwork { get; set; }
    [Export] public Texture2D? defeated_artwork { get; set; }

    [ExportCategory("英雄战斗数据")]
    [Export(PropertyHint.Range, "1,999,1")] public int character_number { get; set; } = 1;
    [Export] public HeroType hero_type { get; set; }
    [Export(PropertyHint.Range, "1,999,1")] public int max_hp { get; set; } = 10;
    [Export(PropertyHint.Range, "0,999,1")] public int attack { get; set; } = 1;
    [Export(PropertyHint.Range, "0,6,1")] public int initial_star { get; set; }
    [Export(PropertyHint.Range, "1,999,1")] public int exp_to_star { get; set; } = 6;
    [Export] public StringName innate_ability { get; set; } = new();
    [Export] public string[] skill_ids { get; set; } = [];
    [Export(PropertyHint.MultilineText)] public string passive_text { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string skill_1_text { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string skill_2_text { get; set; } = "";
    [Export(PropertyHint.MultilineText)] public string leader_bonus_text { get; set; } = "";
    [Export(PropertyHint.Range, "0,20,1")] public int skill_cooldown { get; set; } = 5;
    [Export] public int[] star_attack_choices { get; set; } = [0, 0, 0, 0, 0, 0];
    [Export] public int[] star_hp_choices { get; set; } = [0, 0, 0, 0, 0, 0];
    [Export(PropertyHint.MultilineText)] public string star_progression_text { get; set; } = "";
    public string TypeName() => new[] { "先锋", "刺客", "斥候", "祭司" }[(int)hero_type];
}
