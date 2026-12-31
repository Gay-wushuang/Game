using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class UnitSlot : Control
{
    [Signal] public delegate void SlotChosenEventHandler(UnitSlot slot);
    [Signal] public delegate void SkillRequestedEventHandler(UnitSlot slot);
    public event Action<UnitSlot>? DetailRequested;
    public event Action<UnitSlot, CardInstance>? CardDropped;

    public string Side { get; set; } = "ally";
    public int SlotIndex { get; set; }
    public UnitState? Unit { get; private set; }
    public string DisplayText => _preview;
    private string _preview = "";
    private TextureRect _portrait = null!;
    private Control _portraitAnchor = null!;
    private Tween? _portraitMotion;
    private Label _placeholder = null!;
    private Button _interactionArea = null!, _skill = null!;
    private Control _caption = null!;
    private Font _captionFont = null!;
    private ShaderMaterial _crop = null!;
    private int _placementHp;
    private bool Previewing => _placement && _hovered && !Occupied;
    private Texture2D? _classIcon;
    private bool _interactionEnabled = true;
    private bool _showInfo, _allowSkill = true, _heroActionsRestricted;
    private bool _compactCaption, _choosingCardTarget, _legalCardTarget;
    private bool _storyTarget, _storySelected;
    public readonly record struct SkillPrompt(string Label, string Detail, bool Disabled, bool Pinned);
    private SkillPrompt _skillPrompt;
    private int _battleRound = 1;
    private bool _selected, _hovered, _placement, _dragTarget, _open;
    private Tween? _fold;
    private float _weight;
    private bool Occupied => Unit?.Alive == true;
    private bool Enemy => Side == "enemy";
    public HeroCardInstance? PlacementHero { get; private set; }

    public override void _Ready()
    {
        TextureFilter = TextureFilterEnum.Nearest;
        _portrait = GetNode<TextureRect>("%CharacterSprite");
        _portraitAnchor = _portrait.GetParent<Control>();
        _placeholder = GetNode<Label>("%CharacterPlaceholder");
        _crop = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/ui/battle/panel_crop.gdshader") };
        _portrait.Material = _crop;
        _caption = GetNode<Control>("Caption");
        SetNotifyTransform(true);
        _captionFont = new FontVariation { BaseFont = GetThemeDefaultFont(), VariationEmbolden = .52f };
        _caption.Draw += DrawCaption;
        CreateStatusStrip();
        _interactionArea = GetNode<Button>("%InteractionArea");
        _skill = GetNode<Button>("%ContextSkillButton");
        AcademyStyle.Button(_skill, compact: true, primary: true, hud: true);
        AcademyStyle.Icon(_skill, "attack", 20);
        foreach (var state in new[] { "normal", "focus", "hover" })
            _skill.AddThemeColorOverride($"icon_{state}_color", AcademyStyle.Ink);
        foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
            _interactionArea.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        _interactionArea.Pressed += Activate;
        _interactionArea.MouseEntered += () => { _hovered = true; UpdatePresentation(); };
        _interactionArea.MouseExited += () => { _hovered = false; UpdatePresentation(); };
        _skill.Pressed += () =>
        {
            if (!_skill.Disabled && Unit is { Alive: true, CeasefireTurns: <= 0 })
                EmitSignal(SignalName.SkillRequested, this);
        };
        ItemRectChanged += LayoutArt;
        Refresh();
    }

    public void Activate() => EmitSignal(SignalName.SlotChosen, this);
    public void RequestDetail() { if (Unit != null) DetailRequested?.Invoke(this); }
    public void SetInteractionEnabled(bool enabled) { _interactionEnabled = enabled; UpdatePresentation(); }
    public void SetUnit(UnitState? value)
    {
        if (value != Unit && _portraitMotion != null)
        {
            _portraitMotion.Kill();
            _portraitMotion = null;
            _portraitAnchor.Position = Vector2.Zero;
        }
        Unit = value;
        _preview = "";
        _classIcon = value == null ? null : AcademyArt.Icon(value.Type switch
        {
            "先锋" => "vanguard", "刺客" => "assassin", "斥候" => "scout",
            "祭司" => "priest", _ => "spark"
        });
        Refresh();
    }
    public void SetActionPreview(string value) { _preview = value.Length == 0 ? "" : $"预计 {value}"; UpdatePresentation(); }
    public void SetSkillTargetHint(string name) { _preview = $"点选 · {name}"; UpdatePresentation(); }
    public void ClearActionPreview() { _preview = ""; UpdatePresentation(); }
    public void SetSelected(bool value) { _selected = value; UpdatePresentation(); }

    public void SetBattleInfo(bool show, bool allowSkill, bool heroActionsRestricted = false, int round = 1,
        SkillPrompt skillPrompt = default, bool compactCaption = false)
    {
        if (_showInfo == show && _allowSkill == allowSkill && _heroActionsRestricted == heroActionsRestricted
            && _battleRound == round && _skillPrompt == skillPrompt && _compactCaption == compactCaption) return;
        _skillPrompt = skillPrompt;
        _battleRound = round;
        _showInfo = show;
        _compactCaption = compactCaption;
        _allowSkill = allowSkill;
        _heroActionsRestricted = heroActionsRestricted;
        UpdatePresentation();
    }

    internal void SetCardTargetHints(CardInstance? card)
    {
        bool choosing = card != null;
        bool legal = card != null && CanAcceptCard(card);
        if (_choosingCardTarget == choosing && _legalCardTarget == legal) return;
        _choosingCardTarget = choosing;
        _legalCardTarget = legal;
        UpdatePresentation();
    }

    internal void SetStoryTarget(bool available, bool selected)
    {
        if (_storyTarget == available && _storySelected == selected) return;
        _storyTarget = available;
        _storySelected = selected;
        RedrawPanel();
    }
    public void SetPlacementHint(HeroCardInstance? hero, int hpBonus = 0)
    {
        PlacementHero = hero;
        _placementHp = hpBonus;
        _placement = hero != null;
        UpdatePresentation();
    }

    public void Refresh()
    {
        if (_portrait == null) return;
        _portrait.Texture = Unit == null ? null : ResolvePortrait(Unit);
        _portrait.FlipH = Enemy;
        _portrait.Visible = _portrait.Texture != null && (Occupied || !_placement);
        _placeholder.Text = Unit?.Name ?? "";
        _placeholder.Visible = Unit != null && _portrait.Texture == null;
        LayoutArt();
        UpdatePresentation();
    }

    private void UpdatePresentation()
    {
        if (_portrait == null) return;
        var enabled = _interactionEnabled && (Occupied || _placement);
        _interactionArea.Disabled = !enabled;
        _interactionArea.MouseFilter = enabled ? MouseFilterEnum.Pass : MouseFilterEnum.Ignore;
        _interactionArea.MouseDefaultCursorShape = _placement && Occupied || _choosingCardTarget && !_legalCardTarget
            ? CursorShape.Forbidden : CursorShape.PointingHand;
        MouseFilter = enabled ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        _interactionArea.TooltipText = _placement
            ? (Occupied ? $"{Unit!.Name} 已在此驻守" : $"部署至 {SlotIndex + 1} 号位")
            : _showInfo && Unit is { } u ? $"{u.Name} · {u.Type}" + (Enemy ? "" : $"\nEXP {u.Exp}/{u.ExpToStar}") : "";
        if (_legalCardTarget) _interactionArea.TooltipText += "\n点选后预览，再点一次确认";
        if (!_placement && _showInfo && Unit is { } shown && BattleReadout.ArmorStatus(shown, _battleRound) is { Length: > 0 } armor)
            _interactionArea.TooltipText += $"\n{armor}";
        // 部署编号和落点预览与战况共用绘制层，不能跟随数值开关一起消失。
        _caption.Visible = _placement || (_showInfo && Occupied);
        RefreshStatusStrip();
        bool hasSkill = _allowSkill && enabled && !Enemy && Occupied && !_placement
            && Unit?.Definition is HeroDefinition { skill_ids.Length: > 0 };
        _skill.Visible = hasSkill && (_selected || _skillPrompt.Pinned);
        if (_skill.Visible)
        {
            _skill.Disabled = _skillPrompt.Disabled || _heroActionsRestricted || Unit!.CeasefireTurns > 0 || Unit.Cooldown > 0;
            _skill.MouseDefaultCursorShape = _skill.Disabled ? CursorShape.Forbidden : CursorShape.PointingHand;
            _skill.TooltipText = _skillPrompt.Detail ?? "使用英雄技能";
            var label = _skillPrompt.Label ?? "技能";
            if (_skill.Text != label)
            {
                _skill.Text = label;
                _skill.ResetSize();
            }
        }
        if (!Occupied)
            _portrait.Texture = Previewing ? ResolvePortrait(PlacementHero!.State)
                : !_placement && Unit != null ? ResolvePortrait(Unit) : null;
        _portrait.Visible = _portrait.Texture != null && (Occupied || Previewing || !_placement);
        _portrait.SelfModulate = Previewing ? new Color(1,1,1,.88f)
            : _placement ? new Color(.85f,.88f,.92f)
            : _selected ? new Color(1.18f,1.18f,1.18f) : _hovered ? new Color(1.09f,1.09f,1.09f) : Colors.White;
        SetOpen(Occupied || _placement);
        LayoutArt();
    }

    // Never remove/reorder slots. Their stretch weights animate the camera cuts;
    // the save file, battle rules and card targets always retain their indices.
    private void SetOpen(bool open)
    {
        if (GetParent() is not HBoxContainer) return;
        if (_open == open)
        {
            if (!open && _fold == null) Hide();
            return;
        }
        _open = open;
        _fold?.Kill();
        if (open)
        {
            SetWeight(_weight);
            Show();
        }
        _fold = CreateTween();
        if (open)
            _fold.TweenMethod(Callable.From<float>(SetWeight), _weight, 1f, .24)
                .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        else
        {
            // A brief tension before the unused gutters spring back into the border.
            _fold.TweenMethod(Callable.From<float>(SetWeight), _weight, _weight * 1.06f, .065)
                .SetTrans(Tween.TransitionType.Sine);
            _fold.TweenMethod(Callable.From<float>(SetWeight), _weight * 1.06f, 0f, .265)
                .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.InOut);
        }
        _fold.TweenCallback(Callable.From(() =>
        {
            _fold = null;
            if (!_open) { _hovered = false; Hide(); }
        }));
    }

    private void SetWeight(float value)
    {
        _weight = value;
        SizeFlagsStretchRatio = Mathf.Max(.001f, value);
        Modulate = new Color(Colors.White, Mathf.Clamp(value * 2, 0, 1));
        RedrawPanel();
    }

    private static Texture2D? ResolvePortrait(UnitState unit)
    {
        // 召唤物不会分配英雄或怪物定义，续战时也通过同一个 ID 恢复。
        if (unit.Id == "summon_rabbit") return GD.Load<Texture2D>("res://assets/art/monsters/rabbit_battle_flat_cel.png");
        if (unit.Definition is not HeroDefinition hero) return unit.Definition?.artwork;
        // 退场收拢期间也保持同一张特写。未配置半身像的英雄沿用五姿态小图。
        if (hero.battle_portrait != null) return hero.battle_portrait;
        return unit.Alive
            ? hero.idle_artwork ?? hero.artwork
            : hero.defeated_artwork ?? hero.idle_artwork ?? hero.artwork;
    }

    private string StatusSummary(UnitState unit)
    {
        var values = new List<string>(4);
        var stats = unit.RuntimeInts;
        if (_heroActionsRestricted) values.Add("囚笼");
        var reduction = DamageResolution.GuardArmor(unit, _battleRound).Reduction;
        if (reduction > 0) values.Add($"减伤{reduction}%");
        if (unit.ShieldPoints > 0) values.Add($"盾{unit.ShieldPoints}");
        else if (unit.ShieldTurns > 0) values.Add("盾");
        if (unit.CeasefireTurns > 0) values.Add("沉默");
        if (unit.RuntimeFlags.Contains("rest_no_attack")) values.Add("禁攻");
        if (stats.TryGetValue("flame_marks", out int marks) && marks > 0) values.Add($"烈焰{marks}");
        foreach (var (key, label, suffix, _) in BattleReadout.PublicSkillStates)
            if (stats.TryGetValue(key, out var count) && count > 0)
                values.Add(suffix.Length > 0 ? $"{label}{count}" : label);
        foreach (var (key, label, _, _) in BattleReadout.PublicSkillFlags)
            if (unit.RuntimeFlags.Contains(key)) values.Add(label);
        if (unit.GrudgeStacks > 0) values.Add($"怨恨{unit.GrudgeStacks}");
        if (stats.ContainsKey("cicada_rounds")) values.Add("金蝉");
        if (unit.RuntimeFlags.Contains("stealth")) values.Add("潜行");
        if (unit.DamageTakenMultiplier > 1) values.Add("易伤");
        if (stats.TryGetValue("charge_stacks", out int stacks) && stacks > 0) values.Add($"蓄力{stacks}");
        if (!_heroActionsRestricted && unit.ExtraAttacksRemaining > 0) values.Add($"追击{unit.ExtraAttacksRemaining}");
        if (stats.ContainsKey("breaker_bonus")) values.Add("破局");
        if (unit.LinkTurns > 0) values.Add("绑定");
        if (unit.TauntTurns > 0) values.Add("嘲讽");
        if (unit.DebuffTurns > 0) values.Add("虚弱");
        if (!Enemy && unit.Cooldown > 0 && !_skill.Visible) values.Add($"冷却{unit.Cooldown}");
        var visibleCount = Math.Min(2, values.Count);
        var result = string.Join(" · ", values.GetRange(0, visibleCount));
        return values.Count > visibleCount ? $"{result} +{values.Count - visibleCount}" : result;
    }

    private static GodotObject? DragSource(Variant value) =>
        value.VariantType == Variant.Type.Int && GodotObject.IsInstanceIdValid(value.AsUInt64())
            ? GodotObject.InstanceFromId(value.AsUInt64()) : null;

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        if (!_interactionEnabled) return false;
        return DragSource(data) switch
        {
            HeroReserveButton hero => !Enemy && !Occupied && _placement && hero.Hero == PlacementHero && _HasPoint(atPosition),
            CardTile tile => tile.Card != null && CanAcceptCard(tile.Card),
            _ => false
        };
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (!_CanDropData(atPosition, data)) return;
        if (DragSource(data) is CardTile tile) CardDropped?.Invoke(this, tile.Card);
        else Activate();
    }

    public override void _Notification(int what)
    {
        if (!IsNodeReady()) return;
        if (what == NotificationTransformChanged) _crop.SetShaderParameter("panel_origin",GlobalPosition);
        if (what == NotificationDragBegin && DragSource(GetViewport().GuiGetDragData()) is CardTile tile)
        {
            _dragTarget = tile.Card != null && CanAcceptCard(tile.Card);
            if (!_dragTarget) Modulate = new Color(.55f,.55f,.6f,.78f);
            UpdatePresentation();
        }
        else if (what == NotificationDragEnd)
        {
            _dragTarget = false;
            if (_open) Modulate = Colors.White;
            UpdatePresentation();
        }
    }

    private bool CanAcceptCard(CardInstance card)
    {
        if (!CardApi.Eligible(Unit) || card.Definition.card_kind == CardDefinition.CardKind.Passive ||
            card.Definition.target_kind is CardDefinition.TargetKind.None or CardDefinition.TargetKind.AllEnemies
                or CardDefinition.TargetKind.SelectCards or CardDefinition.TargetKind.SetGate) return false;
        var target = card.Definition.target_kind;
        return Side == "enemy"
            ? target is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AnyUnit or CardDefinition.TargetKind.AllyEnemyPair
            : target is not CardDefinition.TargetKind.Enemy and not CardDefinition.TargetKind.None;
    }

    public async Task PlayDeployAnimation()
    {
        _portrait.Modulate = new Color(1.65f,1.65f,1.65f,.15f);
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(_portrait,"modulate",Colors.White,.28);
        tween.TweenProperty(_portrait,"scale",Vector2.One,.36).From(new Vector2(.82f,.82f))
            .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        await ToSignal(tween,Tween.SignalName.Finished);
    }

    public async Task PlayTargetFlash(Color? color = null) { var flash = color ?? new Color(1.45f, 1.2f, .55f); var tween = CreateTween(); tween.TweenProperty(this, "modulate", flash, .14); tween.TweenProperty(this, "modulate", Colors.White, .14); tween.TweenProperty(this, "modulate", flash, .14); tween.TweenProperty(this, "modulate", Colors.White, .14); await ToSignal(tween, Tween.SignalName.Finished); }
    public Task PlayAttackPose() => PlayPose((Unit?.Definition as HeroDefinition)?.attack_artwork,
        new(1.55f, 1.25f, .55f), new(.058f, -.037f));
    public Task PlaySkillPose() => PlayPose((Unit?.Definition as HeroDefinition)?.skill_artwork,
        new(1.25f, 1.55f, 1.75f), new(0, -.055f));
    public Task PlayHitPose() => PlayPose((Unit?.Definition as HeroDefinition)?.hit_artwork,
        new(1.55f, .7f, .7f), new(-.042f, .021f));

    private async Task PlayPose(Texture2D? pose, Color flash, Vector2 motion)
    {
        if (Unit?.Definition is HeroDefinition { battle_portrait: not null })
        {
            // 只移动插画的父层，战位重排和受击反馈不会相互覆盖，斜切遮罩、数值与点击区不动。
            var offset = motion * Size.Y;
            if (!_portrait.FlipH) offset.X = -offset.X;
            if (Enemy && motion.X != 0) offset.Y = -offset.Y;
            _portraitMotion?.Kill();
            _portraitMotion = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            _portraitMotion.TweenProperty(_portraitAnchor, "position", offset.Round(), motion.X < 0 ? .07 : .14);
            _portraitMotion.TweenProperty(_portraitAnchor, "position", Vector2.Zero, .34);
            _portraitMotion.TweenCallback(Callable.From(() => { _portraitMotion = null; }));
        }
        else if (pose != null) { _portrait.Texture = pose; LayoutArt(); }
        await PlayTargetFlash(flash);
        Refresh();
    }
}
