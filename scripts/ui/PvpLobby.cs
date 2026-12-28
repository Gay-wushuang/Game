using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SecureRandom = System.Security.Cryptography.RandomNumberGenerator;

public partial class PvpLobby : Control
{
    private static readonly Color Muted = new(.70f, .74f, .83f);
    private static readonly Color Accent = new(.96f, .73f, .46f);
    private static readonly Color Friendly = new(.53f, .80f, .93f);
    private static readonly Color Opposing = new(.99f, .57f, .63f);
    private HeroDefinition[] _heroes = [];
    private Dictionary<string, CardDefinition> _cards = new(StringComparer.Ordinal);
    private PvpMatch? _host;
    private PvpConnection? _connection;
    private PvpView? _view;
    private bool _hosting, _local, _waiting, _curtain, _closed, _sending;
    private int _seat, _selectedHero = -1, _clockSeat = -1, _clockMatch, _clockRound;
    private ulong _deadline, _lastClockDraw, _sentAt;
    private int _guestSeconds;
    private string _status = "", _selectedCard = "";
    private string _compatibility = "";
    private readonly LoadoutSelection[] _loadouts = [new(), new()];
    private Label? _timer;
    private VBoxContainer _layout = null!;
    private Control? _page;
    private LineEdit _ip = null!, _secret = null!;
    private SpinBox _port = null!;
    private string _lastAddress = "", _lastSecret = "";
    private int _lastPort = PvpConnection.DefaultPort;

    public override void _Ready()
    {
        var data = GD.Load<TrainingContent>("res://data/training_content.tres");
        // 切磋使用独立的首发、后援与固定锦囊预设，不读取单人编队。
        _heroes = data.StarterHeroes.ToArray();
        _cards = CardCatalog.Load().ToDictionary(card => card.id.ToString());
        _compatibility = PvpMatch.CompatibilitySignature(_heroes, _cards.Values);
        Render();
    }

    public override void _Process(double delta)
    {
        _connection?.Poll();
        if (_closed)
        {
            _closed = false;
            EndSession();
            Render();
        }
        if (_sending && Time.GetTicksMsec() - _sentAt > 6000)
        {
            _sending = false;
            _status = "对方尚未确认指令，请检查网络后再试。";
            Render();
        }
        if (_hosting && _host is { ActiveSeat: >= 0, Winner: PvpMatch.Ongoing } && ClockSeconds == 0)
        {
            _host.Timeout();
            UpdateView();
        }
        if (_timer != null && Time.GetTicksMsec() - _lastClockDraw >= 250)
        {
            _lastClockDraw = Time.GetTicksMsec();
            var seconds = _hosting ? ClockSeconds : Math.Max(0, _guestSeconds - (int)((Time.GetTicksMsec() - _deadline) / 1000));
            _timer.Text = $"剩余 {seconds} 秒";
        }
    }

    public override void _ExitTree() => EndSession();

    private int ClockSeconds => (int)((Math.Max(0L, (long)_deadline - (long)Time.GetTicksMsec()) + 999) / 1000);

    private void Render()
    {
        _timer = null;
        if (_page != null)
        {
            RemoveChild(_page);
            _page.QueueFree();
        }
        var page = new Control();
        AddChild(page);
        page.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _page = page;
        _layout = PeripheralLayout.Build(page, "双人切磋", Header(), "pvp", "orbit", GoBack);
        if (_waiting) WaitingRoom();
        else if (_view == null) Lobby();
        else if (_curtain) Handover();
        else if (_view.Winner != PvpMatch.Ongoing) Result();
        else if (_view.ActiveSeat < 0) Loadout();
        else Battle();
        if (_status.Length > 0)
        {
            var message = PeripheralLayout.Label(_status, 20, Accent);
            message.Name = "DuelStatus";
            _layout.AddChild(message);
        }
    }

