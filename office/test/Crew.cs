using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>One robot with too much to do, hiring help, and what robots have to show for their work.</summary>
public partial class Crew : OfficeTest
{
    private static int Sheets(Furniture desk) => desk.GetChildren().OfType<Node3D>().Where(n => n.Position == desk.Tray).Sum(n => n.GetChildCount());
    private static int Tabs(Furniture desk) => desk.Screen!.GetChildren().Sum(n => n.GetChildCount());

    protected override async Task Run()
    {
        var plan = _office.Plan;
        await Until("a session and its subagents are there", () => _office.Agents.Count == 3, 20);
        var first = _office.Crew.Values.Single();
        Check(first.Data.Paid == 0 && first.Tasks.Count == 3, "a new office has one robot, which gets all the tasks");
        await Until("three tasks at once cost half of the tokens", () => first.Data is { Running: 3, Share: 0.5 });
        await Until("and that is what is earned", () => plan.Balance == Plan.StartingMoney + 2_500_000, 12);
        await Until("commands are counted", () => first.Data is { Commands: 1, Tokens: 2_500_000 });

        // ---- tabs ----
        Check(first.Desk != null && Tabs(first.Desk) == 3, "its screen has a tab for each");
        var seen = new HashSet<string>();
        Engine.TimeScale = 5;
        await Until("it keeps switching between them", () => { if (first.Showing is { } a) seen.Add(a.Data.Id); return seen.Count == 3; }, 12);
        var boss = Kind("watched")[0];
        _office.GoTo(boss.Data.Id);
        var stayed = true;
        for (var end = Time.GetTicksMsec() + 2500; Time.GetTicksMsec() < end;)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            stayed &= first.Showing == boss;
        }
        Engine.TimeScale = 1;
        Check(stayed, "but not while the user is looking");
        _office.SetMode(Mode.View);

        // ---- hiring ----
        var before = plan.Balance!.Value;
        _office.Builder.Remember();
        PressButton("Hire robot");
        Check(_office.Hud.DialogOpen, "hiring asks first");
        PressButton("Hire");
        await Until("a second robot comes in", () => _office.Crew.Count == 2);
        var second = _office.Crew.Values.Last();
        Check(plan.Balance == before - 50_000 && second.Data.Paid == 50_000, "it costs tokens");
        Check(second.Data.Arriving && second.Tasks.Count == 0, "and has nothing to do on its way in");
        _office.Builder.Undo();
        Check(plan.Balance == before - 50_000 && _office.Crew.Count == 2, "undoing building work does not bring that money back");
        Engine.TimeScale = 4;
        var early = false;
        await Until("it sits down at a desk of its own", () => { early |= !second.Robot.Seated && second.Tasks.Count > 0; return second.Robot.Seated && second.Desk != first.Desk; }, 15);
        Engine.TimeScale = 1;
        await Until("and takes over a task", () => first.Tasks.Count == 2 && second.Tasks.Count == 1);
        Check(!early, "but not before");
        await Until("so fewer tokens are lost", () => first.Data.Share == 0.75 && second.Data is { Share: 1, Arriving: false });
        var saved = JsonSerializer.Deserialize<Layout>(File.ReadAllText(Plan.LayoutFile), Bridge.Json)!;
        Check(saved.Items.Single(i => i.Id == second.Desk!.Id).Robot == second.Data.Id, "which it keeps");

        _office.ShowOutside(false);
        Check(_office.Agents.Count == 0 && _office.Crew.Count == 2 && Label(first.Robot, "Working outside the office"), "with outside sessions hidden, the robots stay and go on with them");
        _office.ShowOutside(true);
        Check(_office.Agents.Count == 3, "and they can be shown again");

