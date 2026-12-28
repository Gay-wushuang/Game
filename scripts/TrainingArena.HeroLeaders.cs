using System.Collections.Generic;
using System.Linq;

// 训练时，敌方同样由首发英雄带队。关卡敌人的资源仍由关卡规则决定。
public partial class TrainingArena
{
	private bool HeroLeaderActive(bool ai, string id) => ai
		? _battle.RuntimeStrings.GetValueOrDefault("enemy_leader") == id && _battle.RuntimeInts.GetValueOrDefault("enemy_leader_turns") > 0
		: _leaderId == id && _leaderTurns > 0;

	private void SetTrainingFormation(List<HeroCardInstance> team, bool ai)
	{
		int bonus = BattleRules.FormationDamage(team.Select(h => h.Definition));
		if (bonus == 0) return;
		_battle.RuntimeInts[ai ? "enemy_formation" : "player_formation"] = bonus;
		AddLog($"[color=ffdc8c]出战阵容[/color] {(ai ? "敌方" : "我方")}{BattleRules.FormationText(bonus)}，反伤和技能不变。");
	}

	private void ApplyEntryBonus(UnitState unit, bool ai)
	{
		if (ai && !IsTrainingDuel) return;
		if (_battle.RuntimeInts.TryGetValue(ai ? "enemy_formation" : "player_formation", out var bonus))
			unit.RuntimeInts["formation_damage"] = bonus;
		if (ai && !_battle.RuntimeStrings.ContainsKey("enemy_leader") && unit.Definition is HeroDefinition first)
		{
			_battle.RuntimeStrings["enemy_leader"] = unit.Id;
			_battle.RuntimeInts["enemy_leader_turns"] = first.CustomValue("leader_duration", 0).AsInt32();
			if (unit.Id == "hero_role_3") AssignFreeCard(true);
			AddLog($"[color=ffee88]敌方队长[/color] {unit.Name} 率先登场。");
		}
		if (ai && (HeroLeaderActive(true, "hero_role_1") ||
			_battle.RuntimeStrings.GetValueOrDefault("enemy_leader") == "hero_role_1" &&
			_enemies.Any(s => s.Unit is { Alive: true, Id: "hero_role_1", Star: >= 2 })))
		{
			unit.MaxHp += GuardHpBonus;
			unit.Hp += GuardHpBonus;
		}
		if (HeroLeaderActive(ai, "hero_role_2")) unit.RuntimeInts["leader_counter"] = 3;
		if (HeroLeaderActive(ai, "hero_role_5")) unit.ShieldPoints += 14;
		if (HeroLeaderActive(ai, "hero_role_6") && unit.Id == "hero_role_6") unit.RuntimeFlags.Add("leader_venom");
		if (HeroLeaderActive(ai, "hero_role_7") && unit.Id == "hero_role_7") ApplyMirage(ai);
	}

	private void TickLeader(bool ai)
	{
		if (ai)
		{
			int turns = _battle.RuntimeInts.GetValueOrDefault("enemy_leader_turns");
			if (turns > 0) _battle.RuntimeInts["enemy_leader_turns"] = turns - 1;
		}
		else if (_leaderTurns > 0) _leaderTurns--;
		if (!HeroLeaderActive(ai, "hero_role_2"))
			foreach (var s in ai ? _enemies : _allies) s.Unit?.RuntimeInts.Remove("leader_counter");
	}

	private void AssignFreeCard(bool ai = false)
	{
		var team = ai ? _enemies : _allies;
		var deck = ai ? _aiDeck : _deck;
		if (ai) _battle.RuntimeStrings.Remove("enemy_free");
		else _freeCardId = "";
		if (!HeroLeaderActive(ai, "hero_role_3") && !team.Any(s => s.Unit is { Alive: true, Id: "hero_role_3", Star: >= 2 })) return;
		var candidates = deck.Hand.Where(c => c.CanPlay && c.Definition.cost_mode == "FIXED" && c.CurrentCost() > 0).ToArray();
		if (candidates.Length == 0) return;
		var free = candidates[_battle.Random.Next(candidates.Length)];
		if (ai) _battle.RuntimeStrings["enemy_free"] = free.InstanceId;
		else _freeCardId = free.InstanceId;
	}

	// 旧档记录的是牌定义，新档记录实例，防止同名复制牌抢走免费次数。
	private bool IsPlayerFree(CardInstance card) => card.InstanceId == _freeCardId || card.Definition.id.ToString() == _freeCardId;

	private void ConsumeEnemyFreeCard(CardInstance card, UnitState? source)
	{
		if (_battle.RuntimeStrings.GetValueOrDefault("enemy_free") == card.InstanceId) _battle.RuntimeStrings.Remove("enemy_free");
		else if (IsScoutFree(card, source)) source!.FreeSelfCards--;
	}
}
