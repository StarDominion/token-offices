using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

namespace AiOffice;

public enum Mode { View, Build, Desk, Walk, Board }

/// <summary>
/// Ties the office together: agents arrive from the bridge and are given to a robot (see Crew.cs), and the
/// user's keys go to the console of the desk they are sitting at.
/// </summary>
public partial class Main : Node3D
{
    public Bridge Bridge { get; } = new();
    public Plan Plan { get; } = new();
    public City City { get; } = new();
    public CameraRig Rig { get; } = new();
    public Builder Builder { get; } = new();
    public Hud Hud { get; } = new();

    public Mode Mode { get; private set; } = Mode.View;
    /// <summary>The id of the agent whose desk the user is at.</summary>
    public string Current { get; private set; } = "";
    /// <summary>The whiteboard the user is at.</summary>
    public BoardView? Board { get; private set; }
    public Dictionary<string, Agent> Agents { get; } = new();

    /// <summary>Everyone the bridge knows about, including agents the user chose not to see.</summary>
    private readonly Dictionary<string, AgentData> _known = new();
    /// <summary>Screens of hidden agents, so that they can be shown at any time.</summary>
    private readonly Dictionary<string, Frame> _hiddenFrames = new();
    private bool _showOutside = true;
    /// <summary>The robot that a new session is meant for, or nothing for the least busy one.</summary>
    private string _newAgentRobot = "";
    /// <summary>The painting that the user is choosing a picture for.</summary>
    private Furniture? _painting;
    /// <summary>Counts up, to tell when a download is no longer wanted.</summary>
    private int _pictureRequest;
    private bool _selecting, _rosterDirty = true;
    /// <summary>The save that the user has chosen, in Play or Monitor. Until then there is no office yet.</summary>
    private SaveSlot? _save;
    private Vector2 _pressedAt;
    private readonly ConfigFile _settings = new();

    private static string SettingsFile => Path.Combine(Bridge.Home, "office.cfg");

    public override void _Ready()
    {
        GetTree().AutoAcceptQuit = false;
        MakeLight();
        AddChild(City);
        AddChild(Plan);
        Rig.Plan = Builder.Plan = Plan;
        Builder.Rig = Rig;
        Rig.City = City;
        AddChild(Rig);
        AddChild(Builder);
        AddChild(Hud);
        AddChild(Bridge);

        _settings.Load(SettingsFile);
        _showOutside = _settings.GetValue("office", "show_outside", true).AsBool();
        Hud.SetOutside(_showOutside);
        Hud.SetRosterMinimized(_settings.GetValue("office", "roster_minimized", false).AsBool());
        Hud.AskForSave(SaveSlot.All(), _settings.GetValue("office", "monitor", false).AsBool(),
            _settings.GetValue("office", "save_monitor", "").AsString(), _settings.GetValue("office", "save_play", "").AsString());

        Hud.SaveChosen += Begin;
        Hud.SaveWanted += BeginNew;
        Bridge.Connected += () =>
        {
            Hud.SetStatus("Connected");
            if (_save != null) TellMode();
        };
        Bridge.Disconnected += OnDisconnected;
        Bridge.Problem += text => Hud.Toast(text, 12);
        Bridge.Message += OnMessage;
        Builder.Changed += OnLayoutChanged;
        Builder.Notice += text => Hud.Toast(text);
        Builder.PaintingHung += AskForPicture;
        Hud.PictureChosen += ChangePicture;
        Builder.Finished += () => SetMode(Mode.View);
        Hud.NewAgent += () => OpenNewAgent("");
        Hud.ToggleBuild += () => SetMode(Mode == Mode.Build ? Mode.View : Mode.Build);
        Hud.WalkPressed += () => SetMode(Mode.Walk);
        Hud.AgentChosen += GoTo;
        Hud.LeaveDesk += () => SetMode(Mode.View);
        Hud.EndSession += EndSession;
        Hud.Hire += () => AskToHire("");
        Hud.RobotChosen += ShowCard;
        Hud.NewTask += OpenNewAgent;
        Hud.LetGo += AskToLetGo;
        Hud.ContinueCopy += ContinueCopy;
        Hud.StartSession += r => Bridge.Send(new { t = "spawn", cwd = r.Cwd, prompt = r.Prompt, resume = r.Resume, harness = r.Harness, robot = _newAgentRobot });
        Hud.HarnessChosen += harness => SaveSetting("harness", harness);
        Hud.ItemChosen += Builder.Take;
        Hud.ToolChosen += Builder.Use;
        Builder.Chosen += Hud.ShowChoice;
        Hud.UndoPressed += Builder.Undo;
        Hud.StoreyChanged += ChangeStorey;
        Hud.StartOver += StartOver;
        Hud.OutsideToggled += ShowOutside;
        Hud.RosterMinimized += on => SaveSetting("roster_minimized", on);
        Hud.NoteAdded += () => Board?.Add();
        Hud.NoteDeleted += () => Board?.Delete();
        Hud.NotePainted += paint => Board?.Recolour(paint);
        Hud.NoteUndo += () => Board?.Undo();
        Hud.NoteRedo += () => Board?.Redo();
    }

