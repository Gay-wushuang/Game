using Godot;
using System.Linq;

public partial class TrainingArena
{
    private Control _openingMarker = null!;
    private Label _openingTitle = null!, _openingInstruction = null!;
    private Control? _openingTarget;

    private bool UseCompactReliefHud => _guide != null && !_journey.Test && !_battle.IsFinished && !_battleInfo.ButtonPressed;
    private bool UseReliefOpening => UseCompactReliefHud && _guide.ShowHints && _act == 1 && _turn == 1;

    private bool OpeningShowStats(UnitSlot slot)
    {
        if (_reliefPick != null) return _reliefPick.Options.Contains(slot) || slot.Unit == _reliefPick.Target;
        if (_resolvingAction || _activePoses > 0) return false;
        if (_pendingCard != null && _pendingCard.Definition.design_code != "TA-006" ||
            _pendingCard == null && _allyIndex >= 0) return true;
        return slot == _allies[2] || FirstThreat() is { } next && (slot == next.Source || slot == next.Target) ||
            ProjectAction(out var ally, out var enemy) && FirstThreat(ally, enemy)?.Target == slot ||
            _allyIndex >= 0 && slot == _allies[_allyIndex];
    }

    private void BuildReliefOpening(Control overlay)
    {
        _openingMarker = new Control { Name = "ReliefOpeningMarker", MouseFilter = MouseFilterEnum.Ignore };
        overlay.AddChild(_openingMarker);
        _openingMarker.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _openingMarker.Draw += DrawReliefOpeningMarker;
        _openingMarker.Hide();
    }

    private void SetOpeningMarker(Control? target)
    {
        if (target == _openingTarget) return;
        if (IsInstanceValid(_openingTarget)) _openingTarget!.ItemRectChanged -= _openingMarker.QueueRedraw;
        _openingTarget = target;
        if (IsInstanceValid(target)) target!.ItemRectChanged += _openingMarker.QueueRedraw;
        _openingMarker.Visible = target != null;
        _openingMarker.QueueRedraw();
    }

    private void DrawReliefOpeningMarker()
    {
        if (!IsInstanceValid(_openingTarget) || !_openingTarget!.IsVisibleInTree()) return;
        var target = _openingTarget;
        var xform = _openingMarker.GetGlobalTransformWithCanvas().AffineInverse() * target.GetGlobalTransformWithCanvas();
        var center = target is UnitSlot
            ? xform * new Vector2(target.Size.X * .5f, target.Size.Y * .43f)
            : xform * new Vector2(target.Size.X * .5f, -5);
        var tip = center + Vector2.Down * 2;
        var left = center + new Vector2(-13, -20);
        var right = center + new Vector2(13, -20);
        var gold = AcademyStyle.Gold;
        _openingMarker.DrawColoredPolygon([left + Vector2.Down * 3, right + Vector2.Down * 3, tip + Vector2.Down * 5],
            BattleDecoration.Ink);
        _openingMarker.DrawColoredPolygon([left, right, tip], gold);
        if (target is not CardTile) return;
        var bounds = new Rect2(Vector2.Zero,target.Size).Grow(4);
        Vector2[] corners = [bounds.Position, new(bounds.End.X,bounds.Position.Y), bounds.End, new(bounds.Position.X,bounds.End.Y)];
        for (int i = 0; i < corners.Length; i++)
        {
            var point = corners[i];
            var previous = corners[(i+3)%4];
            var next = corners[(i+1)%4];
            _openingMarker.DrawLine(xform * point, xform * point.MoveToward(previous,23), gold, 4, true);
            _openingMarker.DrawLine(xform * point, xform * point.MoveToward(next,23), gold, 4, true);
        }
    }

