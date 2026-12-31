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
        if (_pendingCard != null && _pendingCard.Definition.design_code is not ("TA-006" or "TA-003") ||
            _pendingCard == null && _allyIndex >= 0) return true;
        return slot == _allies[2] || FirstThreat() is { } next && (slot == next.Source || slot == next.Target) ||
            ProjectAction(out var ally, out var enemy) && FirstThreat(ally, enemy)?.Target == slot ||
            _allyIndex >= 0 && slot == _allies[_allyIndex];
    }

    private Label _turnPreview = null!;

    private void BuildReliefOpening(Control overlay)
    {
        _openingMarker = new Control { Name = "ReliefOpeningMarker", MouseFilter = MouseFilterEnum.Ignore, ZIndex = 80 };
        overlay.AddChild(_openingMarker);
        _openingMarker.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _openingMarker.Draw += DrawReliefOpeningMarker;
        _openingMarker.Hide();

        // 贴在回合键上方。只在玩家准备交棒时解释后果，不拦截按键或额外确认。
        _turnPreview = new Label {
            Name = "ReliefTurnPreview", MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            HorizontalAlignment = HorizontalAlignment.Right, GrowHorizontal = GrowDirection.Begin,
            GrowVertical = GrowDirection.Begin, ZIndex = 82
        };
        _turnControl.AddChild(_turnPreview);
        _turnPreview.AnchorLeft = _turnPreview.AnchorRight = 1;
        _turnPreview.OffsetBottom = _turnPreview.OffsetTop = -3;
        _turnPreview.AddThemeFontSizeOverride("font_size", 20);
        _turnPreview.AddThemeFontOverride("font", new FontVariation {
            BaseFont = _turnPreview.GetThemeFont("font"), VariationEmbolden = .55f
        });
        var paper = BattleDecoration.Panel(new Color("081323f8"), 6);
        paper.BorderWidthRight = 5;
        paper.BorderColor = AcademyStyle.Gold;
        paper.ContentMarginLeft = paper.ContentMarginRight = 14;
        _turnPreview.AddThemeStyleboxOverride("normal", paper);
        var end = N<Button>("EndTurnButton");
        end.MouseEntered += ToggleTurnForecast;
        end.MouseExited += ToggleTurnForecast;
        end.FocusEntered += ToggleTurnForecast;
        end.FocusExited += ToggleTurnForecast;
    }

    private void ToggleTurnForecast()
    {
        if (!IsInsideTree() || _relief == null || _allies.Count < 3 || _allies[2].Unit == null) return;
        RefreshReliefTurnPreview();
        if (BattleInputLocked || !HasBattleSelection || _reliefPick != null) return;
        // 交棒时敌我名条要指向同一组真实目标。移开鼠标，仍能比较刚才选的那一手。
        if (UseReliefOpening) RefreshReliefOpening(true);
        foreach (var slot in _allies.Concat(_enemies)) slot.SetBattleIntent("", Colors.Transparent);
        _forecast.Visible = !UseReliefOpening;
        DrawReliefThreat();
    }

    private void RefreshReliefTurnPreview()
    {
        var end = N<Button>("EndTurnButton");
        bool show = !BattleInputLocked && _activePoses == 0 && !GetViewport().GuiIsDragging()
            && (end.IsHovered() || end.HasFocus(true));
        if (show != _turnPreview.Visible)
        {
            _turnPreview.Visible = show;
            foreach (var slot in _allies.Concat(_enemies)) slot.SetTurnPreview(show);
        }
        if (!_turnPreview.Visible) return;
        // EndTurn 会先取消未确认的预览，故必须看真实首攻，不能用 ProjectAction。
        var hit = FirstThreat();
        bool fatal = hit != null && FatalFirstHit(hit);
        string forecast = Caged ? CageIntent : hit == null ? "敌方暂无普攻" :
            CanRedirect ? $"《背刺》待命 · 可替{hit.Victim.Name}接防" :
            $"现在结束　{hit.Name} → {hit.Victim.Name}　{ReliefHit(hit.Attacker,hit.Victim)}";
        string hand = _battle.PreventsDiscard("player") ? "保留手牌" : $"弃掉 {_deck.Hand.Count} 张手牌";
        string note = _pendingCard != null || _pendingHero != null || _enemyIndex >= 0 || _skillAim != null || _choosingOrder
            ? "取消未确认的操作" :
            _turn >= _rules.RoundLimit ? "最后一轮" :
            _act == 3 ? "敌方出牌可能改变预告" :
            StandardAttackLimit > 1 ? "敌人可能再攻一次" : $"剩余 {_ap} AP 不保留";
        _turnPreview.Text = $"{forecast}\n{note}　·　{hand}";
        _turnPreview.AddThemeColorOverride("font_color", fatal ? new Color("ffb696") : AcademyStyle.Paper);
    }

    private CardTile? ReliefHandTile(string code) => _hand.GetChildren().OfType<CardTile>()
        .FirstOrDefault(tile => tile.Card.Definition.design_code == code && tile.Card.CanPlay &&
            EffectiveCost(tile.Card) <= _ap && (tile.Card.Definition.card_kind != CardDefinition.CardKind.Passive ||
            _battle.PassiveLimitError(tile.Card).Length == 0 && _battle.NextPassiveGateIndex("player") >= 0));

    private void SetOpeningMarker(Control? target)
    {
        if (target == _openingTarget) return;
        if (IsInstanceValid(_openingTarget))
        {
            _openingTarget!.ItemRectChanged -= _openingMarker.QueueRedraw;
            _openingTarget.VisibilityChanged -= _openingMarker.QueueRedraw;
            if (_openingTarget is UnitSlot old) old.SetLessonFocus(false);
        }
        _openingTarget = target;
        if (IsInstanceValid(target))
        {
            target!.ItemRectChanged += _openingMarker.QueueRedraw;
            target.VisibilityChanged += _openingMarker.QueueRedraw;
            if (target is UnitSlot slot) slot.SetLessonFocus(true);
        }
        _openingMarker.Visible = target != null && target is not UnitSlot;
        _openingMarker.QueueRedraw();
    }

    private void DrawReliefOpeningMarker()
    {
        if (!IsInstanceValid(_openingTarget) || !_openingTarget!.IsVisibleInTree()) return;
        var target = _openingTarget;
        var xform = _openingMarker.GetGlobalTransformWithCanvas().AffineInverse() * target.GetGlobalTransformWithCanvas();
        var gold = AcademyStyle.Gold;
        var ink = BattleDecoration.Ink;
        if (target is CardTile)
        {
            var p = xform * new Vector2(target.Size.X * .5f, -5);
            _openingMarker.DrawColoredPolygon([p+new Vector2(-20,-23),p+new Vector2(20,-23),p+Vector2.Down*6],ink);
            _openingMarker.DrawColoredPolygon([p+new Vector2(-14,-20),p+new Vector2(14,-20),p],gold);
        }
        var bounds = new Rect2(Vector2.Zero,target.Size).Grow(3);
        Vector2[] corners = [bounds.Position, new(bounds.End.X,bounds.Position.Y), bounds.End, new(bounds.Position.X,bounds.End.Y)];
        for (int i = 0; i < corners.Length; i++)
        {
            var point = corners[i];
            Vector2[] edge = [xform * point.MoveToward(corners[(i+3)%4],20), xform * point,
                xform * point.MoveToward(corners[(i+1)%4],20)];
            _openingMarker.DrawPolyline(edge, ink, 8, true);
            _openingMarker.DrawPolyline(edge, gold, 4, true);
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
        bool showStatus = !simple || _resolvingAction ||
            _allyIndex >= 0 && _pendingCard == null ||
            _pendingCard is { Definition.design_code: not ("TA-006" or "TA-003") };
        _status.SelfModulate = showStatus && _reliefPick == null ? Colors.White : Colors.Transparent;
        _turnControl.SetOpeningQuiet(simple && (_branch <= 0 || _pendingCard != null));
        N<Button>("EndTurnButton").TooltipText = "";
        SetOpeningMarker(null);
        if (!simple) return;

        void Cue(string title, string instruction, Control? focus = null)
        {
            _openingTitle.Text = title;
            _openingInstruction.Text = instruction;
            if (focus != null) SetOpeningMarker(focus);
        }
        if (_turnPreview.Visible && _pendingCard is { } held && !BattleInputLocked)
        {
            Cue($"《{held.Definition.display_name}》尚未打出", "现在结束会放弃这张牌。\n移开鼠标可继续预览。");
            return;
        }
        if (_choosingOrder) { Cue("交接军令",OrderHandoffHint(),_orderCandidate); return; }
        if (_reliefPick != null)
        {
            Cue("背刺 · 选人接防",$"点亮起的同伴，替{_reliefPick.Target.Name}接这一剑。");
            return;
        }
        if (_resolvingAction || _activePoses > 0) { Cue("北门第三夜", "正在结算…"); return; }
        var threat = FirstThreat();
        if (_pendingCard is { Definition.design_code:"TA-006" or "TA-003" } card)
        {
            string name = card.Definition.display_name;
            bool armor = card.Definition.design_code == "TA-006";
            int cost = EffectiveCost(card);
            if (_allyIndex < 0)
            {
                bool rescue = Courier.Alive && threat?.Victim == Courier && FatalFirstHit(threat);
                var who = rescue ? "右下方的传令兵" : armor ? "一名同伴" : "受伤的同伴";
                Cue($"{name}　·　{cost} AP", $"点{who}预览。\n可换人，右键取消。",rescue ? _allies[2] : null);
                return;
            }
            var slot = _allies[_allyIndex];
            var unit = slot.Unit!;
            string effect = "";
            if (ProjectAction(out var after, out _) && after != null)
            {
                var next = FirstThreat(after);
                if (!armor && unit.Hp == unit.MaxHp) effect = "生命已满，可以换人。";
                else if (!Caged && next != null && threat != null && next.Target != threat.Target)
                    effect = $"敌人会改打{next.Victim.Name}。";
                else if (!Caged && next != null) effect = $"首攻仍指向{next.Victim.Name}。";
            }
            Cue($"预览 · AP {_ap} → {_ap-cost}",$"{effect}\n再点{unit.Name}确认，右键取消。",slot);
            return;
        }
        if (_pendingCard != null)
        {
            var c = _pendingCard;
            bool passive = c.Definition.card_kind == CardDefinition.CardKind.Passive;
            Cue($"{c.Definition.display_name} · {(passive ? "伏牌" : "主动")} {EffectiveCost(c)} AP",
                OpeningCardInstruction(c),RequiresUnitTarget(c.Definition) ? null : ReliefHandTile(c.Definition.design_code));
            return;
        }
        if (_allyIndex >= 0)
        {
            Cue(_skillAim != null ? "选择技能目标" : _allies[_allyIndex].Unit!.Name, ReliefLesson());
            return;
        }
        if (!Courier.Alive) { Cue("击破圣像", "传令兵已倒下。可继续，或从战局树回到上一手。",_treeButton); return; }
        if (CanRedirect && !Caged)
        {
            Cue("背刺已盖好", RedirectInstruction());
            return;
        }
        if (CourierCanFinishGuard && threat?.Victim == Courier)
        {
            Cue($"门卫只剩 {_enemies[0].Unit!.Hp} 血", "点传令兵，再点门卫看反伤。\n也可以先护住他。", _allies[2]);
            return;
        }
        if (threat != null && FatalFirstHit(threat))
        {
            var aid = ReliefHandTile("TA-006") ?? ReliefHandTile("TA-003");
            var trap = _allies.Count(s=>s.Unit?.Alive==true)>1 ? ReliefHandTile("TP-009") : null;
            if (threat.Victim == Courier && aid != null && (!_journey.ScoutBreak || trap == null))
            {
                Cue("护住传令兵", $"{threat.Name}这一剑能击倒他。\n点《{aid.Card.Definition.display_name}》看看能否救他。",aid);
                return;
            }
            if (trap != null)
            {
                Cue($"{threat.Victim.Name}有危险", "试试《背刺》，出剑时换人接防。",trap);
                return;
            }
            Cue($"{threat.Victim.Name}有危险",ReliefRiskAdvice(threat));
            return;
        }
        if (threat != null && ReliefWard(threat) is { } ward)
        {
            Cue($"{threat.Victim.Name}替{ward.Name}接防",
                $"若结束回合，预计 {ReliefHit(threat.Attacker,threat.Victim)}。\n未打出的手牌会弃掉。");
            return;
        }
        Cue("北门换防", ReliefLesson());
    }

    private void ShowInputMistake(string reason)
    {
        BattleHint = reason;
        if (UseReliefOpening || _reliefPick != null) _status.SelfModulate = Colors.White;
    }

    private string OpeningCardInstruction(CardInstance card)
    {
        var definition = card.Definition;
        if (definition.design_code == "TP-009") return _allies.Count(s => s.Unit?.Alive == true) switch
        {
            1 => "只剩一人在场，没人能接防。",
            2 => "再点《背刺》盖放。出剑时由另一位同伴自动接防。",
            _ => "再点《背刺》盖放。\n敌人出剑时，再选人接防。"
        };
        if (definition.card_kind == CardDefinition.CardKind.Passive)
            return $"再点《{definition.display_name}》盖放，等条件满足时发动。";
        if (!RequiresUnitTarget(definition)) return $"再点《{definition.display_name}》继续。";
        if (_pendingCardTarget >= 0 || _enemyIndex >= 0) return "再点同一目标确认，或右键取消。";
        return definition.target_kind == CardDefinition.TargetKind.Enemy
            ? "点敌人预览伤害。出牌不吃反伤。"
            : "点一名同伴，先看出牌效果。";
    }
}
