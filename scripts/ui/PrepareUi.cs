using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class PrepareUi : Control
{
    [Export] public bool CollectionOnly { get; set; }

    private readonly HashSet<string> _selected = [];
    private HashSet<string> _owned = [];
    private Godot.Collections.Array<CardDefinition> _cards = [];
    private Godot.Collections.Array<HeroDefinition> _heroes = [];
    private PackedScene _cardScene = null!;
    private GridContainer _grid = null!;
    private ScrollContainer _scroll = null!;
    private Label _deckCount = null!;
    private Label _validation = null!;
    private RichTextLabel _detail = null!;
    private Button _start = null!;
    private LineEdit? _name;
    private DeckPreset? _editing;
    private DeckPreset? _chosen;
    private int _category = 1;
    private static readonly string[] CategoryNames = ["英雄卡", "主动锦囊", "被动锦囊"];

    public override void _Ready()
    {
        _cards = CardCatalog.Load();
        _owned = PlayerProgress.OwnedCards(_cards);
        _heroes = GD.Load<TrainingContent>("res://data/training_content.tres").heroes;
        _cardScene = GD.Load<PackedScene>("res://scenes/components/card_tile.tscn");
        _grid = GetNode<GridContainer>("%CardGrid");
        _scroll = GetNode<ScrollContainer>("%CardScroll");
        _deckCount = GetNode<Label>("%DeckCount");
        _validation = GetNode<Label>("%DeckValidation");
        _start = GetNode<Button>("%StartButton");
        if (!CollectionOnly)
        {
            _editing = DeckPresetStore.EditingPreset;
            DeckPresetStore.EditingPreset = null;
            SetSelectedDeck(_editing ?? DeckPresetStore.Active(_cards));
        }
        BuildLayout();
        RefreshCards();
    }

    private void BuildLayout()
    {
        foreach (var child in GetChildren().OfType<Control>()) child.Hide();
        var title = CollectionOnly ? "招募大厅" : _editing == null ? "战前准备" : "编辑卡组";
        var subtitle = CollectionOnly ? "学院收藏" : _editing == null ? StoryRun.CurrentStage?.Name ?? BattleScenarioSession.Current?.Name ?? "训练场" :
            $"编入 {_heroes.Count} 名已收录英雄，另选 10 张主动锦囊和 5 张被动锦囊";
        var landscape = CollectionOnly ? "recruit" : _editing != null ? "training" : AcademyArt.Encounter();
        var layout = PeripheralLayout.Build(this, title, subtitle, CollectionOnly ? "recruit" : "deck", landscape);
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 22);
        layout.AddChild(body);
        var panel = PeripheralLayout.Panel(body);
        panel.CustomMinimumSize = new Vector2(450, 0);
        var sidebar = new VBoxContainer();
        sidebar.AddThemeConstantOverride("separation", 14);
        panel.AddChild(sidebar);
        if (CollectionOnly)
            sidebar.AddChild(PeripheralLayout.Label($"已收录 {_heroes.Count} 名英雄、{_owned.Count}/{_cards.Count} 张锦囊", 22, Colors.White));
        else if (_editing == null)
        {
            sidebar.AddChild(PeripheralLayout.Label("出战卡组", 22, Colors.White));
            var presets = DeckPresetStore.All(_cards).Where(preset => DeckPresetStore.IsPlayable(_cards, preset.CardIds)).ToList();
            var picker = new OptionButton { Name = "DeckPresetPicker", CustomMinimumSize = new Vector2(0, 54) };
            PeripheralLayout.StyleButton(picker);
            foreach (var preset in presets) picker.AddItem(preset.Name);
            picker.Selected = presets.FindIndex(preset => preset.Id == _chosen?.Id);
            picker.ItemSelected += index => { SetSelectedDeck(presets[(int)index]); RefreshCards(); };
            sidebar.AddChild(picker);
            if (StoryRun.CurrentStage is { } stage)
            {
                var foes = stage.Enemies.Select(GD.Load<MonsterDefinition>).GroupBy(enemy => enemy.display_name.ToString())
                    .Select(group => $"{group.Key} ×{group.Count()}");
                sidebar.AddChild(PeripheralLayout.Label("敌方 · " + string.Join("、", foes), 20, new Color(.91f, .72f, .74f)));
                sidebar.AddChild(PeripheralLayout.Label(stage.Recommendation, 19, new Color(.76f, .79f, .84f)));
            }
        }
        else
        {
            sidebar.AddChild(PeripheralLayout.Label("卡组名称", 22, Colors.White));
            _name = new LineEdit { Name = "DeckName", Text = _editing.Name, PlaceholderText = "输入卡组名", MaxLength = 20, CustomMinimumSize = new Vector2(0, 54) };
            PeripheralLayout.StyleInput(_name);
            _name.TextChanged += _ => UpdateCount();
            sidebar.AddChild(_name);
        }
        if (!CollectionOnly)
        {
            sidebar.AddChild(PeripheralLayout.Label($"{_heroes.Count} 名英雄已编入", 19, new Color(.76f, .79f, .84f)));
            _validation.Reparent(sidebar, false);
            _validation.HorizontalAlignment = HorizontalAlignment.Left;
            _validation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _validation.Show();
        }
        _detail = new RichTextLabel {
            Name = "ReferenceDetail", Text = "选择卡牌查看效果。", BbcodeEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _detail.AddThemeFontSizeOverride("normal_font_size", 19);
        _detail.AddThemeFontSizeOverride("bold_font_size", 19);
        _detail.AddThemeConstantOverride("line_separation", 3);
        _detail.AddThemeConstantOverride("paragraph_separation", 5);
        _detail.AddThemeColorOverride("default_color", new Color("f2eee3"));
        sidebar.AddChild(_detail);

        var browser = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        browser.AddThemeConstantOverride("separation", 14);
        body.AddChild(browser);
        var tabs = new HBoxContainer();
        tabs.AddThemeConstantOverride("separation", 10);
        browser.AddChild(tabs);
        var categoryButtons = new Button[] { GetNode<Button>("%PrevButton"), new() { Name = "ActiveTab" }, GetNode<Button>("%NextButton") };
        var tabsGroup = new ButtonGroup();
        for (var i = 0; i < categoryButtons.Length; i++)
        {
            var category = i;
            var button = categoryButtons[i];
            if (button.GetParent() == null) tabs.AddChild(button);
            else button.Reparent(tabs, false);
            button.Text = CategoryNames[category];
            button.ToggleMode = true;
            button.ButtonGroup = tabsGroup;
            button.SetPressedNoSignal(category == _category);
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.CustomMinimumSize = new Vector2(0, 48);
            button.FocusMode = FocusModeEnum.All;
            PeripheralLayout.StyleButton(button);
            button.Pressed += () =>
            {
                button.ButtonPressed = true;
                if (_category == category) return;
                _category = category;
                _detail.Text = category == 0 ? "选择英雄查看技能和成长。" : "选择卡牌查看效果。";
                RefreshCards();
            };
            button.Show();
        }
        _deckCount.Reparent(browser, false);
        _deckCount.ThemeTypeVariation = "BodyLabel";
        _deckCount.Show();
        _scroll.Reparent(browser, false);
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _scroll.Show();
        _grid.AddThemeConstantOverride("h_separation", 15);
        _grid.AddThemeConstantOverride("v_separation", 16);
        _scroll.Resized += FitCardColumns;
        FitCardColumns();

        if (CollectionOnly) return;
        _start.Reparent(layout, false);
        _start.Text = _editing == null ? "开始战斗" : "保存卡组";
        _start.CustomMinimumSize = new Vector2(260, 64);
        _start.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _start.FocusMode = FocusModeEnum.All;
        AcademyStyle.Button(_start, primary: true);
        _start.Pressed += OnStartPressed;
        _start.Show();
    }

    private void FitCardColumns()
    {
        var gap = _grid.GetThemeConstant("h_separation");
        var width = _scroll.Size.X - _scroll.GetVScrollBar().GetCombinedMinimumSize().X;
        var minWidth = _category == 0 ? 490f : CardTile.NativeSize.X;
        _grid.Columns = Math.Max(1, Mathf.FloorToInt((width + gap) / (minWidth + gap)));
    }

    private void SetSelectedDeck(DeckPreset preset)
    {
        _chosen = preset;
        _selected.Clear();
        _selected.UnionWith(preset.CardIds);
    }

    private void RefreshCards()
    {
        foreach (var child in _grid.GetChildren()) { _grid.RemoveChild(child); child.QueueFree(); }
        FitCardColumns();
        _grid.SizeFlagsVertical = _category == 0 ? SizeFlags.ExpandFill : SizeFlags.Fill;
        if (_category == 0)
        {
            var group = new ButtonGroup();
            foreach (var definition in _heroes)
            {
                var tile = PeripheralLayout.Button($"Hero{definition.character_number}",
                    "",
                    () => ShowReference(definition.display_name, BattleReadout.Hero(definition)));
                tile.ToggleMode = true;
                tile.ButtonGroup = group;
                HeroRosterCard.Populate(tile, new HeroCardInstance(definition));
                _grid.AddChild(tile);
            }
        }
        else foreach (var definition in _cards.Where(card => card.card_kind == (_category == 1 ? CardDefinition.CardKind.Active : CardDefinition.CardKind.Passive)))
        {
            var card = new CardInstance(definition);
            var tile = _cardScene.Instantiate<CardTile>();
            _grid.AddChild(tile);
            tile.Setup(card);
            tile.TooltipText = definition.rules_text;
            tile.ToggleMode = _editing != null;
            var id = definition.id.ToString();
            var owned = _owned.Contains(id);
            tile.SetPressedNoSignal(_selected.Contains(id));
            ApplySelectionStyle(tile, _selected.Contains(id));
            if (!owned)
            {
                tile.GetChild<CardVisual>(0).SetArtworkTint(new Color(.64f, .66f, .73f));
                tile.TooltipText = $"未招募 · {PlayerProgress.CardPrice(definition)} 点学院补给\n{definition.rules_text}";
            }
            tile.CardChosen += _ => { ShowDetail(card); if (_editing != null) ToggleCard(definition, tile); };
            tile.DetailRequested += _ => ShowDetail(card);
        }
        _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, 0); UpdateCount();
    }
    private void ShowDetail(CardInstance card)
    {
        var definition = card.Definition;
        var locked = _owned.Contains(definition.id.ToString()) ? "" : $"\n未招募 · {PlayerProgress.CardPrice(definition)} 点学院补给";
        ShowReference(definition.display_name + locked, BattleReadout.Card(card, reference: true));
    }
    private void ShowReference(string title, string body)
    {
        _detail.Text = $"[b][color=#7cf4da]{BattleReadout.Escape(title)}[/color][/b]\n{body}";
        _detail.ScrollToLine(0);
    }
    private void ToggleCard(CardDefinition definition, CardTile tile)
    {
        var id = definition.id.ToString();
        if (!_owned.Contains(id))
        {
            tile.SetPressedNoSignal(false);
            SystemNotice.Instance.Show("请先到招募大厅解锁这张锦囊。");
            return;
        }
        if (_selected.Contains(id)) _selected.Remove(id);
        else
        {
            var limit = definition.card_kind == CardDefinition.CardKind.Active ? 10 : 5;
            var current = Count(definition.card_kind);
            if (current >= limit) { tile.SetPressedNoSignal(false); SystemNotice.Instance.Show(definition.card_kind == CardDefinition.CardKind.Active ? "主动锦囊最多携带 10 张" : "被动锦囊最多携带 5 张"); ApplySelectionStyle(tile, false); return; }
            _selected.Add(id);
        }
        tile.SetPressedNoSignal(_selected.Contains(id)); ApplySelectionStyle(tile, tile.ButtonPressed); UpdateCount();
    }
    private static void ApplySelectionStyle(CardTile tile, bool selected)
    {
        tile.SetSelectedVisual(selected);
        tile.SelfModulate = selected ? new Color(1.3f, 1.2f, .78f) : Colors.White;
    }
    private int Count(CardDefinition.CardKind kind) => _cards.Count(card => card.card_kind == kind && _selected.Contains(card.id.ToString()));
    private void UpdateCount()
    {
        if (CollectionOnly)
        {
            var count = _category == 0 ? _heroes.Count :
                _cards.Count(card => card.card_kind == (_category == 1 ? CardDefinition.CardKind.Active : CardDefinition.CardKind.Passive));
            _deckCount.Text = $"{CategoryNames[_category]}　　共 {count} 张";
            return;
        }
        var active = Count(CardDefinition.CardKind.Active);
        var passive = Count(CardDefinition.CardKind.Passive);
        _deckCount.Text = $"{CategoryNames[_category]}　　主动 {active}/10　被动 {passive}/5";
        var valid = IsPlayable();
        var nameMissing = _editing != null && string.IsNullOrWhiteSpace(_name?.Text);
        _validation.Text = !_selected.All(_owned.Contains) ? "卡组含尚未招募的锦囊" :
            !valid ? $"还需 {10 - active} 张主动、{5 - passive} 张被动" :
            nameMissing ? "请输入卡组名称" : "牌组符合出战条件";
        _start.Disabled = !valid || nameMissing;
    }
    private void OnStartPressed()
    {
        if (!IsPlayable()) return;
        var selected = _cards.Where(card => _selected.Contains(card.id.ToString())).Select(card => card.id.ToString()).ToList();
        if (_editing != null)
        {
            _editing.CardIds = selected;
            _editing.Name = _name!.Text;
            if (!DeckPresetStore.Save(_editing, _cards))
            {
                SystemNotice.Instance.Show("卡组无法保存，请检查名称、数量或存档目录");
                return;
            }
            SceneRouter.Instance.Back();
            return;
        }
        if (_chosen != null && _chosen.Id != DeckPresetStore.Active(_cards).Id && !DeckPresetStore.Use(_chosen.Id, _cards))
            SystemNotice.Instance.Show("本次对局将使用所选卡组，默认卡组设置未能保存");
        GameSaveManager.SelectedDeckIds.Clear();
        GameSaveManager.SelectedDeckIds.AddRange(selected);
        SceneRouter.Instance.LoadAndEnter(SceneRouter.Scenes.Battle);
    }

    private bool IsPlayable() => DeckPresetStore.IsValid(_cards, _selected) && _selected.All(_owned.Contains);
}
