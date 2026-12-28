using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class PrepareUi : Control
{
    [Export] public bool CollectionOnly { get; set; }

    private readonly HashSet<string> _selected = [];
    private readonly List<string> _team = [];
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
    private Button _teamButton = null!;
    private Label _teamNames = null!;
    private LineEdit? _name;
    private DeckPreset? _editing;
    private DeckPreset? _chosen;
    private int _category = 1;
    private static readonly string[] CategoryNames = ["英雄卡", "主动锦囊", "被动锦囊"];

    public override void _Ready()
    {
        _cards = CardCatalog.Load();
        _owned = PlayerProgress.OwnedCards(_cards);
        _heroes = TrainingContent.Catalog().heroes;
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
            // 从试战或加载失败回到备战页，普通开局不继承上一场的模式。
            if (_editing == null) ReliefSession.Clear();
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
            $"从 {_heroes.Count} 名英雄中选 {TrainingContent.TeamSize} 人，另选 10 张主动锦囊和 5 张被动锦囊";
        var landscape = CollectionOnly ? "recruit" : _editing != null ? "training" : AcademyArt.Encounter();
        var layout = PeripheralLayout.Build(this, title, subtitle, CollectionOnly ? "recruit" : "deck", landscape);
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 22);
        layout.AddChild(body);
        var panel = PeripheralLayout.Panel(body);
        var sidebar = new VBoxContainer();
        panel.AddChild(sidebar);
        var training = !CollectionOnly && _editing == null && StoryRun.IsTraining && BattleScenarioSession.Current == null;
        if (CollectionOnly)
            sidebar.AddChild(PeripheralLayout.Label($"已收录 {_heroes.Count} 名英雄、{_owned.Count}/{_cards.Count} 张锦囊", 22, Colors.White));
        else if (_editing == null)
        {
            sidebar.AddChild(PeripheralLayout.Label("出战卡组", 22, Colors.White));
            var presets = DeckPresetStore.All(_cards).Where(preset => DeckPresetStore.IsPlayable(_cards, preset.CardIds)).ToList();
            var picker = new OptionButton
            {
                Name = "DeckPresetPicker", CustomMinimumSize = new Vector2(0, 54),
                FitToLongestItem = false, ClipText = true
            };
            PeripheralLayout.StyleButton(picker);
            foreach (var preset in presets) picker.AddItem(preset.Name);
            picker.Selected = presets.FindIndex(preset => preset.Id == _chosen?.Id);
            picker.ItemSelected += index => { SetSelectedDeck(presets[(int)index]); RefreshCards(); };
            sidebar.AddChild(picker);
            if (training) AddTrainingOpponent(sidebar);
            if (StoryRun.CurrentStage is { } stage)
            {
                var foes = stage.Enemies.Select(MonsterDefinition.ForPath).GroupBy(enemy => enemy.display_name.ToString())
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
            var heroTab = GetNode<Button>("%PrevButton");
            _teamButton = PeripheralLayout.Button("EditTeam", "调整阵容", () => heroTab.EmitSignal(Button.SignalName.Pressed));
            _teamButton.TooltipText = "打开英雄卡，调整当前卡组的出战阵容";
            sidebar.AddChild(_teamButton);
            _teamNames = PeripheralLayout.Label("", 20, AcademyStyle.Mint);
            _teamNames.Name = "TeamNames";
            sidebar.AddChild(_teamNames);
            _validation.Reparent(sidebar, false);
            _validation.HorizontalAlignment = HorizontalAlignment.Left;
            _validation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            if (training) _validation.MouseFilter = MouseFilterEnum.Pass;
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
                _detail.Text = category == 0 ? CollectionOnly ? "选择英雄查看技能和成长。" :
                    "点击出战英雄撤下，点击候补英雄加入。\n右键查看技能与成长。" : "选择卡牌查看效果。";
                RefreshCards();
            };
            button.Show();
        }
        _deckCount.Reparent(browser, false);
        _deckCount.ThemeTypeVariation = "BodyLabel";
        _deckCount.Show();
        _scroll.Reparent(browser, false);
        // 按视口重新算列数，避免启动时的旧列数把整页撑出窗口。
        _scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.ShowNever;
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _scroll.Show();
        _grid.AddThemeConstantOverride("h_separation", 15);
        _grid.AddThemeConstantOverride("v_separation", 16);
        // 让两排英雄在常用横屏尺寸下可直接对照，技能详情独立滚动。
        var margins = layout.GetParent<MarginContainer>();
        void FitPage()
        {
            var narrow = Size.X < 1600;
            var shortPage = Size.Y < 840;
            var horizontal = narrow ? 28 : 72;
            var vertical = shortPage ? 20 : 48;
            margins.AddThemeConstantOverride("margin_left", horizontal);
            margins.AddThemeConstantOverride("margin_right", horizontal);
            margins.AddThemeConstantOverride("margin_top", vertical);
            margins.AddThemeConstantOverride("margin_bottom", vertical);
            panel.CustomMinimumSize = new Vector2(Mathf.Clamp(Size.X * .28f, 340, 450), 0);
            layout.AddThemeConstantOverride("separation", shortPage ? 14 : 24);
            sidebar.AddThemeConstantOverride("separation", shortPage ? 8 : 14);
            _deckCount.AddThemeFontSizeOverride("font_size", narrow ? 20 : 26);
        }
        Resized += FitPage;
        FitPage();
        _scroll.Resized += FitCardColumns;
        FitCardColumns();

        if (CollectionOnly) return;
        _start.Reparent(training ? TrainingActions(layout) : layout, false);
        _start.Text = training ? "自由训练 · AI" : _editing == null ? "开始战斗" : "保存卡组";
        _start.CustomMinimumSize = new Vector2(260, 64);
        _start.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _start.FocusMode = FocusModeEnum.All;
        AcademyStyle.Button(_start, primary: true);
        _start.Pressed += OnStartPressed;
        _start.Show();
    }

    private void AddTrainingOpponent(VBoxContainer sidebar)
    {
        var picker = new OptionButton
        {
            Name = "TrainingOpponentPicker", CustomMinimumSize = new Vector2(0, 44),
            FitToLongestItem = false, ClipText = true, FocusMode = FocusModeEnum.All
        };
        PeripheralLayout.StyleButton(picker);
        picker.AddItem("对手 · 同阵容", (int)TrainingOpponent.Lineup.Mirror);
        picker.AddItem("对手 · 原四人", (int)TrainingOpponent.Lineup.Original);
        picker.AddItem("对手 · 新四人", (int)TrainingOpponent.Lineup.New);
        picker.AddItem("对手 · 随机四人", (int)TrainingOpponent.Lineup.Random);
        void Choose(TrainingOpponent.Lineup lineup)
        {
            var catalog = TrainingContent.Catalog();
            TrainingOpponent.Select(catalog, lineup);
            var enemy = lineup == TrainingOpponent.Lineup.Mirror ? "跟随我方出战阵容" :
                string.Join("、", TrainingOpponent.Resolve(catalog, catalog.StarterHeroes).Select(hero => hero.display_name));
            picker.TooltipText = $"对手 · {enemy}\n仅本次训练生效，重开保留所选阵容。";
        }
        Choose(TrainingOpponent.Lineup.Mirror);
        picker.ItemSelected += index =>
        {
            Choose((TrainingOpponent.Lineup)picker.GetItemId((int)index));
            UpdateCount();
        };
        sidebar.AddChild(picker);
    }

    private HBoxContainer TrainingActions(VBoxContainer layout)
    {
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 22);
        layout.AddChild(actions);
        var note = PeripheralLayout.Label("三战相连　·　可选教学气泡　·　跨战回溯", 19, AcademyStyle.Paper);
        note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        note.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        note.HorizontalAlignment = HorizontalAlignment.Right;
        actions.AddChild(note);
        var relief = new Button
        {
            Name = "ReliefButton", Text = "第一章 · 换防", CustomMinimumSize = new Vector2(280, 64),
            TooltipText = "用每战的教学牌组重玩第一章，保留常规出战卡组。",
            FocusMode = FocusModeEnum.All
        };
        AcademyStyle.Button(relief, accent: AcademyStyle.Gold);
        AcademyStyle.Icon(relief, "story", AcademyStyle.DialogIcon);
        actions.AddChild(relief);
        relief.Owner = this;
        relief.UniqueNameInOwner = true;
        relief.Pressed += () =>
        {
            ReliefSession.Start();
            SceneRouter.Instance.LoadAndEnter(SceneRouter.Scenes.Battle);
        };
        return actions;
    }

    private void FitCardColumns()
    {
        var gap = _grid.GetThemeConstant("h_separation");
        var width = _scroll.Size.X - _scroll.GetVScrollBar().GetCombinedMinimumSize().X;
        var minWidth = _category == 0 ? HeroRosterCard.MinimumWidth : CardTile.NativeSize.X;
        var columns = Math.Max(1, Mathf.FloorToInt((width + gap) / (minWidth + gap)));
        _grid.Columns = _category == 0 ? Math.Min(columns, TrainingContent.TeamSize) : columns;
    }

    private void SetSelectedDeck(DeckPreset preset)
    {
        _chosen = preset;
        _selected.Clear();
        _selected.UnionWith(preset.CardIds);
        _team.Clear();
        _team.AddRange(TrainingContent.Catalog().TeamIds(preset.HeroIds));
    }

    private void RefreshCards()
    {
        foreach (var child in _grid.GetChildren()) { _grid.RemoveChild(child); child.QueueFree(); }
        FitCardColumns();
        _grid.SizeFlagsVertical = _category == 0 ? SizeFlags.ExpandFill : SizeFlags.Fill;
        if (_category == 0)
        {
            var group = CollectionOnly ? new ButtonGroup() : null;
            foreach (var definition in _heroes)
            {
                var tile = PeripheralLayout.Button($"Hero{definition.character_number}", "");
                tile.ToggleMode = true;
                tile.ButtonGroup = group;
                var state = HeroRosterCard.Populate(tile, new HeroCardInstance(definition));
                void Inspect() => ShowReference(definition.display_name, BattleReadout.Hero(definition));
                if (CollectionOnly)
                {
                    state.Hide();
                    tile.Pressed += Inspect;
                }
                else
                {
                    var id = definition.id.ToString();
                    HeroRosterCard.SetSelected(tile, state, _team.Contains(id));
                    tile.GuiInput += input =>
                    {
                        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) Inspect();
                    };
                    tile.Pressed += () =>
                    {
                        Inspect();
                        if (!_team.Remove(id) && _team.Count < TrainingContent.TeamSize) _team.Add(id);
                        var selected = _team.Contains(id);
                        HeroRosterCard.SetSelected(tile, state, selected);
                        UpdateCount();
                        if (!selected && _team.Count == TrainingContent.TeamSize)
                            _validation.Text = "阵容已满，请先点一名出战英雄撤下";
                    };
                }
                _grid.AddChild(tile);
            }
        }
        else foreach (var definition in _cards.Where(card => card.card_kind == (_category == 1 ? CardDefinition.CardKind.Active : CardDefinition.CardKind.Passive)))
        {
            var card = new CardInstance(definition);
            var tile = _cardScene.Instantiate<CardTile>();
            _grid.AddChild(tile);
            tile.Setup(card);
            tile.TooltipText = CardRuleLayout.Summary(definition);
            tile.ToggleMode = _editing != null;
            var id = definition.id.ToString();
            var owned = _owned.Contains(id);
            tile.SetPressedNoSignal(_selected.Contains(id));
            ApplySelectionStyle(tile, _selected.Contains(id));
            if (!owned)
            {
                tile.GetChild<CardVisual>(0).SetArtworkTint(new Color(.64f, .66f, .73f));
                tile.TooltipText = $"未招募 · {PlayerProgress.CardPrice(definition)} 点学院补给\n{CardRuleLayout.Summary(definition)}";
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
        _teamButton.Text = $"调整阵容　{_team.Count}/{TrainingContent.TeamSize}";
        _teamNames.Text = _team.Count == 0 ? "尚未选择英雄" :
            string.Join("、", _team.Select(id => _heroes.First(hero => hero.id.ToString() == id).display_name));
        _deckCount.Text = _category == 0
            ? $"英雄卡　共 {_heroes.Count} 名　·　点击出战或撤下，右键查看详情"
            : $"{CategoryNames[_category]}　　主动 {active}/10　被动 {passive}/5";
        var valid = IsPlayable();
        var nameMissing = _editing != null && string.IsNullOrWhiteSpace(_name?.Text);
        _validation.Text = !_selected.All(_owned.Contains) ? "卡组含尚未招募的锦囊" :
            _team.Count < TrainingContent.TeamSize ? $"还需 {TrainingContent.TeamSize - _team.Count} 名出战英雄" :
            !valid ? $"还需 {10 - active} 张主动、{5 - passive} 张被动" :
            nameMissing ? "请输入卡组名称" : "牌组符合出战条件";
        _validation.TooltipText = "";
        if (_editing == null && StoryRun.IsTraining && BattleScenarioSession.Current == null && valid)
        {
            var catalog = TrainingContent.Catalog();
            var roster = catalog.ResolveTeam(_team).ToArray();
            int ours = BattleRules.FormationDamage(roster);
            int theirs = BattleRules.FormationDamage(TrainingOpponent.Resolve(catalog, roster));
            _validation.Text = $"我方{BattleRules.FormationText(ours)}　敌方{BattleRules.FormationText(theirs)}";
            _validation.TooltipText = "自由训练按初始阵容调整普攻。以一名先锋、一名祭司为基准。\n少一名先锋 +6，多一名 −6。多一名祭司 +2，少一名 −2。\n阵亡和转职不改变这项调整。反伤和技能不变。";
        }
        _start.Disabled = !valid || nameMissing;
    }
    private void OnStartPressed()
    {
        if (!IsPlayable()) return;
        var selected = _cards.Where(card => _selected.Contains(card.id.ToString())).Select(card => card.id.ToString()).ToList();
        if (_editing != null)
        {
            _editing.CardIds = selected;
            _editing.HeroIds = [.._team];
            _editing.Name = _name!.Text;
            if (!DeckPresetStore.Save(_editing, _cards))
            {
                SystemNotice.Instance.Show("卡组无法保存，请检查名称、数量或存档目录");
                return;
            }
            SceneRouter.Instance.Back();
            return;
        }
        if (_chosen != null && (!_team.SequenceEqual(_chosen.HeroIds) || _chosen.Id != DeckPresetStore.Active(_cards).Id)
            && !DeckPresetStore.Use(_chosen.Id, _cards, _team))
            SystemNotice.Instance.Show("本局使用所选阵容和锦囊，出战设置未能保存");
        GameSaveManager.SelectedDeckIds.Clear();
        GameSaveManager.SelectedDeckIds.AddRange(selected);
        GameSaveManager.SelectedHeroIds.Clear();
        GameSaveManager.SelectedHeroIds.AddRange(_team);
        SceneRouter.Instance.LoadAndEnter(SceneRouter.Scenes.Battle);
    }

    private bool IsPlayable() => _team.Count == TrainingContent.TeamSize &&
        DeckPresetStore.IsValid(_cards, _selected) && _selected.All(_owned.Contains);
}
