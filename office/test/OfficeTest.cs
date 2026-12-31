using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace AiOffice;

/// <summary>Opens the office without a window, runs one test in it and quits. Started by run.mjs.</summary>
public abstract partial class OfficeTest : Node
{
    protected Main _office = null!;
    private int _failures;

    public override async void _Ready()
    {
        if (DisplayServer.GetName() != "headless")
        {
            GD.PrintErr("Run this test with office/test/run.mjs, so that it does not take over the mouse and keyboard.");
            GetTree().Quit(1);
            return;
        }
        try
        {
            // Without a window it would be 64 pixels wide, and everything would be under some button.
            GetTree().Root.Size = new(1600, 900);
            OpenOffice();
            if (OpensWith != "") PressButton(OpensWith);
            await Run();
        }
        catch (Exception e)
        {
            Check(false, e.ToString());
        }
        GD.Print($"done, {_failures} failed");
        GetTree().Quit(_failures > 0 ? 1 : 0);
    }

    protected void OpenOffice()
    {
        _office = GD.Load<PackedScene>("res://main.tscn").Instantiate<Main>();
        AddChild(_office);
    }

    /// <summary>Closes the office and opens it again, with the same bridge.</summary>
    protected async Task Reopen(string mode = "")
    {
        _office.Bridge.Close();
        _office.QueueFree();
        await Pause(0.5);
        OpenOffice();
        if (mode != "") PressButton(mode);
    }

    protected void Check(bool ok, string what)
    {
        GD.Print($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    protected async Task Until(string what, Func<bool> test, double seconds = 8)
    {
        var end = Time.GetTicksMsec() + seconds * 1000;
        while (!test() && Time.GetTicksMsec() < end) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(test(), what);
    }

    protected async Task Pause(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    protected Main.Agent[] Kind(string kind) => _office.Agents.Values.Where(a => a.Data.Kind == kind).ToArray();

    protected void Press(Key code, char character = '\0', bool shift = false, bool ctrl = false)
    {
        foreach (var pressed in new[] { true, false })
            GetTree().Root.PushInput(new InputEventKey { Keycode = code, PhysicalKeycode = code, Unicode = character, ShiftPressed = shift, CtrlPressed = ctrl, Pressed = pressed });
    }

    protected Button[] Buttons(string text) => _office.Hud.FindChildren("*", "Button", true, false).Cast<Button>().Where(b => b.IsVisibleInTree() && b.Text == text).ToArray();

    /// <summary>Presses the button with this text. Prices behind it do not matter.</summary>
    protected void PressButton(string text)
    {
        var button = Buttons(text).FirstOrDefault() ?? _office.Hud.FindChildren("*", "Button", true, false).Cast<Button>().FirstOrDefault(b => b.IsVisibleInTree() && b.Text.StartsWith(text + "  "));
        Check(button != null, $"there is a button to press: {text}");
        button?.EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>Tells the office that the mouse moved. The real pointer stays where it is.</summary>
    protected async Task PointAt(Vector3 world, bool shift = false)
    {
        var at = _office.Rig.Camera.UnprojectPosition(world);
        GetTree().Root.PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at, ShiftPressed = shift });
        await Pause(0.1);
    }

    /// <summary>Drags the mouse from one point of the world to another. Again, only the office is told.</summary>
    protected async Task Drag(Vector3 from, Vector3 to, bool shift = false)
    {
        void Button(Vector3 world, bool pressed)
        {
            var at = _office.Rig.Camera.UnprojectPosition(world);
            GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at, ShiftPressed = shift });
        }
        await PointAt(from, shift);
        Button(from, true);
        await PointAt(to, shift);
        Button(to, false);
        await Pause(0.05);
    }

    /// <summary>Turns the mouse wheel, so that everything a test points at is in view and beside the controls.</summary>
    protected async Task ZoomOut(int notches)
    {
        for (var i = 0; i < notches; i++) GetTree().Root.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = new(800, 300), GlobalPosition = new(800, 300) });
        await Pause(0.8);
    }

    /// <summary>What to choose when the office asks, or nothing to leave that to the test.</summary>
    protected virtual string OpensWith => "Play";

    protected abstract Task Run();
}
