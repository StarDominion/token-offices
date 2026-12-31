using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace AiOffice;

/// <summary>What the user asked for in the "new agent" dialog.</summary>
public sealed record SessionRequest(string Cwd, string Prompt, string? Resume, string Harness);

/// <summary>Everything drawn on top of the office: the roster, build catalogue, desk bar and dialogs.</summary>
public partial class Hud : CanvasLayer
{
    public event Action? NewAgent, ToggleBuild, WalkPressed, LeaveDesk, UndoPressed, StartOver, Hire;
    public event Action? NoteAdded, NoteDeleted, NoteUndo, NoteRedo;
    public event Action<int>? NotePainted;
    public event Action<string>? AgentChosen, EndSession, ContinueCopy, ItemChosen, PictureChosen;
    /// <summary>These come with the id of a robot.</summary>
    public event Action<string>? RobotChosen, NewTask, LetGo;
    public event Action<SessionRequest>? StartSession;
    /// <summary>The user prefers this one for new conversations.</summary>
    public event Action<string>? HarnessChosen;
    public event Action<Tool>? ToolChosen;
    /// <summary>One storey up (1) or down (-1).</summary>
    public event Action<int>? StoreyChanged;
    public event Action<bool>? OutsideToggled, RosterMinimized;
    public event Action<SaveSlot>? SaveChosen;
    /// <summary>A new save with this name, in Monitor if true and in Play if false.</summary>
    public event Action<string, bool>? SaveWanted;

    private static readonly Color Ink = new("e6eaf2"), Muted = new("98a3b5");
    public static readonly Color Gold = new("ffd479");
    /// <summary>For what costs tokens.</summary>
    private static readonly Color Loss = new("f0917f");
    private static readonly Color PanelColor = new(0.075f, 0.09f, 0.125f, 0.93f), DialogColor = new("161b26"), FieldColor = new("10141d");
    private static readonly Dictionary<string, string> StateNames = new()
    {
        ["starting"] = "Starting", ["working"] = "Working", ["idle"] = "Ready", ["attention"] = "Needs you", ["done"] = "Done", ["exited"] = "Stopped",
    };

    private readonly Control _root = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private PanelContainer _top = null!, _rosterPanel = null!, _buildBar = null!, _deskBar = null!, _boardBar = null!, _dialog = null!, _confirm = null!, _pictureDialog = null!, _card = null!, _modes = null!, _newSave = null!;
    private Label _summary = null!, _deskTitle = null!, _deskHint = null!, _boardHint = null!, _confirmText = null!, _walkHint = null!, _rosterTitle = null!, _money = null!, _storey = null!, _buildHint = null!;
    private VBoxContainer _roster = null!, _rosterBody = null!, _toasts = null!;
    private readonly List<Button> _paints = new();
    private Button _noteDelete = null!, _noteUndo = null!, _noteRedo = null!;
    private Button _buildButton = null!, _deskEnd = null!, _deskRobot = null!, _hire = null!, _cardLetGo = null!, _deskCopy = null!, _start = null!, _hang = null!, _minimize = null!;
    private Panel _deskDot = null!, _crosshair = null!;
    private CheckBox _outside = null!;
    private ColorRect _shade = null!;
    private HBoxContainer _confirmButtons = null!;
    private ItemList _projectList = null!, _sessionList = null!;
    private LineEdit _task = null!, _address = null!;
    private Label _pictureNote = null!;
    private FileDialog _browser = null!;
    private Label _taskTitle = null!;
    private Button _cardTask = null!, _startOver = null!;
    /// <summary>What the start screen has for Monitor (true) and for Play (false).</summary>
    private readonly Dictionary<bool, (ItemList List, Button Button)> _saveLists = new();
    private List<SaveSlot> _saves = new();
    private Label _newSaveTitle = null!;
    private LineEdit _saveName = null!;
    private bool _wantsMonitor;
    /// <summary>Every agent has a robot of its own, and nothing costs anything.</summary>
    private bool _monitor;
    /// <summary>One thing in the build bar. Tools that sell have no price.</summary>
    private sealed record Card(Tool Tool, string Type, Button Button, TextureRect Picture, Label Price, string Unit)
    {
        public long Cost;
    }

    private readonly List<Card> _cards = new();
    private readonly Dictionary<Category, (Button Tab, Control Page)> _pages = new();
    private long? _balance;
    private List<ProjectData> _projects = new();
    private HBoxContainer _harnessRow = null!;
    private readonly Dictionary<string, Button> _harnesses = new();
    /// <summary>What new conversations run in.</summary>
    private string _harness = "claude";
    /// <summary>There is more than one, so it has to be said which is meant.</summary>
    private bool _severalHarnesses;
    private string _deskAgent = "", _deskWorker = "";
    private Label _cardName = null!, _cardRank = null!, _cardFacts = null!, _cardNumbers = null!;
    private ProgressBar _cardProgress = null!;
    /// <summary>The robot whose card is open or was open last.</summary>
    private string _cardRobot = "", _cardAgent = "";
    /// <summary>How many agents are in the roster, and how many of them need the user.</summary>
    private int _present, _waiting;

    public bool DialogOpen => _shade.Visible;
    public bool AsksForPicture => DialogOpen && _pictureDialog.Visible;
    public int ProjectCount => _projects.Count;

    public override void _Ready()
    {
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.Theme = MakeTheme();
        AddChild(_root);
        MakeTop();
        MakeRoster();
        MakeBuildBar();
        MakeDeskBar();
        MakeBoardBar();
        MakeWalk();
        MakeDialogs();
        _toasts = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        Pin(_toasts, 0.5f, 0, new(-260, 76), new(520, 0));
    }

    // ---- styling ---------------------------------------------------------------------------------

    private static StyleBoxFlat Fill(Color color, int radius = 10, int pad = 12, int? sides = null)
    {
        var s = new StyleBoxFlat { BgColor = color };
        s.SetCornerRadiusAll(radius);
        s.SetContentMarginAll(pad);
        if (sides is { } side) s.ContentMarginLeft = s.ContentMarginRight = side;
        return s;
    }

