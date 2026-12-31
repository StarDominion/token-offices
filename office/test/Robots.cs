using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>What robots do with their bodies: typing, thinking and asking.</summary>
public partial class Robots : OfficeTest
{
    protected override async Task Run()
    {
        CheckModels();
        await CheckTyping();
        await Until("robots arrive", () => Kind("watched").Length == 1 && Kind("sub").Length == 2, 20);
        var big = Kind("watched")[0];
        Engine.TimeScale = 4;
        await Until("they sit down", () => _office.Agents.Values.All(a => a.Robot.Seated), 15);
        await Until("and are all at work", () => _office.Crew.Values.Sum(w => w.Data.Running) == 3);
        Engine.TimeScale = 1;
        await CheckOutput();

        big.Robot.SetState("working");
        await Pause(0.5);
        await CheckFists(big);

        big.Robot.SetState("working", thinks: true);
        await Until("a robot stops typing to think", () => big.Robot.Musing, 4);
        var chair = big.Desk!.Chair!;
        Engine.TimeScale = 6;
        await Until("it turns its chair while thinking", () => MathF.Abs(chair.Rotation.Y) > 2, 12);
        await Until("and leans back in it", () => chair.Rotation.X > 0.2f, 12);
        big.Robot.SetState("working");
        Check(!big.Robot.Musing, "using a tool ends the thinking at once");
        await Pause(2);
        Check(chair.Rotation.Length() < 0.05f, "and the chair faces the desk again");

        big.Robot.SetState("attention");
        var badge = big.Robot.FindChildren("*", "Label3D", true, false).Cast<Label3D>().Single(l => l.Text == "?");
        Check(badge.IsVisibleInTree(), "a question mark shows that it needs an answer");
        big.Robot.SetState("attention", asks: false);
        Check(badge.Text == "!", "an error shows an exclamation mark");
        big.Robot.SetState("working");
        Check(!badge.IsVisibleInTree(), "the mark goes away when work goes on");

    }

    private void CheckModels()
    {
        Check(RobotModel.LookFor("codex") != RobotModel.LookFor("claude") && RobotModel.LookFor("something new") == RobotModel.LookFor("claude"), "Codex has a look of its own, and what is unknown gets the usual one");
        foreach (var look in RobotModel.All) CheckModel(look);
    }

    /// <summary>The poses are worked out for these measures, so a new look must keep to them.</summary>
    private void CheckModel(RobotModel.Look look)
    {
        var node = new MeshInstance3D();
        AddChild(node);
        var materials = look.Materials(new StandardMaterial3D(), new StandardMaterial3D());
        Aabb Of(RobotModel.Part part)
        {
            look.Dress(node, part, materials);
            return node.GetAabb();
        }
        bool Near(float a, float b) => MathF.Abs(a - b) < 0.006f;
        foreach (var part in new[] { RobotModel.Part.LeftArm, RobotModel.Part.RightArm })
            Check(Of(part) is var arm && Near(arm.Position.Y, -0.45f) && Near(arm.End.Z, 0.06f), $"{look.Name}, {part}: the fist is where the poses expect it");
        foreach (var part in new[] { RobotModel.Part.LeftLeg, RobotModel.Part.RightLeg })
            Check(Of(part) is var leg && leg.Position.Y is > -0.491f and < -0.46f, $"{look.Name}, {part}: the sole meets the floor");
        Check(Of(RobotModel.Part.Torso).End.Z < 0.22f, $"{look.Name}: what is on the back fits in front of the chair's back");
        Check(Of(RobotModel.Part.Head) is var head && Near(head.Position.X, -head.End.X) && head.Position.Y is > -0.18f and < -0.15f, $"{look.Name}: the head sits on the neck");
        node.QueueFree();
    }

