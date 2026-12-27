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
            CheckLettering(visual, "violent_means", "1");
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
            var sheetPath = OS.GetCmdlineUserArgs().FirstOrDefault(value => value.StartsWith("--sheet=", StringComparison.Ordinal));
            if (sheetPath != null) await CaptureCatalog(catalog, sheetPath[8..]);
            foreach (var expected in new[] { (id: "card_miracle_heal", name: "妙手回春", stars: 1), (id: "card_violent_means", name: "暴力手段", stars: 2) })
            {
                var realDefinition = catalog.First(card => card.id.ToString() == expected.id);
                var realInstance = new CardInstance(realDefinition);
                Check(realInstance.CurrentCost() == 1, expected.name + "真实数据的基础AP不是1");
                visual.Bind(realInstance);
                Check(visual.illustration_texture?.ResourcePath == $"res://assets/art/cards/{expected.id[5..]}/illustration.png",
                    expected.name + "重新绑定未使用原稿");
                Check(visual.GetNode<Label>("APValue").Text == "1", expected.name + "真实数据绑定AP错误");
                Check(visual.GetNode<Label>("CardName").Text == expected.name, expected.name + "真实数据名称错误");
                Check(visual.GetNode<Control>("Stars").GetChildCount() == expected.stars, expected.name + "真实数据星级错误");
            }
            var definition = new CardDefinition { id = "card_violent_means", display_name = "运行时暴力手段", action_cost = 1, rarity = 2 };
            var instance = new CardInstance(definition);
            visual.Bind(instance);
            Check(visual.GetNode<Label>("APValue").Text == "1", "AP未绑定CardInstance.CurrentCost()");
            Check(visual.GetNode<Label>("CardName").Text == "运行时暴力手段", "卡名未绑定CardDefinition.display_name");
            Check(visual.GetNode<Label>("CardName").Visible && !visual.GetNode<TextureRect>("TitleGlyphs").Visible,
                "改名后仍显示旧卡名字形");
            Check(visual.GetNode<Control>("Stars").GetChildCount() == 2, "星级未绑定CardDefinition.rarity");

            instance.RuntimeCostModifier = 2;
            visual.Bind(instance);
            Check(visual.GetNode<Label>("APValue").Text == "3", "运行时费用修正没有显示在AP标签");
            instance.RuntimeCostOverride = 0;
            visual.Bind(instance);
            Check(visual.GetNode<Label>("APValue").Text == "0", "运行时费用覆盖没有显示在AP标签");
            visual.SetCardName("暴力手段");
            visual.SetActionPointCost(12);
            CheckLettering(visual, "violent_means", "12");
            visual.SetActionPointCost(1);
            CheckLettering(visual, "violent_means", "1");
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
            CheckLettering(miracle, "miracle_heal", "1");
            Check(miracle.GetNode<Control>("Stars").GetChildCount() == 1, "妙手回春Prefab稀有度不是1");

            var miracleDefinition = new CardDefinition { id = "card_miracle_heal", display_name = "妙手回春", action_cost = 1, rarity = 1 };
            var miracleTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn").Instantiate<CardTile>();
            viewport.AddChild(miracleTile);
            miracleTile.Setup(new CardInstance(miracleDefinition));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(miracleTile.GetChildren().OfType<CardVisual>().Single().Name == "MiracleHeal", "CardTile未自动装入妙手回春正式场景");

            viewport.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        catch (Exception exception)
        {
            GD.PushError("CARD_VISUAL_SMOKE_FAILED: " + exception);
            await Finish(1);
            return;
        }
        await Finish(0);
    }

    private async System.Threading.Tasks.Task Finish(int exitCode)
    {
        AudioManager.Instance?.QueueFree();
        await ToSignal(GetTree().CreateTimer(.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        if (exitCode == 0) GD.Print("CARD_VISUAL_SMOKE_OK");
        GetTree().Quit(exitCode);
    }

    private async System.Threading.Tasks.Task CaptureCatalog(Godot.Collections.Array<CardDefinition> catalog, string path)
    {
        const int columns = 10;
        var stride = (Vector2I)CardVisual.NativeSize + new Vector2I(12, 12);
        var sheet = new SubViewport
        {
            Size = stride * new Vector2I(columns, (catalog.Count + columns - 1) / columns),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        AddChild(sheet);
        sheet.AddChild(new ColorRect { Size = sheet.Size, Color = new Color("191b22") });
        var scene = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn");
        int index = 0;
        foreach (var definition in catalog.OrderBy(card => card.design_code, StringComparer.Ordinal))
        {
            var tile = scene.Instantiate<CardTile>();
            sheet.AddChild(tile);
            tile.Setup(new CardInstance(definition));
            tile.Size = CardVisual.NativeSize;
            tile.Position = stride * new Vector2I(index % columns, index / columns) + new Vector2I(6, 6);
            index++;
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Check(sheet.GetTexture().GetImage().SavePng(path) == Error.Ok, "全卡表截图保存失败");
        sheet.QueueFree();
    }

    private static void CheckLettering(CardVisual visual, string key, string cost)
    {
        const string root = "res://assets/art/cards";
        var title = visual.GetNode<TextureRect>("TitleGlyphs");
        var caption = visual.GetNode<TextureRect>("APGlyphs");
        Check(title.Visible && title.Texture?.ResourcePath == $"{root}/{key}/title.png" &&
            title.Position == Vector2.Zero && title.Size == CardVisual.NativeSize &&
            !visual.GetNode<Label>("CardName").Visible, $"{key} 专属卡名字形错误");
        Check(caption.Visible && caption.Texture?.ResourcePath == $"{root}/templates/ap.png" &&
            caption.Position == Vector2.Zero && caption.Size == CardVisual.NativeSize &&
            !visual.GetNode<Label>("APLabel").Visible, $"{key} 原稿 AP 文字错误");
        var label = visual.GetNode<Label>("APValue");
        Check(label.Text == cost && !label.Visible, $"{key} 实际费用和字形不同步");
        for (int i = 0; i < cost.Length; i++)
        {
            var digit = visual.GetNode<TextureRect>($"CostDigit{i}");
            Check(digit.Visible && digit.Position == new Vector2(8 + i * 11, 22) && digit.Size == new Vector2(16, 16)
                && digit.Texture is AtlasTexture atlas && atlas.Atlas.ResourcePath == $"{root}/templates/digits.png"
                && atlas.Region == new Rect2("0123456789X".IndexOf(cost[i]) * 16, 0, 16, 16),
                $"{key} 费用 {cost} 第 {i + 1} 位字形或位置错误");
        }
        if (cost.Length == 1)
            Check(visual.GetNodeOrNull<TextureRect>("CostDigit1")?.Visible != true, $"{key} 多余的第二位数字未清除");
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
            var id = definition.id.ToString();
            var folder = $"res://assets/art/cards/{id[5..]}";
            CheckLettering(visual, id[5..], CardTile.CostText(instance));
            Check(illustration?.ResourcePath == $"{folder}/illustration.png"
                && illustration.GetSize() == CardVisual.NativeSize, $"{definition.id} 插图缺失、尺寸错误或绑定了另一张牌");
            Check(frame?.ResourcePath == $"{folder}/frame.png"
                && frame.GetSize() == CardVisual.NativeSize, $"{definition.id} 主动或被动卡框不匹配");
            Check(visual.UsesPosterLayers && visual.star_texture?.ResourcePath == $"{folder}/star_unit.png",
                $"{id} 星标图层被覆盖");
            Check(!visual.GetNode<Label>("CardKind").Visible, $"{id} 额外的类别文字遮挡原稿");
            var stars = visual.GetNode<Control>("Stars");
            Check(stars.GetChildCount() == definition.rarity, $"{id} 星级错误");
            for (var i = 0; i < definition.rarity; i++)
            {
                var star = stars.GetChild<TextureRect>(i);
                var x = 93 - (definition.rarity - 1) * 7 / 2 + i * 7;
                Check(star.Position == new Vector2(x, 231) && star.Size == new Vector2(5, 5) &&
                    star.Texture is AtlasTexture atlas && atlas.Atlas == visual.star_texture &&
                    atlas.Region == new Rect2(93, 231, 5, 5), $"{id} 星级没有落在专属卡框上");
            }
            var title = visual.GetNode<Label>("CardName");
            Check(title.OffsetTop == 202, $"{id} 原稿标题位置错误");
            var width = title.GetThemeFont("font").GetStringSize(title.Text, fontSize: title.GetThemeFontSize("font_size")).X;
            Check(title.Text == definition.display_name && width <= title.Size.X, $"{definition.id} 卡名显示不完整");
            Check(visual.GetNode<Label>("CardKind").Text == (passive ? "被动" : "主动"), $"{definition.id} 类别错误");
            Check(visual.GetNode<Label>("APValue").Text == CardTile.CostText(instance), $"{definition.id} 费用错误");
        }

        var battleHand = new HandFan { Size = new Vector2(900, 276) };
        viewport.AddChild(battleHand);
        battleHand.SetDeploying(false);
        tile.Reparent(battleHand);
        var variable = new CardInstance(catalog.First(card => card.cost_mode == "VARIABLE_AP"));
        tile.Setup(variable);
        var cost = tile.GetChild<CardVisual>(0).GetNode<Label>("APValue");
        CheckLettering(tile.GetChild<CardVisual>(0), CardVisual.ArtKey(variable.Definition), "X");
        Check(cost.Text == "X" && !cost.HasThemeStyleboxOverride("normal"), "战场 X 费显示错误或费用底板遮挡花纹");
        variable.RuntimeCostOverride = 0;
        tile.Setup(variable);
        CheckLettering(tile.GetChild<CardVisual>(0), CardVisual.ArtKey(variable.Definition), "0");
        var dimmed = tile.GetChild<CardVisual>(0);
        dimmed.SetArtworkTint(Colors.Gray);
        dimmed.SetVisualState(false, false, true);
        var zero = dimmed.GetNode<TextureRect>("CostDigit0");
        Check(zero.GetIndex() > dimmed.GetNode<Control>("StateOverlay").GetIndex() &&
            zero.Modulate == Colors.White && zero.SelfModulate == Colors.White &&
            dimmed.GetNode<TextureRect>("Frame").SelfModulate == Colors.Gray, "不可用状态改变了白色费用数字");
        Check(tile.GetChild<CardVisual>(0).GetNode<Label>("APValue").Text == "0", "手牌临时费用未覆盖 X 费");
        tile.Reparent(viewport);
        battleHand.QueueFree();

        var futureCard = new CardInstance(new CardDefinition { id = "card_new_test", display_name = "新锦囊" })
        {
            CooldownRemaining = 2
        };
        tile.Setup(futureCard);
        var fallback = tile.GetChildren().OfType<CardVisual>().Single();
        Check(fallback.GetNode<TextureRect>("Illustration").Texture != null, "待绘制锦囊未显示备用图案");
        Check(fallback.GetNode<Label>("CardName").Visible && fallback.GetNode<Label>("APValue").Visible &&
            fallback.GetNode<Label>("APLabel").Visible, "备用卡框丢失名称或费用");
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
