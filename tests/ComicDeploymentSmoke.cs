using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Exercise the real UI hit regions and drag lifecycle, without emitting button or slot signals.
public partial class ComicDeploymentSmoke : Node
{
    private SubViewport _viewport = null!;
    private TrainingArena _arena = null!;
    private UnitSlot[] _slots = [];
    private Vector2 _cursor;
    private string? _outputDir;
    private bool _demo;
    private int _frameNumber;

    public override async void _Ready()
    {
        try
        {
            if (DisplayServer.GetName() != "headless")
                _outputDir = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--output-dir=", StringComparison.Ordinal))?[13..];
            if (!string.IsNullOrWhiteSpace(_outputDir)) Directory.CreateDirectory(_outputDir);
            _demo = _outputDir != null && OS.GetCmdlineUserArgs().Contains("--demo");
            await Run();
            GD.Print("COMIC_DEPLOYMENT_SMOKE_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PushError("COMIC_DEPLOYMENT_SMOKE_FAILED: " + error);
            GetTree().Quit(1);
        }
    }

    private async Task Run()
    {
        _viewport = new SubViewport
        {
            Size = new Vector2I(1920, 1080),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            GuiEmbedSubwindows = true
        };
        AddChild(_viewport);
        _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(!_demo);
        if (_demo) RenderingServer.FramePostDraw += Record;
        _viewport.AddChild(_arena);
        _viewport.NotifyMouseEntered();
        _slots = _arena.GetNode<HBoxContainer>("%AllyRow").GetChildren().OfType<UnitSlot>().ToArray();
        Check(_slots.Length == 5, "我方需要五个固定逻辑站位");
        await Capture("01-establishing");
        await Delay(1.8);
        await Capture("02-field");
        var hand = _arena.GetNode<HandFan>("%Hand");
        var faces = hand.GetChildren().OfType<CardTile>().ToArray();
        Check(faces.Length > 1 && faces.First().Rotation < 0 && faces.Last().Rotation > 0,
            "实战手牌没有展开为微扇形");
        var initial = _arena.CaptureSave();
        Check(initial.PlayerHeroBagIds.Count >= 2, "测试至少需要两名候选英雄");

        if (!_demo)
        {
            // Clicking an entry is also a valid way to enter and leave placement mode.
            await Click(await FirstReserve());
            await Delay(.2);
            CheckExpanded();
            _viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
            _viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
            await Delay(.55);
            Check(_slots.All(slot => !slot.IsVisibleInTree()), "取消点选后五格没有收起");

            // An invalid release must leave the same hero available on the same turn.
            await BeginDrag();
            await ReleaseAt(_arena.GetNode<Control>("%EnemyRow").GetGlobalRect().GetCenter());
            var cancelled = _arena.CaptureSave();
            Check(_arena.RequiresHeroDeployment() && cancelled.PlayerHeroBagIds.SequenceEqual(initial.PlayerHeroBagIds)
                && cancelled.PlayerSlots.All(unit => unit == null), "拖出我方区域取消时错误消耗了英雄或部署机会");
            Check(_slots.All(slot => !slot.IsVisibleInTree()), "取消部署后五格没有收起");
        }

        await BeginDrag();
        var fourth = _slots[3].GetGlobalRect();
        // The fourth panel extends into the fifth rectangle at its upper right.
        var corner = new Vector2(fourth.End.X+12, fourth.Position.Y+fourth.Size.Y*.16f);
        await ReleaseAt(_demo ? fourth.GetCenter() : corner, "03-five");
        await Capture("04-one");
        var first = _slots[3].Unit;
        Check(first?.Id == initial.PlayerHeroBagIds[0] && !_arena.RequiresHeroDeployment(), "第一位英雄未落在第 4 格");
        Check(_slots.Count(slot => slot.IsVisibleInTree()) == 1 && _slots[3].IsVisibleInTree()
            && _slots[3].Size.X > fourth.Size.X * 3, "单人分镜没有占据收起后的下半场");

        if (_demo) await Delay(.75);
        await Click(_arena.GetNode<Button>("%EndTurnButton"));
        for (var i = 0; i < 50 && !_arena.RequiresHeroDeployment(); i++) await Delay(.1);
        Check(_arena.CaptureSave().Turn == initial.Turn + 1 && _arena.RequiresHeroDeployment(), "结束回合后未重新获得部署机会");
        if (_demo) await Delay(.55);
        await BeginDrag();
        Check(_slots[3].Unit == first && _slots[3].GetGlobalRect().GetCenter().DistanceTo(fourth.GetCenter()) < 4,
            "重新展开时首位英雄没有回到原第 4 格");
        if (!_demo)
        {
            await ReleaseAt(_slots[3].GetGlobalRect().GetCenter());
            Check(_slots[3].Unit == first && _arena.RequiresHeroDeployment()
                && _slots.Count(slot => slot.IsVisibleInTree()) == 1, "占用位错误地替换了原有英雄或消耗了部署机会");
            await BeginDrag();
        }
        var second = _slots[1].GetGlobalRect();
        var lowerLeft = new Vector2(second.Position.X-12,second.End.Y-second.Size.Y*.16f);
        await ReleaseAt(_demo ? second.GetCenter() : lowerLeft, "05-next-five");
        await Capture("06-two");
        var saved = _arena.CaptureSave();
        Check(saved.PlayerSlots[1]?.DefinitionId == initial.PlayerHeroBagIds[1] && saved.PlayerSlots[3]?.DefinitionId == first!.Id
            && saved.PlayerSlots.Count(unit => unit != null) == 2, "收拢分镜改变了实际站位或英雄身份");
        Check(_slots.Where(slot => slot.IsVisibleInTree()).SequenceEqual(new[] { _slots[1], _slots[3] })
            && _slots[1].GlobalPosition.X < _slots[3].GlobalPosition.X
            && _slots[1].Size.X > fourth.Size.X * 1.5f && _slots[3].Size.X > fourth.Size.X * 1.5f,
            "双人分镜未按第 2、4 格从左至右铺开");
        if (_demo)
        {
            await Delay(1);
            await Click(_arena.GetNode<Button>("%BattleInfo"));
            Move(Vector2.Zero, false);
            Check(_slots[1].GetNode<Control>("Caption").Visible, "点击战况后没有显示阵容");
            await Delay(1.1);
            _viewport.PushInput(new InputEventKey { Keycode = Key.Tab, Pressed = true }, true);
            _viewport.PushInput(new InputEventKey { Keycode = Key.Tab, Pressed = false }, true);
            await Delay(.7);
            var aimed = hand.GetChildren().OfType<CardTile>().FirstOrDefault(tile =>
                tile.Card.Definition.card_kind == CardDefinition.CardKind.Active &&
                tile.Card.Definition.target_kind == CardDefinition.TargetKind.AllyHero);
            if (aimed != null)
            {
                await Click(aimed);
                Move(Vector2.Zero, false);
                Check(_slots[1].GetNode<Control>("Caption").Visible, "点击指定友方英雄的锦囊后未显示阵容");
                await Capture("07-targeting");
                await Delay(.7);
                _viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
                _viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
                Move(Vector2.Zero, false);
                await Delay(.65);
                Check(!_slots[1].GetNode<Control>("Caption").Visible, "通过鼠标选择卡牌后，Esc 未退出战况预览");
            }
            var gate = _arena.GetNode<PassiveGate>("%PassiveGate");
            var trap = hand.GetChildren().OfType<CardTile>().FirstOrDefault(tile =>
                tile.Card.Definition.card_kind == CardDefinition.CardKind.Passive && !tile.Disabled);
            if (trap != null)
            {
                await Click(trap);
                await Click(trap);
                await Delay(.5);
            }
            await Click(gate);
            Check(gate.Expanded, "鼠标点击伏牌书封面没有翻开书页");
            await Capture("08-open-book");
            await Delay(1.15);
            var popup = gate.GetChildren().OfType<PopupPanel>().Single();
            popup.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
            popup.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
            Move(Vector2.Zero, false);
            await Delay(.7);
            Check(!gate.Expanded, "Esc 未合上伏牌书");
            RenderingServer.FramePostDraw -= Record;
        }
        _viewport.QueueFree();
        await Frame();
        AudioManager.Instance.QueueFree();
        await Delay(.35);
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    // With --fixed-fps and --demo, capture the game's own rendered frames, including
    // the opening tween, actual pointer travel and AI turn, for visual inspection.
    private void Record()
    {
        using var frame = _viewport.GetTexture().GetImage();
        var path = Path.Combine(_outputDir!, $"frame-{_frameNumber++:0000}.jpg");
        if (frame.SaveJpg(path, .96f) != Error.Ok) throw new IOException(path);
    }

    private async Task<Button> FirstReserve()
    {
        var list = _arena.GetNode<Control>("%HeroList");
        if (!list.IsVisibleInTree())
        {
            var tab = _arena.GetNode<Button>("%HeroBag");
            Move(tab.GetGlobalRect().GetCenter(), false);
            await Delay(_demo ? .65 : .25);
            Check(list.IsVisibleInTree(), "悬停待命书签未展开英雄头像");
            if (_slots.All(slot => slot.Unit == null)) await Capture("02-bookmark");
        }
        return list.GetChildren().OfType<Button>().FirstOrDefault(button => button.IsVisibleInTree() && !button.Disabled)
            ?? throw new InvalidOperationException("左侧英雄入口没有显示可拖动的候选英雄");
    }

    private async Task BeginDrag()
    {
        var source = await FirstReserve();
        Move(source.GetGlobalRect().GetCenter(), false);
        MouseButtonEvent(true);
        await Frame();
        Move(_cursor + Vector2.Right * 24, true);
        await Delay(.5);
        CheckExpanded();
    }

    private void CheckExpanded()
    {
        Check(_slots.All(slot => slot.IsVisibleInTree() && slot.Size.X > 0)
            && _slots.Zip(_slots.Skip(1)).All(pair => pair.First.GlobalPosition.X < pair.Second.GlobalPosition.X),
            "选择英雄后未按序展开五个不同站位");
        var hand = _arena.GetNode<HandFan>("%Hand");
        Check(!_arena.GetNode<BattleRightSidebar>("%ContentHost").ShowingDetail
            && hand.MouseBehaviorRecursive == Control.MouseBehaviorRecursiveEnum.Disabled
            && hand.Modulate.A < .55f && hand.GetChild<Control>(0).Position.Y > 120,
            "部署时详情或手牌仍在遮挡落点");
        for (var i = 0; i < 4; i++)
        {
            var panel = _slots[i].GetGlobalRect();
            foreach (float t in new[] { .18f, .45f, .72f, .94f })
            {
                var edge = panel.Position + new Vector2(panel.Size.X + (1-2*t)*Mathf.Min(64,panel.Size.Y*.138f),panel.Size.Y*t);
                foreach (float dx in new[] { -3f, 3f })
                {
                    var p = edge + new Vector2(dx,0);
                    var hits = _slots.Where(slot => slot._HasPoint(p-slot.GlobalPosition)).ToArray();
                    Check(hits.Length == 1 && hits[0] == _slots[dx < 0 ? i : i+1], "斜线两侧的可点击范围不准确");
                }
            }
        }
    }

    private async Task ReleaseAt(Vector2 target, string? preview = null)
    {
        if (_demo)
        {
            var start = _cursor;
            for (int i = 1; i <= 28; i++)
            {
                var progress = i / 28f;
                Move(start.Lerp(target, Mathf.SmoothStep(0, 1, progress))
                    + Vector2.Up * (34 * Mathf.Sin(Mathf.Pi * progress)), true);
                await Frame();
            }
            await Delay(.4);
        }
        Move(target, true);
        await Frame();
        if (preview != null)
        {
            var ghost = _slots.Single(s => s._HasPoint(target - s.GlobalPosition));
            var sprite = ghost.GetNode<TextureRect>("%CharacterSprite");
            Check(ghost.Unit == null && sprite.Visible && sprite.Texture != null && sprite.Size.Y > ghost.Size.Y,
                "预览没有使用同一画格内的半身立绘，或提前改变了战斗状态");
            await Capture(preview);
        }
        MouseButtonEvent(false);
        await Delay(.6);
        Check(!_viewport.GuiIsDragging(), "松手后仍处于拖拽状态");
    }

    private async Task Click(Control control)
    {
        Move(control.GetGlobalRect().GetCenter(), false);
        MouseButtonEvent(true);
        MouseButtonEvent(false);
        await Delay(.35);
    }

    private void Move(Vector2 target, bool held)
    {
        _viewport.PushInput(new InputEventMouseMotion
        {
            Position = target, GlobalPosition = target, Relative = target - _cursor,
            ButtonMask = held ? MouseButtonMask.Left : 0
        }, true);
        _cursor = target;
    }

    private void MouseButtonEvent(bool pressed) => _viewport.PushInput(new InputEventMouseButton
    {
        Position = _cursor, GlobalPosition = _cursor, ButtonIndex = MouseButton.Left,
        ButtonMask = pressed ? MouseButtonMask.Left : 0, Pressed = pressed
    }, true);

    private async Task Capture(string name)
    {
        if (string.IsNullOrWhiteSpace(_outputDir)) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _viewport.GetTexture().GetImage();
        var path = Path.Combine(_outputDir, name + ".png");
        Check(image.SavePng(path) == Error.Ok, "截图写入失败 " + path);
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Delay(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