    private string Header()
    {
        if (_view == null) return "同屏轮流游玩，或和朋友在局域网交手";
        return $"第 {_view.Match} 局　　玩家 {_seat + 1}　　比分 {_view.OwnWins} : {_view.OpponentWins}";
    }

    private void Lobby()
    {
        var panels = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        panels.AddThemeConstantOverride("separation", 24);
        _layout.AddChild(panels);
        var mode = Column(panels);
        Label(mode, "同屏对战", 32, Friendly);
        Label(mode, "两位玩家共用一台电脑。选队和每次交接时先遮住战况，拿到操作权再翻开手牌。", 23);
        AddButton(mode, "LocalBattleButton", "开始同屏对战", StartLocal);
        Label(mode, "\n切磋规则", 25, Accent);
        Label(mode, "每人选首发、后援和战术。首发同时出场，第二轮起可投入后援。普通攻击耗 1 AP，选择合适的目标能减轻反伤。", 21);
        Label(mode, "每回合抽 4 张，未用手牌在回合结束时弃置。伏牌上限为 2。第六轮开始疲劳加剧，第十二轮后按场上剩余生命判定。", 21);
        var online = Column(panels);
        Label(online, "局域网对战", 32, Opposing);
        Label(online, "在可信局域网建房。房主将 IP、UDP 端口和房间码告诉另一位玩家。", 23);
        _port = new SpinBox { Name = "RoomPort", MinValue = 1024, MaxValue = 65535, Value = _lastPort, CustomMinimumSize = new(0, 46) };
        PeripheralLayout.StyleInput(_port.GetLineEdit());
        Label(online, "UDP 端口", 20);
        online.AddChild(_port);
        AddButton(online, "HostBattleButton", "创建房间", Host);
        _ip = new LineEdit { Name = "RoomAddress", Text = _lastAddress, PlaceholderText = "房主的 IP 地址", MaxLength = 120, CustomMinimumSize = new(0, 48) };
        _secret = new LineEdit { Name = "RoomCode", Text = _lastSecret, PlaceholderText = "6 位房间码", MaxLength = 6, CustomMinimumSize = new(0, 48) };
        PeripheralLayout.StyleInput(_ip);
        PeripheralLayout.StyleInput(_secret);
        online.AddChild(_ip);
        online.AddChild(_secret);
        AddButton(online, "JoinBattleButton", "加入房间", Join);
    }

    private void StartLocal()
    {
        _local = true;
        _seat = 0;
        _host = CreateMatch();
        UpdateView();
    }

    private void Host()
    {
        var port = _lastPort = (int)_port.Value;
        var secret = SecureRandom.GetInt32(100_000, 1_000_000).ToString();
        _connection = new(_compatibility);
        var error = _connection.Listen(port, secret);
        if (error != Error.Ok) { SocketError($"无法创建 UDP {port} 房间", error); return; }
        _hosting = _waiting = true;
        _seat = 0;
        _connection.Ready += () =>
        {
            _waiting = false;
            _status = "";
            _host = CreateMatch();
            UpdateView();
        };
        _connection.CommandReceived += command => Apply(1, command);
        _connection.Closed += OnClosed;
        var addresses = IP.GetLocalAddresses().Where(address => address.Contains('.') && !address.StartsWith("127.")).ToArray();
        _status = $"等待玩家加入\n本机 IP：{(addresses.Length > 0 ? string.Join("、", addresses) : "127.0.0.1")}　端口：{port}　房间码：{secret}";
        Render();
    }

