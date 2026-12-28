using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>一帧已结算的战局。存档和画面数据同时生成，浏览其他路线时不读取活跃战场。</summary>
public sealed record ReliefMoment(int Parent, BattleSave Save, string Title, string Effect, string[] Changes,
    string Kind, string[] CardIds, string[] FocusIds, string Intent, string Route, BattleOutcome Outcome, int Defenses,
    ReliefLine[] Lines, int Act)
{
    public bool IsTest { get; init; }
}

public sealed record ReliefLine(string Speaker, string Text);

/// <summary>行动中的即时事件和最终状态差异分开记录。例：3 血受击倒下再复活，不能写成治疗 29。</summary>
internal sealed class ReliefMomentBuilder
{
    private readonly List<string> _cards = [], _focus = [], _changes = [];
    private readonly Dictionary<string, int> _hitHp = [];
    private string _title = "回合交接", _kind = "敌袭", _effect = "", _handler = "", _switch = "";
    private string[] _drawn = [];
    private readonly List<ReliefLine> _lines = [];

    public void Quote(string speaker, string text) => _lines.Add(new(speaker,text));

    public void Focus(string id) => _focus.Add(id);

    public void Event(string kind,string title,string effect,params string[] details)
    {
        _kind = kind;
        _title = title;
        _effect = effect;
        _changes.Add(effect);
        _changes.AddRange(details);
    }

    private static string Short(string name) => name.Replace("封存", "");
    private static string Health(string name, int from, int to) =>
        $"{Short(name)}　{from} → {to}" + (to <= 0 ? "　倒下" : " HP");

    public void Play(CardInstance card, UnitState? target, int? previousHp, bool cancelled)
    {
        var def = card.Definition;
        _title = def.display_name;
        _kind = def.card_kind == CardDefinition.CardKind.Passive ? "盖伏" : "出牌";
        _cards.Insert(0, def.id.ToString());
        if (target != null) _focus.Add(target.Id);
        if (cancelled) _effect = "效果被抵消";
        else
        {
            _handler = def.handler_key;
            if (_handler == "HEAL_PERCENT" && target != null && previousHp == target.MaxHp)
                _effect = $"{target.Name}　生命已满";
        }
    }

    public void EnemyPlay(CardInstance card, UnitState? target, bool cancelled)
    {
        _cards.Add(card.Definition.id.ToString());
        string effect = cancelled ? "被抵消" : target != null ? $" → {Short(target.Name)}" : "";
        _changes.Add($"敌方 · {card.Definition.display_name}{effect}");
    }

    public void Trigger(CardInstance card, PassiveEventContext? hit, UnitState? redirect)
    {
        var def = card.Definition;
        _cards.Add(def.id.ToString());
        var unit = hit?.SubjectUnit;
        var result = def.handler_key switch
        {
            "REDIRECT_ATTACK" when redirect != null && unit != null => $"{unit.Name} → {redirect.Name}",
            "CANCEL_DAMAGE" when unit != null => $"{unit.Name}免伤 {hit!.PendingDamage}",
            "SUBSTITUTION" when unit != null => $"{unit.Name}挡下致命伤并获得护盾",
            _ when def.design_code=="TP-010" => "封锁敌方普攻和技能",
            "REVIVE_WITH_PENALTY" when unit is { Alive: true } => _effect = $"{unit.Name}复活　{unit.Hp} HP",
            _ => "发动"
        };
        var side = card.OwnerId=="ai" ? "敌方 · " : "";
        _changes.Add($"{side}{def.display_name}　{result}");
    }

    public void Strike(bool enemy, UnitState actor, UnitState target, int damage, int counter, UnitState? covered = null)
    {
        _focus.Add(actor.Id);
        _focus.Add(target.Id);
        var loss = damage > 0 ? Health(target.Name, target.Hp + damage, target.Hp) : $"{Short(target.Name)}　未损失生命";
        if (_focus.Count == 2 || covered != null)
        {
            _kind = covered != null ? "接防" : enemy ? "敌袭" : "普攻";
            _title = covered != null ? $"{target.Name}接防" : Short(actor.Name) + (enemy ? "出击" : "普攻");
            _effect = loss;
        }
        if (covered != null) _changes.Add($"{target.Name}替{covered.Name}接防");
        _changes.Add($"{Short(actor.Name)} → {loss}");
        _hitHp[target.Id] = target.Hp;
        if (counter > 0)
        {
            _changes.Add("反伤　" + Health(actor.Name, actor.Hp + counter, actor.Hp));
            _hitHp[actor.Id] = actor.Hp;
        }
    }

