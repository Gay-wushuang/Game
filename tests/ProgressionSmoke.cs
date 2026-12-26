using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ProgressionSmoke : Node
{
    public override async void _Ready()
    {
        const string profileVariable = "RULE_EVOLUTION_PROFILE_PATH";
        var originalPath = System.Environment.GetEnvironmentVariable(profileVariable);
        var sandbox = Directory.CreateTempSubdirectory("rule-evolution-progression-");
        var exitCode = 0;
        try
        {
            System.Environment.SetEnvironmentVariable(profileVariable, sandbox.FullName);
            await Run();
            GD.Print("PROGRESSION_SMOKE_OK");
        }
        catch (Exception error)
        {
            GD.PushError($"PROGRESSION_SMOKE_FAILED: {error}");
            exitCode = 1;
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(profileVariable, originalPath);
            sandbox.Delete(recursive: true);
            GetTree().Quit(exitCode);
        }
    }

    private async Task Run()
    {
        var cards = CardCatalog.Load().ToArray();
        var starter = DeckPresetStore.Starter(cards);
        var before = PlayerProgress.Read();
        var owned = PlayerProgress.OwnedCards(cards, before);
        Check(before.Supplies == PlayerProgress.StartingSupplies && starter.CardIds.All(owned.Contains), "初始补给或初始卡组不可用");
        Check(owned.Count > starter.CardIds.Count && owned.Count < cards.Length, "初始收藏缺少组牌余地或没有可招募卡");
        var recruit = cards.Where(card => card.card_kind == CardDefinition.CardKind.Active && !owned.Contains(card.id.ToString()))
            .OrderBy(PlayerProgress.CardPrice).First();
        var recruitId = recruit.id.ToString();
        var deck = new DeckPreset { Name = "补给烟测", CardIds = [..starter.CardIds] };
        var removed = cards.First(card => starter.CardIds.Contains(card.id.ToString()) && card.card_kind == recruit.card_kind);
        deck.CardIds.Remove(removed.id.ToString());
        deck.CardIds.Add(recruitId);
        Check(!DeckPresetStore.Save(deck, cards), "未招募卡可以直接保存进卡组");

        var shop = GD.Load<PackedScene>("res://scenes/shop_ui.tscn").Instantiate<ShopUi>();
        AddChild(shop);
        await Frame();
        Press(Find<Button>(shop, $"Offer_{recruit.design_code}"));
        Press(Find<Button>(shop, "PurchaseButton"));
        var confirm = shop.GetNode<ConfirmationDialog>("RecruitConfirm");
        Check(confirm.Visible, "招募没有弹出确认窗口");
        confirm.EmitSignal(AcceptDialog.SignalName.Confirmed);
        confirm.Hide();
        await Frame();
        var afterRecruit = before.Supplies - PlayerProgress.CardPrice(recruit);
        Check(PlayerProgress.Read().Supplies == afterRecruit && PlayerProgress.OwnedCards(cards).Contains(recruitId), "招募未持久化或扣费错误");
        Check(!PlayerProgress.TryRecruit(recruitId, cards, out _) && PlayerProgress.Read().Supplies == afterRecruit, "重复购买扣费");
        var expensive = cards.First(card => card.rarity == 5 && !owned.Contains(card.id.ToString()));
        Check(!PlayerProgress.TryRecruit(expensive.id.ToString(), cards, out _) &&
            PlayerProgress.Read().Supplies == afterRecruit, "余额不足时仍可招募或扣费");
        Check(DeckPresetStore.Save(deck, cards) && DeckPresetStore.All(cards).Any(preset => preset.CardIds.Contains(recruitId)), "已招募卡无法编入卡组");
        shop.QueueFree();
        await Frame();

        Check(PlayerProgress.CompleteBattle("story", "1", BattleOutcome.PlayerVictory, 3, "play-1").Length > 0, "主线胜利缺少补给");
        Check(PlayerProgress.Read().Supplies == afterRecruit + 22, "主线首通+速通奖励数值错误");
        Check(PlayerProgress.CompleteBattle("story", "1", BattleOutcome.PlayerVictory, 3, "play-1").Length == 0, "同一局重复结算");
        Check(PlayerProgress.CompleteBattle("story", "1", BattleOutcome.PlayerVictory, 3, "play-2").Length > 0 &&
            PlayerProgress.Read().Supplies == afterRecruit + 27, "真实重打应发普通补给");
        Check(PlayerProgress.CompleteBattle("arena", "rookie", BattleOutcome.EnemyVictory, 3, "loss-1").Length == 0, "战败不应产生物资");
        Check(PlayerProgress.TryAward("medal:supplies:1", 70) && PlayerProgress.TryAward("medal:supplies:1", 70) &&
            PlayerProgress.Read().Supplies == afterRecruit + 97, "勋章补给重复发放");

        var hero = GD.Load<TrainingContent>("res://data/training_content.tres").heroes.OrderBy(item => item.character_number).First();
        var lab = GD.Load<PackedScene>("res://scenes/lab_ui.tscn").Instantiate<LabUi>();
        AddChild(lab);
        await Frame();
        Press(Find<Button>(lab, "Research_assault"));
        var researchDialog = lab.GetNode<ConfirmationDialog>("ResearchConfirm");
        Check(researchDialog.Visible, "研发没有弹出确认窗口");
        researchDialog.EmitSignal(AcceptDialog.SignalName.Confirmed);
        researchDialog.Hide();
        await Frame();
        var afterFirstRank = afterRecruit + 97 - PlayerProgress.ResearchPrice(1);
        Check(PlayerProgress.Read().Supplies == afterFirstRank, "一阶研发花费错误");
        Check(PlayerProgress.TryResearch(hero, "assault", out _) && !PlayerProgress.TryResearch(hero, "assault", out _), "二阶上限失效");
        var unit = new HeroCardInstance(hero).Deploy();
        var attack = unit.Attack;
        PlayerProgress.ApplyResearch(unit);
        PlayerProgress.ApplyResearch(unit);
        Check(unit.Attack == attack + 4, "二阶攻击加成缺失或重复应用");
        Check(!PlayerProgress.TryEquip(hero, "ward", out _), "未研发路线可配置");
        Check(PlayerProgress.TryResearch(hero, "ward", out _) && PlayerProgress.TryEquip(hero, "ward", out _), "护盾研发或换装失败");
        var otherDeployment = new HeroCardInstance(hero).Deploy();
        PlayerProgress.ApplyResearch(otherDeployment);
        Check(otherDeployment.Attack == attack && otherDeployment.ShieldPoints == 16, "两个研发增益错误叠加");
        Check(unit.Attack == attack + 4 && unit.ShieldPoints == 0, "旧部署单位被基地换装反向修改");
        lab.QueueFree();
        await Frame();

        StoryRun.StartTraining();
        BattleScenarioSession.Clear();
        await CheckActualHeroDeployment(hero, expectedShield: 16);
        Check(StoryRun.OpenSlot(1) && StoryRun.SelectStage(1), "无法创建研发验证用故事档案");
        await CheckActualHeroDeployment(hero, expectedShield: 16);
        BattleScenarioSession.Start(new BattleScenario("标准模式研发验证", SceneRouter.Scenes.ModeSelect)
        {
            EnemyMonsterPaths = StoryRun.Stages[0].Enemies,
        });
        await CheckActualHeroDeployment(hero, expectedShield: 0);
        BattleScenarioSession.Clear();
        CheckLegacyMigration(cards, deck);
        GD.Print("[PASS] 招募、卡组所有权、奖励幂等、研发付费消耗和独占配置");
    }

    private static void CheckLegacyMigration(CardDefinition[] cards, DeckPreset deck)
    {
        var oldFolder = Path.Combine(PlayerDataFile.Folder, "legacy");
        var oldDeck = new DeckPreset { Id = "legacy_grandfathered", Name = deck.Name, CardIds = deck.CardIds };
        System.Environment.SetEnvironmentVariable("RULE_EVOLUTION_PROFILE_PATH", oldFolder);
        Check(PlayerDataFile.Write(Path.Combine(oldFolder, "decks.json"), new { ActiveId = oldDeck.Id, Presets = new[] { oldDeck } }),
            "无法建立用于迁移测试的旧卡组");
        Check(StoryRun.OpenSlot(1) && StoryRun.SelectStage(1) &&
            StoryRun.RecordOutcome(BattleOutcome.PlayerVictory, 3, 30).Saved && StoryRun.CopySlot(1, 2), "无法建立用于迁移测试的旧故事档案");
        Check(DeckPresetStore.Active(cards).Id == oldDeck.Id, "旧卡组在初次迁移时不可使用");
        Check(PlayerProgress.EnsureProfile() && PlayerProgress.Read().Supplies == PlayerProgress.StartingSupplies + 18, "旧故事多档案录入了重复首通奖励");
        Check(DeckPresetStore.Delete(oldDeck.Id) && DeckPresetStore.IsPlayable(cards, oldDeck.CardIds),
            "移除旧卡组后错误地收回了已迁移锦囊");
        StoryRun.StartTraining();
    }

    private async Task CheckActualHeroDeployment(HeroDefinition hero, int expectedShield)
    {
        var arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        AddChild(arena);
        await Frame();
        Press(arena.GetNode<Button>("%HeroBag"));
        var choice = arena.GetNode<VBoxContainer>("%HeroList").GetChildren().OfType<Button>()
            .First(button => button.Text.Contains(hero.display_name, StringComparison.Ordinal));
        Press(choice);
        var slot = arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0);
        slot.Activate();
        Check(slot.Unit is { } deployed && deployed.Id == hero.id.ToString() &&
            deployed.ShieldPoints == expectedShield, $"真实部署的研发护盾应为 {expectedShield}");
        await ToSignal(GetTree().CreateTimer(.8), SceneTreeTimer.SignalName.Timeout);
        arena.QueueFree();
        await Frame();
    }

    private Task Frame() => WaitFrame();
    private async Task WaitFrame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static T Find<T>(Node node, string name) where T : Node =>
        node.FindChild(name, recursive: true, owned: false) as T ?? throw new InvalidOperationException($"控件不存在：{name}");
    private static void Press(Button button)
    {
        Check(!button.Disabled, $"按钮不可操作：{button.Name}");
        button.EmitSignal(Button.SignalName.Pressed);
    }
    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
