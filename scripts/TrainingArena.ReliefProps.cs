using Godot;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
    private Control _reliefProps = null!;
    private Button _orderButton = null!;
    private Label _orderResult = null!, _ledgerTag = null!, _exitTag = null!;
    private bool _choosingOrder;
    private UnitSlot? _orderCandidate;

    private void BuildReliefProps(Control overlay)
    {
        _reliefProps = overlay;
        _orderButton = new Button { Name = "ReliefOrder", CustomMinimumSize = new(120, 38), Visible = false };
        AcademyStyle.Button(_orderButton, compact:true, hud:true, accent:AcademyStyle.Gold);
        AcademyStyle.Icon(_orderButton, "story", 20);
        _orderButton.Pressed += BeginOrderHandoff;
        overlay.AddChild(_orderButton);
        _ledgerTag = PropLabel("ReliefLedger");
        _exitTag = PropLabel("ReliefExit");
        _orderResult = PropLabel("ReliefOrderResult");
    }

    private Label PropLabel(string name)
    {
        var label = new Label
        {
            Name = name, Visible = false, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore
        };
        label.AddThemeFontSizeOverride("font_size", 18);
        label.AddThemeColorOverride("font_color", AcademyStyle.Paper);
        var ink = BattleDecoration.Panel(new Color("101e2aee"), 5);
        ink.BorderWidthLeft = 4;
        ink.BorderColor = AcademyStyle.Gold;
        label.AddThemeStyleboxOverride("normal", ink);
        _reliefProps.AddChild(label);
        return label;
    }

    private static void PlaceReliefProp(Control prop, UnitSlot slot, float y, int width, float x = .5f)
    {
        if (prop.GetParent() != slot) prop.Reparent(slot, false);
        prop.AnchorLeft = prop.AnchorRight = x;
        prop.AnchorTop = prop.AnchorBottom = y;
        prop.OffsetLeft = -width / 2f;
        prop.OffsetRight = width / 2f;
        prop.OffsetTop = -19;
        prop.OffsetBottom = 19;
    }

    private UnitSlot? LivingOrderHolder() =>
        _allies.FirstOrDefault(slot => slot.Unit is { Alive:true } unit && unit.Id == _journey.OrderHolder);

    private string OrderHandoffBlock(UnitSlot holder)
    {
        if (_ap < _relief!.HandoffCost) return $"需要 {_relief.HandoffCost} 点行动";
        if (!_allies.Any(slot => slot != holder && slot.Unit is { Alive:true, Definition:HeroDefinition }))
            return "需要一名还站着的同伴";
        if (!Caged && FirstThreat() is { } threat && threat.Target == holder &&
            PreviewHpDamage(threat.Victim, BattleRules.CalculateAttackValue(threat.Attacker, threat.Victim)) >= threat.Victim.Hp)
            return "持令者被致命首攻锁定。先用锦囊或技能替他解围。";
        return "";
    }

    private string OrderHandoffHint() => _orderCandidate?.Unit is { } target
        ? $"再点{target.Name}，花 {_relief!.HandoffCost} 点行动交令。也可右键取消。"
        : "点亮起的同伴，把军令交给对方。";

    private void RefreshReliefProps(bool over)
    {
        var holder = LivingOrderHolder();
        bool idle = !over && !_resolvingAction && _activePoses == 0 && _reliefPick == null;
        _orderButton.Visible = idle && _act < 3 && holder != null;
        _ledgerTag.Visible = idle && _act == 2 && _enemies[0].Unit?.Alive == true;
        _exitTag.Visible = idle && _act == 2 && _enemies[1].Unit?.Alive == true;
        _orderResult.Visible = idle && _act == 3 && _enemies[1].Unit?.Alive == true;
        if (_orderButton.Visible)
        {
            var reason = OrderHandoffBlock(holder!);
            const int width = 144;
            float x = .73f;
            if (holder!.Unit?.Id == ScoutId)
                x = Mathf.Min(.86f,1-(width*.5f+8)/Mathf.Max(holder.Size.X,width+16));
            PlaceReliefProp(_orderButton,holder,.38f,width,x);
            _orderButton.Text = _choosingOrder ? "取消交令" : reason.Length == 0 ? "交接军令" : "持有军令";
            _orderButton.Disabled = reason.Length > 0 && !_choosingOrder;
            _orderButton.TooltipText = reason.Length > 0 ? reason :
                $"花 {_relief!.HandoffCost} 点行动把军令交给同伴。持令者活着上钟楼，圣像少 {_relief.SilentShield} 点盾。";
        }
        if (_ledgerTag.Visible)
        {
            PlaceReliefProp(_ledgerTag,_enemies[0],.51f, 232);
            _ledgerTag.Text = "先破书记 · 夺回名册";
        }
        if (_exitTag.Visible)
        {
            PlaceReliefProp(_exitTag,_enemies[1],.51f, 232);
            _exitTag.Text = $"先破门卫 · 转场多回 {_relief!.ShortcutHp} 血";
        }
        if (_orderResult.Visible)
        {
            PlaceReliefProp(_orderResult,_enemies[1],.51f, 250);
            _orderResult.Text = _journey.OrderDelivered ? "军令已到 · 圣像来不及架盾" : "军令未达 · 圣像已架盾";
        }
        foreach (var slot in _allies)
        {
            bool eligible = idle && _choosingOrder && slot != holder &&
                slot.Unit is { Alive:true, Definition:HeroDefinition };
            slot.SetStoryTarget(eligible, eligible && slot == _orderCandidate);
        }
    }

    private void BeginOrderHandoff()
    {
        if (_choosingOrder) { CancelSelection(); return; }
        if (BattleInputLocked || _activePoses > 0 || _act >= 3 || GetViewport().GuiIsDragging() ||
            LivingOrderHolder() is not { } holder || OrderHandoffBlock(holder).Length > 0) return;
        CancelSelection(false);
        _choosingOrder = true;
        BattleHint = OrderHandoffHint();
        RefreshSelection();
    }

    private async Task PickOrderReceiver(UnitSlot recipient)
    {
        var holder = LivingOrderHolder();
        if (holder == null || holder == recipient || recipient.Unit is not { Alive:true, Definition:HeroDefinition } ||
            OrderHandoffBlock(holder).Length > 0) return;
        if (_orderCandidate != recipient)
        {
            _orderCandidate = recipient;
            BattleHint = OrderHandoffHint();
            RefreshSelection();
            return;
        }
        await RunBattleAction(async () =>
        {
            var giver = holder.Unit!;
            var receiver = recipient.Unit!;
            int before = _ap;
            _ap -= _relief!.HandoffCost;
            _battle.PlayerActionPoints = _ap;
            _journey = _journey with { OrderHolder = receiver.Id };
            CancelSelection(false);
            _reliefAction = $"交接军令 · {giver.Name} → {receiver.Name}";
            _moment.Event("交接", "交接军令", $"{giver.Name} → {receiver.Name}",
                $"行动点 {before} → {_ap}", $"{receiver.Name}现在携带换防令。");
            _moment.Focus(giver.Id);
            _moment.Focus(receiver.Id);
            Address(giver.Id, giver.Id == ScoutId ? "信先给你。我还能守一会儿。" : "令交给你。我守这一段。", true);
            Address(receiver.Id, receiver.Id switch
            {
                IronId => "交给我。你人也得跟上。",
                PriestId => "我替你送到。你答应我别掉队。",
                FanId => "绑在我的线上。你跑前头。",
                _ => "我亲手送上去。"
            }, true);
            await ShowOrderTransfer(holder, recipient);
            await CheckActionPointsZero("player", before);
            await MarkDefeated();
            RefreshAll();
        });
    }

    private async Task ShowOrderTransfer(UnitSlot from, UnitSlot to)
    {
        var slip = PropLabel("MovingReliefOrder");
        slip.Text = "换防令";
        slip.Size = new Vector2(98, 36);
        slip.ZIndex = 40;
        var inverse = _reliefProps.GetGlobalTransformWithCanvas().AffineInverse();
        Vector2 Point(UnitSlot slot) =>
            inverse * (slot.GetGlobalTransformWithCanvas() * (slot.Size * new Vector2(.5f,.38f))) - slip.Size / 2;
        slip.Position = Point(from);
        slip.Show();
        if (DisplayServer.GetName() != "headless") AudioManager.Instance?.PlaySfx(GameSfx.PlayCard);
        var move = slip.CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        move.TweenProperty(slip,"position",Point(to),_cardNotices.ReducedMotion ? 0 : .31f);
        move.TweenInterval(.09);
        await ToSignal(move,Tween.SignalName.Finished);
        slip.QueueFree();
    }
}