    /// <summary>
    /// Opens the office. In Play, robots are hired and building costs tokens. In Monitor, every agent has a robot
    /// of its own and building is free.
    /// </summary>
    private void Begin(SaveSlot save)
    {
        _save = save;
        SaveSetting("monitor", save.IsMonitor);
        SaveSetting(save.IsMonitor ? "save_monitor" : "save_play", save.Id);
        GetWindow().Title = $"AI Office  ·  {save.Name}";
        Hud.CloseDialog();
        (Plan.IsMonitor, Plan.Folder) = (save.IsMonitor, save.Folder);
        Plan.Load();
        Rig.ShowAll();
        Hud.SetMonitor(save.IsMonitor);
        Hud.SetMode(Mode);
        ShowState();
        TellMode();
    }

    private void BeginNew(string name, bool monitor)
    {
        try
        {
            Begin(SaveSlot.Create(name, monitor));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Hud.Toast($"The new save could not be made: {e.Message}", 8);
        }
    }

    /// <summary>The bridge answers with everything there is to see.</summary>
    private void TellMode() => Bridge.Send(new { t = "mode", mode = _save!.Mode, save = _save.Id });

    private void MakeLight()
    {
        // The city fades into the colour of the horizon before it ends.
        var haze = new Color("c3d5e2");
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial { SkyTopColor = new("4f86bf"), SkyHorizonColor = haze, GroundHorizonColor = haze, GroundBottomColor = haze } },
                FogEnabled = true, FogMode = Godot.Environment.FogModeEnum.Depth, FogLightColor = haze, FogDensity = 1, FogSkyAffect = 0,
                FogDepthBegin = 90, FogDepthEnd = 460, FogDepthCurve = 1,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new("cdd6ea"), AmbientLightEnergy = 0.55f,
                TonemapMode = Godot.Environment.ToneMapper.Linear,
                SsaoEnabled = true, SsaoRadius = 0.6f, SsaoIntensity = 1.6f,
                GlowEnabled = true, GlowIntensity = 0.35f, GlowHdrThreshold = 1.1f,
            },
        });
        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new(-58, 32, 0), LightColor = new("fff1dc"), LightEnergy = 0.75f,
            ShadowEnabled = true, ShadowOpacity = 0.75f, LightAngularDistance = 0.5f,
            // Most of the detail goes to the office, the last part to the streets around it.
            DirectionalShadowMaxDistance = 220, DirectionalShadowSplit1 = 0.045f, DirectionalShadowSplit2 = 0.127f, DirectionalShadowSplit3 = 0.295f,
        });
    }

    // ---- modes -----------------------------------------------------------------------------------

    public void SetMode(Mode next)
    {
        var from = Agents.GetValueOrDefault(Current);
        if (Mode == Mode.Build) Builder.Stop();
        if (Mode == Mode.Desk) StandUp();
        if (Mode == Mode.Board) LeaveBoard();
        Mode = next;
        if (next == Mode.Walk) Rig.Walk(from?.Desk?.Behind ?? from?.Robot.Floor, from?.Desk?.GlobalRotation.Y ?? from?.Robot.GlobalRotation.Y ?? 0);
        else if (next is not (Mode.Desk or Mode.Board)) Rig.Orbit();
        if (next == Mode.Build)
        {
            Builder.Start();
            CallBack(); // nobody should sit on a sofa that is about to move
        }
        Input.SetDefaultCursorShape();
        Hud.SetMode(next);
        if (next == Mode.View && Plan.ViewLevel > Plan.HighestLevel) Plan.ViewLevel = Plan.HighestLevel;
        ShowState();
    }

    /// <summary>One storey up or down. While building one can go one higher than the office is, to add to it.</summary>
    private void ChangeStorey(int by)
    {
        Plan.ViewLevel = Mathf.Clamp(Plan.ViewLevel + by, 0, Math.Min(Plan.Levels - 1, Plan.HighestLevel + (Mode == Mode.Build ? 1 : 0)));
        ShowState();
    }

    private void ShowState()
    {
        Hud.ShowMoney(Plan.Balance);
        Hud.ShowStorey(Plan.ViewLevel, Plan.HighestLevel);
    }

    private void StandUp()
    {
        if (Agents.TryGetValue(Current, out var a))
        {
            a.View.ClearSelection();
            a.Robot.Unseen = false;
            a.Robot.Attended = false;
        }
        Current = "";
        if (a != null) Refresh(a.Worker);
        _selecting = false;
        Bridge.Send(new { t = "focus", id = "" });
    }

    public void GoTo(string id)
    {
        if (!Agents.TryGetValue(id, out var a) ) return;
        SetMode(Mode.Desk);
        Current = id;
        Refresh(a.Worker);
        a.Robot.Attended = true;
        // Without a desk, the console is on the laptop in the robot's hands.
        if (a.Desk != null) Rig.GoToScreen(a.Desk.Screen!, a.Desk.ScreenSize);
        else Rig.GoToScreen(a.Robot.LaptopScreen, Robot.LaptopScreenSize);
        ShowState();
        Hud.ShowDesk(a.Data, a.Worker.Data);
        Bridge.Send(new { t = "focus", id });
    }

    public void GoToBoard(Furniture f)
    {
        if (f.Board == null) return;
        SetMode(Mode.Board);
        Board = f.Board;
        Rig.GoToScreen(f.Surface!, f.ScreenSize, seeThrough: true);
        Board.Updated += ShowBoard;
        Board.Open();
        ShowState();
        ShowBoard();
    }

    private void LeaveBoard()
    {
        if (Board == null) return;
        Board.Updated -= ShowBoard;
        Board.Close();
        Board = null;
    }

    private void ShowBoard() => Hud.ShowBoard(Board!);

    private void NextDesk(int step)
    {
        var order = InOrder(Agents.Values.Select(a => a.Data)).Select(d => d.Id).ToList();
        if (order.Count > 0) GoTo(order[Mathf.PosMod(order.IndexOf(Current) + step, order.Count)]);
    }

    // ---- agents ----------------------------------------------------------------------------------

    private void OnMessage(JsonElement m)
    {
        T Read<T>(string name) => m.GetProperty(name).Deserialize<T>(Bridge.Json)!;
        switch (m.GetProperty("t").GetString())
        {
            // A bridge from before one could choose is still running if agents stayed in the office.
            case "hello" when !m.TryGetProperty("save", out _):
                Bridge.Close();
                Hud.SetStatus("Not connected");
                Hud.Toast("An older version still runs in the background. Close the office, end all sessions, and open it again after two minutes.", 15);
                break;
            case "hello":
                var installed = Harness.All.Where(h => m.TryGetProperty(h, out var found) && found.GetBoolean()).ToList();
                Hud.SetHarnesses(installed, _settings.GetValue("office", "harness", "").AsString());
                if (installed.Count == 0) Hud.Toast("Neither Claude Code nor Codex was found on this computer, so new agents cannot start.", 12);
                var present = Read<List<AgentData>>("agents");
                foreach (var id in _known.Keys.Except(present.Select(a => a.Id)).ToList()) Gone(id);
                foreach (var data in present) _known[data.Id] = data; // which robots are there can depend on it
                SetEarned(Read<long>("earned"));
                ShowCrew(Read<List<RobotData>>("robots"), Read<long>("price"), atOnce: true);
                foreach (var data in InOrder(present)) Update(data, atOnce: true);
                break;
            case "agent": Update(Read<AgentData>("agent"), atOnce: false); break;
            case "gone": Gone(Read<string>("id")); break;
            case "robots": ShowCrew(Read<List<RobotData>>("robots"), Read<long>("price"), atOnce: false); break;
            case "wallet":
                SetEarned(Read<long>("earned"));
                foreach (var gain in m.GetProperty("gains").EnumerateObject())
                    if (Crew.TryGetValue(gain.Name, out var worker)) worker.Robot.Earn(gain.Value.GetProperty("written").GetInt64(), gain.Value.GetProperty("kept").GetInt64());
                break;
            case "screen":
                var screen = Read<string>("id");
                var frame = Frame.Parse(m);
                if (Agents.TryGetValue(screen, out var agent))
                {
                    ShowTyping(agent); // it may have begun to type just now
                    agent.View.Apply(frame);
                }
                else if (!_hiddenFrames.TryAdd(screen, frame)) _hiddenFrames[screen].Merge(frame);
                break;
            case "spawned": GoTo(Read<string>("id")); break;
            case "projects": Hud.ShowProjects(Read<List<ProjectData>>("projects")); break;
            case "error": Hud.Toast(Read<string>("message"), 7); break;
            case "quit": // the bridge was told to stop, and all sessions have ended
                if (Mode == Mode.Board) SetMode(Mode.View); // keeps the note that is being written
                GetTree().Quit();
                break;
        }
    }

    private void SetEarned(long tokens)
    {
        Plan.Earned = tokens;
        Hud.ShowMoney(Plan.Balance);
    }

    private void OnDisconnected()
    {
        // They may still be at work, and come back when the connection does.
        foreach (var id in _known.Keys.ToList()) Gone(id);
        foreach (var w in Crew.Values)
        {
            w.Data.Running = 0;
            w.Reported = false;
            Refresh(w);
        }
        Hud.SetStatus("Reconnecting…");
    }

    private void SaveSetting(string name, Variant value)
    {
        _settings.SetValue("office", name, value);
        Directory.CreateDirectory(Bridge.Home);
        _settings.Save(SettingsFile);
    }

    public void ShowOutside(bool on)
    {
        _showOutside = on;
        SaveSetting("show_outside", on);
        foreach (var data in InOrder(_known.Values))
        {
            if (IsShown(data)) Update(data, atOnce: false);
            else if (Agents.TryGetValue(data.Id, out var a))
            {
                _hiddenFrames[data.Id] = a.View.Capture();
                PutAway(data.Id);
            }
        }
        if (Plan.IsMonitor) ShowCrew(_staff, 0, atOnce: false);
        foreach (var w in Crew.Values) Refresh(w);
        _rosterDirty = true;
    }

    /// <summary>Sessions by project, each followed by its subagents. Those whose session is not among them come last.</summary>
    private static List<AgentData> InOrder(IEnumerable<AgentData> agents)
    {
        var all = agents.ToList();
        var subs = all.Where(a => a.IsSub).ToLookup(a => a.Parent);
        var sessions = all.Where(a => !a.IsSub).OrderBy(a => a.Project).ThenBy(a => a.Id).ToList();
        return [.. sessions.SelectMany(a => subs[a.Id].Prepend(a)), .. all.Where(a => a.IsSub && sessions.All(s => s.Id != a.Parent))];
    }

    // ---- what the user asks for ------------------------------------------------------------------

    private void OpenNewAgent(string robot)
    {
        if (!Bridge.IsOpen)
        {
            Hud.Toast("Still connecting. Try again in a moment.");
            return;
        }
        if (Mode != Mode.View) SetMode(Mode.View);
        _newAgentRobot = robot;
        Hud.AskForProject();
        Bridge.Send(new { t = "projects" });
    }

    private void AskForPicture(Furniture painting)
    {
        if (Mode == Mode.Walk) SetMode(Mode.View);
        _painting = painting;
        _pictureRequest++;
        Hud.AskForPicture(painting.Picture);
    }

    /// <summary>Gets the picture first, so that the dialog can say what is wrong with the address.</summary>
    private async void ChangePicture(string url)
    {
        if (_painting is not { } painting) return;
        var request = ++_pictureRequest;
        try
        {
            var picture = url == "" ? painting.OwnPicture : await Pictures.Get(url, fresh: true);
            if (request != _pictureRequest || !Hud.AsksForPicture || Plan.Items.GetValueOrDefault(painting.Id) != painting) return;
            if (url != painting.Picture) Builder.Remember();
            painting.Hang(url, picture);
            Plan.Save();
            Hud.CloseDialog();
        }
        catch (PictureException e)
        {
            if (request == _pictureRequest) Hud.ShowPictureProblem(e.Message);
        }
    }

    private void ContinueCopy(string id)
    {
        if (Agents.TryGetValue(id, out var a)) Bridge.Send(new { t = "spawn", cwd = a.Data.Cwd, resume = a.Data.Session, harness = a.Data.Harness, fork = true });
    }

    public void EndSession(string id)
    {
        if (!Agents.TryGetValue(id, out var a)) return;
        void Close() => Bridge.Send(new { t = "close", id });
        if (a.Data.IsManaged && a.Data.State is "working" or "attention")
            Hud.Ask($"{a.Data.Project} is in the middle of something. End this session anyway?", ("End session", Close));
        else Close();
    }

    private void StartOver() => Hud.Ask(Plan.IsMonitor
        ? "Start over with the office you began with? Everything you built is taken away, and the robots stay. You can still undo this."
        : "Start over with a small office on the ground floor? Everything you built is sold for what it cost, and your robots stay. You can still undo this.", ("Start over", () =>
    {
        Builder.Cancel();
        Builder.Remember();
        Plan.StartOver();
        Plan.ViewLevel = 0;
        OnLayoutChanged();
    }));

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) Quit();
        // The office often stays open beside other work, so it should not cost much there.
        else if (what == NotificationApplicationFocusOut) Engine.MaxFps = 20;
        else if (what == NotificationApplicationFocusIn) Engine.MaxFps = 60;
    }

    private void Quit()
    {
        if (Mode == Mode.Board) SetMode(Mode.View); // keeps the note that is being written
        var staying = _known.Values.Count(a => a.IsManaged && a.State != "exited");
        if (staying == 0 || !Bridge.IsOpen)
        {
            GetTree().Quit();
            return;
        }
        if (Mode != Mode.View) SetMode(Mode.View);
        var who = staying == 1 ? "1 session is still open." : $"{staying} sessions are still open.";
        Hud.Ask($"{who} What you leave open goes on, and will be on the screens of your robots when you open the office again.",
            ("End all sessions", async () =>
            {
                Bridge.Send(new { t = "close_all" });
                await ToSignal(GetTree().CreateTimer(0.4), SceneTreeTimer.SignalName.Timeout);
                GetTree().Quit();
            }),
            ("Leave them working", () => GetTree().Quit()));
    }

    // ---- input -----------------------------------------------------------------------------------

    public override void _Process(double delta)
    {
        if (_rosterDirty && Bridge.IsOpen)
        {
            _rosterDirty = false;
            Hud.ShowRoster(Plan.IsMonitor
                ? InOrder(Agents.Values.Select(a => a.Data)).Select(d => (Agents[d.Id].Worker.Data, new List<AgentData> { d })).ToList()
                : Crew.Values.Select(w => (w.Data, InOrder(w.Tasks.Select(t => t.Data)))).ToList());
        }
        if (Bridge.IsOpen) ReportArrivals();
        SwitchTabs(delta);
        foreach (var a in Agents.Values) ShowTyping(a);
        if (Agents.TryGetValue(Current, out var here))
        {
            // The camera sits where the robot's head is, unless the robot is still on its way back.
            here.Robot.Unseen = Rig.Arrived && (here.Desk == null || here.Robot.GlobalPosition.DistanceTo(here.Desk.SeatTransform.Origin) <= 1.3f);
            if (_selecting && Rig.ConsoleCell(here.View) is { } cell) here.View.Select(here.View.SelectionStart, cell);
        }
        foreach (var robot in GetChildren().OfType<Robot>()) robot.SetShown(Plan.IsShown(Plan.LevelOf(robot.Position.Y)));
        if (Mode == Mode.View && !Hud.DialogOpen)
        {
            var pointing = GetViewport().GuiGetHoveredControl() == null && PointedAt() != null;
            Input.SetDefaultCursorShape(pointing ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow);
        }
        else if (Board != null) Input.SetDefaultCursorShape(Board.Dragging || GetViewport().GuiGetHoveredControl() == null ? Board.Cursor : Input.CursorShape.Arrow);
    }

    public override void _Input(InputEvent e)
    {
        // A drag that began on the board goes on over the bar below it.
        if (Board is { Dragging: true } && e is InputEventMouse mouse)
        {
            PointAtBoard(mouse);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is not InputEventKey { Pressed: true } key) return;
        if (_save == null)
        {
            if (key.Keycode == Key.Escape && Hud.BackToSaves()) GetViewport().SetInputAsHandled();
            return;
        }
        if (Hud.DialogOpen)
        {
            if (key.Keycode != Key.Escape) return;
            Hud.CloseDialog();
        }
        else if (Mode == Mode.Desk) Type(key);
        else if (Board != null)
        {
            if (!Board.Type(key)) SetMode(Mode.View);
        }
        else return;
        GetViewport().SetInputAsHandled();
    }

    private void PointAtBoard(InputEventMouse e)
    {
        if (Rig.ScreenPoint(e.Position) is { } at) Board!.Point(e, at * BoardView.Area);
    }

    private void Type(InputEventKey e)
    {
        if (!Agents.TryGetValue(Current, out var a)) return;
        var live = a.Data.IsManaged && a.Data.State != "exited";
        switch (e.Keycode)
        {
            case Key.Escape when e.ShiftPressed || !live:
                SetMode(Mode.View);
                return;
            case Key.Tab when e.CtrlPressed:
                NextDesk(e.ShiftPressed ? -1 : 1);
                return;
            case Key.C when e.CtrlPressed && e.ShiftPressed:
                Copy(a);
                return;
            case Key.Pageup or Key.Pagedown when e.ShiftPressed || !live:
                Scroll((a.View.Rows - 2) * (e.Keycode == Key.Pageup ? -1 : 1));
                return;
        }
        if (!live) return;
        a.View.ClearSelection();
        if (e.Keycode == Key.V && (e.CtrlPressed || e.MetaPressed) && !e.AltPressed)
            Bridge.Send(new { t = "paste", id = Current, text = DisplayServer.ClipboardGet() });
        else if (TerminalKeys.Sequence(e) is { Length: > 0 } data)
            Bridge.Send(new { t = "input", id = Current, data });
    }

    private void Scroll(int lines) => Bridge.Send(new { t = "scroll", id = Current, lines });

    private void Copy(Agent a)
    {
        var text = a.View.SelectedText();
        if (text == "") return;
        DisplayServer.ClipboardSet(text);
        Hud.Toast("Copied", 1.2);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Hud.DialogOpen) return;
        if (Mode == Mode.Desk)
        {
            if (e is InputEventMouseButton button && Agents.TryGetValue(Current, out var a)) MouseAtDesk(button, a);
            return;
        }
        if (Board != null)
        {
            if (e is InputEventMouse mouse) PointAtBoard(mouse);
            return;
        }
        if (Builder.Handle(e) || Rig.Handle(e)) return;
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } click:
                if (click.Pressed) _pressedAt = click.Position;
                else if (Mode == Mode.Walk || click.Position.DistanceTo(_pressedAt) < 6) Click();
                break;
            case InputEventKey { Pressed: true, Echo: false, CtrlPressed: false, AltPressed: false } key:
                switch (key.Keycode)
                {
                    case Key.N: OpenNewAgent(""); break;
                    case Key.B: SetMode(Mode == Mode.Build ? Mode.View : Mode.Build); break;
                    case Key.V when Mode != Mode.Build: SetMode(Mode == Mode.Walk ? Mode.View : Mode.Walk); break;
                    case Key.Pageup when Mode != Mode.Walk: ChangeStorey(1); break;
                    case Key.Pagedown when Mode != Mode.Walk: ChangeStorey(-1); break;
                    case Key.Escape when Mode == Mode.Walk: SetMode(Mode.View); break;
                }
                break;
        }
    }

    private void MouseAtDesk(InputEventMouseButton e, Agent a)
    {
        switch (e.ButtonIndex)
        {
            case MouseButton.Left when e.Pressed:
                a.View.ClearSelection();
                if (Rig.ConsoleCell(a.View) is { } cell)
                {
                    a.View.Select(cell, cell);
                    _selecting = true;
                }
                break;
            case MouseButton.Left when _selecting:
                _selecting = false;
                Copy(a);
                break;
            case MouseButton.WheelUp when e.Pressed: Scroll(-3); break;
            case MouseButton.WheelDown when e.Pressed: Scroll(3); break;
        }
    }

    /// <summary>The robot, desk, painting or whiteboard being pointed at.</summary>
    private Node? PointedAt() => Rig.Pick(Furniture.SolidLayer | Robot.Layer) switch
    {
        Robot robot when Crew.ContainsKey(robot.Id) => robot,
        Furniture { IsDesk: true } desk => desk,
        Furniture { Board: not null } board => board,
        Furniture { IsPainting: true } painting => painting,
        _ => null,
    };

    private void Click()
    {
        switch (PointedAt())
        {
            case Robot robot: ShowCard(robot.Id); break;
            case Furniture { IsPainting: true } painting: AskForPicture(painting); break;
            case Furniture { Board: not null } board: GoToBoard(board); break;
            case Furniture desk when Crew.TryGetValue(desk.Occupant, out var worker): Visit(worker); break;
            case Furniture when Plan.IsMonitor: OpenNewAgent(""); break;
            case Furniture desk: AskToHire(desk.Id); break;
        }
    }
}