    private static Theme MakeTheme()
    {
        var t = new Theme
        {
            DefaultFont = new SystemFont { FontNames = ["Segoe UI", "SF Pro Text", "Noto Sans", "sans-serif"] },
            DefaultFontSize = 15,
        };
        t.SetStylebox("panel", "PanelContainer", Fill(PanelColor));
        foreach (var kind in new[] { "Button", "CheckBox" })
        {
            t.SetColor("font_color", kind, Ink);
            t.SetColor("font_hover_color", kind, Colors.White);
        }
        t.SetStylebox("normal", "Button", Fill(new("28303f"), 7, 7, 14));
        t.SetStylebox("hover", "Button", Fill(new("35405a"), 7, 7, 14));
        t.SetStylebox("pressed", "Button", Fill(new("46557a"), 7, 7, 14));
        t.SetStylebox("disabled", "Button", Fill(new("1d232f"), 7, 7, 14));
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            t.SetStylebox(state, "CheckBox", Fill(Colors.Transparent, 7, 4));
        var ring = Fill(Colors.Transparent, 7, 7);
        ring.SetBorderWidthAll(2);
        ring.BorderColor = new("7db4ff");
        foreach (var kind in new[] { "Button", "LineEdit", "ItemList" }) t.SetStylebox("focus", kind, ring);
        t.SetStylebox("normal", "LineEdit", Fill(FieldColor, 7, 9));
        t.SetColor("font_placeholder_color", "LineEdit", new("7c879a"));
        t.SetStylebox("panel", "ItemList", Fill(FieldColor, 7, 6));
        foreach (var state in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" })
            t.SetStylebox(state, "ItemList", Fill(new("35507f"), 5, 4));
        t.SetStylebox("hovered", "ItemList", Fill(new("1c2331"), 5, 4));
        t.SetColor("font_color", "ItemList", Ink);
        t.SetColor("font_selected_color", "ItemList", Colors.White);
        t.SetConstant("v_separation", "ItemList", 8);
        t.SetColor("font_color", "Label", Ink);
        return t;
    }

    /// <summary>Places a control relative to a point of the window: (0, 0) is top left, (1, 1) bottom right.</summary>
    private void Pin(Control c, float x, float y, Vector2 offset, Vector2 minimum = default)
    {
        (c.AnchorLeft, c.AnchorRight, c.AnchorTop, c.AnchorBottom) = (x, x, y, y);
        (c.OffsetLeft, c.OffsetRight, c.OffsetTop, c.OffsetBottom) = (offset.X, offset.X, offset.Y, offset.Y);
        c.CustomMinimumSize = minimum;
        c.GrowHorizontal = x < 1 ? Control.GrowDirection.End : Control.GrowDirection.Begin;
        c.GrowVertical = y < 1 ? Control.GrowDirection.End : Control.GrowDirection.Begin;
        _root.AddChild(c);
    }

    private static Button MakeButton(string text, string tip, Action action)
    {
        var b = new Button { Text = text, TooltipText = tip, FocusMode = Control.FocusModeEnum.None };
        b.Pressed += action;
        return b;
    }

    private static Label MakeText(string text, int size = 15, Color? color = null)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Ink);
        return l;
    }

    private static void Trim(Label l)
    {
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
    }

    private static Panel MakeDot(Color color)
    {
        var p = new Panel { CustomMinimumSize = new(10, 10), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        p.AddThemeStyleboxOverride("panel", Fill(color, 5, 0));
        return p;
    }

    /// <summary>Takes the place of the dot for an agent that needs the user.</summary>
    private static Label MakeBadge(string mark)
    {
        var l = MakeText(mark, 16, new("1c1408"));
        l.CustomMinimumSize = new(24, 24);
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        l.HorizontalAlignment = HorizontalAlignment.Center;
        l.VerticalAlignment = VerticalAlignment.Center;
        l.AddThemeStyleboxOverride("normal", Fill(Robot.ColorOf("attention"), 12, 0));
        return l;
    }

    private static HBoxContainer Row(Node parent, int gap = 10)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", gap);
        parent.AddChild(row);
        return row;
    }

    private static VBoxContainer Column(Node parent, int gap = 10)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", gap);
        parent.AddChild(column);
        return column;
    }

    private static void Clear(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    // ---- top bar and roster ----------------------------------------------------------------------

    private void MakeTop()
    {
        _top = new PanelContainer();
        Pin(_top, 0, 0, new(16, 14));
        var row = Row(_top);
        row.AddChild(MakeButton("New agent", "Give the robots something to do (N)", () => NewAgent?.Invoke()));
        row.AddChild(_hire = MakeButton("Hire robot", "", () => Hire?.Invoke()));
        _buildButton = MakeButton("Build", "Place and move desks and furniture (B)", () => ToggleBuild?.Invoke());
        row.AddChild(_buildButton);
        row.AddChild(MakeButton("Walk", "Walk around the office (V)", () => WalkPressed?.Invoke()));
        row.AddChild(MakeButton("▼", "One storey down (Page Down)", () => StoreyChanged?.Invoke(-1)));
        row.AddChild(_storey = MakeText("", 14, Muted));
        row.AddChild(MakeButton("▲", "One storey up (Page Up)", () => StoreyChanged?.Invoke(1)));
        _money = MakeText("", 16, Gold);
        _money.MouseFilter = Control.MouseFilterEnum.Stop;
        row.AddChild(_money);
        _summary = MakeText("Opening the office…", 15, Muted);
        row.AddChild(_summary);
    }

    /// <summary>Leaves out what has to do with hiring and paying, or not.</summary>
    public void SetMonitor(bool on)
    {
        _monitor = on;
        _hire.Visible = !on;
        _money.TooltipText = on
            ? "All tokens that Claude Code and Codex have written on this computer since you began this save,\nless what robots lost in Play by doing several things at once. In Play you can spend them.\nWhat they read does not count."
            : "Tokens to build with. Every token that Claude Code or Codex writes on this computer is added,\nless 25% for each extra task that a robot does at the same time.\nWhat it reads does not count.";
        _taskTitle.Text = on ? "Start an agent" : "Give a robot a task";
        _startOver.TooltipText = on ? "Take everything away and begin again with the first office" : "Sell everything and begin again with a small office";
        foreach (var card in _cards)
        {
            card.Price.Visible = !on;
            card.Button.CustomMinimumSize = new(144, on ? 114 : 134);
        }
        _cards.Single(c => c.Tool == Tool.Floor).Button.TooltipText = on ? "Drag over the area" : "Drag over the area. Every storey costs twice as much as the one below it.";
        ShowChoice(Tool.None, "");
        ShowRosterTitle();
        ShowPrices();
    }

    /// <summary>Shows what is left to spend, or null while that is not known.</summary>
    public void ShowMoney(long? balance)
    {
        _money.Text = balance is { } tokens ? $"{Money.Text(tokens)} tokens" : "… tokens";
        _balance = balance;
        ShowPrices();
    }

    public void ShowRobotPrice(long price)
    {
        _hire.Text = $"Hire robot  {Money.Text(price)}";
        _hire.TooltipText = "Robots that do several tasks at once lose 25% of the tokens for each extra one.\nThe next robot costs more than this one.";
    }

    public void ShowStorey(int level, int top)
    {
        _storey.Text = level == 0 && top == 0 ? "Ground floor" : level == 0 ? $"Ground floor of {top + 1}" : $"Floor {level + 1} of {Math.Max(top, level) + 1}";
        _cards.Single(c => c.Tool == Tool.Floor).Cost = Plan.FloorPrice(level);
        ShowPrices();
    }

    /// <summary>What there is not enough money for is dimmed.</summary>
    private void ShowPrices()
    {
        foreach (var card in _cards)
        {
            var sells = card.Tool is Tool.KnockDown or Tool.TakeUp;
            var affordable = sells || _monitor || _balance >= card.Cost;
            card.Price.Text = sells ? "Full refund" : Money.Text(card.Cost) + card.Unit;
            card.Price.AddThemeColorOverride("font_color", sells ? Muted : affordable ? Gold : new("d97a6c"));
            card.Picture.Modulate = new(1, 1, 1, affordable ? 1 : 0.4f);
        }
    }

    private void MakeRoster()
    {
        _rosterPanel = new PanelContainer();
        Pin(_rosterPanel, 1, 0, new(-16, 14));
        var column = Column(_rosterPanel, 8);
        var header = Row(column);
        _rosterTitle = MakeText("", 14, Muted);
        _rosterTitle.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(_rosterTitle);
        _minimize = MakeButton("", "", () =>
        {
            SetRosterMinimized(_rosterBody.Visible);
            RosterMinimized?.Invoke(!_rosterBody.Visible);
        });
        _minimize.CustomMinimumSize = new(36, 0);
        header.AddChild(_minimize);
        _rosterBody = Column(column, 8);
        _roster = Column(_rosterBody, 4);
        _outside = new CheckBox { Text = "Show sessions outside the office", FocusMode = Control.FocusModeEnum.None };
        _outside.AddThemeFontSizeOverride("font_size", 13);
        _outside.Toggled += on => OutsideToggled?.Invoke(on);
        _rosterBody.AddChild(_outside);
        SetRosterMinimized(false);
    }

    /// <summary>Minimized, only the number of agents is left, or of those that need the user.</summary>
    public void SetRosterMinimized(bool on)
    {
        _rosterBody.Visible = !on;
        _rosterPanel.CustomMinimumSize = new(on ? 0 : 320, 0);
        _minimize.Text = on ? "+" : "–";
        _minimize.TooltipText = on ? "Show the agent list" : "Minimize the agent list";
        ShowRosterTitle();
    }

    private static string NeedYou(int waiting) => waiting == 1 ? "1 needs you" : $"{waiting} need you";

    private void ShowRosterTitle()
    {
        var alert = !_rosterBody.Visible && _waiting > 0;
        _rosterTitle.Text = _rosterBody.Visible ? _monitor ? "Agents" : "Robots" : alert ? NeedYou(_waiting) : _present == 1 ? "1 agent" : $"{_present} agents";
        _rosterTitle.AddThemeColorOverride("font_color", alert ? Robot.ColorOf("attention") : Muted);
    }

    public void SetOutside(bool on) => _outside.SetPressedNoSignal(on);

    /// <summary>One entry in the roster: a dot or badge, with two lines of text beside it.</summary>
    private void AddEntry(int indent, Control mark, string title, string text, Color? textColor, Color back, Action action, string side = "")
    {
        var b = MakeButton("", "", action);
        b.CustomMinimumSize = new(0, 44);
        b.AddThemeStyleboxOverride("normal", Fill(back, 7, 6));
        _roster.AddChild(b);
        var row = Row(b);
        row.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        row.OffsetLeft = indent;
        row.OffsetRight = -8;
        row.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(mark);
        var lines = Column(row, -3);
        lines.MouseFilter = Control.MouseFilterEnum.Ignore;
        lines.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        lines.Alignment = BoxContainer.AlignmentMode.Center;
        foreach (var l in new[] { MakeText(title, 14), MakeText(text, 12, textColor ?? Muted) })
        {
            Trim(l);
            lines.AddChild(l);
        }
        if (side == "") return;
        var note = MakeText(side, 13, Gold);
        note.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        row.AddChild(note);
    }

    /// <summary>
    /// Lists the robots, each with its tasks in the given order. In Monitor a robot and its one task are the same
    /// thing, so there is one entry for both, with the tokens it has written.
    /// </summary>
    public void ShowRoster(IReadOnlyList<(RobotData Robot, List<AgentData> Tasks)> crew)
    {
        Clear(_roster);
        foreach (var (robot, tasks) in crew)
        {
            var id = robot.Id;
            if (!_monitor) AddEntry(10, MakeDot(robot.Running > 0 ? Robot.ColorOf("working") : Robot.ColorOf("idle")), $"{robot.Name}  ·  {robot.Rank}", robot.Load,
                robot.Share < 1 ? Loss : null, new("1b212d"), () => RobotChosen?.Invoke(id));
            foreach (var a in tasks)
            {
                var task = a.Id;
                AddEntry((a.IsSub ? 44 : 28) - (_monitor ? 18 : 0), a.State == "attention" ? MakeBadge(a.Asks ? "?" : "!") : MakeDot(Robot.ColorOf(a.State)), a.IsSub ? a.Type : Heading(a), Describe(a),
                    null, a.State == "attention" ? new Color(1, 0.7f, 0.3f, 0.16f) : Colors.Transparent, () => AgentChosen?.Invoke(task), _monitor ? Money.Text(robot.Tokens) : "");
            }
        }
        if (crew.Count == 0) _roster.AddChild(MakeText("Nobody is here yet", 14, Muted));

        var agents = crew.SelectMany(c => c.Tasks).ToList();
        var waiting = agents.Count(a => a.State == "attention" && !a.IsSub);
        (_present, _waiting) = (agents.Count, waiting);
        ShowRosterTitle();
        var parts = new List<string> { $"{agents.Count(a => a.Works)} working", _monitor ? agents.Count == 1 ? "1 agent" : $"{agents.Count} agents" : crew.Count == 1 ? "1 robot" : $"{crew.Count} robots" };
        if (waiting > 0) parts.Insert(0, NeedYou(waiting));
        SetStatus(string.Join("  ·  ", parts), waiting > 0 ? Robot.ColorOf("attention") : Muted);
    }

    /// <summary>The project that an agent works on, and what it runs in if that could be several things.</summary>
    private string Heading(AgentData a) => _severalHarnesses ? $"{a.Project}  ·  {Harness.Name(a.Harness)}" : a.Project;

    /// <summary>What an agent is doing, in a few words.</summary>
    public static string Describe(AgentData a)
    {
        if (a.Activity != "") return a.Activity;
        var state = StateNames.GetValueOrDefault(a.State, a.State);
        return a.Title != "" ? $"{state} · {a.Title}" : state;
    }

    public void SetStatus(string text, Color? color = null)
    {
        _summary.Text = text;
        _summary.AddThemeColorOverride("font_color", color ?? Muted);
    }

    // ---- build, desk and walk --------------------------------------------------------------------

    private void MakeBuildBar()
    {
        _buildBar = new PanelContainer();
        Pin(_buildBar, 0, 1, new(16, -16));
        _buildBar.AnchorRight = 1;
        _buildBar.OffsetRight = -16;
        var column = Column(_buildBar, 10);
        var top = Row(column, 6);
        foreach (var (category, name) in new[] { (Category.Building, "Building"), (Category.Desks, "Desks"), (Category.Work, "Work"), (Category.BreakRoom, "Break room"), (Category.Decoration, "Decoration"), (Category.Wall, "On the wall") })
        {
            var tab = MakeButton(name, "", () => ShowCategory(category));
            tab.ToggleMode = true;
            top.AddChild(tab);
            var page = new HFlowContainer();
            page.AddThemeConstantOverride("h_separation", 8);
            page.AddThemeConstantOverride("v_separation", 8);
            column.AddChild(page);
            _pages[category] = (tab, page);
        }
        top.AddChild(_buildHint = MakeText("", 13, Muted));
        Trim(_buildHint);
        top.AddChild(MakeButton("Undo", "Ctrl+Z", () => UndoPressed?.Invoke()));
        top.AddChild(_startOver = MakeButton("Start over…", "", () => StartOver?.Invoke()));

        var photos = new Preview();
        AddChild(photos);
        void AddCard(Category category, string name, string tip, long cost, string unit, Tool tool, string type = "")
        {
            var button = MakeButton("", tip, () => { });
            button.ToggleMode = true;
            button.CustomMinimumSize = new(144, 134);
            button.AddThemeStyleboxOverride("normal", Fill(new("1b212d"), 9, 6));
            button.AddThemeStyleboxOverride("hover", Fill(new("28324a"), 9, 6));
            var chosen = Fill(new("2f4672"), 9, 6);
            chosen.SetBorderWidthAll(2);
            chosen.BorderColor = new("7db4ff");
            foreach (var state in new[] { "pressed", "hover_pressed" }) button.AddThemeStyleboxOverride(state, chosen);
            _pages[category].Page.AddChild(button);

            var inside = Column(button, 0);
            inside.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            (inside.OffsetLeft, inside.OffsetRight, inside.OffsetTop, inside.OffsetBottom) = (6, -6, 5, -5);
            inside.MouseFilter = Control.MouseFilterEnum.Ignore;
            var picture = new TextureRect
            {
                CustomMinimumSize = new(132, 84), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            inside.AddChild(picture);
            photos.Draw(type, tool, picture);
            var price = MakeText("", 13, Gold);
            foreach (var line in new[] { MakeText(name, 14), price })
            {
                Trim(line);
                line.HorizontalAlignment = HorizontalAlignment.Center;
                line.MouseFilter = Control.MouseFilterEnum.Ignore;
                inside.AddChild(line);
            }
            _cards.Add(new(tool, type, button, picture, price, unit) { Cost = cost });
            // Clicking the chosen card again puts it away.
            button.Toggled += on =>
            {
                if (on && type != "") ItemChosen?.Invoke(type);
                else ToolChosen?.Invoke(on ? tool : Tool.None);
            };
        }
        AddCard(Category.Building, "Floor", "", Plan.FloorPrice(0), " / m²", Tool.Floor);
        AddCard(Category.Building, "Wall", "Drag along the line, or with Shift around a room", Plan.PriceOf(WallKind.Wall), " / m", Tool.Wall);
        AddCard(Category.Building, "Window", "Click or drag. Also replaces a wall.", Plan.PriceOf(WallKind.Window), " / m", Tool.Window);
        AddCard(Category.Building, "Door", "Click where it should go. Also replaces a wall.", Plan.PriceOf(WallKind.Door), "", Tool.Door);
        foreach (var (type, kind) in Catalog.Items) AddCard(kind.Category, kind.Name, "", kind.Price, "", Tool.None, type);
        AddCard(Category.Building, "Knock down walls", "Click or drag along walls, windows and doors to take them away", 0, "", Tool.KnockDown);
        AddCard(Category.Building, "Take up floor", "Drag over floor to take it away", 0, "", Tool.TakeUp);
        ShowCategory(Category.Building);
        ShowChoice(Tool.None, "");
    }

    public void ShowCategory(Category category)
    {
        foreach (var (each, (tab, page)) in _pages)
        {
            tab.SetPressedNoSignal(each == category);
            page.Visible = each == category;
        }
    }

    /// <summary>Marks the card of the tool or piece that the user has in hand.</summary>
    public void ShowChoice(Tool tool, string type)
    {
        foreach (var card in _cards) card.Button.SetPressedNoSignal((tool != Tool.None || type != "") && card.Tool == tool && card.Type == type);
        var (sells, sell) = _monitor ? ("removes", "remove") : ("sells", "sell");
        _buildHint.Text = "   " + tool switch
        {
            Tool.None when type != "" && Catalog.Items[type].IsHanging => "Point at a wall and click to hang it there  ·  Shift+click hangs several  ·  Esc puts it away",
            Tool.None when type != "" => "Click to put it down  ·  R turns  ·  Shift+click places several  ·  Esc puts it away",
            Tool.None => $"Click a piece in the room to move it  ·  R turns  ·  Delete {sells}  ·  Page Up/Down changes storey  ·  Esc closes",
            Tool.Floor => "Drag over the area  ·  upper floors need a room below  ·  Page Up/Down changes storey  ·  Esc stops",
            Tool.KnockDown => $"Click or drag along walls to {sell} them  ·  Shift+drag for all sides of a room  ·  Esc stops",
            Tool.TakeUp => $"Drag over floor to {sell} it  ·  Esc stops",
            _ => "Click one metre or drag a line  ·  Shift+drag goes around a room  ·  Esc stops",
        };
    }

    private void MakeDeskBar()
    {
        _deskBar = new PanelContainer();
        Pin(_deskBar, 0, 1, new(16, -10));
        _deskBar.AnchorRight = 1;
        _deskBar.OffsetRight = -16;
        _deskBar.AddThemeStyleboxOverride("panel", Fill(PanelColor, 10, 7, 14));
        var row = Row(_deskBar);
        row.AddChild(_deskDot = MakeDot(Ink));
        row.AddChild(_deskTitle = MakeText(""));
        row.AddChild(_deskHint = MakeText("", 13, Muted));
        Trim(_deskHint);
        row.AddChild(_deskCopy = MakeButton("Continue as a copy", "Opens a copy of this conversation in the office, where you can type", () => ContinueCopy?.Invoke(_deskAgent)));
        row.AddChild(_deskRobot = MakeButton("", "See how this robot is doing", () => RobotChosen?.Invoke(_deskWorker)));
        row.AddChild(_deskEnd = MakeButton("End session", "", () => EndSession?.Invoke(_deskAgent)));
        row.AddChild(MakeButton("Leave desk", "Shift+Esc", () => LeaveDesk?.Invoke()));
    }

    public void ShowDesk(AgentData a, RobotData robot)
    {
        (_deskAgent, _deskWorker) = (a.Id, robot.Id);
        _deskRobot.Text = $"{robot.Name}  ·  {robot.Rank}";
        _deskDot.AddThemeStyleboxOverride("panel", Fill(Robot.ColorOf(a.State), 5, 0));
        _deskTitle.Text = a.IsSub ? $"{a.Type} · {a.Project}" : Heading(a);
        var keys = a.IsManaged
            ? "Shift+Enter new line  ·  drag to copy  ·  Ctrl+Tab next task  ·  Shift+Esc leave"
            : "Read-only  ·  scroll to look back  ·  Ctrl+Tab next task  ·  Esc leave";
        _deskHint.Text = $"{Describe(a)}      {keys}";
        _deskEnd.Visible = !a.IsSub;
        _deskEnd.Text = a.IsManaged ? "End session" : "Hide";
        _deskEnd.TooltipText = a.IsManaged ? "Ends this session. You can resume it later from New agent." : "Takes this session out of the office. It keeps running, but not as a task of this robot.";
        _deskCopy.Visible = a.IsWatched;
    }

    private void MakeBoardBar()
    {
        _boardBar = new PanelContainer();
        Pin(_boardBar, 0, 1, new(16, -10));
        _boardBar.AnchorRight = 1;
        _boardBar.OffsetRight = -16;
        _boardBar.AddThemeStyleboxOverride("panel", Fill(PanelColor, 10, 7, 14));
        var row = Row(_boardBar);
        row.AddChild(MakeButton("Add note", "N, or double-click the board", () => NoteAdded?.Invoke()));
        var colours = Row(row, 5);
        for (var i = 0; i < BoardView.Paints.Length; i++)
        {
            var paint = i;
            var b = MakeButton("", "Colour of the selected note and of new ones", () => NotePainted?.Invoke(paint));
            b.CustomMinimumSize = new(28, 28);
            b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            colours.AddChild(b);
            _paints.Add(b);
        }
        row.AddChild(_noteDelete = MakeButton("Delete", "Delete the selected note or arrow (Delete)", () => NoteDeleted?.Invoke()));
        row.AddChild(_noteUndo = MakeButton("Undo", "Ctrl+Z", () => NoteUndo?.Invoke()));
        row.AddChild(_noteRedo = MakeButton("Redo", "Ctrl+Y", () => NoteRedo?.Invoke()));
        row.AddChild(_boardHint = MakeText("", 13, Muted));
        Trim(_boardHint);
        row.AddChild(MakeButton("Leave board", "Esc", () => LeaveDesk?.Invoke()));
    }

    public void ShowBoard(BoardView board)
    {
        for (var i = 0; i < _paints.Count; i++)
        {
            foreach (var state in new[] { "normal", "hover", "pressed" })
            {
                var fill = Fill(BoardView.Paints[i], 7, 0);
                fill.SetBorderWidthAll(i == board.Paint ? 3 : 0);
                fill.BorderColor = new("2f7de1");
                _paints[i].AddThemeStyleboxOverride(state, fill);
            }
        }
        _noteDelete.Disabled = board.Selected == null && board.SelectedLink == null;
        _noteUndo.Disabled = !board.CanUndo;
        _noteRedo.Disabled = !board.CanRedo;
        _boardHint.Text = board.Editing ? "Esc or a click beside the note finishes it"
            : board.SelectedLink != null ? "Delete removes this arrow  ·  drag a dot the other way to turn it round"
            : board.Selected != null ? "Drag to move  ·  drag a blue dot to another note to connect them  ·  drag the corner to resize  ·  double-click to write  ·  Ctrl+D copies"
            : "Double-click to add a note  ·  click a note or arrow to select it  ·  Esc leaves";
    }

    private void MakeWalk()
    {
        _crosshair = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        _crosshair.AddThemeStyleboxOverride("panel", Fill(new(1, 1, 1, 0.75f), 3, 0));
        Pin(_crosshair, 0.5f, 0.5f, new(-3, -3), new(6, 6));
        _walkHint = MakeText("WASD walk  ·  Shift run  ·  click a desk or whiteboard to use it  ·  Esc stop walking", 14);
        _walkHint.HorizontalAlignment = HorizontalAlignment.Center;
        _walkHint.AddThemeConstantOverride("outline_size", 6);
        _walkHint.AddThemeColorOverride("font_outline_color", new(0.05f, 0.06f, 0.09f));
        Pin(_walkHint, 0.5f, 1, new(-350, -24), new(700, 0));
    }

    /// <summary>Shows the controls that belong to what the user is doing.</summary>
    public void SetMode(Mode mode)
    {
        _top.Visible = mode is Mode.View or Mode.Build;
        _rosterPanel.Visible = mode == Mode.View;
        _buildBar.Visible = mode == Mode.Build;
        _deskBar.Visible = mode == Mode.Desk;
        _boardBar.Visible = mode == Mode.Board;
        _crosshair.Visible = _walkHint.Visible = mode == Mode.Walk;
        _buildButton.Text = mode == Mode.Build ? "Done" : "Build";
    }

    public void Toast(string text, double seconds = 4)
    {
        // Three at a time is as much as anyone reads.
        foreach (var old in _toasts.GetChildren().SkipLast(2)) old.QueueFree();
        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var label = MakeText(text);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        panel.AddChild(label);
        _toasts.AddChild(panel);
        var fade = panel.CreateTween();
        fade.TweenInterval(seconds);
        fade.TweenProperty(panel, "modulate:a", 0.0, 0.3);
        fade.TweenCallback(Callable.From(panel.QueueFree));
    }

    // ---- dialogs ---------------------------------------------------------------------------------

    private void MakeDialogs()
    {
        _shade = new ColorRect { Color = new(0.02f, 0.03f, 0.05f, 0.55f), Visible = false };
        _shade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_shade);
        var middle = new CenterContainer();
        middle.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _shade.AddChild(middle);

        _dialog = new PanelContainer();
        _dialog.AddThemeStyleboxOverride("panel", Fill(DialogColor, 14, 22));
        middle.AddChild(_dialog);
        var column = Column(_dialog, 14);
        column.AddChild(_taskTitle = MakeText("Give a robot a task", 21));
        var lists = Row(column, 14);
        _projectList = MakeList(lists, "Project", 330);
        _projectList.ItemSelected += index => ShowSessions((int)index);
        _sessionList = MakeList(lists, "Conversation", 470);
        _sessionList.ItemSelected += _ => ShowHarness();
        _harnessRow = Row(column, 8);
        _harnessRow.AddChild(MakeText("Works with", 13, Muted));
        foreach (var id in Harness.All)
        {
            var b = MakeButton(Harness.Name(id), "", () =>
            {
                _harness = id;
                ShowHarness();
                HarnessChosen?.Invoke(id);
            });
            b.ToggleMode = true;
            _harnessRow.AddChild(b);
            _harnesses[id] = b;
        }
        _task = new LineEdit { PlaceholderText = "First task (optional)" };
        _task.TextSubmitted += _ => Submit();
        column.AddChild(_task);
        var row = Row(column);
        row.AddChild(MakeButton("Another folder…", "", () => _browser.PopupCentered()));
        row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        row.AddChild(MakeButton("Cancel", "Esc", CloseDialog));
        row.AddChild(_start = MakeMainButton("Start", Submit));

        _confirm = new PanelContainer();
        _confirm.AddThemeStyleboxOverride("panel", Fill(DialogColor, 14, 22));
        middle.AddChild(_confirm);
        column = Column(_confirm, 18);
        _confirmText = MakeText("", 16);
        _confirmText.CustomMinimumSize = new(420, 0);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_confirmText);
        _confirmButtons = Row(column);
        _confirmButtons.Alignment = BoxContainer.AlignmentMode.End;

        _pictureDialog = new PanelContainer();
        _pictureDialog.AddThemeStyleboxOverride("panel", Fill(DialogColor, 14, 22));
        middle.AddChild(_pictureDialog);
        column = Column(_pictureDialog, 14);
        column.AddChild(MakeText("Choose a picture", 21));
        _address = new LineEdit { PlaceholderText = "Address of an image: https://…", CustomMinimumSize = new(560, 0), KeepEditingOnTextSubmit = true };
        _address.TextSubmitted += _ => SubmitPicture();
        column.AddChild(_address);
        _pictureNote = MakeText("", 13, Muted);
        _pictureNote.CustomMinimumSize = new(560, 0);
        _pictureNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_pictureNote);
        row = Row(column);
        row.Alignment = BoxContainer.AlignmentMode.End;
        row.AddChild(MakeButton("Cancel", "Esc", CloseDialog));
        row.AddChild(_hang = MakeMainButton("Hang it up", SubmitPicture));

        MakeCard(middle);
        MakeModes(middle);

        _browser = new FileDialog
        {
            Access = FileDialog.AccessEnum.Filesystem, FileMode = FileDialog.FileModeEnum.OpenDir, UseNativeDialog = true, Title = "Choose a project folder",
        };
        _browser.DirSelected += AddFolder;
        AddChild(_browser);
    }

    /// <summary>What the user sees first: two ways to use the office, each with the saves there are.</summary>
    private void MakeModes(Node parent)
    {
        _modes = new PanelContainer();
        _modes.AddThemeStyleboxOverride("panel", Fill(DialogColor, 14, 26));
        parent.AddChild(_modes);
        var column = Column(_modes, 18);
        column.AddChild(MakeText("How do you want to use the office?", 21));
        var both = Row(column, 16);
        void Add(string name, string text, bool monitor)
        {
            var panel = new PanelContainer();
            panel.AddThemeStyleboxOverride("panel", Fill(new("1b212d"), 10, 18));
            both.AddChild(panel);
            var inside = Column(panel, 12);
            inside.AddChild(MakeText(name, 18, Gold));
            var about = MakeText(text, 14, Muted);
            about.CustomMinimumSize = new(320, 0);
            about.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            about.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            inside.AddChild(about);
            var list = new ItemList { CustomMinimumSize = new(320, 150) };
            list.ItemActivated += _ => OpenSave(monitor);
            inside.AddChild(list);
            var row = Row(inside);
            row.AddChild(MakeButton("New save…", "Begin another office. The ones you have stay as they are.", () => AskForName(monitor)));
            row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            var button = MakeMainButton(name, () => OpenSave(monitor));
            button.FocusMode = Control.FocusModeEnum.All;
            row.AddChild(button);
            _saveLists[monitor] = (list, button);
        }
        Add("Monitor", "Every agent gets a robot of its own, which shows what that agent has done. Building is free. Tokens are still counted.", true);
        Add("Play", "Start small. The tokens that your agents write pay for robots, rooms and furniture, and robots gain levels by working.", false);
        column.AddChild(MakeText("Every save is an office of its own. You can choose again every time you open the office.", 13, Muted));

        _newSave = new PanelContainer();
        _newSave.AddThemeStyleboxOverride("panel", Fill(DialogColor, 14, 22));
        parent.AddChild(_newSave);
        column = Column(_newSave, 14);
        column.AddChild(_newSaveTitle = MakeText("", 21));
        _saveName = new LineEdit { PlaceholderText = "Name", CustomMinimumSize = new(420, 0), MaxLength = 40, KeepEditingOnTextSubmit = true };
        _saveName.TextSubmitted += _ => SubmitSave();
        column.AddChild(_saveName);
        var buttons = Row(column);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        buttons.AddChild(MakeButton("Back", "Esc", () => BackToSaves()));
        buttons.AddChild(MakeMainButton("Create", SubmitSave));
    }

    private List<SaveSlot> SavesOf(bool monitor) => _saves.Where(s => s.IsMonitor == monitor).ToList();

    private void OpenSave(bool monitor) => SaveChosen?.Invoke(SavesOf(monitor)[_saveLists[monitor].List.GetSelectedItems().FirstOrDefault()]);

    /// <summary>Asks which save to open. Enter takes the one that was open the last time.</summary>
    public void AskForSave(List<SaveSlot> saves, bool monitor, string lastMonitor, string lastPlay)
    {
        foreach (var c in new Control[] { _top, _rosterPanel, _buildBar, _deskBar, _boardBar, _crosshair, _walkHint }) c.Visible = false;
        (_saves, _wantsMonitor) = (saves, monitor);
        foreach (var (mode, (list, _)) in _saveLists)
        {
            list.Clear();
            var own = SavesOf(mode);
            foreach (var s in own) list.AddItem(s.Changed is { } time ? $"{s.Name}   {Ago(time)}" : s.Name);
            var last = Math.Max(0, own.FindIndex(s => s.Id == (mode ? lastMonitor : lastPlay)));
            list.Select(last);
            Callable.From(list.EnsureCurrentIsVisible).CallDeferred();
        }
        OpenDialog(_modes);
        _saveLists[monitor].Button.GrabFocus();
    }

    private void AskForName(bool monitor)
    {
        _wantsMonitor = monitor;
        OpenDialog(_newSave);
        _newSaveTitle.Text = monitor ? "New save in Monitor" : "New save in Play";
        var names = SavesOf(monitor).Select(s => s.Name).ToHashSet();
        var number = 2;
        while (names.Contains($"Office {number}")) number++;
        _saveName.Text = $"Office {number}";
        _saveName.GrabFocus();
        _saveName.SelectAll();
    }

    /// <summary>From the name of a new save back to the list. False when that was not open.</summary>
    public bool BackToSaves()
    {
        if (!_newSave.Visible) return false;
        OpenDialog(_modes);
        _saveLists[_wantsMonitor].Button.GrabFocus();
        return true;
    }

    private void SubmitSave()
    {
        if (_saveName.Text.Trim() is { Length: > 0 } name) SaveWanted?.Invoke(name, _wantsMonitor);
        else _saveName.GrabFocus();
    }

    /// <summary>What one robot has done so far, and how far it is from the next level.</summary>
    private void MakeCard(Node parent)
    {
        _card = new PanelContainer { CustomMinimumSize = new(440, 0) };
        _card.AddThemeStyleboxOverride("panel", Fill(DialogColor, 14, 22));
        parent.AddChild(_card);
        var column = Column(_card, 14);
        column.AddChild(_cardName = MakeText("", 21));
        column.AddChild(_cardRank = MakeText("", 14, Gold));
        _cardProgress = new ProgressBar { ShowPercentage = false, CustomMinimumSize = new(0, 10) };
        _cardProgress.AddThemeStyleboxOverride("background", Fill(FieldColor, 5, 0));
        _cardProgress.AddThemeStyleboxOverride("fill", Fill(Gold, 5, 0));
        column.AddChild(_cardProgress);
        var facts = Row(column);
        facts.AddChild(_cardFacts = MakeText("", 15, Muted));
        _cardFacts.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        facts.AddChild(_cardNumbers = MakeText(""));
        _cardNumbers.HorizontalAlignment = HorizontalAlignment.Right;
        var row = Row(column);
        row.AddChild(_cardLetGo = MakeButton("Let go…", "This robot leaves for good", () => LetGo?.Invoke(_cardRobot)));
        row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        row.AddChild(MakeButton("Close", "Esc", CloseDialog));
        row.AddChild(_cardTask = MakeMainButton("New task", () =>
        {
            if (!_monitor)
            {
                NewTask?.Invoke(_cardRobot);
                return;
            }
            CloseDialog();
            AgentChosen?.Invoke(_cardAgent);
        }));
    }

    public void ShowCard(RobotData robot, bool canLeave)
    {
        OpenDialog(_card);
        _cardRobot = robot.Id;
        _cardLetGo.Visible = canLeave && !_monitor;
        _cardProgress.Visible = !_monitor;
        _cardTask.Text = _monitor ? "Go to console" : "New task";
    }

    /// <summary>The robot has left.</summary>
    public void CloseCard(string robot)
    {
        if (DialogOpen && _card.Visible && robot == _cardRobot) CloseDialog();
    }

    /// <summary>Keeps the card up to date while it is open. In Monitor it is about the one agent that the robot is there for.</summary>
    public void UpdateCard(RobotData robot, AgentData? agent)
    {
        if (!DialogOpen || !_card.Visible || robot.Id != _cardRobot) return;
        _cardName.Text = robot.Name;
        _cardAgent = robot.Agent;
        if (_monitor)
        {
            if (agent == null) return;
            _cardRank.Text = agent.IsSub ? $"{agent.Type}  ·  {agent.Project}" : agent.Project;
            ShowFacts(("Doing now", agent.Activity != "" ? agent.Activity : StateNames.GetValueOrDefault(agent.State, agent.State)), ("Works with", Harness.Name(agent.Harness)),
                ("Commands", $"{robot.Commands:N0}"), ("Lines written", $"{robot.Lines:N0}"), ("Tokens written", $"{robot.Tokens:N0}"));
            return;
        }
        _cardRank.Text = $"{robot.Rank}  ·  {robot.Experience:N0} of {robot.Needed:N0} experience";
        (_cardProgress.MaxValue, _cardProgress.Value) = (robot.Needed, robot.Experience);
        ShowFacts(("Doing now", robot.Load), ("Tasks started", $"{robot.Started:N0}"), ("Tasks finished", $"{robot.Ended:N0}"),
            ("Commands", $"{robot.Commands:N0}"), ("Lines written", $"{robot.Lines:N0}"), ("Tokens earned", Money.Text(robot.Tokens)));
    }

    private void ShowFacts(params (string Name, string Value)[] facts)
    {
        _cardFacts.Text = string.Join('\n', facts.Select(f => f.Name));
        _cardNumbers.Text = string.Join('\n', facts.Select(f => f.Value));
    }

    private static Button MakeMainButton(string text, Action action)
    {
        var b = MakeButton(text, "", action);
        b.AddThemeStyleboxOverride("normal", Fill(new("3a6fc4"), 7, 7));
        b.AddThemeStyleboxOverride("hover", Fill(new("4a82dc"), 7, 7));
        b.CustomMinimumSize = new(110, 0);
        return b;
    }

    private ItemList MakeList(Node parent, string title, float width)
    {
        var column = Column(parent, 6);
        column.AddChild(MakeText(title, 13, Muted));
        var list = new ItemList { CustomMinimumSize = new(width, 340) };
        list.ItemActivated += _ => Submit();
        column.AddChild(list);
        return list;
    }

    private void OpenDialog(PanelContainer which)
    {
        _shade.Visible = true;
        _dialog.Visible = which == _dialog;
        _confirm.Visible = which == _confirm;
        _pictureDialog.Visible = which == _pictureDialog;
        _card.Visible = which == _card;
        _modes.Visible = which == _modes;
        _newSave.Visible = which == _newSave;
    }

    public void CloseDialog()
    {
        _shade.Visible = false;
        GetViewport().GuiReleaseFocus();
    }

    /// <summary>Asks for the address of the picture in a painting.</summary>
    public void AskForPicture(string current)
    {
        OpenDialog(_pictureDialog);
        _address.Text = current;
        ShowPictureNote("PNG, JPEG, WebP or BMP. Leave it empty for the picture that the painting came with.", Muted);
        _address.GrabFocus();
        _address.SelectAll();
    }

    public void ShowPictureProblem(string text) => ShowPictureNote(text, new("f0917f"));

    private void ShowPictureNote(string text, Color color, bool busy = false)
    {
        _pictureNote.Text = text;
        _pictureNote.AddThemeColorOverride("font_color", color);
        _hang.Disabled = busy;
    }

    private void SubmitPicture()
    {
        if (_hang.Disabled) return;
        ShowPictureNote("Fetching the picture…", Muted, busy: true);
        PictureChosen?.Invoke(_address.Text.Trim());
    }

    public void AskForProject()
    {
        OpenDialog(_dialog);
        _task.Text = "";
        _projects.Clear();
        _projectList.Clear();
        _sessionList.Clear();
        _projectList.AddItem("Looking for projects…", null, false);
        _start.Disabled = true;
    }

    public void ShowProjects(List<ProjectData> projects)
    {
        if (!DialogOpen || !_dialog.Visible) return;
        _projects = projects;
        _projectList.Clear();
        foreach (var p in projects) _projectList.SetItemTooltip(_projectList.AddItem($"{p.Name}   {Ago(p.Time)}"), p.Cwd);
        if (projects.Count == 0)
        {
            _projectList.AddItem("No projects yet. Choose a folder below.", null, false);
            return;
        }
        _projectList.Select(0);
        _projectList.GrabFocus();
        ShowSessions(0);
    }

    /// <summary>Tells which harnesses there are on this computer, and which of them the user chose last.</summary>
    public void SetHarnesses(IReadOnlyList<string> installed, string preferred)
    {
        _severalHarnesses = installed.Count > 1;
        _harness = installed.Contains(preferred) ? preferred : installed.FirstOrDefault("claude");
        _harnessRow.Visible = _severalHarnesses;
        ShowHarness();
    }

    /// <summary>A conversation goes on in what it was started with. For a new one there is a choice.</summary>
    private void ShowHarness()
    {
        var own = Picked()?.Session?.Harness;
        foreach (var (id, b) in _harnesses)
        {
            b.SetPressedNoSignal(id == (own ?? _harness));
            b.Disabled = own != null && id != own;
        }
    }

    /// <summary>The project that is selected, with the conversation unless it is to be a new one.</summary>
    private (ProjectData Project, SessionData? Session)? Picked()
    {
        if (_projectList.GetSelectedItems() is not [var picked] || picked >= _projects.Count) return null;
        var project = _projects[picked];
        var session = _sessionList.GetSelectedItems().FirstOrDefault();
        return (project, session > 0 ? project.Sessions[session - 1] : null);
    }

    private void ShowSessions(int project)
    {
        if (project >= _projects.Count) return;
        _sessionList.Clear();
        _sessionList.AddItem("Start a new conversation");
        foreach (var s in _projects[project].Sessions) _sessionList.AddItem($"{s.Title}   {Ago(s.Time)}{(_severalHarnesses ? $"  ·  {Harness.Name(s.Harness)}" : "")}");
        _sessionList.Select(0);
        ShowHarness();
        _start.Disabled = false;
    }

    private void AddFolder(string dir)
    {
        var cwd = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(dir));
        var name = System.IO.Path.GetFileName(cwd);
        var folder = new ProjectData { Cwd = cwd, Name = name == "" ? cwd : name, Time = Time.GetUnixTimeFromSystem() };
        ShowProjects(_projects.Prepend(folder).ToList());
    }

    public void Submit()
    {
        if (_start.Disabled || Picked() is not var (project, session)) return;
        CloseDialog();
        StartSession?.Invoke(new(project.Cwd, _task.Text, session?.Id, session?.Harness ?? _harness));
    }

    /// <summary>Asks a question. Cancel is always offered beside the given choices.</summary>
    public void Ask(string text, params (string Label, Action Action)[] choices)
    {
        OpenDialog(_confirm);
        _confirmText.Text = text;
        Clear(_confirmButtons);
        _confirmButtons.AddChild(MakeButton("Cancel", "Esc", CloseDialog));
        foreach (var (label, action) in choices)
            _confirmButtons.AddChild(MakeButton(label, "", () => { CloseDialog(); action(); }));
    }

    private static string Ago(double time)
    {
        var s = Math.Max(0, Time.GetUnixTimeFromSystem() - time);
        return s < 3600 ? $"{Math.Max(1, (int)(s / 60))} min ago" : s < 86400 ? $"{(int)(s / 3600)} h ago" : $"{(int)(s / 86400)} d ago";
    }
}