    private static Frame Rows(params (int Y, string Text)[] rows) => new()
    {
        Cols = TerminalView.DefaultCols, Rows = TerminalView.DefaultRows, CursorX = 0, CursorY = 20,
        Lines = rows.ToDictionary(r => r.Y, r => r.Text == "" ? Array.Empty<Run>() : [new Run(0, r.Text, 0xffffff, -1, 0, 1)]),
    };

    /// <summary>Only text that is really new is typed out.</summary>
    private async Task CheckTyping()
    {
        var view = new TerminalView();
        AddChild(view);
        view.Apply(Rows((0, "one"), (1, "* Working (1s)")));
        Check(view.Unwritten == 0, "without anyone typing, text is there at once");
        view.TypesOut = true;
        const string command = "a command that is new here";
        view.Apply(Rows((1, command), (2, "* Working (2s)")));
        Check(view.Unwritten == command.Length, "with someone typing, only the new row is still to be written");
        await Pause(0.4);
        var left = view.Unwritten;
        Check(left > 0 && left < command.Length, $"it appears bit by bit ({left} of {command.Length} left)");
        view.Apply(Rows((0, command), (1, "* Working (3s)"), (2, "")));
        Check(view.Unwritten == left, "a row that moves up goes on where it was");
        view.Apply(Rows((0, command + ", and more")));
        Check(view.Unwritten == left + 10, "and so does one that gets longer");
        await Until("until all of it is there", () => view.Unwritten == 0, 3);
        view.Apply(Rows(Enumerable.Range(0, 30).Select(y => (y, new string((char)('A' + y), 100))).ToArray()));
        Check(view.Unwritten == 3000, "a whole screen is typed too");
        await Until("but does not take long", () => view.Unwritten == 0, 3);
        view.Apply(Rows((3, "something else entirely")));
        view.TypesOut = false;
        Check(view.Unwritten == 0, "when the typing ends, the rest appears");
        view.QueueFree();
    }

    /// <summary>A subagent uses a tool, and its robot types that on the screen.</summary>
    private async Task CheckOutput()
    {
        var a = Kind("sub").First(s => s.Data.Title == "Look through the shaders");
        var file = Directory.GetFiles(System.Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")!, "agent-a1.jsonl", SearchOption.AllDirectories).Single();
        const string command = "make every one of the planets a little bit rounder than before";
        File.AppendAllText(file, "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Bash\",\"input\":{\"command\":\"" + command + "\"}}]}}\n");
        await Until("new output reaches the screen of a robot", () => a.View.AllText().Contains(command));
        Check(a.Robot.Typing && a.View.Unwritten > 0, $"which types it out ({a.View.Unwritten} characters to go)");
        await Until("to the end", () => a.View.Unwritten == 0, 4);
        Check(a.Robot.Typing, "before it stops typing");
    }

    /// <summary>Both fists must rise high, and come down on the keyboard rather than in the air or the desk.</summary>
    private async Task CheckFists(Main.Agent a)
    {
        var keyboard = a.Desk!.GlobalTransform * new Vector3(0, 0.787f, -0.25f);
        float low = 9, high = 0, off = 0;
        var end = Time.GetTicksMsec() + 6000;
        while (Time.GetTicksMsec() < end)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (var i = 0; i < 2; i++)
            {
                var fist = a.Desk.GlobalTransform.AffineInverse() * a.Robot.Fist(i);
                var gap = fist.Y - 0.06f - 0.787f;
                (low, high) = (MathF.Min(low, gap), MathF.Max(high, gap));
                if (gap < 0.02f) off = MathF.Max(off, MathF.Max(MathF.Abs(fist.X) - 0.22f, MathF.Abs(fist.Z + 0.25f) - 0.075f));
            }
        }
        GD.Print($"     fists {low:0.000} to {high:0.000} m over the keyboard, {off:0.000} m beside it");
        Check(low is > -0.03f and < 0.015f && high > 0.2f && off < 0.04f, "a robot hammers on its keyboard with its fists");
    }
}
