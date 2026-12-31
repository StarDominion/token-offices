using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>
/// Drives the whole office without a window: agents arrive, get desks, take typing, and furniture moves.
/// Started by run.mjs, which provides a stand-in for Claude Code and a private folder.
/// </summary>
public partial class Smoke : OfficeTest
{
    private static Vector3 MiddleOf(Vector2I cell, Vector2I size) => new Vector3(cell.X + size.X / 2f, 0, cell.Y + size.Y / 2f) * Plan.CellSize;

    /// <summary>Buildings must not hide the office from the camera, wherever it goes.</summary>
    private void CheckCity()
    {
        var (blocks, plan) = (_office.City.Blocks, _office.Plan);
        Check(blocks.Max(b => b.Top) > 60, "there is a skyline");
        Check(blocks.All(b => b.Center.Y - b.Size.Y / 2 >= City.Street - 0.01f), "every building stands on the ground");
        Check(!blocks.Any(b => b.Top > 0 && b.Size.X > 1 && b.Center.X + b.Size.X / 2 > 0 && b.Center.X - b.Size.X / 2 < Plan.Tiles && b.Center.Z + b.Size.Z / 2 > 0 && b.Center.Z - b.Size.Z / 2 < Plan.Tiles), "the plot is free to build on");
        var focus = new Vector3(20, 0, 20);
        _office.City.ClearView(new(Basis.Identity, new(20, 9, 20 + CameraRig.MaxDistance)), focus);
        Check(_office.City.Hidden > 0, "buildings between a low camera and the office are left out");
        _office.City.ClearView(null, focus);
        Check(_office.City.Hidden == 0, "and all are there when walking");
    }