        // ---- papers ----
        Check(Sheets(first.Desk!) + Sheets(second.Desk!) == 0, "there are no papers yet");
        Press(Key.N, 'n');
        await Until("the project list fills", () => _office.Hud.ProjectCount > 0);
        await Pause(0.3);
        _office.Hud.Submit();
        await Until("a new session goes to a robot", () => Kind("managed").Length == 1);
        var mine = Kind("managed")[0];
        var worker = mine.Worker;
        var (started, ended) = (worker.Data.Started, worker.Data.Ended);
        Check(worker == second, "to the one with the least to do");
        _office.Bridge.Send(new { t = "close", id = mine.Data.Id });
        await Until("it is closed", () => Kind("managed").Length == 0);
        await Until("the robot has finished a task", () => worker.Data.Ended == ended + 1 && worker.Data.Started == started);
        Check(_office.Crew.ContainsKey(worker.Data.Id) && !worker.Robot.Leaving, "and stays");
        Check(Sheets(worker.Desk!) == 1, "with a sheet of paper on its desk");
        foreach (var (count, things) in new[] { (9, 9), (10, 1), (37, 10), (245, 11), (5000, 23) })
        {
            worker.Desk!.ShowPapers(count);
            Check(Sheets(worker.Desk) == things, $"{count} papers are {things} things on the pile");
        }

        // ---- ranks ----
        _office.Hud.CloseDialog();
        OpenCard(second);
        Check(_office.Hud.DialogOpen && Texts().Any(t => t.StartsWith("Doing now\nTasks started")), "the list opens a card with what a robot has done");
        _office.Hud.CloseDialog();
        Check(first.Showing != null, "a robot is busy");
        await Pause(0.8);
        await PointAt(first.Robot.GlobalPosition + new Vector3(0, 1, 0));
        ClickHere();
        Check(_office.Mode == Mode.View && _office.Hud.DialogOpen && Texts().Contains(first.Data.Name) && Texts().Any(t => t.StartsWith("Doing now\nTasks started")), "clicking it in the office opens the same card");
        _office.Hud.CloseDialog();
        await PointAt(first.Desk!.Screen!.GlobalPosition);
        ClickHere();
        Check(_office.Mode == Mode.Desk && _office.Current == first.Showing!.Data.Id, "and clicking its desk goes to the console");
        _office.SetMode(Mode.View);
        var head = first.Robot.FindChildren("*", "MeshInstance3D", true, false).Count;
        first.Robot.ShowRank("Prestige 1, level 1", 1);
        Check(first.Robot.FindChildren("*", "MeshInstance3D", true, false).Count > head && Label(first.Robot, "Prestige 1, level 1"), "prestige brings a crown");

        // ---- letting go ----
        OpenCard(second);
        PressButton("Let go…");
        var desk = second.Desk!;
        PressButton("Let go");
        await Until("a robot can be let go", () => _office.Crew.Count == 1);
        Check(plan.Balance == before && second.Robot.Leaving && second.Robot.Fate != null, "its price comes back, and it heads for the shredder");
        Check(first.Tasks.Count == 3 && desk is { Occupant: "", Robot: "" } && Sheets(desk) == 0, "its tasks go to the other, and its desk is cleared");
        OpenCard(first);
        Check(!Buttons("Let go…").Any(), "the last one has to stay");
        _office.Hud.CloseDialog();
    }

    /// <summary>Clicks where the office was last told that the mouse is.</summary>
    private void ClickHere()
    {
        foreach (var pressed in new[] { true, false })
            GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = _office.Rig.Pointer, GlobalPosition = _office.Rig.Pointer });
    }

    /// <summary>Clicks on a robot in the list.</summary>
    private void OpenCard(Main.Worker w) => Buttons("").Single(b => b.FindChildren("*", "Label", true, false).Cast<Label>().Any(l => l.Text.StartsWith(w.Data.Name))).EmitSignal(BaseButton.SignalName.Pressed);

    private string[] Texts() => _office.Hud.FindChildren("*", "Label", true, false).Cast<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToArray();
    private static bool Label(Robot robot, string text) => robot.FindChildren("*", "Label3D", true, false).Cast<Label3D>().Any(l => l.Text.StartsWith(text));
}