    private void RefreshReliefOpening(bool simple)
    {
        _rightSidebar.SetCompactOverview(simple, UseCompactReliefHud && _aiDeck.Hand.Count == 0);
        N<Button>("HeroBag").Visible = !UseCompactReliefHud || _heroBag.Count > 0;
        _passiveGate.Visible = !UseCompactReliefHud || _battle.Passives.Count > 0;
        N<Button>("LogButton").Visible = !simple;
        _battleInfo.Text = _journey.Test || _battle.IsFinished ? "战况  Tab"
            : UseCompactReliefHud ? "完整战况" : "简明战况";
        _openingTitle.Visible = _openingInstruction.Visible = simple;
        bool showStatus = !simple || _resolvingAction || _reliefPick != null ||
            _allyIndex >= 0 && _pendingCard == null ||
            _pendingCard is { Definition.design_code: not "TA-006" };
        _status.SelfModulate = showStatus ? Colors.White : Colors.Transparent;
        _turnControl.SetOpeningQuiet(simple && (_branch <= 0 || _pendingCard != null));
        N<Button>("EndTurnButton").TooltipText = "结束回合后，未打出的手牌会弃掉。";
        if (!simple)
        {
            SetOpeningMarker(null);
            return;
        }

        _openingTitle.Text = "保住传令兵";
        if (_choosingOrder)
        {
            _openingTitle.Text = "交接军令";
            _openingInstruction.Text = OrderHandoffHint();
            SetOpeningMarker(_orderCandidate);
            return;
        }
        if (_reliefPick != null)
        {
            _openingInstruction.Text = $"点一位亮起的同伴，替{_reliefPick.Target.Name}挡下这一击。";
            SetOpeningMarker(null);
            return;
        }
        if (_resolvingAction || _activePoses > 0)
        {
            _openingInstruction.Text = "正在结算…";
            SetOpeningMarker(null);
            return;
        }
        if (_pendingCard?.Definition.design_code == "TA-006")
        {
            if (_allyIndex < 0)
                _openingInstruction.Text = "点右下方的传令兵，先看护盾效果。";
            else if (_allies[_allyIndex].Unit == Courier)
            {
                _openingInstruction.Text = $"再点传令兵一次，花 {EffectiveCost(_pendingCard)} 点加盾。";
                if (FirstThreat()?.Victim == Courier && ProjectAction(out var protectedAlly, out _) &&
                    FirstThreat(protectedAlly) is { } revised && revised.Victim.Id != ScoutId)
                    _openingInstruction.Text += $"\n加盾后，敌人会改打{revised.Victim.Name}。";
            }
            else
                _openingInstruction.Text = $"再点{_allies[_allyIndex].Unit!.Name}确认，也可换人。";
            SetOpeningMarker(_allies[_allyIndex < 0 ? 2 : _allyIndex]);
            return;
        }
        if (_pendingCard != null || _allyIndex >= 0)
        {
            if (_skillAim != null)
                _openingInstruction.Text = "点一位亮起的敌人，查看技能确认。";
            else if (_pendingCard is { } card)
                _openingInstruction.Text = OpeningCardInstruction(card);
            else
                _openingInstruction.Text = _enemyIndex >= 0 ? "再点同一名敌人确认普攻。"
                    : "点敌人可预览攻击。点角色旁的「技能」可查看技能。";
            SetOpeningMarker(null);
            return;
        }
        var threat = FirstThreat();
        if (_branch == 0 && threat?.Victim == Courier && _hand.GetChildren().OfType<CardTile>()
            .FirstOrDefault(tile => tile.Card.Definition.design_code == "TA-006") is { } armor)
        {
            _openingInstruction.Text = "点下方亮起的《重甲》。";
            SetOpeningMarker(armor);
            return;
        }
        if (threat?.Victim != Courier && Courier.Alive)
        {
            _openingTitle.Text = "传令兵暂时安全";
            _openingInstruction.Text = (threat == null ? "可以继续出牌。" :
                $"敌人现在盯着{threat.Victim.Name}。") + "\n结束回合时，未打出的手牌会弃掉。";
        }
        else
            _openingInstruction.Text = "你还可以加盾、治疗，或让同伴引开敌人。";
        SetOpeningMarker(null);
    }

    private string OpeningCardInstruction(CardInstance card)
    {
        var definition = card.Definition;
        if (definition.card_kind == CardDefinition.CardKind.Passive)
            return $"再点《{definition.display_name}》盖放，等条件满足时发动。";
        if (!RequiresUnitTarget(definition)) return $"再点《{definition.display_name}》继续。";
        if (_pendingCardTarget >= 0) return "再点同一个目标确认，也可以换目标。";
        return definition.target_kind == CardDefinition.TargetKind.Enemy
            ? "点一名敌人，先看出牌效果。"
            : "点一名同伴，先看出牌效果。";
    }
}
