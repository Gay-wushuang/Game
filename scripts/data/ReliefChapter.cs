using Godot;

// 剧情的初始快照只覆盖 UnitState，不改原角色资源或全局卡牌。
public partial class ReliefChapter : Resource
{
    [Export] public HeroDefinition Courier { get; set; } = null!;
    [Export] public int GuardHp { get; set; } = 31;
    [Export] public int GuardAttack { get; set; } = 13;
    [Export] public int StatueHp { get; set; } = 68;
    [Export] public int StatueAttack { get; set; } = 10;
    [Export] public int CourierStart { get; set; } = 12;
    [Export] public int IronStart { get; set; } = 60;
    [Export] public int PriestStart { get; set; } = 16;
    [Export] public int ActionPoints { get; set; } = 5;
    [Export] public int DrawCount { get; set; } = 4;
    [Export] public int HandoffCost { get; set; } = 1;
    [Export] public string[] Deck { get; set; } = [];
    [Export] public string[] Monsters { get; set; } = [];

    [Export(PropertyHint.File, "*.tres")] public string Scribe { get; set; } = "";
    [Export] public string[] LibraryDeck { get; set; } = [];
    [Export] public string[] BellDeck { get; set; } = [];
    [Export] public string[] EnemyDeck { get; set; } = [];
    [Export] public int LibraryScribeHp { get; set; } = 82;
    [Export] public int LibraryGuardHp { get; set; } = 96;
    [Export] public int BellHp { get; set; } = 146;
    [Export] public int PursuerHp { get; set; } = 44;
    [Export] public int RestHp { get; set; } = 8;
    [Export] public int ShortcutHp { get; set; } = 10;
    [Export] public int SilentShield { get; set; } = 20;
    [Export] public int LockedGateShield { get; set; } = 12;
    [Export] public int ScoutAdvantage { get; set; } = 12;
    [Export] public int[] RoundLimits { get; set; } = [8,7,9];

    public string[] Cards(int act) => act switch { 2 => LibraryDeck, 3 => BellDeck, _ => Deck };
    public static string ActName(int act) => act switch { 2 => "无灯书库", 3 => "晨钟", _ => "北门第三夜" };

    public BattleScenario Scenario(int act=1,bool rescuedLedger=false) => new(ActName(act), SceneRouter.Scenes.MainMenu)
    {
        EnemyMonsterPaths = act switch
        {
            2 => [Scribe,Monsters[0]],
            3 => [rescuedLedger ? Monsters[0] : Scribe,Monsters[1]],
            _ => Monsters
        },
        Rules = new BattleRuleset
        {
            PlayerStartingAp = ActionPoints, PlayerDraw = DrawCount, EnemyDraw = act == 3 ? 1 : 0,
            EnemyCardCodes = act == 3 ? EnemyDeck : [], EnemyCardsPerTurn = act == 3 ? 1 : 0,
            RoundLimit = RoundLimits[act-1],
            Description = act switch
            {
                2 => "先击破巡游书记夺回名册，或先击破门卫打开近路。另一人会追到钟楼。",
                3 => "击破圣像敲响晨钟。可先清除追兵。敌方现在会使用防御锦囊。",
                _ => "击破圣像，或让荆铁与神无月各接防一次，三人都存活即可完成换防。"
            }
        }
    };
}
