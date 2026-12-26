using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class EncounterPreview
{
    internal static void AddTo(Container layout, IReadOnlyList<string> opponents)
    {
        var row = Lineup(layout);
        foreach (var group in opponents.GroupBy(path => path))
        {
            if (GD.Load<MonsterDefinition>(group.Key) is not { } enemy) continue;
            AddUnit(row, enemy.artwork, $"{enemy.display_name} ×{group.Count()}", enemy.TypeName(), enemy.max_hp, enemy.attack);
        }
    }

    internal static void AddTeam(Container layout, IEnumerable<HeroDefinition> heroes, int healthPercent)
    {
        var row = Lineup(layout);
        foreach (var hero in heroes)
        {
            var hp = System.Math.Max(1, hero.max_hp * healthPercent / 100);
            AddUnit(row, hero.idle_artwork ?? hero.artwork, hero.display_name, hero.TypeName(), hp, hero.attack);
        }
    }

    private static HFlowContainer Lineup(Container layout)
    {
        layout.AddChild(PeripheralLayout.Label("敌方阵容", 21, new(.89f, .62f, .66f)));
        var row = new HFlowContainer();
        row.AddThemeConstantOverride("h_separation", 15);
        row.AddThemeConstantOverride("v_separation", 15);
        layout.AddChild(row);
        return row;
    }

    private static void AddUnit(Container row, Texture2D? art, string title, string role, int hp, int attack)
    {
        var panel = PeripheralLayout.Panel(row, "panel_inner");
        panel.CustomMinimumSize = new Vector2(272, 0);
        var unit = new VBoxContainer();
        unit.AddThemeConstantOverride("separation", 7);
        panel.AddChild(unit);
        unit.AddChild(new TextureRect
        {
            Texture = art, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(0, 160),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        });
        var name = PeripheralLayout.Label(title, 21, Colors.White);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        unit.AddChild(name);
        var stats = PeripheralLayout.Label($"{role} · HP {hp} · 攻击 {attack}", 19, new(.77f, .80f, .87f));
        stats.HorizontalAlignment = HorizontalAlignment.Center;
        unit.AddChild(stats);
    }
}
