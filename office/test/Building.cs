using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Earning tokens, building with them on several storeys, and robots that have no desk.</summary>
public partial class Building : OfficeTest
{
    protected override async Task Run()
    {
        var (plan, builder) = (_office.Plan, _office.Builder);
        Check(plan.Desks.Count() == 3 && plan.HighestLevel == 0, "a new office is a small room on the ground");
        await Until("robots arrive", () => Kind("watched").Length == 1 && Kind("sub").Length == 2, 20);
        Check(plan.Balance == Plan.StartingMoney || plan.Earned > 0, "there is some money to begin with");
        await Until("the tokens that a session writes are earned, and not those it reads, less what one robot loses on three tasks", () => plan.Balance == Plan.StartingMoney + 2_500_000, 12);

        // ---- a robot without a desk ----
        Engine.TimeScale = 4;
        for (var i = 2; i <= 4; i++)
        {
            _office.Bridge.Send(new { t = "hire" });
            await Until($"robot {i} is hired", () => _office.Crew.Count == i);
            await Until("and starts when it arrives, with or without a desk", () => _office.Crew.Values.All(w => !w.Data.Arriving), 15);
        }
        Engine.TimeScale = 1;
        await Until("each task has a robot of its own", () => _office.Crew.Values.Count(w => w.Tasks.Count == 1) == 3);
        Check(plan.Balance == Plan.StartingMoney + 2_500_000 - 300_000, "each costs more than the one before");
        Press(Key.N, 'n');
        await Until("the project list fills", () => _office.Hud.ProjectCount > 0);
        await Pause(0.3);
        _office.Hud.Submit();
        await Until("a new agent arrives", () => Kind("managed").Length == 1);
        var mine = Kind("managed")[0];
        Check(_office.Crew.Values.Count(w => w.Desk != null) == 3 && mine is { Desk: null, Robot.NoDesk: true }, "there is no desk left for it");
        await Until("the user can use its laptop", () => _office.Current == mine.Data.Id && mine.View.AllText().Contains("fake claude"));
        foreach (var c in "hello") Press(Key.A + (c - 'a'), c);
        await Until("typing reaches the console", () => mine.View.AllText().Contains("hello"));
        Engine.TimeScale = 4;
        await Until("it finds a place to stand inside", () => !mine.Robot.Walking && plan.IsFree(mine.Robot.Floor), 15);
        Engine.TimeScale = 1;
        await Pause(0.8);
        var half = Robot.LaptopScreenSize / 2;
        await PointAt(mine.Robot.LaptopScreen.GlobalTransform * new Vector3(-half.X * 0.99f, half.Y * 0.98f, 0));
        Check(_office.Rig.ConsoleCell(mine.View) == new Vector2I(0, 0), "the mouse finds its way on the laptop's screen");
        Press(Key.Escape, shift: true);
        Check(_office.Mode == Mode.View && !mine.Robot.Unseen, "Shift+Escape leaves the laptop");
        foreach (var state in new[] { "working", "idle", "attention" }) await CheckLaptop(mine.Robot, state);

        // ---- building ----
        Press(Key.B, 'b');
        await ZoomOut(6);
        long before = plan.Balance!.Value;
        builder.Use(Tool.Floor);
        await Drag(new(9.5f, 0, 0.5f), new(13.5f, 0, 7.5f));
        Check(plan.HasTile(0, new(13, 7)) && !plan.HasTile(0, new(14, 7)), "dragging lays a floor");
        Check(plan.Balance == before - 5 * 8 * Plan.FloorPrice(0), "and it costs tokens");
        builder.Use(Tool.Wall);
        await Drag(new(9, 0, 0), new(14, 0, 8), shift: true);
        Check(plan.Walls.Count(w => w.Key.X >= 9 && w.Key is { Level: 0 }) == 5 * 2 + 8 * 2, "Shift+drag puts walls around a room");
        var wall = new Edge(0, 9, 4, false);
        Check(plan.Walls[wall] == WallKind.Wall, "also in place of the windows that were there");
        Check(plan.WallBetween(new(8.5f, 0, 4.5f), new(9.5f, 0, 4.5f)), "one cannot walk through them");
        plan.Route(new(8.6f, 0, 4.6f), new(12, 0, 4), out var open);
        Check(!open, "so the new room cannot be reached");

        builder.Take("desk");
        await PointAt(new(12, 0, 4));
        Check(builder.Drop(false), "a desk fits in the new room");
        await Pause(0.2);
        Check(mine.Desk == null, "a desk behind walls is no use");
        builder.Use(Tool.Door);
        await Drag(new(9.1f, 0, 4.5f), new(9.1f, 0, 4.5f));
        Check(plan.Walls[wall] == WallKind.Door, "a door goes into the wall");
        Check(mine.Desk != null && mine.Robot.Walking, "and the robot sets out for its desk at once");
        Engine.TimeScale = 4;
        await Until("it sits down and is content", () => mine.Robot is { Seated: true, NoDesk: false }, 12);
        Engine.TimeScale = 1;
        Check(!plan.Fits("plant", new(18, 9), 0), "nothing may block the door");
        Check(plan.Wall([new(0, 12, 4, true)], WallKind.Wall).Problem != null, "walls cannot go through a desk");
        Check(plan.TakeUp(0, new(12, 4, 1, 1)).Problem != null, "the floor under a desk stays");

        await CheckCards();

        // ---- upstairs ----
        Check(plan.Floor(1, new(20, 20, 2, 2)).Problem != null, "an upper floor needs a room below");
        builder.Take("stairs");
        await PointAt(new(13.5f, 0, 3));
        Check(builder.Drop(false), "stairs can be placed");
        Press(Key.Pageup);
        Check(plan.ViewLevel == 1, "Page Up goes to the storey above");
        await Pause(0.8);
        builder.Use(Tool.Floor);
        before = plan.Balance!.Value;
        await Drag(new(0.5f, 3, 0.5f), new(13.5f, 3, 7.5f));
        Check(plan.Balance == before - 14 * 8 * 2 * Plan.FloorPrice(0), "floor on the second storey costs twice as much");
        Check(plan.TakeUp(1, new(0, 0, 1, 1)).Cost == -2 * Plan.FloorPrice(0) && Plan.FloorPrice(3) == 8 * Plan.FloorPrice(0), "selling it brings the same back, and each storey doubles again");
        Check(plan.HasTile(1, new(0, 0)) && plan.HighestLevel == 1, "a floor can be laid over the rooms below");
        Check(!plan.HasFloor(1, new(26, 6)) && plan.HasFloor(1, new(24, 6)), "with a hole where the stairs come up");
        builder.Take("sofa");
        await PointAt(new(4, 3, 4));
        Check(builder.Drop(false) && plan.Items.Values.Single(f => f.Type == "sofa").Level == 1, "furniture can be placed upstairs");
        Check(!plan.Fits("plant", new(26, 6), 0, 1), "but not over the stairs");
        builder.PickUp(mine.Desk!);
        await PointAt(new(6, 3, 5));
        Check(builder.Drop(false) && mine.Desk!.Level == 1, "and a desk can be moved there");
        await Pause(0.1);
        Check(mine.Robot.GlobalPosition.DistanceTo(mine.Desk!.SeatTransform.Origin) < 0.05f, "with its robot");
        Press(Key.Escape);
        Check(plan.IsShown(1), "the upper floor is in view");

        var up = plan.Route(Plan.Arrival, mine.Desk.Approach, out open);
        Check(open && up[^1].Y == 3 && up.Zip(up.Skip(1)).All(p => p.First.DistanceTo(p.Second) < 5.2f), "there is a way up the stairs");
        mine.Robot.StandAt(Plan.Arrival);
        _office.SetMode(Mode.Build); // sends everyone to their desks
        _office.SetMode(Mode.View);
        Engine.TimeScale = 4;
        var steps = 0;
        await Until("a robot climbs them to its desk", () =>
        {
            if (mine.Robot.Floor.Y is > 0.5f and < 2.5f) steps++;
            return mine.Robot.Seated;
        }, 15);
        Engine.TimeScale = 1;
        Check(steps > 3, "step by step");

        // ---- on foot ----
        var stairs = plan.Items.Values.Single(f => f.Kind.IsStairs);
        _office.SetMode(Mode.Walk);
        var walker = _office.Rig.GetChildren().OfType<CharacterBody3D>().Single();
        walker.GlobalPosition = stairs.GlobalTransform * new Vector3(0, 0, 2.4f);
        _office.Rig.Look = new(stairs.GlobalRotation.Y, 0);
        _office.Rig.TestMove = new(0, -1);
        await Until("the user can walk up the stairs", () => walker.GlobalPosition.Y > 2.95f, 6);
        _office.Rig.TestMove = null;
        await Pause(0.3);
        Check(MathF.Abs(walker.GlobalPosition.Y - 3) < 0.1f, "and stand on the floor above");
        _office.SetMode(Mode.View);

        // ---- money and saving ----
        _office.SetMode(Mode.Build);
        before = plan.Balance!.Value;
        var saved = JsonSerializer.Deserialize<Layout>(File.ReadAllText(Plan.LayoutFile), Bridge.Json)!;
        Check(saved.Spent == plan.Spent && saved.Floors!.Any(f => f.Level == 1) && saved.Walls.Count == plan.Walls.Count, "all of it is saved");
        var sofa = plan.Items.Values.Single(f => f.Type == "sofa");
        builder.Delete(sofa);
        Check(plan.Balance == before + sofa.Kind.Price, "selling a piece brings its price back");
        builder.Undo();
        Check(plan.Balance == before && plan.Items.Values.Any(f => f.Type == "sofa"), "undo takes the money again");
        var earned = plan.Earned;
        plan.Earned = plan.Spent + plan.CrewCost + 1000;
        builder.Take("plant");
        await PointAt(new(2.25f, plan.ViewLevel * 3, 6.25f));
        Check(!builder.Drop(false) && plan.Balance == 1000, "nothing can be bought without money");
        builder.Cancel();
        plan.Earned = earned;
        plan.StartOver();
        builder.Undo();
        Check(plan.HighestLevel == 1 && plan.Balance == before, "starting over can be undone");
        _office.SetMode(Mode.View);
    }

