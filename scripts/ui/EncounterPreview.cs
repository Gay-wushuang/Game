using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class EncounterPreview
{
    internal static void AddTo(Container layout, IReadOnlyList<string> opponents)
    {
        layout.AddChild(PeripheralLayout.Label("敌方阵容", 21, new(.89f, .62f, .66f)));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 15);
        layout.AddChild(row);
        foreach (var group in opponents.GroupBy(path => path))
        {
            if (GD.Load<MonsterDefinition>(group.Key) is not { } enemy) continue;
            var panel = PeripheralLayout.Panel(row);
            panel.CustomMinimumSize = new Vector2(272, 0);
            var unit = new VBoxContainer();
            unit.AddThemeConstantOverride("separation", 7);
            panel.AddChild(unit);
            unit.AddChild(new TextureRect
            {
                Texture = enemy.artwork, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, CustomMinimumSize = new Vector2(0, 128),
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            });
            var name = PeripheralLayout.Label($"{enemy.display_name} ×{group.Count()}", 21, Colors.White);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            unit.AddChild(name);
            var stats = PeripheralLayout.Label($"{enemy.TypeName()} · HP {enemy.max_hp} · 攻击 {enemy.attack}", 19, new(.77f, .80f, .87f));
            stats.HorizontalAlignment = HorizontalAlignment.Center;
            unit.AddChild(stats);
        }
    }
}
