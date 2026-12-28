using Godot;
using System.Linq;

public partial class DeckSelect : Control
{
    private Godot.Collections.Array<CardDefinition> _cards = [];
    private VBoxContainer _list = null!;
    private Button _create = null!;

    public override void _Ready()
    {
        _cards = CardCatalog.Load();
        var layout = PeripheralLayout.Build(this, "备战中心", $"每套卡组携带 {TrainingContent.TeamSize} 名英雄、10 张主动锦囊和 5 张被动锦囊。战前也可调整阵容。", "deck", "training");
        _create = PeripheralLayout.Button("NewDeckButton", "新建卡组", () => Edit(new DeckPreset { Name = "新卡组" }), primary: true);
        _create.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        layout.AddChild(_create);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        layout.AddChild(scroll);
        _list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _list.AddThemeConstantOverride("separation", 14);
        scroll.AddChild(_list);
        RefreshDecks();
    }

    private void Edit(DeckPreset deck)
    {
        DeckPresetStore.EditingPreset = deck;
        SceneRouter.Instance.GoTo(SceneRouter.Scenes.DeckEdit);
    }

    private void RefreshDecks()
    {
        foreach (var child in _list.GetChildren()) { _list.RemoveChild(child); child.QueueFree(); }
        var active = DeckPresetStore.Active(_cards);
        var decks = DeckPresetStore.All(_cards);
        var heroes = TrainingContent.Catalog().heroes.ToDictionary(hero => hero.id.ToString());
        _create.Disabled = decks.Count > DeckPresetStore.MaxCustomPresets;
        foreach (var deck in decks)
        {
            var starter = deck.Id == DeckPresetStore.StarterId;
            var selected = deck.Id == active.Id;
            var valid = DeckPresetStore.IsPlayable(_cards, deck.CardIds);
            var panel = PeripheralLayout.Panel(_list, selected ? "panel_outer" : "panel_inner");
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 14);
            panel.AddChild(row);
            var subtitle = valid ? $"10 主动 · 5 被动{(starter ? " · 初始卡组" : $" · {deck.UpdatedAt:yyyy-MM-dd HH:mm}")}" : "有卡牌变更，请编辑后使用";
            var team = string.Join("、", deck.HeroIds.Select(id => heroes[id].display_name));
            var title = PeripheralLayout.Label($"{deck.Name}{(selected ? "  ·  当前出战" : "")}\n{team}\n{subtitle}", 23, Colors.White);
            title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(title);
            var use = PeripheralLayout.Button($"Use_{deck.Id}", "使用", () =>
            {
                if (!DeckPresetStore.Use(deck.Id, _cards)) SystemNotice.Instance.Show("卡组设置保存失败");
                RefreshDecks();
            });
            use.Disabled = selected || !valid;
            row.AddChild(use);
            var edit = PeripheralLayout.Button($"Edit_{deck.Id}", "编辑", () => Edit(deck));
            edit.Disabled = starter;
            row.AddChild(edit);
            var copy = PeripheralLayout.Button($"Copy_{deck.Id}", "复制", () =>
            {
                var name = deck.Name.Length > 17 ? deck.Name[..17] : deck.Name;
                Edit(new DeckPreset { Name = name + " 副本", CardIds = [..deck.CardIds], HeroIds = [..deck.HeroIds] });
            });
            copy.Disabled = _create.Disabled;
            row.AddChild(copy);
            var delete = PeripheralLayout.Button($"Delete_{deck.Id}", "删除", () => ConfirmDelete(deck), destructive: true);
            delete.Disabled = starter;
            row.AddChild(delete);
        }
    }

    private void ConfirmDelete(DeckPreset deck)
    {
        var confirm = new ConfirmationDialog
        {
            Title = "删除卡组", DialogText = $"确定删除「{deck.Name}」？",
            OkButtonText = "删除", CancelButtonText = "取消",
        };
        PeripheralLayout.StyleDialog(confirm, destructive: true);
        AddChild(confirm);
        confirm.Confirmed += () =>
        {
            if (!DeckPresetStore.Delete(deck.Id)) SystemNotice.Instance.Show("卡组删除失败");
            RefreshDecks();
            confirm.QueueFree();
        };
        confirm.Canceled += confirm.QueueFree;
        confirm.PopupCentered();
    }
}
