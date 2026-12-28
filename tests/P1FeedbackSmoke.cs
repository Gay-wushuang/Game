using Godot;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// 在真实训练场点选手牌和目标。带渲染时输出关键帧，--fixed-fps 30 -- --p1-frames 另录常规模式。
public partial class P1FeedbackSmoke : Node
{
    private SubViewport _view = null!;
    private TrainingArena _arena = null!;
    private BattleFeedback _feedback = null!;
    private UnitSlot _ally = null!, _enemy = null!;
    private DeckState _player = null!;
    private bool _render;
    private string? _frames;
    private string _captureRoot = "res://outputs/p1_ui";
    private int _frameIndex;
    private string? _writeError;

    public override async void _Ready()
    {
        int code = 0;
        try
        {
            _render = DisplayServer.GetName() != "headless";
            var args = OS.GetCmdlineUserArgs();
            bool review = args.Contains("--review");
            if (review) _captureRoot = "res://outputs/art-previews/battle-live";
            if (_render && args.Contains("--p1-frames"))
                _frames = Directory.CreateDirectory(ProjectSettings.GlobalizePath(review ? "res://.tmp/battle-live/frames" : "res://.tmp/p1/frames")).FullName;
            await SetupBattle();
            if (_frames != null) RenderingServer.FramePostDraw += Record;
            try { await ResolveFate(false); }
            finally { if (_frames != null) RenderingServer.FramePostDraw -= Record; }
            Check(_writeError == null && (_frames == null || _frameIndex > 0), _writeError ?? "未录到演示帧");
            await ResolveFate(true);
            await CheckCardOverride();
            await CheckResponse();
        }
        catch (Exception error)
        {
            GD.PushError("P1_FEEDBACK_SMOKE_FAILED " + error);
            code = 1;
        }
        // 在 Godot 原生接口仍存活时回收托管资源，避免退出阶段才执行 Array.Finalize。
        if (IsInstanceValid(_arena))
        {
            foreach (var player in _arena.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
            {
                player.Stop();
                player.Stream = null;
            }
            await Frame();
        }
        if (IsInstanceValid(_view)) _view.QueueFree();
        await Frame();
        _arena = null!;
        _view = null!;
        _feedback = null!;
        _ally = _enemy = null!;
        _player = null!;
        if (IsInstanceValid(AudioManager.Instance)) AudioManager.Instance.QueueFree();
        await Frame();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await ToSignal(GetTree().CreateTimer(.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        if (code == 0) GD.Print($"P1_FEEDBACK_SMOKE_OK frames={_frameIndex}");
        GetTree().Quit(code);
    }

    private async Task SetupBattle()
    {
        _view = new SubViewport
        {
            Size = new(1920, 1080), GuiEmbedSubwindows = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        AddChild(_view);
        _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(true);
        _view.AddChild(_arena);
        _view.NotifyMouseEntered();
        await Frame();
        foreach (var down in new[] { true, false })
            _view.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = down }, true);

        _feedback = _arena.GetNode<BattleFeedback>("%Battlefield/BattleFxLayer/BattleFeedback");
        Check(_feedback.MouseFilter == Control.MouseFilterEnum.Ignore, "反馈层拦截了战场输入");
        _player = (DeckState)Field(_arena, "_deck")!;
        _player.Setup(_arena.content.cards.Skip(10).Take(10), "player");
        foreach (var id in new[] { "TA-001", "TA-003", "TA-010", "TA-018" }) _player.Hand.Add(Card(id));
        _ally = _arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(1);
        var enemies = _arena.GetNode<HBoxContainer>("%EnemyRow").GetChildren().OfType<UnitSlot>().ToArray();
        _enemy = enemies[0];
        var reserve = _arena.GetNode<Container>("%HeroList").GetChildren().OfType<HeroReserveButton>().ToArray();
        HeroCardInstance Hero(int id) => reserve.Single(button => button.Hero.State.Id == $"hero_role_{id}").Hero;
        foreach (var slot in enemies) slot.SetUnit(null);
        _enemy.SetUnit(new HeroCardInstance(Hero(1).Definition, "ai").Deploy());
        enemies[2].SetUnit(new HeroCardInstance(Hero(4).Definition, "ai").Deploy());
        _arena.SelectHero(Hero(2));
        Press(_ally.GetNode<Button>("%InteractionArea"));
        await Until(() => _ally.Unit?.Alive == true && (int)Field(_arena, "_activePoses")! == 0, "部署测试英雄");
        _ally.Unit!.Attack = 20;
        _arena.RefreshAll();
        await Until(() => _feedback.ActiveCount == 0, "收起部署反馈");
    }

    private CardInstance Card(string code) => new(_arena.content.cards.Single(d => d.design_code == code), "player")
        { Zone = CardInstance.ZoneKind.Hand, FaceUp = true };

    private async Task CheckCardOverride()
    {
        // 仅改运行时副本。前两次保留正式资源和录制画面，第三次沿用同一张牌的真实结算路径。
        var profile = _feedback.Profile;
        var original = profile.styles;
        using var custom = original.Duplicate(false);
        custom["card:TA-009:Buff"] = new Godot.Collections.Dictionary
        {
            ["glyph"] = "Shield", ["burst"] = "Heal", ["duration"] = 1.65f,
            ["accent"] = new Color("53c2ff"), ["travel"] = new Vector2(-45, 25)
        };
        custom["status:attack"] = new Godot.Collections.Dictionary
        {
            ["priority"] = 95, ["label"] = "强攻 +{value}", ["glyph"] = "Energy"
        };
        try
        {
            profile.styles = custom;
            profile.RefreshStyles();
            await ResolveFate(reduced: true, customStyle: true);
        }
        finally
        {
            profile.styles = original;
            profile.RefreshStyles();
            _ally.Refresh();
        }
    }

    private async Task ResolveFate(bool reduced, bool customStyle = false)
    {
        _arena.GetNode<CheckButton>("SettingsDialog/Settings/ReducedCardMotion").ButtonPressed = reduced;
        Check(_feedback.ReducedMotion == reduced, "简化牌效选项未同步");
        var card = Card("TA-009");
        _player.Hand.Insert(2, card);
        _arena.RefreshAll();
        await Delay(.52);
        var unit = _ally.Unit!;
        var strip = _ally.GetNode<Control>("StatusStrip");
        var caption = _ally.GetNode<Control>("Caption");
        var hit = _ally.GetNode<Button>("%InteractionArea");
        var tile = _arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().Single(t => t.Card == card);
        var history = _arena.GetNode<RichTextLabel>("%LogText");
        string[] Results() => history.Text.Split('\n').Where(line => line.Contains(card.Definition.display_name)).ToArray();
        int previous = Results().Length;
        Check(!strip.Visible && strip.MouseFilter == Control.MouseFilterEnum.Ignore, "无状态时仍显示或拦截鼠标");
        Press(tile);
        await Frame();
        Press(hit);
        await Delay(.42);
        Check(caption.Visible && _ally.DisplayText.Contains("20 → 25") && _player.Hand.Contains(card)
            && unit.Attack == 20 && _feedback.ActiveCount == 0, "预览未显示预期攻击变化或提前结算");
        if (!reduced) await Capture("01_preview");

        // 第二次指定同一英雄，由 AllyChosen → UseCard → ResolveActiveCard 执行 Lua。
        Press(hit);
        var played = _arena.GetNode<CardTile>("PlayedCard");
        Check(played.Card == card && played.FaceDown == !reduced && played.MouseFilter == Control.MouseFilterEnum.Ignore,
            "常规模式应从卡背翻开，简化模式应直接亮牌，均不得拦截输入");
        var start = played.Position;
        await Delay(.27);
        Check(IsInstanceValid(played) && !played.FaceDown && played.IsVisibleInTree() &&
            !_player.Hand.Contains(card) && !_player.DiscardPile.Contains(card), "演出中应亮出正面，结算后才进入弃牌堆");
        if (reduced) Check(played.Position == start && Mathf.IsZeroApprox(played.Rotation) &&
            Mathf.IsEqualApprox(played.Scale.X, played.Scale.Y), "简化模式下亮牌发生了位移、旋转或翻转压缩");
        if (!reduced) await Capture("02_card");
        await Until(() => _player.DiscardPile.Contains(card) && !(bool)Field(_arena, "_resolvingAction")!, "结算同甘共苦");
        Check(unit.Attack == 25 && Mathf.IsEqualApprox(unit.DamageTakenMultiplier, 1.2f), "同甘共苦数值不符");
        var entries = Results();
        Check(entries.Length == previous + 1 && entries[0].Contains("攻击 20 → 25") && entries[0].Contains("易伤 +20%")
            && !entries.Any(line => line.Contains("效果已结算")),
            $"每次出牌只应新增一条包含两项数值的日志，实际为 {string.Join(" | ", entries)}");
        var notices = ((IEnumerable)Field(_feedback, "_notices")!).Cast<object>()
            .Where(n => ReferenceEquals(Field(n, "Slot"), _ally))
            .Select(n => (Kind: (BattleFeedback.Kind)Field(n, "Effect")!, Text: (string)Field(n, "Text")!,
                Style: (BattleFeedbackProfile.Style)Field(n, "Style")!)).ToArray();
        Check(notices.Any(n => n.Kind == BattleFeedback.Kind.Buff && n.Text.Contains("攻击 +5"))
            && notices.Any(n => n.Kind == BattleFeedback.Kind.Debuff && n.Text.Contains("易伤") && n.Text.Contains("+20%")),
            "目标画格应同时显示攻击增益和易伤代价");
        if (customStyle)
        {
            var gain = notices.Single(n => n.Kind == BattleFeedback.Kind.Buff).Style;
            var cost = notices.Single(n => n.Kind == BattleFeedback.Kind.Debuff).Style;
            Check(gain.Glyph == BattleFeedback.Kind.Shield && gain.Burst == BattleFeedback.Kind.Heal &&
                gain.Accent == new Color("53c2ff") && Mathf.IsEqualApprox(gain.Lifetime, 1.65f) &&
                cost.Glyph == BattleFeedback.Kind.Debuff && cost.Lifetime < gain.Lifetime,
                "单牌增益覆盖未应用到实际弹字，或误改了同次结算的易伤");
        }
        Check(!strip.Visible && !caption.Visible, "弹字期间常驻标识或战况未避让");
        await Delay(.20);
        if (!customStyle) await Capture(reduced ? "05_reduced" : "03_effects");
        await Until(() => _feedback.ActiveCount == 0, "反馈自动退场");
        Check(strip.IsVisibleInTree() && !caption.Visible && hit.TooltipText.Contains("攻击 +5")
            && hit.TooltipText.Contains("受到伤害 +20%") && !_feedback.IsProcessing(),
            "弹字消退后应恢复攻击、易伤两项状态及完整悬停提示");
        if (customStyle)
        {
            var first = ((IEnumerable)Field(_ally, "_marks")!).Cast<object>().First();
            Check((string)first.GetType().GetProperty("Label")!.GetValue(first)! == "强攻 +5" &&
                (BattleFeedback.Kind)first.GetType().GetProperty("Glyph")!.GetValue(first)! == BattleFeedback.Kind.Energy,
                "简化模式下状态标签、数值、优先级或图标未按覆盖配置显示");
        }
        if (!reduced)
        {
            await Capture("04_status");
            if (_frames != null) await Delay(.95);
        }
        var info = _arena.GetNode<Button>("%BattleInfo");
        info.ButtonPressed = true;
        Check(caption.Visible && !strip.Visible, "战况与小标识重复");
        info.ButtonPressed = false;
        Check(!caption.Visible && strip.Visible, "关闭战况后未恢复状态标识");
        CardApi.EndOwnTurnBuffs(unit);
        _ally.Refresh();
        Check(unit.Attack == 20 && !strip.Visible && hit.TooltipText.Length == 0, "状态到期后悬停提示或标识残留");
        _feedback.Strike(_ally, _enemy);
        Check(_feedback.ActiveCount == (reduced ? 0 : 1), "攻击轨迹未遵循简化牌效设置");
        _feedback.Clear();
    }

    private async Task CheckResponse()
    {
        var trap = Card("TP-008");
        trap.FaceUp = false;
        _feedback.RevealResponse(trap);
        Check(_feedback.ActiveCount == 0 && _feedback.GetChildCount() == 0, "未揭示的伏牌泄露给演出层");
        trap.FaceUp = true;
        _feedback.ReducedMotion = false;
        _feedback.RevealResponse(trap);
        var response = _feedback.GetChild<CardTile>(0);
        Check(response.FaceDown, "即时响应没有先展示卡背");
        await Delay(.26);
        Check(!response.FaceDown && response.Card == trap, "即时伏牌没有翻开");
        await Capture("06_response");
        _feedback.Clear();
        await Frame();
        Check(_feedback.ActiveCount == 0 && _feedback.GetChildCount() == 0, "战场重置时留有上次响应");
    }

    private static object? Field(object source, string key) => (source.GetType().GetField(key,
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(source.GetType().Name, key)).GetValue(source);

    private static void Press(Button button)
    {
        Check(!button.Disabled && button.IsVisibleInTree(), $"按钮不可用 {button.GetPath()}");
        button.EmitSignal(Button.SignalName.Pressed);
    }

    private async Task Until(Func<bool> ready, string operation)
    {
        ulong deadline = Time.GetTicksMsec() + 15000;
        do
        {
            await Frame();
            if (ready()) return;
        } while (Time.GetTicksMsec() < deadline);
        throw new TimeoutException($"{operation} 超时，{_arena.GetNode<Label>("%Status").Text}");
    }

    private async Task Capture(string name)
    {
        if (!_render) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = _view.GetTexture().GetImage();
        var path = Directory.CreateDirectory(ProjectSettings.GlobalizePath(_captureRoot)).FullName;
        Check(frame.SavePng(Path.Combine(path, $"feedback_{name}.png")) == Error.Ok, $"截图失败 {name}");
    }

    private void Record()
    {
        if (_writeError != null) return;
        using var frame = _view.GetTexture().GetImage();
        var path = Path.Combine(_frames!, $"frame-{_frameIndex++:0000}.jpg");
        if (frame.SaveJpg(path, .96f) != Error.Ok) _writeError = $"录帧失败 {path}";
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task Delay(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
