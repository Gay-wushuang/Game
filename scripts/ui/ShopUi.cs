using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class ShopUi : Control
{
    private static readonly Color Gold = new(.98f, .77f, .49f);
    private static readonly Color Muted = new(.68f, .71f, .77f);
    private CardDefinition[] _cards = [];
    private HashSet<string> _owned = [];
    private GridContainer _offers = null!;
    private VBoxContainer _detail = null!;
    private Label _balance = null!;
    private Label _message = null!;
    private OptionButton _kind = null!;
    private OptionButton _ownership = null!;
    private ConfirmationDialog _confirmation = null!;
    private CardDefinition? _selected;
    private CardDefinition? _pending;
    private PackedScene _cardTile = null!;
    private AcademyProfile _profile = null!;

    public override void _Ready()
    {
        _cards = CardCatalog.Load().ToArray();
        _cardTile = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn");
        var layout = PeripheralLayout.Build(this, "招募大厅", "用学院补给兑换锦囊。招募完成后，去备战中心将它编入卡组。", "recruit", "recruit");
        var tools = new HBoxContainer();
        tools.AddThemeConstantOverride("separation", 16);
        layout.AddChild(tools);
        _balance = PeripheralLayout.Label("", 26, Gold);
        _balance.Name = "SupplyBalance";
        _balance.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        tools.AddChild(_balance);
        _kind = AddFilter(tools, "KindFilter", ["全部类型", "主动锦囊", "被动锦囊"]);
        _ownership = AddFilter(tools, "OwnershipFilter", ["全部锦囊", "待招募", "已收录"]);
        _ownership.Select(1);
        tools.AddChild(PeripheralLayout.Button("DeckCenterButton", "前往备战中心", () =>
            SceneRouter.Instance.GoTo(SceneRouter.Scenes.DeckSelect)));

        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 24);
        layout.AddChild(row);
        var detailPanel = PeripheralLayout.Panel(row);
        detailPanel.CustomMinimumSize = new Vector2(480, 0);
        var detailScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        detailPanel.AddChild(detailScroll);
        _detail = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _detail.AddThemeConstantOverride("separation", 14);
        detailScroll.AddChild(_detail);

        var offerPanel = PeripheralLayout.Panel(row, "panel_inner");
        offerPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        offerPanel.AddChild(scroll);
        _offers = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _offers.AddThemeConstantOverride("h_separation", 12);
        _offers.AddThemeConstantOverride("v_separation", 12);
        scroll.AddChild(_offers);

        _message = PeripheralLayout.Label("故事与竞技场的胜利、挑战的新勋章均可获得补给。", 20, Muted);
        _message.Name = "RecruitmentMessage";
        layout.AddChild(_message);
        _confirmation = new ConfirmationDialog
        {
            Name = "RecruitConfirm", Title = "确认招募", OkButtonText = "招募", CancelButtonText = "返回", Exclusive = true,
        };
        PeripheralLayout.StyleDialog(_confirmation);
        AddChild(_confirmation);
        _confirmation.Confirmed += FinishRecruit;
        _confirmation.Canceled += () => _pending = null;
        Refresh();
    }

    private OptionButton AddFilter(HBoxContainer row, string name, string[] items)
    {
        var filter = new OptionButton { Name = name, CustomMinimumSize = new Vector2(172, 54) };
        PeripheralLayout.StyleButton(filter);
        filter.AddThemeFontSizeOverride("font_size", 20);
        foreach (var item in items) filter.AddItem(item);
        filter.ItemSelected += _ => Refresh();
        row.AddChild(filter);
        return filter;
    }

    private void Refresh()
    {
        _profile = PlayerProgress.Read();
        _owned = PlayerProgress.OwnedCards(_cards, _profile);
        _balance.Text = $"学院补给 {_profile.Supplies}   ·   锦囊收藏 {_owned.Count}/{_cards.Length}";
        var visible = _cards
            .Where(card => _kind.Selected == 0 || (_kind.Selected == 1) == (card.card_kind == CardDefinition.CardKind.Active))
            .Where(card => _ownership.Selected == 0 || (_ownership.Selected == 2) == _owned.Contains(card.id.ToString()))
            .OrderBy(PlayerProgress.CardPrice).ThenBy(card => card.design_code).ToArray();
        if (!visible.Contains(_selected)) _selected = visible.FirstOrDefault();
        Clear(_offers);
        foreach (var card in visible)
        {
            var owned = _owned.Contains(card.id.ToString());
            var price = owned ? "已收录" : $"{PlayerProgress.CardPrice(card)} 补给";
            var kind = card.card_kind == CardDefinition.CardKind.Active ? "主动" : "被动";
            var offer = PeripheralLayout.Button($"Offer_{card.design_code}", $"{card.display_name}\n{kind} · {price}", () =>
            {
                _selected = card;
                ShowSelected();
            });
            offer.Alignment = HorizontalAlignment.Left;
            offer.ToggleMode = true;
            offer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            offer.CustomMinimumSize = new Vector2(0, 90);
            offer.TooltipText = CardRuleLayout.Summary(card);
            offer.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            _offers.AddChild(offer);
            if (_selected == card) offer.SetPressedNoSignal(true);
        }
        if (visible.Length == 0)
            _offers.AddChild(PeripheralLayout.Label("此处没有符合筛选条件的锦囊。", 22, Muted));
        ShowSelected();
    }

    private void ShowSelected()
    {
        Clear(_detail);
        _detail.GetParent<ScrollContainer>().ScrollVertical = 0;
        foreach (var offer in _offers.GetChildren().OfType<Button>())
            offer.SetPressedNoSignal(_selected != null && offer.Name == $"Offer_{_selected.design_code}");
        if (_selected is not { } card) return;

        var cost = PlayerProgress.CardPrice(card);
        var owned = _owned.Contains(card.id.ToString());
        _detail.AddChild(PeripheralLayout.Label(card.display_name, 31, Colors.White));
        var preview = _cardTile.Instantiate<CardTile>();
        _detail.AddChild(preview);
        preview.Setup(new CardInstance(card));
        preview.Disabled = false;
        preview.MouseFilter = MouseFilterEnum.Ignore;
        preview.FocusMode = FocusModeEnum.None;
        _detail.AddChild(PeripheralLayout.Label($"稀有度 {card.rarity}   ·   {(owned ? "已收录" : $"招募需 {cost} 点补给")}", 20, Gold));
        var rules = new RichTextLabel
        {
            Name = "RecruitRules", BbcodeEnabled = true, FitContent = true, ScrollActive = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            Text = BattleReadout.Card(new CardInstance(card, "catalog"), reference: true)
        };
        rules.AddThemeFontSizeOverride("normal_font_size", 20);
        rules.AddThemeFontSizeOverride("bold_font_size", 20);
        rules.AddThemeConstantOverride("line_separation", 5);
        _detail.AddChild(rules);
        if (owned) return;
        var purchase = PeripheralLayout.Button("PurchaseButton", $"招募 · {cost} 补给", () => ConfirmRecruit(card));
        purchase.Disabled = _profile.Supplies < cost;
        _detail.AddChild(purchase);
        if (purchase.Disabled)
            _detail.AddChild(PeripheralLayout.Label($"还缺 {cost - _profile.Supplies} 点学院补给", 19, Muted));
    }

    private void ConfirmRecruit(CardDefinition card)
    {
        _pending = card;
        _confirmation.DialogText = $"消耗 {PlayerProgress.CardPrice(card)} 点学院补给招募「{card.display_name}」？";
        _confirmation.PopupCentered();
    }

    private void FinishRecruit()
    {
        if (_pending is not { } card) return;
        _pending = null;
        PlayerProgress.TryRecruit(card.id.ToString(), _cards, out var message);
        _message.Text = message;
        Refresh();
    }

    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            node.RemoveChild(child);
            child.QueueFree();
        }
    }
}
