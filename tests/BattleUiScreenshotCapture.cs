using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class BattleUiScreenshotCapture : Node
{
    public override async void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            var output = arguments.FirstOrDefault(value => value.StartsWith("--output=", StringComparison.Ordinal))?[9..];
            var sizeText = arguments.FirstOrDefault(value => value.StartsWith("--size=", StringComparison.Ordinal))?[7..] ?? "1920x1080";
            if (string.IsNullOrWhiteSpace(output)) throw new InvalidOperationException("缺少 --output=截图路径");
            var parts = sizeText.Split('x');
            var outputSize = new Vector2I(int.Parse(parts[0]), int.Parse(parts[1]));

            var viewport = new SubViewport
            {
                Size = new Vector2I(1920, 1080),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                GuiEmbedSubwindows = true
            };
            AddChild(viewport);
            var arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
            viewport.AddChild(arena);
            var hand = arena.GetNode<HandFan>("%Hand");
            var timeout = GetTree().CreateTimer(4);
            while (!Mathf.IsEqualApprox(hand.DealProgress, 1f))
            {
                if (timeout.TimeLeft <= 0) throw new TimeoutException("战场开场发牌未按时完成");
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            if (arguments.Contains("--units"))
            {
                arena.GetNode<CheckButton>("%DummyMode").ButtonPressed = true;
                arena.GetNode<Button>("%HeroBag").EmitSignal(Button.SignalName.Pressed);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                arena.GetNode<Container>("%HeroList").GetChildren().OfType<Button>().First(button => button.Text.Contains("荆铁")).EmitSignal(Button.SignalName.Pressed);
                arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0).Activate();
                await ToSignal(GetTree().CreateTimer(.6), SceneTreeTimer.SignalName.Timeout);
                if (arguments.Contains("--passive"))
                {
                    var tile = arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().First(card => card.Card.Definition.card_kind == CardDefinition.CardKind.Passive);
                    tile.EmitSignal(Button.SignalName.Pressed);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    tile.EmitSignal(Button.SignalName.Pressed);
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    arena.GetNode<PassiveGate>("%PassiveGate").EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
                    await ToSignal(GetTree().CreateTimer(.36), SceneTreeTimer.SignalName.Timeout);
                }
                if (arguments.Contains("--card"))
                {
                    arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().First().EmitSignal(Button.SignalName.Pressed);
                    // 等待选中手牌的抬升与放大结束。
                    await ToSignal(GetTree().CreateTimer(.2), SceneTreeTimer.SignalName.Timeout);
                }
                if (arguments.Contains("--target"))
                {
                    arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0).Activate();
                    arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0).Activate();
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }
            var full = arguments.Contains("--full-field");
            if (full || arguments.Contains("--party"))
            {
                for (int i = 0; i < 5; i++)
                {
                    var hero = arena.content.heroes[i % arena.content.heroes.Count];
                    arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(i)
                        .SetUnit(full || i < 3 ? new HeroCardInstance(hero, "ai").Deploy() : null);
                    arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(i)
                        .SetUnit(full || i < 4 ? new HeroCardInstance(hero).Deploy() : null);
                }
                arena.RefreshAll();
                await ToSignal(GetTree().CreateTimer(2.15), SceneTreeTimer.SignalName.Timeout);
            }
            if (arguments.Contains("--reserve"))
            {
                arena.GetNode<Button>("%HeroBag").EmitSignal(Button.SignalName.MouseEntered);
                await ToSignal(GetTree().CreateTimer(.25), SceneTreeTimer.SignalName.Timeout);
            }
            if (arguments.Contains("--info"))
            {
                viewport.PushInput(new InputEventKey { Keycode = Key.Tab, Pressed = true }, true);
                viewport.PushInput(new InputEventKey { Keycode = Key.Tab, Pressed = false }, true);
            }
            if (arguments.Contains("--choice"))
            {
                var card = hand.GetChildren().OfType<CardTile>().Single(tile => tile.Card.Definition.design_code == "TA-007");
                card.EmitSignal(Button.SignalName.Pressed);
                card.EmitSignal(Button.SignalName.Pressed);
                await ToSignal(GetTree().CreateTimer(.28), SceneTreeTimer.SignalName.Timeout);
                var choice = arena.GetChildren().OfType<AcceptDialog>().Single(w => w.Visible);
                if (arguments.Contains("--pick"))
                {
                    var choices = choice.FindChildren("*", "ItemList", true, false).OfType<ItemList>().Single();
                    choices.Select(0, false);
                    choices.EmitSignal(ItemList.SignalName.MultiSelected, 0, true);
                }
                if (choice.Size.Y > 530) throw new InvalidOperationException("三张候选牌不应把弹窗撑到手牌区");
            }
            if (arguments.Contains("--target-card"))
            {
                var card = hand.GetChildren().OfType<CardTile>().First(tile =>
                    tile.Card.Definition.card_kind == CardDefinition.CardKind.Active &&
                    tile.Card.Definition.target_kind == CardDefinition.TargetKind.AllyHero);
                card.EmitSignal(Button.SignalName.Pressed);
                await ToSignal(GetTree().CreateTimer(.3), SceneTreeTimer.SignalName.Timeout);
                if (arguments.Contains("--preview") || arguments.Contains("--resolve-card"))
                {
                    var ally = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(1);
                    ally.Activate();
                    if (arguments.Contains("--resolve-card")) ally.Activate();
                    await ToSignal(GetTree().CreateTimer(.92), SceneTreeTimer.SignalName.Timeout);
                }
            }
            if (arguments.Contains("--settings"))
            {
                arena.GetNode<Button>("%SettingsButton").EmitSignal(Button.SignalName.Pressed);
                await ToSignal(GetTree().CreateTimer(.25), SceneTreeTimer.SignalName.Timeout);
            }
            if (arguments.Contains("--hero-detail"))
            {
                arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(1).Activate();
                await ToSignal(GetTree().CreateTimer(.32), SceneTreeTimer.SignalName.Timeout);
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            foreach (var (flag, node) in new[] { ("--log", "%LogButton"), ("--pile", "%CatalogButton"), ("--empty-pile", "%DiscardPile") })
                if (arguments.Contains(flag)) arena.GetNode<Button>(node).EmitSignal(Button.SignalName.Pressed);
            if (arguments.Contains("--rules"))
                arena.FindChildren("ToggleCardRules", "Button", true, false).OfType<Button>().Single().EmitSignal(Button.SignalName.Pressed);
            if (arguments.Contains("--skills"))
            {
                var caster = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(3);
                caster.EmitSignal(UnitSlot.SignalName.SkillRequested, caster);
            }
            await ToSignal(GetTree().CreateTimer(.14), SceneTreeTimer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = viewport.GetTexture().GetImage();
            if (outputSize != viewport.Size) image.Resize(outputSize.X, outputSize.Y, Image.Interpolation.Nearest);
            var error = image.SavePng(output);
            if (error != Error.Ok) throw new InvalidOperationException($"截图保存失败：{error}");
            if (arguments.Contains("--settings"))
            {
                arena.GetNode<AcceptDialog>("%SettingsDialog").Hide();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            // 满编画面会启动第二条循环轨。先停播，给音频线程一帧处理后再销毁视口。
            foreach (var player in arena.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
            {
                player.Stop();
                player.Stream = null;
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            viewport.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AudioManager.Instance.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await ToSignal(GetTree().CreateTimer(.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
            GD.Print($"BATTLE_UI_SCREENSHOT_OK {outputSize.X}x{outputSize.Y}: {output}");
            GetTree().Quit(0);
        }
        catch (Exception exception)
        {
            GD.PushError("BATTLE_UI_SCREENSHOT_FAILED: " + exception);
            GetTree().Quit(1);
        }
    }
}