    /// <summary>The agent list folds away with a click on its button, and that is remembered.</summary>
    private async Task CheckRoster()
    {
        Button Toggle() => _office.Hud.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.TooltipText.EndsWith("the agent list"));
        CheckBox Outside() => _office.Hud.FindChildren("*", "CheckBox", true, false).OfType<CheckBox>().Single();
        Control Panel() => Toggle().GetParent().GetParent().GetParent<Control>();
        async Task Click()
        {
            var at = Toggle().GetGlobalRect().GetCenter();
            foreach (var pressed in new[] { true, false })
                GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
            await Pause(0.1);
        }
        bool Saved(bool on)
        {
            var file = new ConfigFile();
            file.Load(Path.Combine(Bridge.Home, "office.cfg"));
            return file.GetValue("office", "roster_minimized", !on).AsBool() == on;
        }
        await Pause(0.1);
        var full = Panel().GetGlobalRect();
        await Click();
        var small = Panel().GetGlobalRect();
        Check(!Outside().IsVisibleInTree() && small.Size.X < full.Size.X && small.Size.Y < full.Size.Y, "the agent list can be minimized");
        Check(Mathf.IsEqualApprox(small.End.X, full.End.X) && small.Position.Y == full.Position.Y, "and stays in its corner");
        Check(Toggle().GetParent().GetChild<Label>(0).Text == "3 agents", "it still says how many agents there are");
        Check(Saved(true), "the office remembers that");
        await Click();
        Check(Outside().IsVisibleInTree() && Panel().GetGlobalRect() == full && Saved(false), "and the list can be opened again");
    }

    protected override async Task Run()
    {
        CheckCity();
        await Until("the office starts the bridge and connects", () => _office.Bridge.IsOpen, 15);
        await Until("a session outside the office appears", () => Kind("watched").Length == 1);
        await Until("and its subagents", () => Kind("sub").Length == 2);
        var watched = Kind("watched")[0];
        var sub = Kind("sub")[0];
        Check(sub.Desk != null && sub.Desk != watched.Desk && _office.Crew.Count == 4, "a subagent goes to another robot");
        Check(File.Exists(Plan.LayoutFile + ".tower") && _office.Plan.Items.Values.Count(f => f.Shredder == null) == 26 && _office.Plan.Walls.Count == 2 * (18 + 13), "an office from the tower comes down to the ground with everything in it");
        await Until("a subagent's screen shows its transcript", () => sub.View.AllText().Contains("Look through the shaders"));
        await CheckRoster();

        Press(Key.N, 'n');
        await Until("the project list fills", () => _office.Hud.ProjectCount > 0);
        await Pause(0.3);
        _office.Hud.Submit();
        await Until("a new agent arrives", () => Kind("managed").Length == 1);
        var mine = Kind("managed")[0];
        await Until("the camera goes to the new agent's desk", () => _office.Current == mine.Data.Id);
        await Until("the screen shows the console", () => mine.View.AllText().Contains("fake claude"));
        foreach (var c in "hello from the office") Press(c == ' ' ? Key.Space : Key.A + (c - 'a'), c);
        await Until("typing reaches the console", () => mine.View.AllText().Contains("hello from the office"));
        Press(Key.B, 'b');
        Check(_office.Mode == Mode.Desk, "shortcuts do not fire while typing");
        await Pause(1);

        // Every corner of the console must map back to the right cell, or copying picks the wrong text.
        var half = mine.Desk!.ScreenSize / 2;
        foreach (var (corner, cell) in new[] { (new Vector3(-0.99f, 0.98f, 0), new Vector2I(0, 0)), (new Vector3(0.99f, -0.98f, 0), new Vector2I(109, 31)) })
        {
            await PointAt(mine.Desk.Screen!.GlobalTransform * (corner * new Vector3(half.X, half.Y, 0)));
            Check(_office.Rig.ConsoleCell(mine.View) == cell, $"the mouse finds console cell {cell}");
        }
        mine.View.Select(new(0, 0), new(10, 0));
        Check(mine.View.SelectedText() == "fake claude", "selected text can be copied");

        Press(Key.Escape, shift: true);
        Check(_office.Mode == Mode.View, "Shift+Escape leaves the desk");

        // Move the desk while its robot is still on the way there.
        mine.Robot.StandAt(Plan.Arrival);
        Press(Key.B, 'b');
        Check(_office.Mode == Mode.Build, "B opens build mode");
        await Pause(0.7);
        var (plan, builder, desk) = (_office.Plan, _office.Builder, mine.Desk);
        var (from, size) = (desk.Cell, desk.Footprint);
        Vector2I goal = new(26, 19);
        Check(mine.Robot.Walking, "the robot is still walking");
        builder.PickUp(desk);
        await PointAt(MiddleOf(goal, size));
        Check(desk.Cell == goal, "a held desk follows the mouse on the grid");
        Check(builder.Drop(false), "it can be put down on free floor");
        await Until("the robot finds its moved desk", () => mine.Robot.Seated && mine.Robot.GlobalPosition.DistanceTo(desk.SeatTransform.Origin) < 0.05f, 12);
        bool Saved(Vector2I cell) => JsonSerializer.Deserialize<Layout>(File.ReadAllText(Plan.LayoutFile), Bridge.Json)!.Items.Any(i => i.Id == desk.Id && i.X == cell.X && i.Z == cell.Y);
        Check(Saved(goal), "the new layout is saved");

        Check(!plan.Fits("desk", new(4, 0), 0), "furniture cannot block the door");
        Check(!plan.Fits("plant", goal, 0), "furniture cannot overlap");
        builder.PickUp(desk);
        await PointAt(MiddleOf(from, size));
        builder.Cancel();
        Check(desk.Cell == goal, "cancelling puts a held piece back");
        builder.Undo();
        await Pause(0.1);
        Check(desk.Cell == from && Saved(from), "undo returns the desk");
        Check(mine.Robot.GlobalPosition.DistanceTo(desk.SeatTransform.Origin) < 0.05f, "a seated robot moves with its desk");
        var money = plan.Balance;
        builder.Delete(desk);
        Check(!plan.Items.ContainsKey(desk.Id) && plan.Balance == money + desk.Kind.Price && mine.Desk is { } other && other != desk && mine.Robot.Walking, "when its desk is sold, a robot goes to another one");
        builder.Undo();
        Check(plan.Items.ContainsKey(desk.Id) && plan.Balance == money, "which can be undone");
        var before = plan.Items.Count;
        builder.Take("plant");
        await PointAt(MiddleOf(new(30, 20), Vector2I.One));
        Press(Key.R, 'r');
        var spot = builder.Held!.Cell;
        Check(builder.Drop(false) && plan.Items.Count == before + 1, $"a new piece can be placed at {spot}");
        Press(Key.Escape);
        Check(_office.Mode == Mode.View, "Escape closes build mode");
        await Pause(0.8);

        _office.ShowOutside(false);
        Check(Kind("watched").Length == 0 && Kind("sub").Length == 0, "outside sessions can be hidden");
        await Pause(0.3);
        _office.ShowOutside(true);
        Check(Kind("sub").Length == 2 && Kind("watched") is [var again] && again.View.AllText().Contains("Tidy up the shaders"), "and shown again with their screens intact");

        _office.SetMode(Mode.Walk);
        await Pause(1);
        _office.SetMode(Mode.View);

        var worker = mine.Worker;
        _office.EndSession(mine.Data.Id);
        if (_office.Hud.DialogOpen)
        {
            Check(mine.Data.State is "working" or "attention", "ending a busy session asks first");
            _office.Hud.CloseDialog();
            _office.Bridge.Send(new { t = "close", id = mine.Data.Id });
        }
        await Until("a session can be ended", () => Kind("managed").Length == 0);
        Check(worker is { Tasks.Count: 0, Showing: null, Desk: not null } && worker.Desk.Occupant == worker.Data.Id, "and its robot stays at its desk");
        await CheckCodex();
    }

    /// <summary>A session can run in Codex as well, and shows that by what its robot looks like.</summary>
    private async Task CheckCodex()
    {
        async Task Open()
        {
            Press(Key.N, 'n');
            await Until("the project list fills", () => _office.Hud.ProjectCount > 0 && !Buttons("Start")[0].Disabled);
        }
        ItemList Conversations() => _office.Hud.FindChildren("*", "ItemList", true, false).Cast<ItemList>().Last(l => l.IsVisibleInTree());
        Button Of(string name) => Buttons(name).Single();

        await Open();
        Check(Of("Claude Code").ButtonPressed && !Of("Codex").ButtonPressed, "a new conversation runs in Claude Code at first");
        Conversations().Select(1);
        Conversations().EmitSignal(ItemList.SignalName.ItemSelected, 1);
        Check(Of("Codex").Disabled && Of("Claude Code").ButtonPressed, "an earlier one goes on in what it was started with");
        Conversations().Select(0);
        Conversations().EmitSignal(ItemList.SignalName.ItemSelected, 0);
        Of("Codex").EmitSignal(BaseButton.SignalName.Pressed);
        Check(Of("Codex").ButtonPressed && !Of("Claude Code").ButtonPressed, "Codex can be chosen for a new one");
        _office.Hud.Submit();
        await Until("Codex starts at a desk", () => Kind("managed") is [var a] && a.View.AllText().Contains("fake codex"));
        var codex = Kind("managed")[0];
        Check(codex.Data.Harness == "codex" && codex.Robot.Look == RobotModel.LookFor("codex"), "and its robot looks the part");
        Check(_office.Crew.Values.Where(w => w.Showing is { Data.Harness: "claude" }).All(w => w.Robot.Look == RobotModel.LookFor("claude")), "the others look as they did");
        foreach (var c in "hi") Press(Key.A + (c - 'a'), c);
        Press(Key.Enter);
        await Until("it answers", () => codex.View.AllText().Contains("did hi") && codex.Data is { State: "idle", Title: "hi" });

        Press(Key.Escape, shift: true);
        await Open();
        Check(Of("Codex").ButtonPressed, "the choice is remembered");
        _office.Hud.CloseDialog();
        _office.Bridge.Send(new { t = "close", id = codex.Data.Id });
        await Until("it ends", () => Kind("managed").Length == 0);
    }
}
