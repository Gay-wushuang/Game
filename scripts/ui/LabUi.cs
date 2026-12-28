using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class LabUi : Control
{
    private static readonly Color Gold = new(.98f, .77f, .49f);
    private static readonly Color Muted = new(.68f, .71f, .77f);
    private HeroDefinition[] _heroes = [];
    private HeroDefinition _hero = null!;
    private Label _balance = null!, _message = null!, _loadout = null!;
    private GridContainer _heroPicker = null!;
    private HBoxContainer _branches = null!;
    private ConfirmationDialog _confirmation = null!;
    private (HeroDefinition Hero, ResearchBranch Branch)? _pending;

    public override void _Ready()
    {
        _heroes = TrainingContent.Catalog().heroes.OrderBy(hero => hero.character_number).ToArray();
        var layout = PeripheralLayout.Build(this, "研发基地", "每名英雄只能配置一条路线。已解锁的路线可随时免费切换。", "lab", "lab");
        if (_heroes.Length == 0)
        {
            layout.AddChild(PeripheralLayout.Label("英雄资料无法载入。", 22, Colors.White));
            return;
        }
        _hero = _heroes[0];

        _balance = PeripheralLayout.Label("", 26, Gold);
        _balance.Name = "SupplyBalance";
        layout.AddChild(_balance);
        _heroPicker = new GridContainer { Columns = 4 };
        _heroPicker.AddThemeConstantOverride("h_separation", 12);
        _heroPicker.AddThemeConstantOverride("v_separation", 10);
        layout.AddChild(_heroPicker);
        foreach (var hero in _heroes)
        {
            var button = PeripheralLayout.Button($"Hero{hero.character_number}", $"{hero.display_name} · {hero.TypeName()}", () =>
            {
                _hero = hero;
                Refresh();
            });
            button.ToggleMode = true;
            button.Icon = hero.idle_artwork ?? hero.artwork;
            button.ExpandIcon = true;
            button.AddThemeConstantOverride("icon_max_width", 48);
            button.AddThemeConstantOverride("h_separation", 12);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _heroPicker.AddChild(button);
        }

        _loadout = PeripheralLayout.Label("", 22, Colors.White);
        layout.AddChild(_loadout);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        layout.AddChild(scroll);
        _branches = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _branches.AddThemeConstantOverride("separation", 22);
        scroll.AddChild(_branches);
        _message = PeripheralLayout.Label("研发仅在故事模式和训练场生效。", 20, Muted);
        _message.Name = "ResearchMessage";
        layout.AddChild(_message);

        _confirmation = new ConfirmationDialog
        {
            Name = "ResearchConfirm", Title = "确认投入", OkButtonText = "开始研发", CancelButtonText = "取消", Exclusive = true,
        };
        PeripheralLayout.StyleDialog(_confirmation);
        AddChild(_confirmation);
        _confirmation.Confirmed += FinishResearch;
        _confirmation.Canceled += () => _pending = null;
        Refresh();
    }

    private void Refresh()
    {
        var profile = PlayerProgress.Read();
        var research = profile.Heroes.GetValueOrDefault(_hero.id.ToString());
        var equipped = PlayerProgress.FindBranch(research?.Equipped ?? "");
        _balance.Text = $"学院补给 {profile.Supplies}";
        _loadout.Text = equipped == null
            ? $"{_hero.display_name} · 当前未配置"
            : $"{_hero.display_name} · 已配置 {equipped.Name} · {equipped.Describe(research!.Ranks[equipped.Id])}";

        foreach (var button in _heroPicker.GetChildren().OfType<Button>())
            button.SetPressedNoSignal(button.Name == $"Hero{_hero.character_number}");
        foreach (var child in _branches.GetChildren())
        {
            _branches.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var branch in PlayerProgress.Branches)
            BuildBranch(branch, research?.Ranks.GetValueOrDefault(branch.Id) ?? 0, equipped == branch, profile.Supplies);
    }

    private void BuildBranch(ResearchBranch branch, int rank, bool equipped, int balance)
    {
        var panel = PeripheralLayout.Panel(_branches, equipped ? "panel_outer" : "panel_inner");
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 20);
        panel.AddChild(body);

        var heading = new HBoxContainer();
        heading.AddThemeConstantOverride("separation", 16);
        body.AddChild(heading);
        heading.AddChild(AcademyArt.Emblem(branch.Id switch { "ward" => "shield", "vitality" => "heart", _ => "energy" }, 48));
        var title = PeripheralLayout.Label(branch.Name, 32, Colors.White);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.VerticalAlignment = VerticalAlignment.Center;
        heading.AddChild(title);
        body.AddChild(PeripheralLayout.Label(equipped ? "当前配置" : rank > 0 ? $"已研发至 {rank} 阶" : "尚未研发", 21, Gold));
        body.AddChild(PeripheralLayout.Label(Usage(branch.Id), 21, Colors.White));
        for (var level = 1; level <= PlayerProgress.MaxRank; level++)
        {
            var detail = $"{level} 阶　{branch.Describe(level)}　{(rank >= level ? "已完成" : $"{PlayerProgress.ResearchPrice(level)} 补给")}";
            body.AddChild(PeripheralLayout.Label(detail, 22, rank >= level ? Gold : Muted));
        }
        body.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var cost = PlayerProgress.ResearchPrice(rank + 1);
        var training = PeripheralLayout.Button($"Research_{branch.Id}",
            rank == PlayerProgress.MaxRank ? "已达最高阶" : $"研发 {rank + 1} 阶 · {cost} 补给", () => ConfirmResearch(branch, rank + 1));
        training.Disabled = rank == PlayerProgress.MaxRank || balance < cost;
        if (rank < PlayerProgress.MaxRank && balance < cost)
            training.TooltipText = $"还缺 {cost - balance} 点学院补给";
        body.AddChild(training);
        var equip = PeripheralLayout.Button($"Equip_{branch.Id}", equipped ? "卸下配置" : "配置此路线", () =>
        {
            PlayerProgress.TryEquip(_hero, equipped ? "" : branch.Id, out var message);
            _message.Text = message;
            Refresh();
        });
        equip.Disabled = rank == 0;
        body.AddChild(equip);
    }

    private static string Usage(string id) => id switch
    {
        "assault" => "部署后获得攻击加成，适合主动压制或快速消灭高威胁目标。",
        "ward" => "部署时附带护盾，适合第一轮迎击。护盾会在承受伤害时消耗。",
        _ => "部署后提高最大生命并补足新增生命，适合持久战和反复治疗。",
    };

    private void ConfirmResearch(ResearchBranch branch, int rank)
    {
        _pending = (_hero, branch);
        _confirmation.DialogText = $"消耗 {PlayerProgress.ResearchPrice(rank)} 点学院补给，为「{_hero.display_name}」研发{branch.Name} {rank} 阶？";
        _confirmation.PopupCentered();
    }

    private void FinishResearch()
    {
        if (_pending is not { } request) return;
        _pending = null;
        PlayerProgress.TryResearch(request.Hero, request.Branch.Id, out var message);
        _message.Text = message;
        Refresh();
    }
}