    private void Join()
    {
        var address = _lastAddress = _ip.Text.Trim();
        var secret = _lastSecret = _secret.Text.Trim();
        _lastPort = (int)_port.Value;
        if (!System.Net.IPAddress.TryParse(address, out _) || secret.Length != 6 || secret.Any(ch => ch is < '0' or > '9'))
        {
            _status = "请输入有效的 IP 和 6 位房间码。";
            if (_layout.GetNodeOrNull<Label>("ConnectionError") is { } errorLabel) errorLabel.Text = _status;
            else
            {
                var alert = PeripheralLayout.Label(_status, 20, Accent);
                alert.Name = "ConnectionError";
                _layout.AddChild(alert);
            }
            return;
        }
        _connection = new(_compatibility);
        var error = _connection.Join(address, _lastPort, secret);
        if (error != Error.Ok) { SocketError("无法连接", error); return; }
        _seat = 1;
        _waiting = true;
        _status = "正在加入房间……";
        _connection.Closed += OnClosed;
        _connection.ViewReceived += (view, seconds, message) =>
        {
            _waiting = _sending = false;
            _view = view;
            _status = message;
            _guestSeconds = seconds;
            _deadline = Time.GetTicksMsec();
            ClearSelection();
            Render();
        };
        Render();
    }

    private PvpMatch CreateMatch() => new(_heroes, _cards.Values, SecureRandom.GetInt32(int.MaxValue));

    private void SocketError(string message, Error error)
    {
        EndSession();
        _status = $"{message}（{error}）";
        Render();
    }

    private void OnClosed(string reason) { _closed = true; _status = reason; }

