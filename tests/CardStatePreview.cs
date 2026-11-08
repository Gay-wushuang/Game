using Godot;
using System;
using System.Linq;

public partial class CardStatePreview : Node
{
    public override async void _Ready()
    {
        try
        {
            var root = new Control { CustomMinimumSize = new Vector2(1920, 720), Size = new Vector2(1920, 720) };
            var viewport = new SubViewport { Size = new Vector2I(1920, 720), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            AddChild(viewport); viewport.AddChild(root);
            root.AddChild(new ColorRect { Color = new Color(.055f, .07f, .10f), Size = root.Size, MouseFilter = Control.MouseFilterEnum.Ignore });
            AddLabel(root, "卡牌组件预览 · Godot 渲染 / 非战斗窗口", 50, 30, 34);
            var titles = new[] { "正面 · 妙手回春", "卡背 · 公共纹理", "Normal", "Hover", "Selected", "Disabled / 冷却", "Used · 未支持" };
            for (var i = 0; i < titles.Length; i++)
            {
                var x = 50 + i * 265;
                AddLabel(root, titles[i], x, 115, 20);
                if (i == 1)
                {
                    var back = CardTile.CreateBackTexture();
                    back.Position = new Vector2(x, 178); back.Size = CardVisual.NativeSize;
                    root.AddChild(back);
                }
                else if (i == 6)
                {
                    root.AddChild(new ColorRect { Position = new Vector2(x, 178), Size = CardVisual.NativeSize, Color = new Color(.12f,.15f,.19f) });
                    AddLabel(root, "无独立状态", x + 24, 260, 20);
                    AddLabel(root, "仅设计占位", x + 24, 300, 20);
                }
                else
                {
                    var resource = i == 0 ? "miracle_heal" : "violent_means";
                    var card = GD.Load<PackedScene>($"res://scenes/ui/cards/cards/{resource}.tscn").Instantiate<CardVisual>();
                    card.Position = new Vector2(x, 178); root.AddChild(card);
                    card.SetVisualState(i == 3, i == 4, i == 5);
                }
            }
            AddLabel(root, "普通 / 悬停 / 选中 / 冷却：组件状态示例；Used 无机制，未模拟。", 50, 510, 22);
            AddLabel(root, "暴力手段 AP 1 为基础费用示例；实际费用取 CurrentCost()。", 50, 550, 20);
            for (var frame = 0; frame < 8; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var output = OS.GetCmdlineUserArgs().FirstOrDefault(s => s.StartsWith("--output=", StringComparison.Ordinal))?[9..];
            if (output != null && viewport.GetTexture().GetImage().SavePng(output) != Error.Ok) throw new InvalidOperationException("状态预览保存失败");
            GD.Print("CARD_STATE_PREVIEW_OK"); GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PushError("CARD_STATE_PREVIEW_FAILED: " + ex); GetTree().Quit(1); }
    }
    private static void AddLabel(Control root, string text, float x, float y, int fontSize)
    {
        var label = new Label { Text = text, Position = new Vector2(x,y), Size = new Vector2(240,40), MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", fontSize); root.AddChild(label);
    }
}
