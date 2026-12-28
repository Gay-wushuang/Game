using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class PvpSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            await LocalHandover();
            await LanLobbyFlow();
            await PlayLanMatch();
            // 让对战界面的临时 Godot 数组在引擎卸载前完成释放。
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GD.Print("PVP_SMOKE_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"PVP_SMOKE_FAILED: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task LocalHandover()
    {
        var lobby = GD.Load<PackedScene>("res://scenes/pvp_lobby.tscn").Instantiate<PvpLobby>();
        AddChild(lobby);
        Press(lobby, "LocalBattleButton");
        Press(lobby, "ReadyDuelButton");
        Check(lobby.FindChild("ReadyDuelButton", true, false) == null, "首发交接时仍显示玩家一的选队界面。");
        Press(lobby, "RevealTurnButton");
        Press(lobby, "ReadyDuelButton");
        if (lobby.FindChild("RevealTurnButton", true, false) != null) Press(lobby, "RevealTurnButton");
        Press(lobby, "DuelEndTurnButton");
        Check(lobby.FindChild("DuelEndTurnButton", true, false) == null, "结束回合后没有遮住上一个玩家的手牌。");
        Press(lobby, "RevealTurnButton");
        Check(lobby.FindChild("DuelEndTurnButton", true, false) is Button { Disabled: false }, "移交后下一位玩家无法操作。");
        await CheckDuelCards(lobby);
        var capture = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--pvp-screenshot=", StringComparison.Ordinal));
        if (capture != null)
        {
            GetTree().Root.Size = GetTree().Root.ContentScaleSize;
            for (var i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(GetViewport().GetTexture().GetImage().SavePng(capture["--pvp-screenshot=".Length..]) == Error.Ok, "对战截图保存失败。");
        }
        lobby.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task CheckDuelCards(PvpLobby lobby)
    {
        for (var frame = 0; frame < 4; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CardTile[] Hand() => Find<HandFan>(lobby, "DuelHand").GetChildren().OfType<CardTile>().ToArray();
        // 「阵地」套牌中的这两种伏牌会留到受伤或死亡，换手时仍可检查保密性。
        static bool StaysAfterHandover(CardTile tile) => tile.Card.Definition.design_code is "TP-001" or "TP-004";
        static string ExpectedArt(string id) => $"res://assets/art/cards/{id[5..]}/illustration.png";
        var hand = Hand();
        Check(hand.Length == 4 && hand.All(tile => !tile.FaceDown && tile.GetChild<CardVisual>(0).UsesPosterLayers &&
            tile.GetChild<CardVisual>(0).GetNode<TextureRect>("Illustration").Texture?.ResourcePath ==
                ExpectedArt(tile.Card.Definition.id.ToString()) &&
            tile.GetChild<CardVisual>(0).GetNode<Label>("APValue").Text == CardTile.CostText(tile.Card)),
            "双人对战手牌缺少插画或实际费用。");
        var replace = hand.First(tile => !StaysAfterHandover(tile));
        var removedId = replace.Card.InstanceId;
        replace.RequestDetail();
        Check(Find<Button>(lobby, "RedrawDuelCardButton").Icon != null, "卡牌详情缺少首轮换牌入口。");
        Press(lobby, "RedrawDuelCardButton");
        Check(Hand().Length == 4 && Hand().All(tile => tile.Card.InstanceId != removedId), "换牌后手牌未更新。");

        // 每人最多三轮即可过完 12 张牌，避免测试依赖随机发牌顺序。
        for (var turn = 0; turn < 4 && !Hand().Any(StaysAfterHandover); turn++)
        {
            Press(lobby, "DuelEndTurnButton");
            Press(lobby, "RevealTurnButton");
        }
        var trap = Hand().First(StaysAfterHandover);
        var definition = trap.Card.Definition;
        trap.EmitSignal(Button.SignalName.Pressed);
        Press(lobby, "ConfirmDuelCardButton");
        Press(lobby, "DuelOwnGate");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var own = Find<PopupPanel>(lobby, "DuelTrapPreview");
        Check(own.Visible && own.Size.X >= CardTile.NativeSize.X && own.Size.Y >= CardTile.NativeSize.Y &&
            own.FindChildren("*", "Button", true, false).OfType<CardTile>().Single() is { FaceDown: false } face &&
            face.Card.Definition.id == definition.id &&
            own.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text == definition.rules_text),
            "我方战门没有展开正确的牌面及效果。");
        own.Hide();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Press(lobby, "DuelEndTurnButton");
        Check(lobby.FindChild("DuelHand", true, false) == null && lobby.FindChild("DuelTrapPreview", true, false) == null,
            "交接时仍可看到上一位玩家的手牌或伏牌。");
        Press(lobby, "RevealTurnButton");
        Press(lobby, "DuelEnemyGate");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var enemy = Find<PopupPanel>(lobby, "DuelTrapPreview");
        var textures = enemy.FindChildren("*", "TextureRect", true, false).OfType<TextureRect>().ToArray();
        Check(enemy.Visible && enemy.Size.X >= CardTile.NativeSize.X && enemy.Size.Y >= CardTile.NativeSize.Y &&
            textures.Length == 1 && textures[0].Texture?.ResourcePath == "res://assets/art/cards/templates/card_back_common.png" &&
            enemy.FindChildren("*", "Label", true, false).Count == 0, "对手的战门应只展示一张卡背。");
        enemy.Hide();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print("[PASS] 双人手牌、换牌、我方战门牌面及对手卡背");
    }

    private async Task LanLobbyFlow()
    {
        var scene = GD.Load<PackedScene>("res://scenes/pvp_lobby.tscn");
        var host = scene.Instantiate<PvpLobby>();
        var guest = scene.Instantiate<PvpLobby>();
        AddChild(host);
        AddChild(guest);
        var port = FreeUdpPort();
        Find<SpinBox>(host, "RoomPort").Value = port;
        Press(host, "HostBattleButton");
        var ownerStatus = Find<Label>(host, "DuelStatus").Text;
        var code = ownerStatus[^6..];
        Check(ownerStatus.Contains("等待玩家加入") && code.All(char.IsAsciiDigit), "房主没有显示 UDP 房间信息。");

        Find<SpinBox>(guest, "RoomPort").Value = port;
        Find<LineEdit>(guest, "RoomAddress").Text = "127.0.0.1";
        Find<LineEdit>(guest, "RoomCode").Text = code == "999999" ? "111111" : "999999";
        Press(guest, "JoinBattleButton");
        await WaitForButton(guest, "JoinBattleButton");
        Check(Find<Label>(guest, "DuelStatus").Text.Contains("房间码"), "错误房间码没有收到拒绝理由。");
        Check(Find<LineEdit>(guest, "RoomAddress").Text == "127.0.0.1" && Find<SpinBox>(guest, "RoomPort").Value == port,
            "重新连接时丢失了 IP 或端口。");

        Find<LineEdit>(guest, "RoomCode").Text = code;
        Press(guest, "JoinBattleButton");
        await WaitForButton(guest, "ReadyDuelButton");
        Select(Find<OptionButton>(guest, "OpeningHero"), 2);
        Select(Find<OptionButton>(guest, "ReserveHero"), 3);
        Select(Find<OptionButton>(guest, "DeckStyle"), 2);
        Press(host, "ReadyDuelButton");
        await WaitForButton(guest, "ReadyDuelButton", button => button.Text.Contains("开战"));
        Check(Find<OptionButton>(guest, "OpeningHero").Selected == 2 && Find<OptionButton>(guest, "ReserveHero").Selected == 3
            && Find<OptionButton>(guest, "DeckStyle").Selected == 2, "收到房主的阵容锁定后丢失了本方选择。");
        Press(guest, "ReadyDuelButton");
        await WaitForButton(guest, "DuelEndTurnButton");
        host.QueueFree();
        await WaitForButton(guest, "JoinBattleButton");
        Check(Find<Label>(guest, "DuelStatus").Text.Contains("房主"), "断开后没有向加入方显示原因。");
        guest.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task WaitForButton(Node scene, string name, Func<Button, bool>? predicate = null)
    {
        var deadline = Time.GetTicksMsec() + 4000;
        while (scene.FindChild(name, true, false) is not Button button || predicate?.Invoke(button) == false)
        {
            if (Time.GetTicksMsec() >= deadline) throw new InvalidOperationException($"未在预期时间显示 {name}。");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void Select(OptionButton button, int index)
    {
        button.Select(index);
        button.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }

    private async Task PlayLanMatch()
    {
        var cards = CardCatalog.Load();
        var definitions = cards.ToDictionary(card => card.id.ToString());
        using var match = new PvpMatch(TrainingContent.Catalog().StarterHeroes, cards, 581);
        Check(match.Heroes.Select(hero => hero.character_number).SequenceEqual([1, 2, 3, 4]), "切磋应保留原四人英雄池");
        var signature = PvpMatch.CompatibilitySignature(match.Heroes, cards);
        using var host = new PvpConnection(signature);
        using var guest = new PvpConnection(signature);
        var port = FreeUdpPort();
        Check(host.Listen(port, "402381", "127.0.0.1") == Error.Ok, "无法建立环回测试 UDP 房间。");
        Check(guest.Join("127.0.0.1", port, "402381") == Error.Ok, "无法启动客户端。");
        PvpView? remote = null;
        var response = 0;
        var remoteError = "";
        void Publish(string error = "") => host.SendView(match.ViewFor(1), 60, error);
        host.Ready += () => Publish();
        host.CommandReceived += action =>
        {
            match.TryAction(1, action, out var error);
            Publish(error);
        };
        guest.ViewReceived += (view, seconds, error) => { remote = view; remoteError = error; response++; };
        await Until(() => remote != null, host, guest, "环回握手");
        Check(host.Established && guest.Established, "房主和客户端未建立有效连接。");

        async Task Command(int seat, PvpActionKind kind, int first = -1, int second = -1, string card = "", bool allowed = true, int? revision = null)
        {
            var before = match.Revision;
            var command = new PvpAction(kind, revision ?? before, first, second, card);
            var priorResponse = response;
            if (seat == 0)
            {
                var accepted = match.TryAction(0, command, out var localError);
                Check(accepted == allowed, $"房主指令 {kind} 检查不符：{localError}");
                Publish();
            }
            else guest.SendCommand(command);
            await Until(() => response > priorResponse, host, guest, $"收到 {kind} 的更新或拒绝");
            if (seat == 1) Check((remoteError.Length == 0) == allowed, $"客户端指令 {kind} 检查不符：{remoteError}");
            Check(match.Revision == before + (allowed ? 1 : 0) && remote?.Revision == match.Revision, "房主与来宾版本不一致。");
        }

        await Command(1, PvpActionKind.Ready, 2, 2, "1", allowed: false);
        await Command(0, PvpActionKind.Ready, 1, 2, "0");
        Check(remote?.OpponentHeroes.Length == 0 && remote.OpponentReady, "未开战就公开了对方阵容。");
        await Command(1, PvpActionKind.Ready, 2, 1, "1");
        var starter = match.ActiveSeat;
        var first = match.ViewFor(starter);
        Check(first.Hand.Length == 4 && first.ActionPoints == 4, "先手的起始手牌/AP 不符。");
        var ownPrivateCard = match.ViewFor(0).Hand.FirstOrDefault()?.InstanceId;
        if (ownPrivateCard != null) Check(!JsonSerializer.Serialize(remote).Contains(ownPrivateCard, StringComparison.Ordinal), "来宾获取了对方手牌 ID。");
        await Command(1 - starter, PvpActionKind.EndTurn, allowed: false);
        await Command(starter, PvpActionKind.Play, card: "forged-card", allowed: false);
        await Command(starter, PvpActionKind.EndTurn, allowed: false, revision: match.Revision - 1);
        await Command(starter, PvpActionKind.Redraw, card: first.Hand[0].InstanceId);
        Check(match.ViewFor(starter).Hand.Length == 4 && !match.ViewFor(starter).CanRedraw, "首轮换牌没有保持手牌数或次数限制。");
        await Command(starter, PvpActionKind.Attack, 0, 0);
        await Command(starter, PvpActionKind.Attack, 0, 0, allowed: false);

        var hadTraps = false;
        var hadSkill = false;
        var deployed = 0;
        for (var i = 0; i < PvpMatch.RoundLimit * 2 && match.Winner == PvpMatch.Ongoing; i++)
        {
            var seat = match.ActiveSeat;
            var view = match.ViewFor(seat);
            if (view.CanDeploy)
            {
                await Command(seat, PvpActionKind.Deploy);
                deployed++;
            }
            view = match.ViewFor(seat);
            foreach (var choice in view.Hand.Where(card => card.Playable).Take(5))
            {
                if (match.Winner != PvpMatch.Ongoing) break;
                var current = match.ViewFor(seat);
                var card = current.Hand.FirstOrDefault(card => card.InstanceId == choice.InstanceId);
                if (card?.Playable != true) continue;
                var definition = definitions[card.DefinitionId];
                if (definition.card_kind == CardDefinition.CardKind.Passive)
                {
                    await Command(seat, PvpActionKind.Play, card: choice.InstanceId);
                    hadTraps = true;
                    if (seat == 0) Check(!JsonSerializer.Serialize(remote).Contains(choice.InstanceId, StringComparison.Ordinal), "伏牌泄露了隐藏卡牌实例。");
                }
                else if (definition.handler_key is "DEAL_DAMAGE" or "TRUE_DAMAGE"
                    && Array.FindIndex(current.OpponentHeroes, hero => hero.Hp > 0) is var target && target >= 0)
                {
                    await Command(seat, PvpActionKind.Play, target, card: choice.InstanceId);
                    hadSkill = true;
                }
            }
            for (var index = 0; index < 2 && match.Winner == PvpMatch.Ongoing; index++)
            {
                view = match.ViewFor(seat);
                var target = Array.FindIndex(view.OpponentHeroes, hero => hero.Hp > 0);
                if (target >= 0 && view.OwnHeroes.ElementAtOrDefault(index)?.CanAttack == true)
                    await Command(seat, PvpActionKind.Attack, index, target);
            }
            if (match.Winner == PvpMatch.Ongoing) await Command(seat, PvpActionKind.EndTurn);
        }

        Check(hadTraps && hadSkill && deployed == 2, "实战未覆盖两名后援、伏牌和主动伤害。");
        Check(match.Winner != PvpMatch.Ongoing && remote?.Winner == match.Winner, "真实 LAN 对局未结算或结果未同步。");
        await Command(0, PvpActionKind.Rematch);
        await Command(1, PvpActionKind.Rematch);
        await Command(0, PvpActionKind.Ready, 0, 1, "2");
        await Command(1, PvpActionKind.Ready, 1, 0, "0");
        Check(match.MatchNumber == 2 && match.ActiveSeat == 1 - starter, "再战未清空对局或交换先手。");
        await Command(1, PvpActionKind.Concede);
        Check(match.Winner == 0 && remote?.Winner == 0, "来宾认输未同步。");
    }

    private async Task Until(Func<bool> predicate, PvpConnection server, PvpConnection client, string action)
    {
        var expires = Time.GetTicksMsec() + 3500;
        while (!predicate())
        {
            if (Time.GetTicksMsec() >= expires) throw new InvalidOperationException($"等待超时：{action}");
            server.Poll();
            client.Poll();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static int FreeUdpPort()
    {
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    private static void Press(Node root, string name)
    {
        var button = root.FindChild(name, true, false) as Button;
        if (button == null || button.Disabled) throw new InvalidOperationException($"测试按钮不可用：{name}");
        button.EmitSignal(Button.SignalName.Pressed);
    }

    private static T Find<T>(Node root, string name) where T : Node => root.FindChild(name, true, false) as T
        ?? throw new InvalidOperationException($"找不到测试控件：{name}");

    private static void Check(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
