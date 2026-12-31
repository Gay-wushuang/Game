using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>章内随查手册。只读取本战规则和锦囊定义，不消费或移动任何一张牌。</summary>
public partial class ReliefGuide : AcceptDialog
{
    private static readonly (string Title, string Icon)[] Chapters =
    [
        ("本战目标","target"), ("抽牌与费用","energy"), ("出牌与伏牌","deck"), ("普攻与反伤","attack"),
        ("预判与救援","shield"), ("角色与技能","heroes"), ("部署与成长","star"), ("战局与回溯","compass"),
        ("本战牌册","draw")
    ];
    private readonly Button[] _tabs = new Button[Chapters.Length];
    private readonly ReliefCardArt _art = new();
    private RichTextLabel _body = null!;
    private VBoxContainer _catalog = null!;
    private ScrollContainer _cards = null!;
    private Label _heading = null!;
    private string _changes = "", _deckKey = "";
    private int _page;
    private BattleRuleset _rules = new();
    private (HeroDefinition Hero, int Star)[] _heroes = [];
    public bool ShowHints { get; private set; } = true;
    public event Action<bool>? HintsChanged;

    public override void _Ready()
    {
        Title = "换防　·　战术手册";
        OkButtonText = "返回战斗";
        Exclusive = true;
        AcademyStyle.Dialog(this);
        var page = new VBoxContainer { Name = "GuidePage" };
        AddChild(page);
        page.AddThemeConstantOverride("separation",16);
        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation",18);
        page.AddChild(columns);
        var nav = new ScrollContainer
        {
            CustomMinimumSize = new(213,0), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        columns.AddChild(nav);
        var bar = new VBoxContainer { Name = "Pages", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        bar.AddThemeConstantOverride("separation",10);
        nav.AddChild(bar);
        var group = new ButtonGroup();
        for (int i = 0; i < Chapters.Length; i++)
        {
            int index = i;
            var tab = new Button
            {
                Name = $"Page{i}", Text = Chapters[i].Title, ButtonGroup = group, ToggleMode = true,
                CustomMinimumSize = new(0,53)
            };
            AcademyStyle.Button(tab,hud:true);
            AcademyStyle.Icon(tab,Chapters[i].Icon,AcademyStyle.DialogIcon);
            tab.Pressed += () => ShowPage(index);
            bar.AddChild(tab);
            _tabs[i] = tab;
        }

        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddChild(right);
        right.AddThemeConstantOverride("separation",12);
        _heading = PeripheralLayout.Label("",28,AcademyStyle.Mint);
        _heading.AutowrapMode = TextServer.AutowrapMode.Off;
        right.AddChild(_heading);
        _body = new RichTextLabel
        {
            Name = "GuideText", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, ScrollActive = true,
            CustomMinimumSize = new(0,188), SelectionEnabled = true
        };
        _body.AddThemeStyleboxOverride("normal", AcademyStyle.Panel(true, 22));
        _body.AddThemeFontSizeOverride("normal_font_size", 20);
        _body.AddThemeColorOverride("default_color", AcademyStyle.Paper);
        _body.AddThemeConstantOverride("line_separation", 5);
        _body.AddThemeConstantOverride("paragraph_separation", 6);
        right.AddChild(_body);

        _cards = new ScrollContainer
        {
            Name = "GuideCards", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, Visible = false
        };
        _catalog = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _catalog.AddThemeConstantOverride("separation",9);
        _cards.AddChild(_catalog);
        right.AddChild(_cards);
        var tips = new CheckBox { Name = "ReliefHints", ButtonPressed = ShowHints, Text = "显示操作提示与教学气泡　　关闭后仍保留目标、敌方预告和剧情对白" };
        tips.Toggled += enabled =>
        {
            ShowHints = enabled;
            HintsChanged?.Invoke(enabled);
        };
        tips.AddThemeFontSizeOverride("font_size", 19);
        tips.AddThemeColorOverride("font_color", AcademyStyle.Paper);
        page.AddChild(tips);
    }

    internal void OpenGuide(string changes, IEnumerable<CardDefinition> deck, BattleRuleset rules,
        IEnumerable<(HeroDefinition Hero, int Star)> heroes)
    {
        _changes = changes.Trim();
        _rules = rules;
        _heroes = heroes.DistinctBy(entry => entry.Hero.id).ToArray();
        var cards = deck.ToArray();
        string key = string.Join("|",cards.Select(c=>c.id.ToString()));
        // 同一战再打开时停在刚才的页签。换战则先看新的目标与规则。
        if (_deckKey != key)
        {
            _page = 0;
            _deckKey = key;
            foreach (var child in _catalog.GetChildren()) child.Free();
            _art.Load(cards);
            foreach (var group in cards.GroupBy(c=>c.id.ToString()))
                AddCard(group.First(),group.Count());
        }
        _tabs[^1].Visible = cards.Length > 0;
        _tabs[_page].ButtonPressed = true;
        ShowPage(_page);
        PopupCenteredClamped(new Vector2I(1200,800),.91f);
    }

    private void AddCard(CardDefinition def,int count)
    {
        var panel = new PanelContainer { Name = def.design_code };
        panel.AddThemeStyleboxOverride("panel",AcademyStyle.Panel(true,13));
        _catalog.AddChild(panel);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation",16);
        panel.AddChild(row);
        var face = new Control
        {
            CustomMinimumSize = CardVisual.NativeSize*.5f, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var id = def.id.ToString();
        face.Draw += () => _art.Draw(face,id,new Rect2(Vector2.Zero,face.Size));
        row.AddChild(face);
        var copy = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddChild(copy);
        bool trap = def.card_kind == CardDefinition.CardKind.Passive;
        string kind = trap ? "伏牌" : "主动";
        string cost = CardTile.CostText(new CardInstance(def,instanceId:id));
        copy.AddChild(PeripheralLayout.Label($"{def.display_name}　×{count}　　{kind}　{cost} AP",22,
            trap ? AcademyStyle.Gold : AcademyStyle.Mint));
        copy.AddChild(PeripheralLayout.Label(CardRuleLayout.Summary(def),19,AcademyStyle.Paper));
        var tiers = CardRuleLayout.AdditionalRules(def,CardRuleLayout.Read(def),true)
            .Where(p=>p.Label=="使用者升星").Select(p=>p.Brief);
        foreach (var rule in tiers)
            copy.AddChild(PeripheralLayout.Label(rule,18,AcademyStyle.Gold));
    }

    private void ShowPage(int index)
    {
        _page = index;
        bool catalog = index == Chapters.Length-1;
        _heading.Text = Chapters[index].Title + (catalog ? "　·　基础费用，实战以手牌为准" : "");
        _body.Visible = !catalog;
        _cards.Visible = catalog;
        if (catalog) { _cards.ScrollVertical = 0; return; }
        _body.Clear();
        void Entry(string title, string description)
        {
            if (_body.GetTotalCharacterCount() > 0) _body.AddText("\n\n");
            _body.PushColor(AcademyStyle.Gold);
            _body.PushFontSize(23);
            _body.AddText(title);
            _body.Pop();
            _body.Pop();
            _body.AddText("\n" + description);
        }

        switch (index)
        {
            case 0:
                Entry("这一仗怎么过",_changes);
                Entry("第一手可以先试探","点手牌，再点目标预览。再点同一人确认，换人可比较，右键或 Esc 可放下牌。金色箭头只是建议，直接拖到目标上会立即出牌。");
                Entry("如果现在收手","把鼠标移到「结束回合」，看敌方首攻和弃牌数。手里选着的牌还没有生效，结束回合会放弃未确认的操作。");
                Entry("不用等对白说完","点角色或卡牌看详情。Tab 切换战况，日志能查结算。气泡自行消退，任何时候都能照自己的想法打。要试另一种打法，可以打开战局树。");
                break;
            case 1:
                Entry("行动点花在哪里",$"本战每轮基础 {_rules.PlayerStartingAp} 点行动点（AP），抽 {_rules.PlayerDraw} 张。用牌看左上角 AP 下的数字。普攻每次花 1 点。点数用完，仍可用零费牌或已就绪的零费技能。");
                Entry("手上留的牌去哪了",$"手牌最多 {DeckState.HandLimit} 张。结束回合通常会弃掉余牌，剩余 AP 也不会累加。抽牌堆不够时，弃牌会洗回去。放逐区的牌不参加回洗。点左下的牌堆能查看。");
                Entry("找回刚用过的牌","拿到《侦查》时，再点一次进入选牌。从抽牌堆和弃牌堆里选牌加入手中。想把翻开过的伏牌再用一次，可以先找弃牌堆。");
                Entry("费用写 X 时","费用取决于当前局势，选牌后看手牌或预览里的实际花费。把《机关算尽》留到最后前，可以先看它会给下一轮留多少行动点。");
                break;
            case 2:
                Entry("主动牌　现在结算","点牌再点目标看预览，再点同一目标出牌。想直接出手，可以把单体牌拖给目标。无需指定目标的牌，再点一次牌确认。有选牌窗口时，按窗口提示完成选择。");
                Entry("伏牌　等机会翻开",$"点两次牌，付费盖到左侧战门。最多放 {BattleState.PassiveGateCapacity} 张。点左边的牌背可查自己盖下的牌。牌在战门里的位置和英雄站位无关。");
                Entry("出牌顺序很重要","想用《异议》挡下一剑？如果先盖下它再普攻，反伤可能先把它用掉。《休养生息》能给全队回血，使用者星级不够时，这一轮就不能再普攻了。");
                Entry("敌人也会出牌","留意右上角的敌方手牌和左侧战门的数量。敌人的牌没有翻开前，先看它可能做什么，再决定这一手值不值得。");
                break;
            case 3:
                Entry("普攻怎么打","点我方角色，再点敌人预览。看双方血条，再点同一个敌人就会出手。通常每人每轮只能主动普攻一次。《村好剑》加一次机会，出手仍要花 AP。");
                Entry("谁克谁","先锋 → 刺客 → 斥候 → 先锋。箭头前面的职业克制后面的职业，三者都克制祭司。同职业和无职业按中性计算。");
                Entry("为什么是我掉血","普攻会吃反伤，击倒对方也可能受伤。克制时反伤减半，被克制时反伤变为 1.5 倍，攻击者达到 3 星时这一项再乘 0.75。克制不会直接提高这一下的普攻伤害。");
                Entry("试试换个人补刀","传令兵是斥候，克制先锋门卫。选他和另一名角色分别预览同一个敌人，比较两边的血线。用《暴力手段》直接造成伤害则不触发普攻反伤。");
                break;
            case 4:
                Entry("谁会挨第一剑","敌人会估算击倒机会、伤害、血量、护盾和反伤。治疗和加盾都可能让它改选目标。首攻只预告当前局面的第一击。敌人出牌或有人倒下后，下一击会重新选敌。");
                Entry("如何让同伴接防","北门每轮开始时记下首攻锁定的人。若他还活着，实际却由同伴挨了这一剑，接手的人就完成接防。荆铁和神无月各接一次，三人都活着就能换防。只在预览中改变锁定不计数。");
                Entry("出剑时再换人","盖下《背刺》。敌人发动普攻时，直接点下方亮起的同伴。只有一名合法人选会自动接防。找不到别的同伴，这张牌就不会发动。");
                Entry("救人要先准备","《替身术》可以挡下致命伤，《杀出冥界》在同伴阵亡时发动。两张都要事先盖放，当前复活比例、星级变化和牌的去向可查「本战牌册」。");
                break;
            case 5:
                Entry("打开技能","点同伴身旁的「技能」，也可以在同一名同伴身上双击右键。选中同伴后，Q 和 E 可以打开对应技能。战斗设置可关闭双击操作。");
                foreach (var (hero, star) in _heroes)
                {
                    string title = $"{hero.display_name}　{(star >= 6 ? "无职业" : hero.TypeName())}";
                    string summary = $"基础生命 {hero.max_hp}　基础攻击 {hero.attack}";
                    var passive = hero.PassiveAt(star);
                    if (!string.IsNullOrWhiteSpace(passive)) summary += "\n" + passive;
                    for (int skill = 0; skill < hero.skill_ids.Length; skill++)
                        summary += $"\n{hero.SkillName(skill)}　{hero.SkillCost(skill)} AP　{hero.SkillText(skill,star)}";
                    if (hero.skill_ids.Length == 0) summary += "\n可普攻、反击、接防和接受锦囊。";
                    Entry(title,summary);
                }
                break;
            case 6:
                Entry("左边的待命英雄","待命栏有人时，点开它，把英雄拖到下方任一空格。也可以先点英雄再点空位。每轮最多部署一人。《换防》中可先观察战况，把援军留到之后。");
                Entry("队长与技能","常规对战里第一位上场的人是队长，能给队伍带来加成。开局已有人驻守时可以查本战目标。技能的费用与冷却可在对应英雄的技能按钮上查看。");
                Entry("锦囊星标与英雄升星","牌底星标代表锦囊稀有度。《升星》提升的是目标英雄的星级。留意升星时的成长选择，以及角色详情里的技能变化。部分锦囊也受使用者星级影响。");
                Entry("带到下一战","每战会重新发牌并重算轮次。活下来的同伴保留站位和星级，能在战间恢复部分生命。倒下的人不能靠换场归队。牺牲谁、守住谁，都会改变后面的路。");
                break;
            case 7:
                Entry("顺着箭头看战局","画格记录已经结算的行动。青色是当前路线，金色是正在预览的路线。滚轮缩放，按住鼠标拖动，双击画格放大居中。「全图」看全部路线，「定位当前」找回进度。");
                Entry("回到行动前","单击画格能看当时的战场、牌面、结果和对白。按「查看行动前」对照血量、首攻和手牌。按下方的「回到行动前」才会回溯。按 Esc 可退出预览。");
                Entry("同一手牌，两种打法","先给传令兵加盾，看看敌人改选谁。再回到起手，用《暴力手段》削弱门卫，让传令兵补刀。看一眼反伤后他的血线，下一剑谁来接？");
                Entry("保留其他路线","回到旧画格再行动，会从那里长出一条新线。之前的分支仍可查看。想回头试另一条路，记得在离开或重开前打开战局树。");
                break;
        }
        _body.ScrollToLine(0);
    }
}
