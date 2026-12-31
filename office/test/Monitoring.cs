using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>The choice when the office opens, and Monitor: a robot for every agent, and nothing to pay.</summary>
public partial class Monitoring : OfficeTest
{
    protected override string OpensWith => "";

    private string[] Texts() => _office.Hud.FindChildren("*", "Label", true, false).Cast<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToArray();
    private static bool Label(Robot robot, string text) => robot.FindChildren("*", "Label3D", true, false).Cast<Label3D>().Any(l => l.Text.StartsWith(text));

    private const string Layout = "layout.json", Robots = "robots.json";

    /// <summary>Closes the office and opens it again, with the same bridge.</summary>
    private async Task Reopen(string mode)
    {
        _office.Bridge.Close();
        _office.QueueFree();
        await Pause(0.5);
        OpenOffice();
        PressButton(mode);
    }

    protected override async Task Run()
    {
        // An office of Play from earlier, with a second robot and something that was bought.
        var (layout, robots) = (Path.Combine(Bridge.Home, Layout), Path.Combine(Bridge.Home, Robots));
        File.WriteAllText(layout, "{ \"spent\": -87000, \"knowsShredders\": true, \"floors\": [ { \"level\": 0, \"x\": 0, \"z\": 0, \"width\": 9, \"depth\": 8 } ], \"walls\": [], \"items\": [ { \"id\": \"1\", \"type\": \"desk\", \"x\": 7, \"z\": 4, \"turns\": 0 }, { \"id\": \"2\", \"type\": \"desk\", \"x\": 12, \"z\": 4, \"turns\": 0 }, { \"id\": \"3\", \"type\": \"sofa\", \"x\": 2, \"z\": 11, \"turns\": 0 } ] }");
        File.WriteAllText(robots, "{ \"robots\": [ { \"id\": \"1\", \"name\": \"Ada\", \"commands\": 150 }, { \"id\": \"2\", \"name\": \"Bob\", \"paid\": 50000 } ] }");
        var before = (File.ReadAllText(layout), File.ReadAllText(robots));
        var plan = _office.Plan;
        // ---- choosing ----
        Check(_office.Hud.DialogOpen && Buttons("Monitor").Length == 1 && Buttons("Play").Length == 1, "the office asks how to use it");
        Check(Buttons("Play")[0].HasFocus() && Buttons("Build").Length == 0, "with what was chosen last at hand, and nothing else");
        Press(Key.Escape);
        Press(Key.B, 'b');
        await Until("the bridge is there meanwhile", () => _office.Bridge.IsOpen, 15);
        await Pause(1);
        Check(_office.Hud.DialogOpen && _office.Mode == Mode.View && _office.Crew.Count == 0 && plan.Items.Count == 0, "nothing happens until there is an answer");
        PressButton("Monitor");
        Check(!_office.Hud.DialogOpen && Buttons("Build").Length == 1 && !_office.Hud.FindChildren("*", "Button", true, false).Cast<Button>().Any(b => b.IsVisibleInTree() && b.Text.StartsWith("Hire")), "in Monitor nobody can be hired");
        var file = new ConfigFile();
        file.Load(Path.Combine(Bridge.Home, "office.cfg"));
        Check(file.GetValue("office", "monitor", false).AsBool(), "the choice is remembered");

        // ---- the office ----
        Check(plan.Items.Values.All(f => plan.Fits(f.Type, f.Cell, f.Turns, f.Level, f)), "everything in the first office stands where it could be put");
        Check(plan.Desks.Count() == 12 && plan.Desks.All(d => { plan.Route(Plan.Arrival, d.Approach, out var arrives); return arrives; }), "and every desk can be reached");

        // ---- a robot for each ----
        await Until("a session and its subagents are there", () => _office.Agents.Count == 3, 20);
        Check(_office.Crew.Count == 3 && _office.Crew.Values.All(w => w is { Tasks.Count: 1, Desk: not null } && w.Data.Agent == w.Tasks[0].Data.Id), "each with a robot and a desk of its own");
        var boss = Kind("watched")[0];
        await Until("the robot shows what its agent has written", () => boss.Worker.Data is { Tokens: 5_000_000, Commands: 1 } && Label(boss.Robot, "5M tokens"), 12);
        Check(Kind("sub").All(a => a.Worker.Data.Tokens == 0), "and nobody else's");
        await Until("nothing is lost, and all of it is counted", () => plan.Balance == 5_000_000 && Texts().Contains("5M tokens"));
        await Until("the list has one entry for each agent", () => Texts().Contains("Agents") && Texts().Contains("5M") && !Texts().Any(t => t.StartsWith(boss.Worker.Data.Name)));

        // ---- the card ----
        await PointAt(boss.Robot.GlobalPosition + new Vector3(0, 0.4f, 0));
        foreach (var pressed in new[] { true, false })
            GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = _office.Rig.Pointer, GlobalPosition = _office.Rig.Pointer });
        Check(_office.Hud.DialogOpen && Texts().Contains(boss.Worker.Data.Name) && Texts().Any(t => t.EndsWith($"\n1\n0\n{5_000_000:N0}")), "clicking the robot shows the numbers of its agent");
        Check(Buttons("Let go…").Length == 0 && Buttons("New task").Length == 0, "which cannot be let go");
        PressButton("Go to console");
        Check(_office.Mode == Mode.Desk && _office.Current == boss.Data.Id && !_office.Hud.DialogOpen, "and leads to its console");
        _office.SetMode(Mode.View);

        // ---- coming and going ----
        _office.ShowOutside(false);
        Check(_office.Crew.Count == 0 && _office.Agents.Count == 0 && plan.Desks.All(d => d.Occupant == ""), "robots of hidden sessions are not in the office");
        _office.ShowOutside(true);
        Check(_office.Crew.Count == 3 && _office.Agents.Count == 3, "and come back with them");
        Press(Key.N, 'n');
        await Until("the project list fills", () => _office.Hud.ProjectCount > 0);
        await Pause(0.3);
        _office.Hud.Submit();
        await Until("a new agent brings a robot", () => Kind("managed").Length == 1 && _office.Crew.Count == 4);
        var mine = Kind("managed")[0];
        Check(mine.Worker.Tasks.Count == 1 && mine.Desk != null, "which has a desk too");
        await Until("the user is there at once", () => _office.Current == mine.Data.Id);
        var (robot, desk) = (mine.Robot, mine.Desk!);
        _office.Bridge.Send(new { t = "close", id = mine.Data.Id });
        await Until("it leaves when the agent is done", () => _office.Crew.Count == 3 && robot.Leaving);
        Check(robot.Fate == null && desk.Occupant == "" && _office.Mode == Mode.View && _office.Agents.Count == 3, "by the door, and its desk is free");

        // ---- building ----
        Press(Key.B, 'b');
        await Pause(0.7);
        Check(!Texts().Any(t => t is "75k" or "Full refund"), "nothing has a price");
        plan.Earned = 0;
        _office.Builder.Take("control_desk");
        await PointAt(new(15.5f, 0, 10.5f));
        Check(_office.Builder.Drop(false) && plan.Balance == 0 && plan.Desks.Count() == 13, "and building is free");
        _office.Builder.Undo();
        Check(plan.Desks.Count() == 12, "with undo as always");
        plan.Restore(plan.Snapshot());
        plan.Save();
        Check(File.Exists(Path.Combine(Bridge.Home, "monitor", "layout.json")) && (File.ReadAllText(layout), File.ReadAllText(robots)) == before, "the save of Play is left alone");

        // ---- going back ----
        plan.Add("cactus", new(30, 20), 0);
        plan.Save();
        await Reopen("Play");
        await Until("Play goes on with its own robots", () => _office.Crew.Count == 2 && _office.Agents.Count == 3, 15);
        Check(_office.Crew["1"].Data is { Name: "Ada", Level: 2 } && _office.Crew["2"].Data is { Name: "Bob", Paid: 50_000 }, "which are what they were");
        Check(_office.Plan.Items.Count == 3 && _office.Plan.Items["3"].Type == "sofa" && _office.Plan.Spent == -87_000, "in the office that was built there");
        Check(_office.Plan.Balance == 5_000_000 + 87_000 - 50_000, "with its money, and what was written during Monitor");
        await Reopen("Monitor");
        await Until("and Monitor goes on too", () => _office.Crew.Count == 3 && _office.Crew.Values.All(w => w.Tasks.Count == 1), 15);
        Check(_office.Plan.Items.Values.Count(f => f.Type == "cactus") == 1 && _office.Plan.Desks.Count() == 12, "with what was built there");
    }
}