    private void WaitingRoom()
    {
        var panel = PeripheralLayout.Panel(_layout);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 24);
        panel.AddChild(content);
        Label(content, _hosting ? "房间已建立" : "正在连接", 36, Friendly);
        Label(content, _hosting ? "请让朋友在另一台电脑上输入以下房间信息。" : "正在等待房主确认。", 23);
        AddButton(content, "CancelConnectionButton", "取消", () => { EndSession(); _status = ""; Render(); });
    }

    private void Handover()
    {
        var panel = PeripheralLayout.Panel(_layout);
        var center = new CenterContainer();
        panel.AddChild(center);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 20);
        center.AddChild(body);
        var name = _view!.Winner == PvpMatch.Ongoing && _view.ActiveSeat >= 0 ? "开始回合" : "继续";
        Label(body, $"请交给玩家 {_seat + 1}", 40, Accent);
        Label(body, "另一位玩家移开视线后，再查看手牌。", 22);
        AddButton(body, "RevealTurnButton", name, () => { _curtain = false; Render(); });
    }

    private void Loadout()
    {
        var view = _view!;
        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 24);
        _layout.AddChild(columns);
        var left = Column(columns);
        Label(left, $"玩家 {_seat + 1} 的阵容", 34, Friendly);
        if (view.OwnReady)
        {
            Label(left, "阵容已锁定。等待对手选择。", 23, Accent);
            return;
        }
        Label(left, "首发英雄", 22);
        var opener = HeroSelect("OpeningHero", _loadouts[_seat].Opening);
        left.AddChild(opener);
        Label(left, "后援英雄", 22);
        var reserve = HeroSelect("ReserveHero", _loadouts[_seat].Reserve);
        left.AddChild(reserve);
        var stats = Label(left, "", 21, Accent);
        void Describe() => stats.Text = $"{_heroes[opener.Selected].display_name} 首发，{_heroes[reserve.Selected].display_name} 从第 2 轮起部署。";
        opener.ItemSelected += index => { _loadouts[_seat] = _loadouts[_seat] with { Opening = (int)index }; Describe(); };
        reserve.ItemSelected += index => { _loadouts[_seat] = _loadouts[_seat] with { Reserve = (int)index }; Describe(); };
        Describe();

        var right = Column(columns);
        Label(right, "战术牌组", 34, Opposing);
        var tactic = new OptionButton { Name = "DeckStyle", CustomMinimumSize = new(0, 56) };
        PeripheralLayout.StyleButton(tactic);
        foreach (var preset in PvpMatch.Presets) tactic.AddItem(preset.Name);
        tactic.Select(_loadouts[_seat].Preset);
        right.AddChild(tactic);
        var summary = Label(right, "", 22);
        var list = Label(right, "", 19);
        void DescribeDeck()
        {
            var preset = PvpMatch.Presets[tactic.Selected];
            summary.Text = preset.Summary;
            var byCode = _cards.Values.ToDictionary(card => card.design_code);
            list.Text = string.Join("、", preset.Cards.Select(code => byCode[code].display_name));
        }
        tactic.ItemSelected += index => { _loadouts[_seat] = _loadouts[_seat] with { Preset = (int)index }; DescribeDeck(); };
        DescribeDeck();
        var ready = AddButton(right, "ReadyDuelButton", view.OpponentReady ? "锁定阵容并开战" : "锁定阵容", () =>
        {
            if (opener.Selected == reserve.Selected)
            {
                stats.Text = "首发和后援必须选择不同英雄。";
                return;
            }
            Submit(PvpActionKind.Ready, opener.Selected, reserve.Selected, tactic.Selected.ToString());
        });
        ready.Disabled = _sending;
    }

    private OptionButton HeroSelect(string name, int selected)
    {
        var button = new OptionButton { Name = name, CustomMinimumSize = new Vector2(0, 58) };
        PeripheralLayout.StyleButton(button);
        foreach (var hero in _heroes)
            button.AddItem($"{hero.display_name} · {hero.TypeName()} · 生命 {(int)Math.Ceiling(hero.max_hp * .6)} · 攻击 {hero.attack}");
        button.Select(selected);
        return button;
    }

    private void Battle()
    {
        var view = _view!;
        var ownTurn = view.ActiveSeat == _seat;
        _layout.AddThemeConstantOverride("separation", 12);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 14);
        _layout.AddChild(header);
        var turn = Label(header, $"第 {view.Round}/{PvpMatch.RoundLimit} 轮　{(ownTurn ? "你的回合" : "对手回合")}", 30, ownTurn ? Accent : Muted);
        turn.AutowrapMode = TextServer.AutowrapMode.Off;
        header.AddChild(AcademyArt.Emblem("energy", 36));
        Label(header, $"AP {view.ActionPoints}", 28, Accent).AutowrapMode = TextServer.AutowrapMode.Off;
        if (!_local)
        {
            _timer = Label(header, $"剩余 {(_hosting ? ClockSeconds : _guestSeconds)} 秒", 20);
            _timer.AutowrapMode = TextServer.AutowrapMode.Off;
            _timer.VerticalAlignment = VerticalAlignment.Center;
        }
        var sections = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        sections.AddThemeConstantOverride("separation", 22);
        _layout.AddChild(sections);
        var field = Column(sections, 2.1f);
        var selected = view.Hand.FirstOrDefault(card => card.InstanceId == _selectedCard);
        var chosen = selected == null ? null : _cards.GetValueOrDefault(selected.DefinitionId);
        BattleSide(field, view, opponent: true);
        var enemy = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        enemy.AddThemeConstantOverride("separation", 16);
        field.AddChild(enemy);
        for (var index = 0; index < 2; index++)
        {
            var slot = index;
            var hero = view.OpponentHeroes.ElementAtOrDefault(index);
            var clickable = ownTurn && !_sending && hero?.Hp > 0 &&
                (chosen?.target_kind == CardDefinition.TargetKind.Enemy && selected?.Playable == true || _selectedHero >= 0);
            UnitTile(enemy, hero, Opposing, clickable, false, () =>
            {
                if (chosen != null) Submit(PvpActionKind.Play, slot, card: _selectedCard);
                else Submit(PvpActionKind.Attack, _selectedHero, slot);
            });
        }
        BattleSide(field, view, opponent: false);
        var ally = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        ally.AddThemeConstantOverride("separation", 16);
        field.AddChild(ally);
        for (var index = 0; index < 2; index++)
        {
            var slot = index;
            var hero = view.OwnHeroes.ElementAtOrDefault(index);
            var canUseTarget = chosen?.target_kind == CardDefinition.TargetKind.AllyHero && selected?.Playable == true;
            var reserve = index == 1 && hero == null ? view.Reserve : null;
            var canDeploy = reserve != null && view.CanDeploy;
            var clickable = ownTurn && !_sending && (canDeploy || (hero?.Hp > 0 && (canUseTarget || hero.CanAttack)));
            UnitTile(ally, hero ?? reserve, Friendly, clickable, _selectedHero == index, () =>
            {
                if (canDeploy) Submit(PvpActionKind.Deploy);
                else if (canUseTarget) Submit(PvpActionKind.Play, slot, card: _selectedCard);
                else { _selectedCard = ""; _selectedHero = _selectedHero == slot ? -1 : slot; Render(); }
            }, reserve != null ? (view.CanDeploy ? "点击部署后援" : "第 2 轮起可部署") : null);
        }
        var detail = Column(sections);
        Label(detail, chosen?.display_name ?? "战斗记录", 28, Accent);
        if (chosen != null)
        {
            Label(detail, chosen.rules_text, 20);
            Label(detail, selected!.Playable ? "选择合法英雄或确认用牌。" : "这张牌当前不可使用。", 19, Muted);
            var targetless = chosen.card_kind == CardDefinition.CardKind.Passive ||
                (chosen.target_kind != CardDefinition.TargetKind.AllyHero && chosen.target_kind != CardDefinition.TargetKind.Enemy);
            if (targetless)
            {
                var button = AddButton(detail, "ConfirmDuelCardButton", chosen.card_kind == CardDefinition.CardKind.Passive ? "盖放伏牌" : "确认用牌",
                    () => Submit(PvpActionKind.Play, card: _selectedCard));
                button.Disabled = !selected.Playable || _sending;
            }
            if (view.CanRedraw)
            {
                var redraw = AddButton(detail, "RedrawDuelCardButton", "替换这张牌（仅首轮一次）", () => Submit(PvpActionKind.Redraw, card: _selectedCard));
                redraw.Icon = AcademyArt.Icon("draw");
                redraw.AddThemeConstantOverride("icon_max_width", 32);
                redraw.Disabled = _sending;
            }
        }
        else if (_selectedHero >= 0)
            Label(detail, "选择一名敌方英雄发起普通攻击。", 21);
        var record = new RichTextLabel { Text = string.Join("\n", view.Log), ScrollFollowing = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        record.AddThemeFontSizeOverride("normal_font_size", 19);
        detail.AddChild(record);
        var bottom = new HBoxContainer();
        bottom.AddThemeConstantOverride("separation", 9);
        _layout.AddChild(bottom);
        if (view.Hand.Length == 0)
        {
            bottom.AddChild(AcademyArt.Emblem("draw"));
            var empty = Label(bottom, ownTurn ? "当前没有手牌" : "等待对手结束回合", 22);
            empty.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            empty.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            var hand = new HandFan { Name = "DuelHand", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new(0, CardTile.NativeSize.Y + 28) };
            bottom.AddChild(hand);
            hand.SetSelected(Array.FindIndex(view.Hand, card => card.InstanceId == _selectedCard));
            foreach (var card in view.Hand)
            {
                var definition = _cards[card.DefinitionId];
                var tile = new CardTile { Name = "DuelCard" };
                hand.AddChild(tile);
                tile.Setup(new CardInstance(definition, instanceId: card.InstanceId) { RuntimeCostOverride = card.Cost });
                tile.TooltipText = definition.rules_text;
                // 即使 AP 不够，首轮仍可选择这张牌换牌。
                if (!card.Playable) tile.GetChild<CardVisual>(0).SetArtworkTint(new Color(.70f, .72f, .78f));
                tile.CardChosen += _ => SelectDuelCard(_selectedCard == card.InstanceId ? "" : card.InstanceId);
                tile.DetailRequested += _ => SelectDuelCard(card.InstanceId);
            }
        }
        var actions = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        bottom.AddChild(actions);
        AddButton(actions, "DuelEndTurnButton", "结束回合", () => Submit(PvpActionKind.EndTurn)).Disabled = !ownTurn || _sending;
        AddButton(actions, "DuelConcedeButton", "认输", ConfirmConcede).Disabled = _sending;
    }

    private void SelectDuelCard(string instanceId)
    {
        _selectedHero = -1;
        _selectedCard = instanceId;
        _status = "";
        Render();
    }

    private void BattleSide(Container field, PvpView view, bool opponent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        field.AddChild(row);
        Label(row, opponent ? "对手" : "我方", 23, opponent ? Opposing : Friendly).AutowrapMode = TextServer.AutowrapMode.Off;
        var count = opponent ? view.OpponentTrapCount : view.OwnTraps.Length;
        void OpenGate() => ShowDuelTraps(field, view, opponent);
        var gate = AddButton(row, opponent ? "DuelEnemyGate" : "DuelOwnGate", $"战门 {count}/{PvpMatch.GateCapacity}", OpenGate);
        gate.Disabled = count == 0;
        gate.CustomMinimumSize = new Vector2(0, 38);
        gate.AddThemeFontSizeOverride("font_size", 18);
        gate.TooltipText = opponent ? "查看对手盖放的卡背" : "查看我方伏牌和效果";
        MiniBacks(row, count, OpenGate);
        if (opponent)
        {
            Label(row, $"手牌 {view.OpponentHandCount}", 19).AutowrapMode = TextServer.AutowrapMode.Off;
            MiniBacks(row, view.OpponentHandCount);
            if (view.OpponentHasReserve) Label(row, "尚有后援", 19).AutowrapMode = TextServer.AutowrapMode.Off;
        }
        else if (count > 0)
            Label(row, string.Join(" / ", view.OwnTraps.Select(id => _cards[id].display_name)), 19, Friendly).SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    private static void MiniBacks(Container row, int count, Action? open = null)
    {
        if (count == 0) return;
        var stack = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        stack.AddThemeConstantOverride("separation", -13);
        if (open != null)
        {
            stack.MouseDefaultCursorShape = CursorShape.PointingHand;
            stack.GuiInput += input =>
            {
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) open();
            };
        }
        row.AddChild(stack);
        for (var i = 0; i < count; i++)
        {
            var back = CardTile.CreateBackTexture();
            back.CustomMinimumSize = new Vector2(28, 36);
            stack.AddChild(back);
        }
    }

    private void ShowDuelTraps(Container field, PvpView view, bool opponent)
    {
        var popup = new PopupPanel { Name = "DuelTrapPreview", Unresizable = true };
        popup.AddThemeStyleboxOverride("panel", AcademyStyle.Panel(inner: true));
        field.AddChild(popup);
        popup.PopupHide += popup.QueueFree;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 18);
        popup.AddChild(row);
        if (opponent)
        {
            for (var i = 0; i < view.OpponentTrapCount; i++)
            {
                var back = CardTile.CreateBackTexture();
                back.CustomMinimumSize = CardTile.NativeSize;
                row.AddChild(back);
            }
        }
        else
        {
            foreach (var id in view.OwnTraps)
            {
                var definition = _cards[id];
                var column = new VBoxContainer { CustomMinimumSize = new Vector2(280, 0) };
                row.AddChild(column);
                var card = new CardTile { MouseFilter = MouseFilterEnum.Ignore };
                column.AddChild(card);
                card.Setup(new CardInstance(definition));
                Label(column, definition.rules_text, 18);
            }
        }
        popup.PopupCentered();
    }

    private void UnitTile(Container row, PvpHeroView? hero, Color color, bool clickable, bool selected, Action action, string? deployment = null)
    {
        var button = AddButton(row, "DuelHero", "", action);
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.SizeFlagsVertical = SizeFlags.ExpandFill;
        button.Disabled = !clickable;
        button.CustomMinimumSize = new Vector2(0, 180);
        var frame = AcademyArt.Box(color == Opposing ? "slot_enemy" : "slot_ally");
        if (selected) frame.ModulateColor = new Color(1.45f, 1.25f, .75f);
        button.AddThemeStyleboxOverride("normal", frame);
        button.AddThemeStyleboxOverride("disabled", frame);
        var body = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Center };
        button.AddChild(body);
        body.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, margin: 10);
        body.AddThemeConstantOverride("separation", 18);
        if (hero == null)
        {
            Label(body, "空阵位", 22).AutowrapMode = TextServer.AutowrapMode.Off;
            return;
        }
        var definition = Array.Find(_heroes, item => item.id.ToString() == hero.Id);
        var idle = definition?.idle_artwork ?? definition?.artwork;
        var art = hero.Hp > 0 ? idle : definition?.defeated_artwork ?? idle;
        if (art != null)
        {
            body.AddChild(new TextureRect
            {
                Texture = art, TextureFilter = TextureFilterEnum.Nearest,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, CustomMinimumSize = new Vector2(128, 160),
                FlipH = color == Opposing,
                Modulate = hero.Hp > 0 ? Colors.White : new Color(.42f, .42f, .45f),
                MouseFilter = MouseFilterEnum.Ignore,
            });
        }
        var info = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddChild(info);
        Label(info, $"{hero.Name}　{hero.Class}", 24, color);
        var stats = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        info.AddChild(stats);
        stats.AddChild(AcademyArt.Emblem("heart", 24));
        Label(stats, $"{hero.Hp}/{hero.MaxHp}　ATK {hero.Attack}" + (hero.Stars > 0 ? $"　★{hero.Stars}" : ""), 20)
            .AutowrapMode = TextServer.AutowrapMode.Off;
        if (hero.Shield > 0 || hero.Hp == 0 || deployment != null)
        {
            var status = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            info.AddChild(status);
            if (hero.Shield > 0 && hero.Hp > 0 && deployment == null) status.AddChild(AcademyArt.Emblem("shield", 24));
            Label(status, deployment ?? (hero.Hp > 0 ? $"护盾 {hero.Shield}" : "已倒下"), 18, Accent)
                .AutowrapMode = TextServer.AutowrapMode.Off;
        }
    }

    private void Result()
    {
        var view = _view!;
        var panel = PeripheralLayout.Panel(_layout);
        var center = new CenterContainer();
        panel.AddChild(center);
        var body = new VBoxContainer { CustomMinimumSize = new Vector2(410, 0) };
        body.AddThemeConstantOverride("separation", 20);
        center.AddChild(body);
        var title = view.Winner == PvpMatch.Draw ? "平局" : _local ? $"玩家 {view.Winner + 1} 获胜" : view.Winner == _seat ? "胜利" : "失败";
        Label(body, title, 44, Accent);
        Label(body, view.ResultReason, 23);
        AddButton(body, "DuelRematchButton", view.OwnRematch ? "等待对手确认" : "再战一局", () => Submit(PvpActionKind.Rematch)).Disabled = view.OwnRematch || _sending;
        AddButton(body, "DuelExitButton", "退出房间", () => { EndSession(); _status = ""; Render(); });
    }

    private void ConfirmConcede()
    {
        var modal = new ConfirmationDialog { Title = "确认认输", DialogText = "认输会将本局胜利记给对手。", OkButtonText = "认输" };
        PeripheralLayout.StyleDialog(modal, destructive: true);
        AddChild(modal);
        modal.Confirmed += () => { modal.QueueFree(); Submit(PvpActionKind.Concede); };
        modal.Canceled += modal.QueueFree;
        modal.PopupCentered();
    }

    private void Submit(PvpActionKind kind, int first = -1, int second = -1, string card = "")
    {
        if (_view == null || _sending || _curtain) return;
        var action = new PvpAction(kind, _view.Revision, first, second, card);
        if (_host != null) Apply(_seat, action);
        else if (_connection?.Established == true)
        {
            _sending = true;
            _sentAt = Time.GetTicksMsec();
            _connection.SendCommand(action);
            Render();
        }
    }

    private void Apply(int seat, PvpAction action)
    {
        if (_host == null) return;
        if (_hosting && _host.ActiveSeat >= 0 && _host.Winner == PvpMatch.Ongoing && ClockSeconds == 0)
        {
            _host.Timeout();
            UpdateView();
            return;
        }
        if (!_host.TryAction(seat, action, out var error))
        {
            if (seat == 1 && _hosting) _connection?.SendView(_host.ViewFor(1), ClockSeconds, error);
            else { _status = error; Render(); }
            return;
        }
        _status = "";
        if (_local)
        {
            if (_host.Winner == PvpMatch.Ongoing && _host.ActiveSeat >= 0) HandoverTo(_host.ActiveSeat);
            else if (action.Kind is PvpActionKind.Ready or PvpActionKind.Rematch) HandoverTo(1 - _seat);
        }
        UpdateView();
    }

    private void HandoverTo(int seat)
    {
        if (seat == _seat) return;
        _curtain = true;
        _seat = seat;
    }

    private void UpdateView()
    {
        if (_host == null) return;
        if (_hosting && _host.ActiveSeat >= 0 && (_host.ActiveSeat != _clockSeat || _host.MatchNumber != _clockMatch || _host.Round != _clockRound))
        {
            _clockSeat = _host.ActiveSeat;
            _clockMatch = _host.MatchNumber;
            _clockRound = _host.Round;
            _deadline = Time.GetTicksMsec() + PvpMatch.TurnSeconds * 1000;
        }
        _view = _host.ViewFor(_seat);
        if (_hosting) _connection?.SendView(_host.ViewFor(1), ClockSeconds);
        ClearSelection();
        Render();
    }

    private void GoBack()
    {
        if (!_waiting && _view == null) { SceneRouter.Instance.Back(); return; }
        if (_curtain && _view is { ActiveSeat: >= 0, Winner: PvpMatch.Ongoing })
        {
            var modal = new ConfirmationDialog { Title = "退出同屏对战", DialogText = "结束本局并返回房间列表。", OkButtonText = "退出" };
            PeripheralLayout.StyleDialog(modal, destructive: true);
            AddChild(modal);
            modal.Confirmed += () => { modal.QueueFree(); EndSession(); _status = ""; Render(); };
            modal.Canceled += modal.QueueFree;
            modal.PopupCentered();
            return;
        }
        if (_view is { ActiveSeat: >= 0, Winner: PvpMatch.Ongoing }) { ConfirmConcede(); return; }
        EndSession();
        _status = "";
        Render();
    }

    private void ClearSelection() { _selectedCard = ""; _selectedHero = -1; }

    private void EndSession()
    {
        _connection?.Dispose();
        _connection = null;
        _host?.Dispose();
        _host = null;
        _view = null;
        _loadouts[0] = new();
        _loadouts[1] = new();
        _seat = 0;
        _hosting = _local = _waiting = _curtain = _sending = false;
        _clockSeat = -1;
        ClearSelection();
    }

    private static Button AddButton(Container where, string name, string text, Action action)
    {
        var button = PeripheralLayout.Button(name, text, action);
        where.AddChild(button);
        return button;
    }

    private static Label Label(Container where, string value, int size, Color? color = null)
    {
        var label = PeripheralLayout.Label(value, size, color ?? Muted);
        label.MouseFilter = MouseFilterEnum.Ignore;
        where.AddChild(label);
        return label;
    }

    private static VBoxContainer Column(Container parent, float stretchRatio = 1f)
    {
        var panel = PeripheralLayout.Panel(parent);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.SizeFlagsStretchRatio = stretchRatio;
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 12);
        panel.AddChild(body);
        return body;
    }

    private sealed record LoadoutSelection(int Opening = 0, int Reserve = 1, int Preset = 0);
}
