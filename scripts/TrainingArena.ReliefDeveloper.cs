using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    private int _reliefTestReturn;

    // 每个节点都是可载入的测试快照。打开总图时，仅生成快照，不结算战斗。
    private List<ReliefPoint> ReliefTestPoints(int offset)
    {
        var points = new List<ReliefPoint>();
        var bell = new Dictionary<(bool Crossed, bool Ledger, bool Courier), int>();
        int libraryForFailures = 0;
        var chapter = _relief!;
        var opening = _points[0];

        int Add(int parent, Journey journey, int survivors, string title, string effect,
            BattleOutcome outcome = BattleOutcome.Playing, int defeated = -1, bool pursuerDown = false, bool timeout = false)
        {
            bool IsAlive(int slot) => (survivors & (1 << slot)) != 0;
            if (journey.Act == 3)
            {
                int carrier = journey.OrderHolder switch { IronId => 0, PriestId => 1, FanId => 3, _ => 2 };
                journey = journey with { OrderDelivered = IsAlive(carrier) };
            }
            bool final = outcome != BattleOutcome.Playing && (journey.Act == 3 || outcome != BattleOutcome.PlayerVictory);
            if (final)
            {
                var ending = ReliefEnding.Resolve(outcome, journey.Act, IsAlive(0), IsAlive(1), IsAlive(2),
                    journey.Joined, IsAlive(3), journey.Ledger, journey.Crossed, pursuerDown, journey.Rescued,
                    journey.OrderDelivered);
                title = ending.Title;
                effect = ending.Story;
            }
            var scenario = chapter.Scenario(journey.Act, journey.Ledger);
            var save = ReliefTestSave(journey, survivors, scenario.Rules, scenario.EnemyMonsterPaths);
            if (defeated >= 0)
            {
                var enemy = save.EnemySlots[defeated]!;
                enemy.Hp = enemy.ShieldPoints = 0;
                enemy.DeathHandled = true;
            }
            if (journey.Act == 1 && journey.ScoutBreak)
            {
                save.EnemySlots[0]!.Hp = 0;
                save.EnemySlots[0]!.DeathHandled = true;
            }
            if (pursuerDown)
            {
                save.EnemySlots[0]!.Hp = 0;
                save.EnemySlots[0]!.DeathHandled = true;
            }
            if (timeout) save.Turn = scenario.Rules.RoundLimit;
            int defenses = journey.Act == 1 && journey.Crossed ? 3 : 0;
            var moment = new ReliefMoment(parent, save, title, effect,
                [effect, "开发用快照，测试结果不写入进度。"], "测试", [], [],
                outcome == BattleOutcome.Playing ? scenario.Rules.Description : title,
                title, outcome, defenses, [], journey.Act) { IsTest = true };
            int index = offset + points.Count;
            points.Add(new(moment, title, "", -1, defenses == 3 ? 0 : -1, [],
                journey with { Test = true }, opening.Seed, "开发测试局面。可从战局树返回实战节点。"));
            return index;
        }

        foreach (var (journey, survivors, gate, gateEffect) in new[]
        {
            (new Journey(Crossed: true), 7, "双人岗哨", "两次接防成功，书库门卫来不及加盾。"),
            (new Journey(ScoutBreak: true), 7, "斥候破阵", $"传令兵击倒北门门卫，书库书记少 {chapter.ScoutAdvantage} 生命。"),
            (new Journey(), 7, "北门换防", "击破北门圣像，三人继续前进。"),
            (new Journey(), 3, "未送达的军令", "传令兵阵亡。圣像倒下，幸存者前往书库。"),
            (new Journey(OrderHolder: IronId, CourierLossReported: true), 3, "带令接防", "传令兵阵亡。荆铁带着交接的军令进入书库。")
        })
        {
            int gateResult = Add(0, journey, survivors, gate, gateEffect, BattleOutcome.PlayerVictory,
                defeated: journey.Crossed ? -1 : 1);
            var book = journey with { Act = 2 };
            int library = Add(gateResult, book, survivors, "无灯书库", "先破书记夺名册，或先破门卫开近路。");
            if (gate == "北门换防") libraryForFailures = library;
            foreach (bool ledger in new[] { true, false })
            {
                var route = book with { Ledger = ledger };
                int bookResult = Add(library, route, survivors, ledger ? "夺回名册" : "近路开通",
                    ledger ? "门卫将追到钟楼。" : "书记将追到钟楼。战间多回复生命。",
                    BattleOutcome.PlayerVictory, defeated: ledger ? 0 : 1);
                int arrival = Add(bookResult, route with { Act = 3 }, survivors, "晨钟",
                    survivors == 7 || journey.OrderHolder == IronId ? "军令送达。敌方开始使用防御锦囊。" : "军令遗失，钟楼圣像获得额外护盾。");
                if (!journey.ScoutBreak && journey.OrderHolder == ScoutId)
                    bell.Add((journey.Crossed, ledger, survivors == 7), arrival);
            }
        }

        // 按同一套结局判定取各条剧情的代表局面。
        for (int act = 1; act <= 3; act++)
        {
            int parent = act switch { 2 => libraryForFailures, 3 => bell[(false, true, true)], _ => 0 };
            var journey = new Journey(Act: act, Ledger: act == 3);
            Add(parent, journey, 0, "", "", BattleOutcome.EnemyVictory);
            Add(parent, journey, 7, "", "", BattleOutcome.EnemyVictory, timeout: true);
        }

        void Win(int survivors, bool joined = false, bool ledger = true, bool crossed = false,
            bool cleared = false, bool rescued = false)
        {
            // 传令兵可能在晨钟阵亡。此处减员用例从送令失败的钟楼进场。
            bool courierArrived = (survivors & 4) != 0;
            int parent = bell[(crossed, ledger, courierArrived)];
            Add(parent, new Journey(3, crossed, Ledger: ledger, Joined: joined, Rescued: rescued),
                survivors, "", "", BattleOutcome.PlayerVictory, defeated: 1, pursuerDown: cleared);
        }

        Win(4);                         // 只有传令兵
        Win(8, joined: true);           // 只有椿偶
        Win(9, joined: true);           // 荆铁与椿偶
        Win(1);
        Win(2);
        Win(6);
        Win(5);
        Win(3);
        Win(7, joined: true);           // 椿偶出战后阵亡
        Win(15, joined: true, crossed: true, cleared: true);
        Win(7, rescued: true);
        Win(7, ledger: false);
        Win(7, cleared: true);
        Win(7);
        return points;
    }

    private BattleSave ReliefTestSave(Journey journey, int survivors, BattleRuleset rules, IReadOnlyList<string> foes)
    {
        var chapter = _relief!;
        var heroes = new[] { IronId, PriestId, ScoutId, FanId };
        var startingHp = new[] { chapter.IronStart, chapter.PriestStart, chapter.CourierStart };
        var slots = new List<UnitSave?>();
        for (int slot = 0; slot < (journey.Joined ? 4 : 3); slot++)
        {
            var unit = new HeroCardInstance(FindHero(heroes[slot])!).Deploy();
            int hp = slot < startingHp.Length ? startingHp[slot] : unit.MaxHp;
            if (journey.Act > 1)
                hp += chapter.RestHp * (journey.Act - 1) + (journey.Act == 3 && !journey.Ledger ? chapter.ShortcutHp : 0);
            unit.Hp = (survivors & (1 << slot)) != 0 ? System.Math.Min(unit.MaxHp, hp) : 0;
            unit.DeathHandled = !unit.Alive;
            slots.Add(SaveUnit(unit));
        }
        var enemies = foes.Select(path => FromMonster(_reliefFoes[path])).ToArray();
        if (journey.Act == 1)
        {
            enemies[0].Hp = enemies[0].MaxHp = chapter.GuardHp;
            enemies[0].Attack = chapter.GuardAttack;
            enemies[1].Hp = enemies[1].MaxHp = chapter.StatueHp;
            enemies[1].Attack = chapter.StatueAttack;
        }
        else SetLaterReliefEnemies(journey, journey.OrderDelivered, enemies[0], enemies[1]);

        List<CardSave> Cards(IEnumerable<string> codes, string owner) => codes
            .Select(code => content.cards.Single(card => card.design_code == code))
            .Select(definition => SaveCard(new CardInstance(definition, owner))).ToList();

        var cards = Cards(chapter.Cards(journey.Act), "player");
        var hand = cards.Take(rules.PlayerDraw).ToList();
        foreach (var card in hand) card.FaceUp = true;
        bool priestAlive = (survivors & 2) != 0;
        return new BattleSave
        {
            DummyMode = false,
            ActionPoints = rules.PlayerStartingAp,
            ActionPointsMaximum = rules.PlayerStartingAp,
            EnemyActionPoints = rules.EnemyStartingAp,
            LeaderId = priestAlive ? PriestId : "on_watch",
            LeaderTurns = priestAlive ? FindHero(PriestId)!.CustomValue("leader_duration", 0).AsInt32() : 0,
            PlayerSlots = slots,
            EnemySlots = enemies.Select(SaveUnit).ToList(),
            PlayerHeroBagIds = journey.Act > 1 && !journey.Joined ? [FanId] : [],
            PlayerDeck = new() { Hand = hand,
                Draw = cards.Skip(rules.PlayerDraw).Reverse().ToList() },
            EnemyDeck = new() { Draw = Cards(rules.EnemyCardCodes, "ai") },
            SelectedDeckIds = cards.Select(card => card.Id).ToList()
        };
    }
}
