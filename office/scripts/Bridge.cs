using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace AiOffice;

/// <summary>Connection to the Node process that runs the sessions of Claude Code and Codex. Starts it when needed.</summary>
public partial class Bridge : Node
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private const double Retry = 0.6;
    private const double LaunchEvery = 10.0;

    public event Action? Connected;
    public event Action? Disconnected;
    public event Action<JsonElement>? Message;
    public event Action<string>? Problem;

    public bool IsOpen { get; private set; }

    private WebSocketPeer? _socket;
    private double _wait;
    private double _sinceLaunch = LaunchEvery;
    private double _age;

    /// <summary>The folder shared with the bridge and the plugin.</summary>
    public static string Home
    {
        get
        {
            var custom = System.Environment.GetEnvironmentVariable("AI_OFFICE_HOME");
            return string.IsNullOrEmpty(custom)
                ? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), ".ai-office")
                : custom;
        }
    }

    public void Send(object message)
    {
        if (IsOpen) _socket!.SendText(JsonSerializer.Serialize(message, Json));
    }

    /// <summary>Gives up on the bridge that is running now, and does not look for another.</summary>
    public void Close()
    {
        _socket?.Close();
        _socket = null;
        IsOpen = false;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        _sinceLaunch += delta;
        if (_socket == null)
        {
            _wait -= delta;
            if (_wait > 0) return;
            _wait = Retry;
            ConnectOrLaunch();
            return;
        }
        _socket.Poll();
        switch (_socket.GetReadyState())
        {
            case WebSocketPeer.State.Open:
                if (!IsOpen)
                {
                    IsOpen = true;
                    Connected?.Invoke();
                }
                while (_socket != null && _socket.GetAvailablePacketCount() > 0)
                {
                    using var document = JsonDocument.Parse(_socket.GetPacket());
                    Message?.Invoke(document.RootElement);
                }
                break;
            case WebSocketPeer.State.Connecting:
                _age += delta;
                if (_age > 3.0) Failed();
                break;
            case WebSocketPeer.State.Closed:
                if (!IsOpen) { Failed(); break; }
                IsOpen = false;
                _socket = null;
                Disconnected?.Invoke();
                break;
        }
    }

    /// <summary>The address on file belongs to a bridge that is no longer running.</summary>
    private void Failed()
    {
        _socket = null;
        Launch();
    }

    private void ConnectOrLaunch()
    {
        int port;
        string token;
        try
        {
            using var state = JsonDocument.Parse(File.ReadAllText(Path.Combine(Home, "bridge.json")));
            port = state.RootElement.GetProperty("port").GetInt32();
            token = state.RootElement.GetProperty("token").GetString() ?? "";
        }
        catch (Exception e) when (e is IOException or JsonException or System.Collections.Generic.KeyNotFoundException or UnauthorizedAccessException)
        {
            Launch();
            return;
        }
        _socket = new WebSocketPeer
        {
            InboundBufferSize = 8 * 1024 * 1024,
            OutboundBufferSize = 2 * 1024 * 1024,
            MaxQueuedPackets = 8192,
            HandshakeHeaders = [$"Authorization: Bearer {token}"],
        };
        _age = 0;
        if (_socket.ConnectToUrl($"ws://127.0.0.1:{port}/?wait") != Error.Ok) _socket = null;
    }

    private void Launch()
    {
        if (_sinceLaunch < LaunchEvery) return;
        _sinceLaunch = 0;
        var folder = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "bridge"));
        var script = Path.Combine(folder, "server.mjs");
        if (!File.Exists(script))
            Problem?.Invoke($"The bridge is missing: {script}");
        else if (!Directory.Exists(Path.Combine(folder, "node_modules")))
            Problem?.Invoke("Run \"node setup.mjs\" in the godot-ai-office folder, then reopen the office.");
        else if (OS.CreateProcess("node", [script, "--log"]) <= 0)
            Problem?.Invoke("Node.js was not found. Install it from nodejs.org, then reopen the office.");
    }
}
