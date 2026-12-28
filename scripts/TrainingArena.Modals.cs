using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public partial class TrainingArena
{
	private sealed record BattleInputPreferences(bool DoubleRightSkill = true);

	private void SetupBattleDialogs()
	{
		var settings = N<AcceptDialog>("SettingsDialog");
		var options = settings.GetNode<VBoxContainer>("Settings");
		settings.Title = StoryRun.IsTraining && _scenario == null ? "训练场设置" : "战斗设置";
		settings.OkButtonText = "继续战斗";
		options.AddThemeConstantOverride("separation", 12);
		var motion = N<CheckButton>("ReducedCardMotion");
		options.MoveChild(motion, 0);
		var inputPath = System.IO.Path.Combine(PlayerDataFile.Folder, "battle_input.json");
		var input = PlayerDataFile.Read<BattleInputPreferences>(inputPath) ?? new BattleInputPreferences();
		_doubleRightSkill = new CheckButton
		{
			Name = "DoubleRightSkill", Text = "双击右键打开英雄技能", ButtonPressed = input.DoubleRightSkill,
			TooltipText = "在同一位我方英雄身上双击右键，打开技能列表"
		};
		_doubleRightSkill.Toggled += enabled =>
		{
			if (!PlayerDataFile.Write(inputPath, new BattleInputPreferences(enabled)))
			{
				_doubleRightSkill.SetPressedNoSignal(!enabled);
				SystemNotice.Instance?.Show("快捷操作设置未能保存，请重试。");
			}
			_lastRightHero = null;
			RefreshBattleInfo();
		};
		options.AddChild(_doubleRightSkill);
		options.MoveChild(_doubleRightSkill, 1);
		foreach (var option in options.GetChildren().OfType<CheckButton>())
		{
			option.AddThemeFontSizeOverride("font_size", 21);
			option.CustomMinimumSize = new(0, 48);
			option.AddThemeStyleboxOverride("normal", AcademyStyle.Panel(true, 10));
			option.MouseDefaultCursorShape = CursorShape.PointingHand;
		}
		// 训练工具与存档操作分行。剧情和竞技模式可分别收起不可用的按钮。
		void Row(string first, string second)
		{
			var left = N<Button>(first);
			var right = N<Button>(second);
			var row = new HBoxContainer { Name = first + "Row" };
			options.AddChild(row);
			row.AddThemeConstantOverride("separation", 12);
			foreach (var button in new[] { left, right })
			{
				button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
				button.Reparent(row, false);
			}
			void UpdateRow() => row.Visible = left.Visible || right.Visible;
			left.VisibilityChanged += UpdateRow;
			right.VisibilityChanged += UpdateRow;
			UpdateRow();
		}
		Row("OpenTestEditor", "ReloadLuaButton");
		Row("SaveManagerButton", "SaveExitButton");
		var reset = N<Button>("ResetButton");
		options.MoveChild(reset, options.GetChildCount() - 1);
		AcademyStyle.Button(reset, compact: true, destructive: true);
		if (!StoryRun.IsTraining || _scenario != null) reset.Text = "重新开始本场";
		if (_scenario != null) AcademyStyle.Button(N<Button>("SaveExitButton"), compact: true, destructive: true);

		var log = N<AcceptDialog>("LogDialog");
		log.Title = "战斗日志";
		log.OkButtonText = "返回战斗";
		var history = N<RichTextLabel>("LogText");
		history.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		history.AddThemeColorOverride("default_color", AcademyStyle.Paper);
		history.AddThemeFontSizeOverride("normal_font_size", 20);
		history.AddThemeFontSizeOverride("bold_font_size", 21);
		history.AddThemeConstantOverride("line_separation", 4);
		history.AddThemeConstantOverride("paragraph_separation", 10);
		history.AddThemeStyleboxOverride("normal", AcademyStyle.Panel(true, 18));
		N<AcceptDialog>("PileDialog").OkButtonText = "返回战斗";
		var skills = N<AcceptDialog>("SkillDialog");
		skills.OkButtonText = "暂不使用";
		AcademyStyle.Button(skills.GetOkButton(), compact: true, accent: AcademyStyle.Muted);
		N<ConfirmationDialog>("StarChoiceDialog").Title = "升星强化";
	}

	private void OpenBattleSettings()
	{
		if (_resolvingAction) return;
		var dialog = N<AcceptDialog>("SettingsDialog");
		dialog.PopupCenteredClamped(new(600, 0), .9f);
	}

	private void RestartFromBattleSettings()
	{
		if (_resolvingAction || _activePoses > 0) return;
		N<AcceptDialog>("SettingsDialog").Hide();
		if (_relief != null) ConfirmReliefExit(restart:true);
		else ResetTraining();
	}

	private void OpenBattleLog()
	{
		var dialog = N<AcceptDialog>("LogDialog");
		var size = GetViewportRect().Size;
		var height = Mathf.Clamp(196 + _logs.Sum(item => 36 + item.Entry.Length / 36 * 30), 340, 790);
		dialog.PopupCenteredClamped(new(Mathf.Min(940, Mathf.RoundToInt(size.X * .7f)), height), .9f);
		N<RichTextLabel>("LogText").ScrollToLine(0);
	}

	// 同回合的记录共用标题，保留最新 80 项，新的排在最前。
	private void AddLog(string entry)
	{
		_logs.Insert(0, (_turn, entry));
		if (_logs.Count > 80) _logs.RemoveAt(_logs.Count - 1);
		var text = new StringBuilder();
		int? previous = null;
		foreach (var (turn, message) in _logs)
		{
			if (previous != turn)
			{
				if (previous.HasValue) text.AppendLine();
				text.Append($"[color=#56ead1][b]第 {turn} 回合[/b][/color]");
				if (!previous.HasValue) text.Append("　[color=#b4c3d7]最新记录在上方[/color]");
				previous = turn;
			}
			text.Append('\n').Append(message);
		}
		N<RichTextLabel>("LogText").Text = text.ToString();
	}

	// 只预告由公开状态决定的数值。伏牌、随机抽牌和未揭示的选择留到结算时处理。
	private string SkillSituation(UnitState hero, int skill, UnitState? target)
	{
		switch (hero.Id)
		{
			case "hero_role_1":
				int count = _allies.Count(s => CardApi.Eligible(s.Unit) && s.Unit != hero);
				return count > 0 ? $"目前可保护 {count} 名队友" : "当前没有可保护的队友";
			case "hero_role_2":
				return hero.HasAttackedThisTurn && !CanAttack(hero) ? "本回合普攻已用，下一回合仍可享受加成" : "";
			case "hero_role_3":
				return _aiDeck.Hand.Count == 0 ? "对手空手，可获得免反伤" : $"对手还有 {_aiDeck.Hand.Count} 张手牌";
			case "hero_role_4" when skill == 1:
				return LinkWard(hero, false) is { } ally ? $"{ally.Name} 护盾 {ally.ShieldPoints} → {ally.ShieldPoints + 14}" : "没有可获得护盾的队友";
			case "hero_role_4" when target != null:
				return $"{target.Name} 攻击 {target.Attack} → {target.Attack - MarkLoss(target)}";
			case "hero_role_6":
				return $"穿盾真伤 {HeroEffects.Pierce(hero)} 点";
			case "hero_role_7":
				return _aiDeck.Hand.Count == 0 ? "对手空手，将预埋封印" : $"对手还有 {_aiDeck.Hand.Count} 张手牌";
			case "hero_role_8" when skill == 1:
				return $"命中 {_enemies.Count(s => CardApi.Eligible(s.Unit))} 名敌人，自身也会灼烧";
			default: return "";
		}
	}

	private void ShowSkillOptions(UnitState unit, int selectedSkill, int targetIndex)
	{
		var hero = (HeroDefinition)unit.Definition;
		var dialog = N<AcceptDialog>("SkillDialog");
		// 候选目标单独保留。取消对话框后，点击同一敌人也不会直接确认普攻。
		var target = targetIndex >= 0 && targetIndex < _enemies.Count ? _enemies[targetIndex].Unit : null;
		CancelSkillAim();
		dialog.Title = selectedSkill < 0 ? $"{unit.Name}的技能" : $"{unit.Name} · 确认释放";
		var list = N<VBoxContainer>("SkillList");
		Clear(list);
		// 先分配文字可用宽度。否则首次排版会按空控件的宽度折行，撑高弹窗。
		int width = Mathf.Clamp(Mathf.FloorToInt(GetViewportRect().Size.X * .88f), 392, 800);
		dialog.MinSize = new(width, 164);
		list.AddThemeConstantOverride("separation", 10);
		var shared = hero.skill_ids.Length > 1 ? "　两招共用冷却" : "";
		var info = new Label
		{
			Size = new(width - 52, 30),
			Text = $"行动力 {_ap}{shared}　Esc 取消",
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		info.AddThemeColorOverride("font_color", AcademyStyle.Gold);
		info.AddThemeFontSizeOverride("font_size", 20);
		list.AddChild(info);
		var rows = 0;
		for (int index = 0; index < hero.skill_ids.Length; index++)
		{
			if (selectedSkill >= 0 && selectedSkill != index) continue;
			rows++;
			var choice = index;
			var error = HeroSkillError(unit, choice, false, checkTarget: false);
			var needsTarget = hero.NeedsEnemy(choice);
			var useTarget = needsTarget && target != null && HeroSkillError(unit, choice, false, targetIndex).Length == 0;
			var action = error.Length > 0 ? error : useTarget ? $"确认释放 → {targetIndex + 1} 号位 · {target!.Name}"
				: needsTarget ? "选择敌人后确认" : "确认释放";
			var cooldown = hero.CooldownAt(unit.Star, HasPriestLeader, choice);
			var situation = error.Length == 0 ? SkillSituation(unit, choice, useTarget ? target : null) : "";
			var button = new Button
			{
				Size = new(width - 52, 130),
				Text = $"{(choice == 0 ? "Q" : "E")}  {hero.SkillName(choice)}　{hero.SkillCost(choice)} 费　冷却 {cooldown} 回合　·　{action}\n\n"
					+ hero.SkillText(choice, unit.Star) + (situation.Length > 0 ? $"\n本次　{situation}" : ""),
				Disabled = error.Length > 0,
				AutowrapMode = TextServer.AutowrapMode.WordSmart,
				Alignment = HorizontalAlignment.Left,
				CustomMinimumSize = new(0, 116),
				SizeFlagsVertical = SizeFlags.ExpandFill
			};
			var confirm = (selectedSkill >= 0 || hero.skill_ids.Length == 1) && (!needsTarget || useTarget);
			AcademyStyle.Button(button, compact: !confirm, primary: confirm);
			button.AddThemeFontSizeOverride("font_size", 20);
			button.AddThemeConstantOverride("line_spacing", 3);
			button.Pressed += () =>
			{
				if (button.Disabled || !dialog.Visible || !button.IsInsideTree() || !CanChooseSkill) return;
				dialog.Hide();
				if (_allyIndex < 0 || _allies[_allyIndex].Unit != unit || useTarget && _enemies[targetIndex].Unit != target)
				{
					BattleHint = "场上单位已变化，请重新选择";
					return;
				}
				if (needsTarget && !useTarget) { BeginSkillAim(unit, choice); return; }
				_enemyIndex = useTarget ? targetIndex : -1;
				ExecuteSkill(choice);
			};
			list.AddChild(button);
		}
		dialog.PopupCentered(new(width, 150 + rows * 138));
	}

	private void ShowPile(string title, IEnumerable<CardInstance> source)
	{
		var cards = source.ToList();
		var dialog = N<AcceptDialog>("PileDialog");
		var grid = N<GridContainer>("PileCards");
		var scroll = grid.GetParent<ScrollContainer>();
		Clear(grid);
		scroll.ScrollVertical = 0;
		dialog.Title = $"{title}　{cards.Count} 张";
		if (cards.Count == 0)
		{
			var empty = new Label { Text = $"{title}里还没有牌。", HorizontalAlignment = HorizontalAlignment.Center,
				SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(0, 92) };
			empty.AddThemeFontSizeOverride("font_size", 22);
			grid.Columns = 1;
			grid.AddChild(empty);
			dialog.PopupCenteredClamped(new(460, 210), .9f);
			return;
		}
		int width = (int)CardTile.NativeSize.X + grid.GetThemeConstant("h_separation");
		int height = (int)CardTile.NativeSize.Y + grid.GetThemeConstant("v_separation");
		int maxColumns = Mathf.Clamp((int)(GetViewportRect().Size.X * .78f - 76) / width, 1, 6);
		int neededRows = (cards.Count + maxColumns - 1) / maxColumns;
		grid.Columns = (cards.Count + neededRows - 1) / neededRows;
		foreach (var card in cards)
		{
			var tile = _cardScene.Instantiate<CardTile>();
			grid.AddChild(tile);
			tile.Setup(card);
			tile.CustomMinimumSize = CardTile.NativeSize;
			tile.CardChosen += ShowCardDetail;
		}
		var rows = Mathf.Min(3, (cards.Count + grid.Columns - 1) / grid.Columns);
		dialog.PopupCenteredClamped(new(width * grid.Columns + 64, rows * height + 106), .88f);
	}
}
