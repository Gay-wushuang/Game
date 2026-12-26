using Godot;
using System;
using System.Linq;

public partial class CardVisualSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            var viewport = new SubViewport
            {
                Size = new Vector2I(720, 360),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always
            };
            AddChild(viewport);
            var preview = GD.Load<PackedScene>("res://scenes/ui/cards/previews/violent_means_preview.tscn").Instantiate<Control>();
            viewport.AddChild(preview);

            for (var frame = 0; frame < 6; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            var visual = preview.GetNode<CardVisual>("Comparison/LiveColumn/ViolentMeans");
            Check(visual.Size == CardVisual.NativeSize, "CardVisual不是192×244");
            Check(visual.TextureFilter == CanvasItem.TextureFilterEnum.Nearest, "CardVisual未使用Nearest过滤");
            Check(visual.GetNode<TextureRect>("Illustration").Texture?.GetSize() == CardVisual.NativeSize, "插图不是192×244");
            Check(visual.GetNode<TextureRect>("Frame").Texture?.GetSize() == CardVisual.NativeSize, "卡框不是192×244");
            Check(visual.GetNode<Label>("APValue").Text == "1", "Prefab默认预览费用未同步正式主数据");
            Check(visual.GetNode<Control>("Stars").GetChildCount() == 2, "Prefab默认预览稀有度未同步正式主数据");

            var outputArgument = OS.GetCmdlineUserArgs().FirstOrDefault(value => value.StartsWith("--output=", StringComparison.Ordinal));
            if (outputArgument != null)
            {
                var output = outputArgument[9..];
                var error = viewport.GetTexture().GetImage().SavePng(output);
                Check(error == Error.Ok, $"预览截图保存失败：{error}");
            }

            var catalog = CardCatalog.Load();
            CheckCatalog(viewport, catalog);
            foreach (var expected in new[] { (id: "card_miracle_heal", name: "妙手回春", stars: 1), (id: "card_violent_means", name: "暴力手段", stars: 2) })
            {
                var realDefinition = catalog.First(card => card.id.ToString() == expected.id);
                var realInstance = new CardInstance(realDefinition);
                Check(realInstance.CurrentCost() == 1, expected.name + "真实数据的基础AP不是1");
                visual.Bind(realInstance);
                Check(visual.GetNode<Label>("APValue").Text == "1", expected.name + "真实数据绑定AP错误");
                Check(visual.GetNode<Label>("CardName").Text == expected.name, expected.name + "真实数据名称错误");
                Check(visual.GetNode<Control>("Stars").GetChildCount() == expected.stars, expected.name + "真实数据星级错误");
            }
            var definition = new CardDefinition { id = "card_violent_means", display_name = "运行时暴力手段", action_cost = 1, rarity = 2 };
            var instance = new CardInstance(definition);
            visual.Bind(instance);
            Check(visual.GetNode<Label>("APValue").Text == "1", "AP未绑定CardInstance.CurrentCost()");
            Check(visual.GetNode<Label>("CardName").Text == "运行时暴力手段", "卡名未绑定CardDefinition.display_name");
            Check(visual.GetNode<Control>("Stars").GetChildCount() == 2, "星级未绑定CardDefinition.rarity");

            instance.RuntimeCostModifier = 2;
            visual.Bind(instance);
            Check(visual.GetNode<Label>("APValue").Text == "3", "运行时费用修正没有显示在AP标签");
            instance.RuntimeCostOverride = 0;
            visual.Bind(instance);
            Check(visual.GetNode<Label>("APValue").Text == "0", "运行时费用覆盖没有显示在AP标签");
            instance.RuntimeCostModifier = 0;
            instance.RuntimeCostOverride = -1;

            var backTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
            viewport.AddChild(backTile);
            backTile.Setup(instance, showBack: true);
            var back = backTile.GetChildren().OfType<TextureRect>().Single();
            Check(back.Texture?.GetSize() == CardVisual.NativeSize, "通用卡背不是192×244");
            Check(back.StretchMode == TextureRect.StretchModeEnum.KeepAspectCentered, "卡背未保持原始比例");
            Check(back.TextureFilter == CanvasItem.TextureFilterEnum.Nearest, "卡背未使用Nearest过滤");
            Check(backTile.Text == "", "卡背仍显示文字占位");
            var tile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
            viewport.AddChild(tile);
            tile.Setup(instance);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(tile.GetChildren().OfType<CardVisual>().Any(), "CardTile未按card_id装入正式CardVisual");
            Check(tile.CustomMinimumSize == CardVisual.NativeSize, "CardTile未采用192×244最小尺寸");
            var overlay = tile.GetChildren().OfType<CardVisual>().Single().GetNode<CardStateOverlay>("StateOverlay");
            tile.EmitSignal(Control.SignalName.MouseEntered);
            Check(overlay.IsHovered, "悬停状态未传递到视觉层");
            tile.EmitSignal(Control.SignalName.MouseExited);
            Check(!overlay.IsHovered, "离开后悬停状态未清除");
            tile.SetSelectedVisual(true);
            Check(overlay.IsSelected, "选中状态未传递到视觉层");
            tile.Disabled = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(overlay.IsDisabled, "禁用状态未传递到视觉层");
            tile.Disabled = false;
            tile.SetSelectedVisual(false);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(!overlay.IsSelected && !overlay.IsDisabled, "状态未复位");
            Check(tile.SizeFlagsHorizontal == Control.SizeFlags.ShrinkCenter, "正面CardTile仍会被Grid横向拉伸");
            tile.Size = new Vector2(300, 300);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(tile.GetChildren().OfType<CardVisual>().Single().Size == CardVisual.NativeSize, "外层动画尺寸拉伸了CardVisual内部图层");

            var grid = new GridContainer { Columns = 3, Size = new Vector2(900, 300) };
            viewport.AddChild(grid);
            for (var index = 0; index < 3; index++)
            {
                var gridTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
                grid.AddChild(gridTile);
                gridTile.Setup(instance);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(grid.GetChildren().OfType<CardTile>().All(card => card.Size == CardVisual.NativeSize), "卡包Grid仍会拉宽正式卡牌");
            Check(grid.GetChildren().OfType<CardTile>().All(card => card.GetChildren().OfType<CardVisual>().Single().Size == CardVisual.NativeSize), "卡包Grid导致动态文字与卡框错位");

            var hand = new HandFan { Size = new Vector2(900, 276), ClipContents = true };
            viewport.AddChild(hand);
            for (var index = 0; index < 8; index++)
            {
                var handTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
                hand.AddChild(handTile);
                handTile.Setup(instance);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            hand.SetSelected(0);
            Check(hand.GetChild<CardTile>(0).GetChildren().OfType<CardVisual>().Single().GetNode<CardStateOverlay>("StateOverlay").IsSelected, "手牌选择未传递到组件");
            hand.SetSelected(-1);
            Check(hand.GetChildren().OfType<CardTile>().All(card => Mathf.IsZeroApprox(card.Rotation)), "正式像素卡在手牌区仍被旋转扭曲");
            Check(hand.GetChildren().OfType<CardTile>().All(card => card.Position == card.Position.Round()), "正式像素卡未对齐整数像素");
            Check(hand.GetChildren().OfType<CardTile>().All(card => card.Position.Y >= 0 && card.Position.Y + card.Size.Y <= hand.Size.Y), "正式卡面仍被HandFan裁剪");

            var miracle = GD.Load<PackedScene>("res://scenes/ui/cards/cards/miracle_heal.tscn").Instantiate<CardVisual>();
            viewport.AddChild(miracle);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(miracle.Size == CardVisual.NativeSize, "妙手回春CardVisual不是192×244");
            Check(miracle.GetNode<TextureRect>("Illustration").Texture?.GetSize() == CardVisual.NativeSize, "妙手回春插图不是192×244");
            Check(miracle.GetNode<TextureRect>("Frame").Texture?.GetSize() == CardVisual.NativeSize, "妙手回春卡框不是192×244");
            Check(miracle.GetNode<Label>("APValue").Text == "1", "妙手回春Prefab费用不是1");
            Check(miracle.GetNode<Control>("Stars").GetChildCount() == 1, "妙手回春Prefab稀有度不是1");

            var miracleDefinition = new CardDefinition { id = "card_miracle_heal", display_name = "妙手回春", action_cost = 1, rarity = 1 };
            var miracleTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
            viewport.AddChild(miracleTile);
            miracleTile.Setup(new CardInstance(miracleDefinition));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(miracleTile.GetChildren().OfType<CardVisual>().Single().Name == "MiracleHeal", "CardTile未自动装入妙手回春正式场景");

            GD.Print("CARD_VISUAL_SMOKE_OK");
            GetTree().Quit(0);
        }
        catch (Exception exception)
        {
            GD.PushError("CARD_VISUAL_SMOKE_FAILED: " + exception);
            GetTree().Quit(1);
        }
    }

    private static void CheckCatalog(SubViewport viewport, Godot.Collections.Array<CardDefinition> catalog)
    {
        Check(catalog.Count == CardCatalog.V2ExpectedCount, "卡面验收未覆盖完整锦囊目录");
        var tile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
        viewport.AddChild(tile);
        foreach (var definition in catalog)
        {
            var instance = new CardInstance(definition);
            tile.Setup(instance);
            var visual = tile.GetChildren().OfType<CardVisual>().Single();
            var illustration = visual.GetNode<TextureRect>("Illustration").Texture;
            var frame = visual.GetNode<TextureRect>("Frame").Texture;
            var passive = definition.card_kind == CardDefinition.CardKind.Passive;
            var frameName = passive ? "frame_passive" : "frame_active";
            Check(illustration?.ResourcePath == $"res://assets/art/cards/illustrations/{definition.id}.png"
                && illustration.GetSize() == CardVisual.NativeSize, $"{definition.id} 插图缺失、尺寸错误或绑定了另一张牌");
            Check(frame?.ResourcePath == $"res://assets/art/cards/templates/{frameName}.png"
                && frame.GetSize() == CardVisual.NativeSize, $"{definition.id} 主动或被动卡框不匹配");
            var title = visual.GetNode<Label>("CardName");
            var width = title.GetThemeFont("font").GetStringSize(title.Text, fontSize: title.GetThemeFontSize("font_size")).X;
            Check(title.Text == definition.display_name && width <= title.Size.X, $"{definition.id} 卡名显示不完整");
            Check(visual.GetNode<Label>("CardKind").Text == (passive ? "被动" : "主动"), $"{definition.id} 类别错误");
            Check(visual.GetNode<Label>("APValue").Text == CardTile.CostText(instance), $"{definition.id} 费用错误");
            Check(visual.GetNode<Control>("Stars").GetChildCount() == definition.rarity, $"{definition.id} 星级错误");
        }

        var futureCard = new CardInstance(new CardDefinition { id = "card_new_test", display_name = "新锦囊" })
        {
            CooldownRemaining = 2
        };
        tile.Setup(futureCard);
        var fallback = tile.GetChildren().OfType<CardVisual>().Single();
        Check(fallback.GetNode<TextureRect>("Illustration").Texture != null, "待绘制锦囊未显示备用图案");
        Check(tile.Disabled && fallback.GetNode<Label>("Cooldown").Text == "冷却 2 回合", "卡面未显示冷却回合");
        Check(tile._GetDragData(Vector2.Zero).VariantType == Variant.Type.Nil, "冷却中的卡牌仍能拖动");
        var details = 0;
        tile.DetailRequested += _ => details++;
        var click = new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true };
        tile.EmitSignal(Control.SignalName.GuiInput, click);
        Check(details == 1, "己方卡面右键没有请求详情");
        tile.Setup(futureCard, showBack: true);
        tile.EmitSignal(Control.SignalName.GuiInput, click);
        Check(details == 1 && !tile.GetChildren().OfType<CardVisual>().Any()
            && tile._GetDragData(Vector2.Zero).VariantType == Variant.Type.Nil, "转为卡背后泄露了卡面");
        tile.QueueFree();
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