    public void Skill(UnitState actor, string skill, UnitState? target = null, bool link = false)
    {
        _kind = "技能";
        _title = $"{actor.Name} · {skill}";
        _focus.Add(actor.Id);
        if (target != null) _focus.Add(target.Id);
        _effect = target == null ? (actor.TauntTurns>0 ? $"{actor.Name}嘲讽 {actor.TauntTurns} 回合" : $"{skill} {actor.SkillTurns} 回合")
            : link ? $"与{Short(target.Name)}共衰 {actor.LinkTurns} 回合"
            : "";
    }

    public void Draw(IReadOnlyList<CardInstance> cards) => _drawn = cards.Select(c => c.Definition.display_name).ToArray();
    public void Redirect(string from, string to) => _switch = $"首攻改选　{from} → {to}";

    public ReliefMoment Finish(int parent, BattleSave save, BattleSave? previous, IReadOnlyList<CardInstance> hand,
        string? attacker, string target, string intent, string route, BattleOutcome outcome, int defenses, int act, bool arrival)
    {
        if (previous == null)
        {
            _kind = "起点";
            _title = "换防令到了";
            _effect = attacker == null ? "三人共守北门" : $"{attacker}锁定{target}";
            _changes.Add($"起手 {hand.Count} 张　行动点 {save.ActionPoints}");
        }
        else if (!arrival)
        {
            if (_kind == "盖伏")
            {
                var placed = save.Passives.FirstOrDefault(p => p.OwnerId == "player" && p.Card.Id == _cards[0]
                    && !previous.Passives.Any(old => old.Card.InstanceId == p.Card.InstanceId));
                if (placed != null) _effect = $"盖入 {placed.SlotIndex + 1} 号战门";
            }
            CompareUnits(previous, save);
            if (_handler == "SELECT_FROM_PILES")
            {
                var added = hand.Where(c => !previous.PlayerDeck.Hand.Any(old => old.InstanceId == c.InstanceId))
                    .Select(c => c.Definition.display_name);
                var names = string.Join("、", added);
                _effect = names.Length == 0 ? "没有新牌入手" : $"取回　{names}";
            }
            if (_switch.Length > 0) _changes.Add(_switch);
            if (previous.Turn != save.Turn)
            {
                _changes.Add($"第 {save.Turn} 轮　抽牌 {_drawn.Length} 张");
                if (_drawn.Length > 0) _changes.Add(string.Join("、", _drawn));
            }
            else if (previous.ActionPoints > save.ActionPoints && _kind is "出牌" or "盖伏" or "普攻")
                _changes.Add($"行动点　{previous.ActionPoints} → {save.ActionPoints}");
        }
        if (_effect.Length == 0) _effect = _changes.FirstOrDefault() ?? (outcome == BattleOutcome.Playing ? "战况未变" : route);
        if (!_changes.Contains(_effect) && _kind is "技能" or "盖伏" or "出牌") _changes.Insert(0, _effect);
        return new(parent, save, _title, _effect, _changes.ToArray(), _kind, _cards.ToArray(),
            _focus.Distinct().ToArray(), intent, route, outcome, defenses, _lines.ToArray(), act);
    }

    private void CompareUnits(BattleSave previous, BattleSave save)
    {
        var oldSlots = previous.PlayerSlots.Concat(previous.EnemySlots);
        var slots = save.PlayerSlots.Concat(save.EnemySlots);
        int healed = 0;
        foreach (var (old, unit) in oldSlots.Zip(slots))
        {
            if (old == null || unit == null || old.DefinitionId != unit.DefinitionId) continue;
            string name = Short(unit.Name);
            int beforeHp = _hitHp.GetValueOrDefault(unit.DefinitionId, old.Hp);
            if (unit.Star != old.Star)
                _changes.Add($"{name}　{old.Star} → {unit.Star} 星");
            if (unit.Hp != beforeHp && beforeHp > 0)
            {
                _changes.Add(Health(name, beforeHp, unit.Hp));
                healed += Math.Max(0, unit.Hp - beforeHp);
            }
            if (unit.ShieldPoints != old.ShieldPoints)
                _changes.Add($"{name}　护盾 {unit.ShieldPoints - old.ShieldPoints:+0;-0}");
            if (unit.Attack != old.Attack)
            {
                string change = $"{name}　攻击 {old.Attack} → {unit.Attack}";
                if (_kind == "技能" && _effect.Length == 0) _effect = change;
                _changes.Add(change);
            }
        }
        if (_handler == "RECUPERATE")
        {
            _effect = $"全队共回复 {healed} HP";
            if (save.PlayerSlots.Any(u => u is { Hp: > 0 } && u.RuntimeFlags.Contains("rest_no_attack")))
                _changes.Add("本回合无法普攻");
        }
    }
}
