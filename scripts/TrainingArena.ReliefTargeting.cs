using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
    private sealed record ReliefPick(UnitSlot[] Options, UnitState Attacker, UnitState Target, TaskCompletionSource<int> Result);
    private ReliefPick? _reliefPick;
    private static readonly Color Danger = new("ff795f");
    private static readonly Color Plan = new("ffd687");

    // 触发背刺后，交给下方真人物的点击区。结算锁保持有效，不能在响应期间多打一张牌。
    private async Task<int> ChooseReliefDefender(UnitSlot[] targets, PassiveEventContext current)
    {
        var pick = new ReliefPick(targets, current.SourceUnit!, current.AttackTarget!, new());
        _reliefPick = pick;
        _speech.Clear();
        BattleHint = $"背刺发动　·　点选一位同伴替{pick.Target.Name}挡下这一击";
        RefreshBattleInfo();
        RefreshReliefHud();
        try { return await pick.Result.Task; }
        finally
        {
            _reliefPick = null;
            foreach (var slot in targets) slot.SetSelected(false);
            RefreshBattleInfo();
            RefreshReliefHud();
        }
    }

    private void PickReliefDefender(UnitSlot slot)
    {
        if (_reliefPick is not { } pick) return;
        if (pick.Options.Contains(slot)) pick.Result.TrySetResult(slot.SlotIndex);
        else ShowInputMistake($"选另一名同伴接防。{pick.Target.Name}正被瞄准。");
    }

    private bool HasReliefPassive(string key) =>
        _battle.Passives.Any(p => p.OwnerId == "player" && p.Card.Definition.handler_key == key);

    private string ReliefHit(UnitState a, UnitState d)
    {
        int hit = PreviewHpDamage(d, BattleRules.CalculateAttackValue(a, d));
        if (hit > 0 && HasReliefPassive("CANCEL_DAMAGE")) return "异议抵消";
        if (hit >= d.Hp && HasReliefPassive("SUBSTITUTION")) return "替身挡下致命伤";
        if (hit >= d.Hp && _battle.Passives.Any(p=>p.OwnerId=="player" && p.Card.Definition.design_code=="TP-004"))
            return "倒下后复活";
        return hit >= d.Hp ? $"{d.Hp} → 0　致命" : $"{d.Hp} → {d.Hp-hit} HP";
    }

    private void DrawReliefPick(ReliefPick pick)
    {
        _objective.Text = "《背刺》发动　·　选人接防";
        _forecast.Text = $"{pick.Attacker.Name} → {pick.Target.Name}";
        _lesson.Visible = !UseReliefOpening;
        _lesson.Text = "比较两人的剩余生命，点亮起的角色接防。";
        _forecast.AddThemeColorOverride("font_color", AcademyStyle.Gold);
        foreach (var slot in _allies.Where(s => s.Unit?.Alive == true))
        {
            bool option = pick.Options.Contains(slot);
            slot.SetSelected(option);
            slot.SetBattleIntent(option ? "点此接防　" + ReliefHit(pick.Attacker, slot.Unit!) : "原目标", option ? AcademyStyle.Mint : Danger);
        }
    }

    private sealed record Threat(UnitSlot Source, UnitSlot Target, UnitState Attacker, UnitState Victim)
    {
        public string Name => Attacker.Name.Replace("封存", "");
    }

    // 只复制评分、反伤与减伤读取的公开数值。预览不提交行动，也不消耗卡牌或随机序列。
    private static UnitState ForecastCopy(UnitState original)
    {
        var copy = new UnitState {
            Definition = original.Definition, Name = original.Name, Type = original.Type, Star = original.Star,
            Hp = original.Hp, MaxHp = original.MaxHp, Attack = original.Attack, ShieldPoints = original.ShieldPoints,
            TauntTurns = original.TauntTurns, DamageTakenMultiplier = original.DamageTakenMultiplier,
            CanRetaliate = original.CanRetaliate, RetaliationRatio = original.RetaliationRatio
        };
        copy.RuntimeFlags.UnionWith(original.RuntimeFlags);
        foreach (var entry in original.RuntimeInts) copy.RuntimeInts[entry.Key] = entry.Value;
        return copy;
    }

    private Threat? FirstThreat(UnitState? ally = null, UnitState? enemy = null)
    {
        if (_battle.IsFinished) return null;
        UnitState? Project(UnitSlot slot) =>
            ally != null && slot == _allies[_allyIndex] ? ally :
            enemy != null && slot == _enemies[_enemyIndex] ? enemy : slot.Unit;
        var ready = _enemies.Where(s => CanAttack(s.Unit, nextTurn:true));
        var best = BestTrainingAttack(ready, Project, freshTurn:true);
        return best.Score > 0 ? new(best.Attacker, best.Defender, best.Attacker.Unit!, Project(best.Defender)!) : null;
    }

    private bool ProjectAction(out UnitState? ally, out UnitState? enemy)
    {
        ally = enemy = null;
        if (_pendingCard is { } card && _allyIndex >= 0 && card.Definition.handler_key is "APPLY_SHIELD" or "HEAL_PERCENT")
        {
            ally = ForecastCopy(_allies[_allyIndex].Unit!);
            bool armor = card.Definition.handler_key == "APPLY_SHIELD";
            int gain = CardApi.Round(ally.MaxHp * ParamFloat(card.Definition, "max_hp_ratio", armor ? .2f : .15f));
            if (armor) ally.ShieldPoints += gain;
            else ally.Hp = Math.Min(ally.Hp + gain, ally.MaxHp);
            return true;
        }
        if (_enemyIndex < 0 || _enemies[_enemyIndex].Unit is not { Alive:true } target) return false;
        if (_pendingCard?.Definition.handler_key == "DEAL_DAMAGE")
        {
            enemy = ForecastCopy(target);
            int amount = Param(_pendingCard.Definition, "damage", 25);
            DamageResolution.Apply(new(null, enemy, _pendingCard, amount), DamageResolution.ModifyNormalDamage(enemy, amount, _battle.Turn));
            return true;
        }
        if (_pendingCard != null || _skillAim != null || _allyIndex < 0 ||
            !CanPreviewReliefAttack(_allies[_allyIndex].Unit)) return false;
        var attacker = _allies[_allyIndex].Unit!;
        var counter = Retaliation(attacker, target);
        // 反伤会提前触发己方伤害响应，此时只预告当前锁定，不提前翻开伏牌。
        if (counter > 0 && (HasReliefPassive("CANCEL_DAMAGE") || PreviewHpDamage(attacker, counter) >= attacker.Hp)) return false;
        enemy = ForecastCopy(target);
        ally = ForecastCopy(attacker);
        var attack = BattleRules.CalculateAttackValue(attacker, target);
        DamageResolution.Apply(new(ally, enemy, null, attack), DamageResolution.ModifyNormalDamage(enemy, attack, _battle.Turn));
        DamageResolution.Apply(new(enemy, ally, null, counter), DamageResolution.ModifyNormalDamage(ally, counter, _battle.Turn));
        return true;
    }

    private bool Caged => _battle.Passives.Any(p => p.OwnerId=="player" && p.Card.Definition.design_code=="TP-010");
    private string CageIntent => _act==3 ? "囚笼待发　·　敌方仍能出牌" : "囚笼待发　·　本轮敌人无法普攻";

    private string ReliefIntent()
    {
        if (Caged) return CageIntent;
        if (FirstThreat() is not { } hit) return "敌方暂无攻击";
        return $"{hit.Name} → {hit.Victim.Name}　" +
            (CanRedirect ? "背刺可改向" : ReliefHit(hit.Attacker, hit.Victim));
    }

    private bool CanRedirect => HasReliefPassive("REDIRECT_ATTACK") && _allies.Count(s => s.Unit?.Alive == true) > 1;

    private bool CanPreviewReliefAttack(UnitState? actor) => _ap > 0 && !PlayerHeroesRestricted && CanAttack(actor);

    private bool ReliefSkillReady(UnitState actor, int index = 0) =>
        HeroSkillError(actor, index, false, checkTarget:false).Length == 0;

    private bool HasReliefLink => _battle.PlayerUnits.Concat(_battle.EnemyUnits).Any(u => u.LinkTurns > 0);

    // 只称为预计接防。必须等实际出剑，且轮初的目标仍然存活，才会在 RecordReliefAttack 记数。
    private UnitState? ReliefWard(Threat hit) =>
        _act == 1 && !Caged && !CanRedirect && _watchTarget >= 0 && _watchTarget != hit.Target.SlotIndex &&
        hit.Target.SlotIndex is 0 or 1 && _allies[_watchTarget].Unit is { Alive:true } ward ? ward : null;

    private bool FatalFirstHit(Threat hit) => !Caged && !CanRedirect &&
        !HasReliefPassive("CANCEL_DAMAGE") && !HasReliefPassive("SUBSTITUTION") &&
        !HasReliefPassive("REVIVE_WITH_PENALTY") &&
        PreviewHpDamage(hit.Victim, BattleRules.CalculateAttackValue(hit.Attacker, hit.Victim)) >= hit.Victim.Hp;

    private void DrawReliefThreat()
    {
        var now = FirstThreat();
        bool projected = ProjectAction(out var ally, out var enemy) && !_turnPreview.Visible;
        var hit = projected ? FirstThreat(ally,enemy) : now;
        if (projected && enemy is { Alive:false } && (_act==2 || _enemyIndex==1))
        {
            _forecast.Text = _act==2 ? (_enemyIndex==0 ? "预计夺回名册　·　门卫将追来" : "预计开通近路　·　书记将追来") : "预计击破圣像";
            _forecast.AddThemeColorOverride("font_color", AcademyStyle.Mint);
            return;
        }
        if (Caged)
        {
            _forecast.Text = CageIntent;
            _forecast.AddThemeColorOverride("font_color", AcademyStyle.Mint);
            return;
        }
        if (hit == null)
        {
            _forecast.Text = projected ? "预计敌方暂不普攻" : "敌方暂无攻击";
            _forecast.AddThemeColorOverride("font_color", AcademyStyle.Mint);
            return;
        }
        var when = _pendingCard != null ? "出牌后" : "普攻后";
        var after = ReliefHit(hit.Attacker, hit.Victim);
        var tone = CanRedirect ? AcademyStyle.Mint : after.Contains("致命") ? Danger : Plan;
        hit.Source.SetBattleIntent((projected ? "预览" : "首攻") + "   →   " + hit.Victim.Name, tone);
        string role = ReliefWard(hit) != null ? "接防" : "锁定";
        hit.Target.SetBattleIntent(CanRedirect ? "背刺待命 · 可改向" : $"{role}　{after}", tone);
        _forecast.Text = projected && now != null && hit.Target != now.Target
            ? $"{when}改选　{now.Victim.Name} → {hit.Victim.Name}"
            : (projected ? when + "　" : "首攻　") + $"{hit.Name} → {hit.Victim.Name}";
        _forecast.AddThemeColorOverride("font_color", tone);
        // 普通首攻已在双方分镜显示。改选、停攻或即将完成战斗等变化继续留在目标栏。
        if (UseCompactReliefHud && (!projected || now?.Target == hit.Target)) _forecast.Hide();
    }
}
