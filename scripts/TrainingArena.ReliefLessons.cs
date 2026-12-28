using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    // 提示只读取当前选择。玩家先出手时，旧提示随选择一起作废。
    private Timer? _coachTimer;
    private readonly HashSet<string> _heardLessons = [];
    private bool _coachIdle;

    private void ResetReliefCoach()
    {
        _coachTimer?.Stop();
        _heardLessons.Clear();
    }

    private void CoachRelief()
    {
        _coachTimer?.Stop();
        if (!_guide.ShowHints || BattleInputLocked || _reliefPick != null || _choosingOrder) return;
        _coachIdle = _pendingCard == null && _pendingHero == null && _allyIndex < 0;
        if (_coachIdle && (_turn != 1 || _heardLessons.Contains("opening"))) return;
        if (!_coachIdle) _heardLessons.Add("opening");
        if (_coachTimer == null)
        {
            _coachTimer = new Timer { Name = "ReliefCoach", OneShot = true, IgnoreTimeScale = true };
            AddChild(_coachTimer);
            _coachTimer.Timeout += OfferReliefHint;
        }
        // 给开场对白和快速换目标留出时间，不追着每次点击说话。
        _coachTimer.Start(_coachIdle ? 5.4 : .38);
    }

    private void OfferReliefHint()
    {
        if (_relief == null || !_guide.ShowHints || BattleInputLocked || _reliefPick != null ||
            _activePoses > 0 || _passiveGate.Expanded || GetViewport().GuiIsDragging() ||
            GetChildren().OfType<Window>().Any(w => w.Visible)) return;
        if (_speech.ActiveCount > 0)
        {
            _coachTimer!.Start(.45);
            return;
        }
        var (key, speaker, text) = ReliefHint();
        if (speaker == null || !_heardLessons.Add(key)) return;
        // 教学不记入日志或剧情树，后续正式对白可以立刻覆盖。
        _speech.Say(speaker, text);
    }

    private (string Key, UnitSlot? Speaker, string Text) ReliefHint()
    {
        var team = _allies.Where(s => s.Unit?.Alive == true).ToArray();
        var iron = team.FirstOrDefault(s => s.Unit!.Id == IronId);
        var priest = team.FirstOrDefault(s => s.Unit!.Id == PriestId);
        var scout = team.FirstOrDefault(s => s.Unit!.Id == ScoutId);
        var fan = team.FirstOrDefault(s => s.Unit!.Id == FanId);
        var voice = iron ?? priest ?? scout ?? team.FirstOrDefault();
        var chosen = _allyIndex >= 0 ? _allies[_allyIndex] : null;
        var actor = chosen?.Unit;
        if (_pendingHero != null) return ("slot", voice, "挑个空位，站过来。");
        if (_coachIdle)
        {
            if (_act >= 2 && _heroBag.Count > 0) return ("opening",voice,"左边还有人等着上场。");
            if (_act == 3) return ("opening",voice,"留心。对面也有牌。");
            if (_act == 2) return ("opening",voice,"先打谁，得想清楚。");
            return scout != null && FirstThreat()?.Victim == scout.Unit && _deck.Hand.Any(c => c.Definition.design_code == "TA-006")
                ? ("opening",scout,"能把那件甲拖给我吗？")
                : ("opening",voice,"点张牌，先看能帮谁。");
        }

        if (_pendingCard is { } card)
        {
            var code = card.Definition.design_code;
            if (actor is { Alive:true } && chosen != null)
            {
                if (code == "TA-003" && actor.Hp == actor.MaxHp) return ("full",chosen,"我没伤。看看别人？");
                if (code == "TA-003" && chosen == iron && actor.Hp*5 <= actor.MaxHp*2 &&
                    ProjectAction(out var healed,out _) && healed != null && healed.Hp*5 > healed.MaxHp*2)
                    return ("armor",iron,"治好我，甲会松些。");
                if (!Caged && code is "TA-003" or "TA-006" && FirstThreat() is { } old &&
                    ProjectAction(out var after,out _) && FirstThreat(after) is { } next && next.Target != old.Target)
                    return ("retarget",next.Target,"这么一来，他会冲我来。");
                if (code == "TA-002" && actor.Star is 0 or 3) return ("growth",chosen,"选攻击，还是生命？");
                if (code == "TA-010" && actor.HasAttackedThisTurn) return ("more",chosen,"拿剑，我还能再打。");
                if (code is "TA-003" or "TA-006") return ("preview",chosen,"再点我就用，换人也行。");
            }
            if (code == "TA-005" && _enemyIndex >= 0)
                return ("hit",voice,"再点他，出牌不吃反伤。");
            string words = code switch
            {
                "TA-002" => "点个同伴，给他升星。",
                "TA-003" => "谁有伤？点他看能治多少。",
                "TA-005" => "点个敌人，试试伤害。",
                "TA-006" => "试着把甲拖给被盯上的人。",
                "TA-008" => $"现在用，下轮起手{_ap+1}点。",
                "TA-009" => "打得更狠，挨得也疼。",
                "TA-010" => "多砍一剑，记得留1点。",
                "TA-013" => "刚用过的牌也能找回。",
                "TA-017" => "下一张主动牌能省点。",
                "TA-023" when team.Any(s=>s.Unit!.LinkTurns > 0) => "斩断牵连，两边都疼。",
                "TA-023" => "先看有谁被绑在一起。",
                "TA-027" => "要出手，趁休息前。",
                "TP-001" => "小心反伤先耗掉它。",
                "TP-004" => "趁还站着，先盖下它。",
                "TP-009" when team.Length < 2 => "只剩我，没人能接防。",
                "TP-009" => "再点一次，等他出手。",
                "TP-010" => "困得住人，拦不住牌。",
                "TP-025" => "留到致命那一下。",
                _ => card.Definition.card_kind == CardDefinition.CardKind.Passive ? "再点它，盖好等机会。" :
                    $"这张要花{EffectiveCost(card)}点。",
            };
            var speaker = code switch
            {
                "TA-005" or "TA-009" or "TA-010" => fan ?? voice,
                "TA-006" or "TP-001" or "TP-009" or "TP-025" => iron ?? voice,
                "TA-002" or "TA-008" or "TA-013" => scout ?? voice,
                _ => priest ?? voice
            };
            return (code,speaker,words);
        }

        if (chosen == null || actor is not { Alive:true }) return default;
        if (_enemyIndex >= 0 && _enemies[_enemyIndex].Unit is { Alive:true } enemy)
        {
            if (actor.Id == PriestId && actor.Cooldown == 0 && actor.CeasefireTurns == 0)
                return ("mark",chosen,"点技能，我能削弱他。");
            if (!CanAttack(actor) || _ap < 1) return default;
            int loss = PreviewHpDamage(actor,Retaliation(actor,enemy));
            if (loss >= actor.Hp && !HasReliefPassive("CANCEL_DAMAGE") &&
                !HasReliefPassive("SUBSTITUTION") && !HasReliefPassive("REVIVE_WITH_PENALTY"))
                return ("fatal",chosen,"这一剑，我怕回不来。");
            if (loss > 0 && HasReliefPassive("CANCEL_DAMAGE")) return ("block",chosen,"反伤也会耗掉异议。");
            if (loss > 0 && PreviewHpDamage(enemy,BattleRules.CalculateAttackValue(actor,enemy)) >= enemy.Hp)
                return ("last",chosen,$"能补刀，我也掉{loss}血。");
            var relation = BattleRules.GetRelation(actor.Type,enemy.Type);
            return relation switch
            {
                "克制" => ("strong",chosen,"我克他，反伤减半。"),
                "被克制" => ("weak",chosen,"他克我，反伤更重。"),
                _ => ("strike",chosen,"再点他，我就出手。")
            };
        }
        if (actor.Id == IronId && actor.Cooldown == 0 && actor.CeasefireTurns == 0)
            return ("taunt",chosen,"点技能，我来引开他。");
        if (actor.Id == PriestId && actor.Cooldown == 0 && actor.CeasefireTurns == 0)
            return ("aim",chosen,"先指给我看，要削弱谁？");
        if (actor.Id == FanId && actor.Cooldown == 0 && actor.CeasefireTurns == 0)
            return ("blood",chosen,"开血价？会更疼哦。");
        if (!CanAttack(actor)) return ("spent",chosen,"这轮我出不了手了。");
        if (_ap < 1) return ("zero",chosen,"没力气了，找找零费牌。");
        return ("attack",chosen,"普攻花1点。点谁？");
    }
}
