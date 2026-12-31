using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
	private string HeroSkillError(UnitState hero, int skill, bool ai, int targetIndex = -1, bool checkTarget = true)
	{
		if (_battle.IsFinished || !hero.Alive || hero.Definition is not HeroDefinition def ||
			(uint)skill >= def.skill_ids.Length) return "技能不可用";
		string owner = ai ? "ai" : "player";
		var targets = ai ? _allies : _enemies;
		if (_battle.HeroActionsRestricted(owner)) return "囚笼生效，不能使用英雄技能";
		if (hero.RuntimeInts.GetValueOrDefault("dormant") > 0) return "沉寂中，不能使用技能";
		if (hero.CeasefireTurns > 0) return $"沉默 {hero.CeasefireTurns} 回合";
		if (hero.Cooldown > 0) return $"冷却 {hero.Cooldown} 回合";
		if ((ai ? _battle.EnemyActionPoints : _ap) < def.SkillCost(skill)) return $"行动力不足，需要 {def.SkillCost(skill)} 点";
		if (hero.Id == "hero_role_6" && (hero.HasAttackedThisTurn || !CanAttack(hero))) return "需要本回合的首次普攻";
		if (hero.Id == "hero_role_7")
		{
			var opponent = ai ? _deck : _aiDeck;
			if (opponent.Hand.Count == 1) return "封印须给对方保留一张手牌";
			if (opponent.Hand.Count > 0 && opponent.Hand.All(c => c.IsTemporaryCopy)) return "没有可放逐的非临时手牌";
			if (_battle.RuntimeInts.ContainsKey($"mirage_seal:{opponent.OwnerId}")) return "封印已准备";
		}
		if (hero.Id == "hero_role_3" && (ai ? _aiDeck : _deck).Hand.Count >= DeckState.HandLimit
			&& (ai ? _deck : _aiDeck).Hand.Count == 0 && !CanAttack(hero)) return "手牌已满，且本回合无法攻击";
		if (def.NeedsEnemy(skill) || hero.Id == "hero_role_8")
		{
			if (!targets.Any(s => CardApi.Eligible(s.Unit))) return "没有可选的敌方目标";
			if (def.NeedsEnemy(skill) && checkTarget &&
				((uint)targetIndex >= targets.Count || !CardApi.Eligible(targets[targetIndex].Unit))) return "请选择存活的敌人";
		}
		return "";
	}

	private static int MarkLoss(UnitState target) => Math.Min(Math.Max(0, 3 - target.AttackRestore), target.Attack);

	// 技能入口只扣一次费用。交互和 AI 在最终提交前复查目标、沉默、囚笼和冷却。
	private void ApplyHeroSkill(UnitState hero, int skill, int targetIndex, bool ai)
	{
		var def = (HeroDefinition)hero.Definition;
		var owner = ai ? _aiDeck : _deck;
		var opponent = ai ? _deck : _aiDeck;
		var foes = ai ? _allies : _enemies;
		var target = def.NeedsEnemy(skill) ? foes[targetIndex].Unit! : null;
		int cost = def.SkillCost(skill);
		if (ai) _battle.EnemyActionPoints -= cost;
		else _battle.PlayerActionPoints = _ap -= cost;
		switch (hero.Id)
		{
			case "hero_role_1":
				hero.TauntTurns = hero.Star >= 5 ? 3 : 2;
				break;
			case "hero_role_2":
				hero.SkillTurns = 2;
				break;
			case "hero_role_3":
				if (opponent.Hand.Count > 0)
				{
					if (!_battle.PreventsDiscard(opponent.OwnerId)) opponent.Discard(opponent.Hand[0]);
				}
				else hero.RuntimeFlags.Add("feather_guard");
				DrawWithResponses(owner, 1);
				break;
			case "hero_role_4":
				if (skill == 0)
				{
					// 再次标记刷新持续时间，不能靠重复减攻叠出过量返还。
					int down = MarkLoss(target!);
					target!.Attack -= down;
					target.AttackRestore += down;
					target.DebuffTurns = 2;
				}
				else
				{
					hero.LinkedEnemy = targetIndex;
					hero.LinkTurns = 2;
					if (LinkWard(hero, ai) is { } ward) ward.ShieldPoints += 14;
				}
				hero.Hp = Math.Min(hero.MaxHp, hero.Hp + CardApi.Round(hero.MaxHp * (hero.Star >= 5 ? .1f : .05f)));
				break;
			case "hero_role_5":
				hero.RuntimeInts["jade_turns"] = hero.Star >= 5 ? 3 : 2;
				AddStone(hero);
				foreach (var ally in ai ? _enemies : _allies)
					if (CardApi.Eligible(ally.Unit)) ally.Unit!.ShieldPoints += 5;
				break;
			case "hero_role_6":
				hero.HasAttackedThisTurn = true;
				var venomHit = HeroEffects.Pierce(hero);
				DamageResolution.Apply(new(hero, target!, null, venomHit, "TRUE", BypassShield: true), venomHit);
				if (target!.Alive) HeroEffects.Inflict(target, hero, "venom", 3, 2, 2);
				hero.RuntimeFlags.Add(hero.Star >= 5 ? "weaken_next" : "dormant_next");
				break;
			case "hero_role_7":
				int limit = hero.Star >= 5 ? 2 : 1;
				if (opponent.Hand.Count == 0) _battle.RuntimeInts[$"mirage_seal:{opponent.OwnerId}"] = limit;
				else SealCards(opponent, opponent.Hand, limit);
				break;
			case "hero_role_8":
				if (skill == 0) HeroEffects.Inflict(target!, hero, "sunburn", hero.Star >= 5 ? 8 : 6, 2);
				else
				{
					foreach (var foe in foes.Where(s => CardApi.Eligible(s.Unit)))
						HeroEffects.Inflict(foe.Unit!, hero, "sunburn", 4, 2);
					HeroEffects.Inflict(hero, hero, "sunburn", 4, 2);
				}
				break;
		}
		hero.Cooldown = def.CooldownAt(hero.Star, HeroLeaderActive(ai, "hero_role_4"), skill);
		if (HeroLeaderActive(ai, "hero_role_8") && _battle.RuntimeInts.GetValueOrDefault($"sun_flare:{owner.OwnerId}") != _turn)
		{
			var choices = foes.Where(s => CardApi.Eligible(s.Unit)).ToArray();
			if (choices.Length > 0)
			{
				HeroEffects.Inflict(choices[_battle.Random.Next(choices.Length)].Unit!, hero, "sunburn", 3, 1);
				_battle.RuntimeInts[$"sun_flare:{owner.OwnerId}"] = _turn;
			}
		}
	}

	private async Task CastHeroSkill(UnitSlot slot, int skill, int targetIndex, bool ai)
	{
		if (slot.Unit is not { Definition: HeroDefinition def } u || HeroSkillError(u, skill, ai, targetIndex).Length != 0) return;
		var opponent = ai ? _deck : _aiDeck;
		var own = ai ? _aiDeck : _deck;
		var enemyHand = opponent.Hand.Count;
		var priorAp = ai ? _battle.EnemyActionPoints : _ap;
		string aimed = def.NeedsEnemy(skill) ? $" → {(ai ? _allies : _enemies)[targetIndex].Unit!.Name}" : "";
		using var before = CaptureEffects();
		ApplyHeroSkill(u, skill, targetIndex, ai);
		string label = ai ? "敌方技能" : "我方技能";
		AddLog($"[color=ffce88]{label}[/color] {u.Name} · {def.SkillName(skill)}{aimed}　{def.SkillCost(skill)} 费　冷却 {u.Cooldown} 回合");
		var changes = DisplayEffectChanges(before);
		if (u.Id == "hero_role_3" && u.RuntimeFlags.Contains("feather_guard")) changes.Add("本回合下次普攻免反伤");
		if (u.Id == "hero_role_6") changes.Add(u.Star >= 5 ? "下回合普攻减半" : "下回合沉寂");
		if (u.Id == "hero_role_7" && enemyHand == 0) changes.Add("封印等待下次正常抽牌");
		if (changes.Count > 0) AddLog($"[color=ffe5a1]技能效果[/color] {string.Join("　", changes)}");
		if (!ai)
		{
			if (_relief != null)
			{
				RecordReliefSkill(u, skill);
				BattleHint = $"{u.Name} · {def.SkillName(skill)}已施放{aimed}";
				RefreshReliefHud();
			}
			_enemyIndex = -1;
			foreach (var s in _enemies.Concat(_allies)) s.ClearActionPreview();
			RefreshAll();
		}
		await slot.PlaySkillPose();
		if (enemyHand > 0 && opponent.Hand.Count == 0) await CheckHandEmpty(opponent);
		await CheckActionPointsZero(own.OwnerId, priorAp);
		await MarkDefeated();
		if (!ai) RefreshAll();
	}

	// 每次普攻只拆分一次，各自结算自己的减伤和护盾。反伤和锦囊不转移。
	private static int WardShare(int raw) => CardApi.Round(raw * .35f);

	private static (UnitSlot? Guard, int Share) JadeWard(UnitState target, int raw, IEnumerable<UnitSlot> row)
	{
		if (!target.CountsForOutcome || raw <= 0) return (null, 0);
		var guard = row.FirstOrDefault(s => s.Unit is { Alive: true, Id: "hero_role_5" } u &&
			u.Id != target.Id && u.RuntimeInts.GetValueOrDefault("jade_turns") > 0);
		return guard == null ? (null, 0) : (guard, WardShare(raw));
	}

	private UnitState? LinkWard(UnitState caster, bool ai) =>
		(ai ? _enemies : _allies).Select(s => s.Unit).Where(u => CardApi.Eligible(u) && u != caster)
			.MinBy(u => (float)u!.Hp / u.MaxHp);

	private static void AddStone(UnitState u) =>
		u.RuntimeInts["jade_stacks"] = Math.Min(u.Star >= 2 ? 4 : 3, u.RuntimeInts.GetValueOrDefault("jade_stacks") + 1);

	private void SealCards(DeckState deck, IEnumerable<CardInstance> pool, int count)
	{
		var candidates = pool.Where(c => deck.Hand.Contains(c) && !c.IsTemporaryCopy).ToList();
		int sealedCount = 0;
		while (sealedCount < count && deck.Hand.Count > 1 && candidates.Count > 0)
		{
			int index = _battle.Random.Next(candidates.Count);
			deck.Exile(candidates[index]);
			candidates.RemoveAt(index);
			sealedCount++;
		}
		AddLog($"[color=b399ff]蜃之封印[/color] {(deck == _deck ? "我方" : "敌方")}放逐 {sealedCount} 张手牌。");
	}

	private void ApplyHeroOnHit(UnitState attacker, UnitState defender, bool ai, int damage)
	{
		if (damage <= 0 || !defender.Alive || !defender.CountsForOutcome) return;
		if (defender.Id == "hero_role_5") AddStone(defender);
		if (attacker.Id == "hero_role_6")
		{
			int count = attacker.RuntimeFlags.Remove("leader_venom") ? 2 : 1;
			HeroEffects.Inflict(defender, attacker, "venom", 3, 2, count);
			AddLog($"[color=7ee9ae]鸩毒[/color] {defender.Name} 身上有 {defender.RuntimeInts["venom"]} 层。");
		}
		if (attacker.Id == "hero_role_7") ApplyMirage(ai);
	}

	private void ApplyMirage(bool ai)
	{
		string enemy = ai ? "player" : "ai";
		if (_battle.RuntimeFlags.Add($"mirage_fee:{enemy}"))
		{
			_battle.IncreaseNextActiveCost(enemy, 1);
			AddLog($"[color=b399ff]蜃影[/color] {(ai ? "我方" : "敌方")}下一张主动锦囊加 1 费。");
		}
	}

	private void TickHeroEnd(List<UnitSlot> row)
	{
		foreach (var slot in row)
		{
			if (slot.Unit is not { } unit) continue;
			unit.RuntimeFlags.Remove("feather_guard");
			if (!unit.Alive) continue;
			if (!HeroEffects.Ailments.Any(k => unit.RuntimeInts.GetValueOrDefault(k) > 0)) continue;
			using var before = CaptureEffects();
			foreach (string key in HeroEffects.Ailments)
			{
				var hits = HeroEffects.TakeTicks(unit, key);
				foreach (var (amount, source) in hits)
				{
					if (!unit.Alive) break;
					var owner = _allies.Concat(_enemies).Select(s => s.Unit).FirstOrDefault(u =>
						u != null && (source == "self" ? u == unit : u.Id == source && !row.Any(x => x.Unit == u)));
					var loss = ApplyCardDamage(new(owner, unit, null, amount, "STATUS"), amount);
					string shield = loss.AbsorbedByShield > 0 ? $"护盾吸收 {loss.AbsorbedByShield}。" : "";
					AddLog($"[color=ffbb88]{(key == "venom" ? "鸩毒" : "灼烧")}[/color] {unit.Name} 受到 {loss.FinalHpDamage} 点伤害。{shield}");
				}
			}
			DisplayEffectChanges(before);
		}
	}
}
