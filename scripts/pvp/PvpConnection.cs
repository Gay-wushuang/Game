using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed class PvpConnection : IDisposable
{
    public const int DefaultPort = 19175;
    private const int MaxMessageSize = 30_000;
    private const int ProtocolVersion = 1;
    private const ulong HandshakeTimeoutMs = 12_000;
    private const ulong RejectionGraceMs = 1_000;
    private readonly SceneMultiplayer _network = new() { RootPath = new NodePath("/root"), ServerRelay = false, AllowObjectDecoding = false };
    private readonly ENetMultiplayerPeer _peer = new();
    private readonly string _compatibility;
    private readonly Dictionary<int, ulong> _awaitingHello = new();
    private readonly Dictionary<int, ulong> _rejected = new();
    private bool _hosting;
    private bool _closed;
    private string _secret = "";
    private int _opponent;
    private ulong _connectedAt;

    public PvpConnection(string compatibility)
    {
        _compatibility = compatibility;
        _network.PeerPacket += Receive;
        _network.ConnectedToServer += ConnectedToServer;
        _network.PeerConnected += PeerConnected;
        _network.PeerDisconnected += Disconnected;
        _network.ConnectionFailed += () => Fail("连接失败。请检查 IP、UDP 端口、房间码及网络连接。");
        _network.ServerDisconnected += () => Fail("房主已离开或连接中断。");
    }

    public event Action? Ready;
    public event Action<PvpAction>? CommandReceived;
    public event Action<PvpView, int, string>? ViewReceived;
    public event Action<string>? Closed;
    public bool Established { get; private set; }

    public Error Listen(int port, string secret, string bindIp = "*")
    {
        _hosting = true;
        _secret = secret;
        _peer.SetBindIP(bindIp);
        var error = _peer.CreateServer(port, 1);
        if (error == Error.Ok) _network.MultiplayerPeer = _peer;
        return error;
    }

    public Error Join(string address, int port, string secret)
    {
        _secret = secret;
        _connectedAt = Time.GetTicksMsec();
        var error = _peer.CreateClient(address, port);
        if (error == Error.Ok) _network.MultiplayerPeer = _peer;
        return error;
    }

    public void Poll()
    {
        if (_closed) return;
        _network.Poll();
        var now = Time.GetTicksMsec();
        if (_hosting && !_closed)
        {
            foreach (var id in _awaitingHello.Where(entry => now >= entry.Value).Select(entry => entry.Key).ToArray())
            {
                _awaitingHello.Remove(id);
                Reject(id, "等待房间握手超时，请重新加入。");
            }
            foreach (var id in _rejected.Where(entry => now >= entry.Value).Select(entry => entry.Key).ToArray())
            {
                _rejected.Remove(id);
                _peer.DisconnectPeer(id);
            }
        }
        else if (!Established && !_closed && now - _connectedAt > HandshakeTimeoutMs)
            Fail("加入超时。请检查房间 IP 和端口。");
    }

    private void ConnectedToServer() => Send(1, new("hello", ProtocolVersion, Secret: _secret, Compatibility: _compatibility));

    private void PeerConnected(long id)
    {
        if (_hosting) _awaitingHello[(int)id] = Time.GetTicksMsec() + HandshakeTimeoutMs;
    }

    private void Disconnected(long id)
    {
        _awaitingHello.Remove((int)id);
        _rejected.Remove((int)id);
        if (_hosting && id == _opponent) Fail("对手已离开或连接中断。");
    }

    private void Reject(int peer, string reason)
    {
        _rejected[peer] = Time.GetTicksMsec() + RejectionGraceMs;
        Send(peer, new("error", ProtocolVersion, Message: reason));
    }

    public void SendCommand(PvpAction action)
    {
        if (Established && !_hosting) Send(1, new("action", ProtocolVersion, Action: action));
    }

    public void SendView(PvpView view, int seconds, string error = "")
    {
        if (Established && _hosting) Send(_opponent, new("view", ProtocolVersion, View: view, Seconds: seconds, Message: error));
    }

    private void Receive(long sender, byte[] packet)
    {
        if (_closed || packet.Length == 0 || packet.Length > MaxMessageSize) return;
        if (_hosting && Established && sender != _opponent || !_hosting && sender != 1) return;
        WireMessage? message;
        try { message = JsonSerializer.Deserialize<WireMessage>(packet); }
        catch (JsonException) { return; }
        if (message == null) return;
        if (_hosting)
        {
            if (_rejected.ContainsKey((int)sender)) return;
            if (message.Kind == "hello" && !Established && _awaitingHello.Remove((int)sender))
            {
                if (message.Version != ProtocolVersion || message.Secret != _secret || message.Compatibility != _compatibility)
                {
                    Reject((int)sender, "房间码或游戏联机版本不符。");
                    return;
                }
                _opponent = (int)sender;
                Established = true;
                Ready?.Invoke();
                return;
            }
            if (Established && message.Version == ProtocolVersion && message.Kind == "action" && message.Action is { } action
                && action.CardId != null && action.CardId.Length <= 64 && Enum.IsDefined(action.Kind))
                CommandReceived?.Invoke(action);
            return;
        }
        if (message.Kind == "error")
        {
            Fail(message.Message ?? "房间拒绝加入请求。");
            return;
        }
        if (message.Version != ProtocolVersion) { Fail("房主的游戏联机版本不同。"); return; }
        if (message.Kind == "view" && message.View is { Seat: 1 } view)
        {
            Established = true;
            ViewReceived?.Invoke(view, Math.Clamp(message.Seconds, 0, PvpMatch.TurnSeconds), message.Message ?? "");
        }
    }

    private void Send(int target, WireMessage message) => _network.SendBytes(JsonSerializer.SerializeToUtf8Bytes(message), target, MultiplayerPeer.TransferModeEnum.Reliable);

    private void Fail(string reason)
    {
        if (_closed) return;
        _closed = true;
        Closed?.Invoke(reason);
    }

    public void Dispose()
    {
        _closed = true;
        _network.MultiplayerPeer = null;
        _peer.Close();
        _peer.Dispose();
        _network.Dispose();
    }

    private sealed record WireMessage(string Kind, int Version, string? Secret = null, PvpAction? Action = null, PvpView? View = null,
        int Seconds = 0, string? Message = null, string? Compatibility = null);
}