    /// <summary>The build bar has a card for everything, under the right tab.</summary>
    private async Task CheckCards()
    {
        var buttons = _office.Hud.FindChildren("*", "Button", true, false).Cast<Button>().ToList();
        Button Card(string name) => buttons.Single(b => b.GetChildCount() > 0 && b.FindChildren("*", "Label", true, false).Cast<Label>().Any(l => l.Text == name));
        void Click(Button b)
        {
            var at = b.GetGlobalRect().GetCenter();
            foreach (var pressed in new[] { true, false })
                GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });
        }
        var (sofa, wall) = (Card("Sofa"), Card("Wall"));
        Check(Catalog.Items.Values.All(k => Card(k.Name) != null) && wall.IsVisibleInTree() && !sofa.IsVisibleInTree(), "there is a card for everything, one category at a time");
        Click(buttons.Single(b => b.Text == "Break room"));
        await Pause(0.1);
        Check(sofa.IsVisibleInTree() && !wall.IsVisibleInTree(), "a tab shows another category");
        Click(sofa);
        Check(_office.Builder.Held?.Type == "sofa" && sofa.ButtonPressed, "clicking a card takes the piece and marks the card");
        await Pause(0.05);
        Click(sofa);
        Check(_office.Builder.Held == null && !sofa.ButtonPressed, "clicking it again puts it away");
        Click(buttons.Single(b => b.Text == "Building"));
        await Pause(0.1);
        Click(wall);
        Check(_office.Builder.Tool == Tool.Wall && wall.ButtonPressed, "tools work the same way");
        Press(Key.Escape);
        Check(_office.Builder.Tool == Tool.None && !wall.ButtonPressed, "and Escape puts them away");
        foreach (var name in new[] { "Desks", "Work", "Break room", "Decoration", "On the wall", "Building" })
        {
            Click(buttons.Single(b => b.Text == name));
            await Pause(0.1);
            var bar = wall.GetParent().GetParent().GetParent<Control>().GetGlobalRect();
            Check(bar.End.X <= 1600 && bar.End.Y <= 900 && bar.Size.Y < 230, $"the bar fits on the screen with {name} ({bar.Size.X:0} x {bar.Size.Y:0})");
        }
    }

    /// <summary>The laptop must lie on the fist, wherever the robot moves its arm.</summary>
    private async Task CheckLaptop(Robot robot, string state)
    {
        robot.SetState(state);
        await Pause(0.6);
        var worst = 0f;
        for (var end = Time.GetTicksMsec() + 1500; Time.GetTicksMsec() < end;)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var laptop = robot.LaptopScreen.GetParent<Node3D>().GetParent<Node3D>();
            worst = MathF.Max(worst, laptop.GlobalPosition.DistanceTo(robot.Fist(0)));
        }
        Check(worst < 0.13f && robot.LaptopScreen.IsVisibleInTree(), $"it holds on to its laptop while {state} ({worst:0.000} m from the fist)");
    }
}
